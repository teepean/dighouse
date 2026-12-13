using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Dighouse;

/// The New project page: a name, a question, and an area picked on the map, with the open lidar that covers it. The
/// map is a MapLibre page in WebView2 (Web/newproject.js), where the Mac uses MapKit.
public sealed partial class NewProjectView : View
{
    static AppState App => Dighouse.App.State;

    sealed record Place(string Name, double Lat, double Lon, double Span);
    sealed record Coverage(string Id, string Title, string Source, string Collected, string Needs);

    static readonly double[] Sizes = [0.3, 0.6, 1, 1.5, 2];

    readonly StartingPoint point;
    string name, question, query = "";
    string[] box;
    double size = 0.6;
    List<Place> places = [];
    bool searching, showEdges, busy, started, wide = true;
    /// How the page was last laid out, so a redraw lays it out again only when the width crosses 820.
    bool? laid;
    bool inGitHub;
    string? searchProblem, coverageProblem, problem;
    List<Coverage>? coverage;
    int asked;
    /// The name Dighouse suggested from the map, replaced while the person has not typed their own.
    string suggested = "";
    /// The place chosen by name and the box it gave, so the project is named after it while the area stays there.
    (string name, string[] box)? picked;

    /// The page is laid out once, so the map is made once: a redraw changes the form and leaves the map alone.
    readonly Grid root = new();
    readonly ScrollViewer formScroll = Ui.Scroll(null!);
    readonly Control line = Pieces.Hairline(vertical: true);
    readonly AreaMap map;

    public NewProjectView(StartingPoint point)
    {
        this.point = point;
        (name, question, box) = (point.Name, point.Question, [.. point.Box]);
        inGitHub = point.InGitHub && Paths.GithubProblem is null;
        map = new AreaMap(this);
        root.Background = Dighouse.Theme.Bg;
        root.Children.Add(formScroll);
        root.Children.Add(line);
        root.Children.Add(map);
        SizeChanged += (_, e) =>
        {
            var now = e.NewSize.Width >= 820;
            if (now != wide) { wide = now; Later(); }
        };
    }

    double[]? Numbers
    {
        get
        {
            var n = box.Select(b => double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : (double?)null).OfType<double>().ToArray();
            return n.Length == 4 && n[0] < n[2] && n[1] < n[3] ? n : null;
        }
    }

    double? AreaKm2 => Numbers is { } n ? (n[2] - n[0]) * 111.32 * Math.Cos((n[1] + n[3]) / 2 * Math.PI / 180) * (n[3] - n[1]) * 110.54 : null;

    bool Valid => name.Trim().Length > 0 && Numbers is not null;

    void SetCentre(double lat, double lon)
    {
        double dLat = size / 110.54 / 2, dLon = size / (111.32 * Math.Cos(lat * Math.PI / 180)) / 2;
        box = new[] { lon - dLon, lat - dLat, lon + dLon, lat + dLat }.Select(n => n.ToString("F5", CultureInfo.InvariantCulture)).ToArray();
        map.Later();
        _ = CheckCoverage();
        _ = SuggestName();
    }

    /// Wide, the form at the left and the map filling the rest; narrow, the map above the form.
    void Lay()
    {
        if (laid == wide) return;
        laid = wide;
        root.ColumnDefinitions.Clear();
        root.RowDefinitions.Clear();
        if (wide)
        {
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(400) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(formScroll, 0); Grid.SetRow(formScroll, 0);
            Grid.SetColumn(line, 1); Grid.SetRow(line, 0);
            Grid.SetColumn(map, 2); Grid.SetRow(map, 0);
            line.IsVisible = true;
        }
        else
        {
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(300) });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(map, 0); Grid.SetRow(map, 0);
            Grid.SetColumn(formScroll, 0); Grid.SetRow(formScroll, 1);
            line.IsVisible = false;
        }
    }

    protected override Control Build()
    {
        Watch(App.Engine, nameof(Engine.ToolsReady));
        if (!started)
        {
            started = true;
            if (Numbers is { } n)
            {
                var km = (n[3] - n[1]) * 110.54;
                size = Sizes.MinBy(s => Math.Abs(s - km));
                _ = CheckCoverage();
            }
            // Started from a typed place name: look it up and take the best match.
            else if (point.Search is { } place) { query = place; Search(pickFirst: true); }
            _ = App.LoadSurveys();
        }
        Lay();
        formScroll.Content = Form().Margin(wide ? 24 : 20);
        return root;
    }

    static Control Labeled(string label, params Control?[] content) => Ui.V(8, [Ui.Text(label, 12.5, Ui.Semibold), .. content]);

    sealed class Choice : Pressable
    {
        readonly bool selected, outlined;

        public Choice(string title, bool selected, bool outlined, Action action)
        {
            (this.selected, this.outlined) = (selected, outlined);
            Content = Ui.Text(title, 12, color: selected ? Dighouse.Theme.Text : Dighouse.Theme.Dim);
            Padding = new Thickness(10, 0, 10, 0);
            Height = outlined ? 26 : 24;
            CornerRadius = new CornerRadius(13);
            BorderThickness = new Thickness(outlined ? 1 : 0);
            BorderBrush = Dighouse.Theme.Line;
            this.Named(title);
            On(action);
        }

        protected override void Show()
        {
            Background = selected ? Dighouse.Theme.Ink(0.12) : Hovering ? Dighouse.Theme.Ink(0.05) : Dighouse.Theme.Clear;
            Opacity = IsEnabled ? 1 : 0.4;
        }
    }

    Control Form()
    {
        var parts = new List<Control?>
        {
            Ui.V(4, Ui.Text("New project", 22, Ui.Bold),
                Ui.Text(point.Kind == StartingPoint.Kinds.Own ? "A project is one question about one area."
                    : point.Kind == StartingPoint.Kinds.Chat ? $"Filled in from the chat “{point.Title}”. Once the project is made, the chat moves into it" + (point.SearchNow ? " and the whole search starts." : ".")
                    : $"Starting from {point.Title}. You can change anything below.", 13, color: Dighouse.Theme.Dim, wrap: true)),
        };
        var create = new PrimaryButton(point.SearchNow ? "Create and search" : "Create project", action: Create) { IsEnabled = !busy && Valid && App.Engine.ToolsReady };
        var hint = Ui.Text("", 12, color: Dighouse.Theme.Faint).Right();
        void Ready()
        {
            create.IsEnabled = !busy && Valid && App.Engine.ToolsReady;
            hint.Text = Valid ? "" : Numbers is null ? "Click the map to place the area first." : "Give the project a name.";
            hint.IsVisible = !(Valid);
        }

        var nameField = Pieces.Field("Project name");
        nameField.Text = name;
        nameField.TextChanged += (_, _) => { name = nameField.Text; Ready(); };
        parts.Add(Labeled("Name", nameField));

        var questionField = Pieces.Field("What should this search answer?");
        (questionField.Text, questionField.TextWrapping, questionField.AcceptsReturn) = (question, TextWrapping.Wrap, false);
        questionField.TextChanged += (_, _) => question = questionField.Text;
        parts.Add(Labeled("Question", questionField));

        var area = new List<Control?>();
        var find = Pieces.Field("Find a place, or paste lat, lon");
        find.Text = query;
        var go = new SecondaryButton("Find", action: () => Search(false)) { IsEnabled = !searching && query.Trim().Length > 0 };
        find.TextChanged += (_, _) => { query = find.Text; go.IsEnabled = !searching && query.Trim().Length > 0; };
        find.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Search(false); } };
        area.Add(Ui.H(8, find.Fill(), go));
        if (searching) area.Add(new DigIndicator().Left());
        if (searchProblem is not null) area.Add(Ui.Text(searchProblem, 12.5, color: Dighouse.Theme.Amber, wrap: true));
        if (places.Count > 0)
        {
            var rows = places.Select(place => (Control)new RowButton(Ui.Text(place.Name, 12.5, lines: 2), action: () =>
            {
                map.Go(place.Lat, place.Lon, place.Span);
                places = [];
                SetCentre(place.Lat, place.Lon);
                picked = (place.Name, box);
                Later();
            }) { Padding = new Thickness(10, 4, 10, 4) }.Named(place.Name)).ToArray();
            area.Add(Pieces.Panel(Ui.V(0, rows), 4, 10));
        }
        var sizes = new List<Control?> { Ui.Text("Size", 12.5, color: Dighouse.Theme.Dim) };
        sizes.AddRange(Sizes.Select(km => new Choice(km < 1 ? $"{(int)(km * 1000)} m" : $"{Words.Number(km)} km", size == km, false, () =>
        {
            size = km;
            if (Numbers is { } n) SetCentre((n[1] + n[3]) / 2, (n[0] + n[2]) / 2);
            Later();
        })));
        area.Add(Ui.H(8, sizes.ToArray()).Left());
        var edges = Ui.H(4, Glyph.Make(showEdges ? "chevron.down" : "chevron.right", 8.5 * Dighouse.Theme.Scale, medium: true, Dighouse.Theme.Dim), Ui.Text("Edges in degrees", 12.5, color: Dighouse.Theme.Dim),
            AreaKm2 is { } km2 ? Ui.Text($"· {km2:F2} square km", 12.5, color: Dighouse.Theme.Faint) : null);
        area.Add(new PlainButton(edges, () => { showEdges = !showEdges; Later(); }).Left().Named("Edges in degrees"));
        if (showEdges)
        {
            var fields = new[] { "West", "South", "East", "North" }.Select((label, i) =>
            {
                var field = Pieces.Field(label, 12);
                field.Text = box[i];
                field.TextChanged += (_, _) => { box[i] = field.Text.Trim(); Ready(); };
                field.LostFocus += (_, _) => { map.Later(); _ = CheckCoverage(); };
                return (Control)field.Fill();
            }).ToArray();
            area.Add(Ui.H(6, fields));
        }
        if (AreaKm2 is > 6)
            area.Add(Ui.Text("This is a large area. The ground is fetched in pieces under 6 square km, so a first project is quicker when it is small.", 12, color: Dighouse.Theme.Amber, wrap: true));
        area.Add(Ui.Text("The area is stored privately in the project and stays on this computer.", 12, color: Dighouse.Theme.Faint, wrap: true));
        parts.Add(Labeled("Area", area.ToArray()));

        parts.Add(Labeled("Open data here", CoverageList()));

        var folder = Ui.H(6, new Choice(Paths.Short(Paths.ProjectsHome), !inGitHub, true, () => { inGitHub = false; Later(); }),
            new Choice("Work out of my GitHub folder", inGitHub, true, () => { inGitHub = true; Later(); }) { IsEnabled = Paths.GithubProblem is null }
                .Tip(Paths.GithubProblem ?? $"Makes the project in {Paths.Short(Paths.GithubHome)}, for people who keep their work there.")).Left();
        parts.Add(Labeled("Folder", folder,
            Ui.Text($"Makes {Paths.Short(AppState.FolderFor(name.Trim(), inGitHub))}, its own folder with its own history.", 12, color: Dighouse.Theme.Faint, wrap: true),
            Paths.GithubProblem is { } reason ? Ui.Text(reason, 12, color: Dighouse.Theme.Faint, wrap: true) : null));

        if (problem is not null) parts.Add(Ui.Text(problem, 12.5, color: Dighouse.Theme.Amber, wrap: true));
        parts.Add(Ui.H(8, new SecondaryButton("Cancel", action: App.GoHome), Ui.Spacer(), busy ? new DigIndicator() : null,
            Coach.Ring(create.Tip("Creates the project and starts fetching its open lidar straight away."), Tutorial.Target.Create)));
        parts.Add(hint);
        Ready();
        return Ui.V(20, parts.ToArray());
    }

    Control CoverageList()
    {
        if (Numbers is null) return Ui.Text("Click the map to see which open surveys cover the area.", 12.5, color: Dighouse.Theme.Faint, wrap: true);
        if (coverageProblem is not null) return Ui.Text(coverageProblem, 12.5, color: Dighouse.Theme.Amber, wrap: true);
        if (coverage is null) return Ui.H(8, new DigIndicator(), Ui.Text("Checking the open catalogs", 12.5, color: Dighouse.Theme.Dim)).Left();
        if (coverage.Count == 0)
            return Ui.V(8, Ui.Text("No open data Dighouse reads covers this spot. Try one of the gold areas, or add your own ground model to a project later.", 12.5, color: Dighouse.Theme.Amber, wrap: true),
                new SecondaryButton("Show where there is data", action: () => map.Go(world: true)).Left());
        var rows = new List<Control?>();
        foreach (var (item, index) in coverage.Select((item, index) => (item, index)))
        {
            if (index > 0) rows.Add(Pieces.Hairline());
            var open = item.Needs.Length == 0;
            var words = Ui.V(2, Ui.Text(item.Title, 12.5, wrap: true),
                Ui.Text(string.Join(" · ", new[] { item.Source, item.Collected }.Where(s => s.Length > 0)), 11.5, color: Dighouse.Theme.Faint),
                open ? null : Ui.Text(item.Needs, 11.5, color: Dighouse.Theme.Amber, wrap: true)).Fill();
            rows.Add(Ui.H(10, VerticalAlignment.Top, Glyph.Make(open ? "checkmark.circle.fill" : "key.fill", 13 * Dighouse.Theme.Scale, color: open ? Dighouse.Theme.Green : Dighouse.Theme.Amber).Margin(0, 1, 0, 0), words).Margin(10));
        }
        return Pieces.Panel(Ui.V(0, rows.ToArray()), radius: 10);
    }

    // MARK: actions

    void Search(bool pickFirst)
    {
        var text = query.Trim();
        if (text.Length == 0 || searching) return;
        // Coordinates go straight to the map: the open lidar there is listed, and nothing is saved until Create.
        var typed = text.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries).Select(t => double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : (double?)null).ToArray();
        if (typed.Length == 2 && typed.All(t => t is not null) && Math.Abs(typed[0]!.Value) <= 90 && Math.Abs(typed[1]!.Value) <= 180)
        {
            (places, searchProblem, picked) = ([], null, null);
            map.Go(typed[0]!.Value, typed[1]!.Value, 0.05);
            SetCentre(typed[0]!.Value, typed[1]!.Value);
            Later();
            return;
        }
        (searching, searchProblem) = (true, null);
        Later();
        _ = Find();

        async Task Find()
        {
            try
            {
                places = Engine.Rows(await App.Engine.CallTool("find_place", new JsonObject { ["query"] = text })).Select(row =>
                {
                    if (row.Str("name") is not { } found || row.Num("lat") is not { } lat || row.Num("lon") is not { } lon) return null;
                    var span = Math.Max(((row.Num("north") ?? lat) - (row.Num("south") ?? lat)) * 1.4, 0.03);
                    return new Place(found, lat, lon, Math.Min(span, 20));
                }).OfType<Place>().ToList();
                if (places.Count == 0) searchProblem = "No place by that name was found.";
                else if (pickFirst)
                {
                    var first = places[0];
                    map.Go(first.Lat, first.Lon, first.Span);
                    SetCentre(first.Lat, first.Lon);
                    picked = (first.Name, box);
                    if (places.Count == 1) places = [];   // more than one: leave the others to choose from
                }
            }
            catch (EngineError error) { searchProblem = error.Message; }
            searching = false;
            Later();
        }
    }

    /// Name an unnamed project after the nearest place to its area, and give it a first question, so a click on the
    /// map is enough to start. A name the person typed is never replaced. A place found by name keeps its own name;
    /// a click on the map asks OpenStreetMap for the nearest town, where the Mac asks Apple Maps.
    async Task SuggestName()
    {
        await Task.Yield();
        var typed = name.Trim();
        if ((typed.Length > 0 && typed != suggested) || Numbers is not { } n) return;
        var mine = box;
        var place = picked is { } p && p.box.SequenceEqual(box) ? p.name : await Whereabouts.NearestTown((n[1] + n[3]) / 2, (n[0] + n[2]) / 2);
        if (place?.Split(',')[0].Trim() is not { Length: > 0 } town || !mine.SequenceEqual(box)) return;
        var now = name.Trim();
        if (now.Length > 0 && now != suggested) return;
        suggested = $"{town} area";
        name = suggested;
        if (question.Trim().Length == 0) question = "What built features show in the ground here, and which of them are already published?";
        if (IsLoaded) Later();
    }

    async Task CheckCoverage()
    {
        var mine = ++asked;
        (coverage, coverageProblem) = (null, null);
        Later();
        if (Numbers is not { } n || !App.Engine.ToolsReady) return;
        await Task.Delay(600);
        if (mine != asked) return;
        try
        {
            var rows = Engine.Rows(await App.Engine.CallTool("find_data", new JsonObject { ["west"] = n[0], ["south"] = n[1], ["east"] = n[2], ["north"] = n[3] }));
            if (mine != asked) return;
            coverage = rows.Select(row => row.Str("id") is { } id
                ? new Coverage(id, row.Str("title") ?? id, row.Str("source") ?? "", (row.Str("collected") ?? "") is { Length: > 4 } when ? when[..4] : row.Str("collected") ?? "",
                               row.Bool("needs_token") == true ? "Needs a free token: paste it in Settings, Data and keys." : "") : null).OfType<Coverage>().ToList();
            if (coverage.Count == 0 && rows.Select(r => r.Strs("errors")).FirstOrDefault(e => e.Count > 0) is { } errors)
                coverageProblem = "A catalog did not answer: " + string.Join("; ", errors);
        }
        catch (EngineError error) { if (mine == asked) coverageProblem = error.Message; }
        if (mine == asked) Later();
    }

    void Create()
    {
        if (Numbers is not { } n) return;
        (busy, problem) = (true, null);
        Later();
        // In the tutorial, getting the terrain is the person's own next step, so the project starts without it.
        var tutorial = App.TutorialOn && point.Id == Tutorial.Point.Id;
        _ = Make();

        async Task Make()
        {
            try
            {
                await App.CreateProject(name.Trim(), question, n, fetch: !tutorial, from: point.Chat is null ? null : point, inGitHub: inGitHub);
                if (tutorial) App.TutorialProject = App.Store.Current?.Path;
            }
            catch (EngineError error) { problem = error.Message; }
            busy = false;
            if (IsLoaded) Later();
        }
    }
}
