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
using System.Text.Json.Nodes;

namespace Dighouse;

public sealed partial class NewProjectView
{
    /// The map of open lidar, surveys and searched areas, with the words over it. The map page draws; this says what
    /// to draw and answers its clicks.
    sealed partial class AreaMap : View
    {
        /// Open lidar on the map: a gold no basemap uses, the same in every look (NewProjectView.lidar on the Mac).
        const string Lidar = "#FFCC4D";
        /// Zoomed out past this, a click zooms in to a region; closer in, a click places the search area and goes to it.
        const double Wide = 8;

        sealed record Spot(string Name, string Path, IReadOnlyList<double> Box);
        sealed record Cluster(double Lat, double Lon, List<string> Names, List<string> Paths, int Count);
        sealed record Gap(double West, double South, double East, double North, int Sites, bool Lidar);
        sealed record Picked(string Title, List<string> Lines, double Lat, double Lon, string? Project = null, Survey? Survey = null);

        readonly NewProjectView owner;
        readonly WebPage web = new("newproject.html");
        /// The map and the words over it, made once: a redraw changes the words.
        readonly Grid layers = new();
        readonly Grid words = new();
        /// How much of the world the map shows, in degrees of latitude, and where it looks.
        double span = 100, lat, lon;
        bool gapsOn, gapsBusy;
        string? gapsNote;
        string gapsFor = "off";
        List<Gap> gaps = [];
        List<Spot> spots = [];
        List<Cluster> clusters = [];
        int spotsFor = -1;
        Picked? shown;

        bool ZoomedOut => span > Wide;
        /// Where open data reaches is drawn roughly, so it shows while a region or more is in view and not close in.
        bool Shaded => span > 0.5;
        /// Close enough in to count what is on record: the grid is at most 2 degrees across.
        bool Countable => span <= 3;

        public AreaMap(NewProjectView owner)
        {
            this.owner = owner;
            layers.Children.Add(words);
            // The words come before the map in the order Narrator reads, which stops at a web view; they are drawn over it.
            layers.Children.Add(web);
            words.ZIndex = 1;
            web.Heard += message => Dispatcher.UIThread.Post(() => Heard(message));
            AttachedToVisualTree += (_, _) => { FinnishLidarSettings.Changed += FinnishChanged; _ = LoadFinnish(); };
            DetachedFromVisualTree += (_, _) => FinnishLidarSettings.Changed -= FinnishChanged;
        }

        public void Go(double lat = 0, double lon = 0, double span = 100, bool world = false, bool now = false) =>
            web.Send(world ? new JsonObject { ["kind"] = "world", ["now"] = now } : new JsonObject { ["kind"] = "go", ["lat"] = lat, ["lon"] = lon, ["span"] = span, ["now"] = now });

        /// Where the page says the person clicked or looked, read as plain numbers.
        static (double lon, double lat)? At(JsonObject m) =>
            m.Num("lon") is { } lon && m.Num("lat") is { } lat && double.IsFinite(lon) && double.IsFinite(lat) && Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180 ? (lon, lat) : null;

        /// What the page said. Only these few things are understood, and each is checked before it is used.
        void Heard(JsonObject m)
        {
            switch (m.Str("kind"))
            {
                case "ready":
                    // Where the map opens: on the area it starts with, where the starting place looks, or the world.
                    if (owner.Numbers is { } n) Go((n[1] + n[3]) / 2, (n[0] + n[2]) / 2, (n[3] - n[1]) * 5, now: true);
                    else if (owner.point.Look is { Count: 3 } look) Go(look[0], look[1], look[2], now: true);
                    else Go(world: true, now: true);
                    _ = LoadFinnish();
                    Send();
                    break;
                case "camera" when At(m) is { } at && m.Num("span") is { } s && s > 0 && s < 400:
                    (span, lon, lat) = (s, at.lon, at.lat);
                    _ = LoadGaps();
                    Later();
                    break;
                case "click" when At(m) is { } at:
                    shown = null;
                    if (ZoomedOut) Go(at.lat, at.lon, 5);   // from a continent to a region, a few hundred kilometres across
                    else
                    {
                        owner.picked = null;
                        owner.SetCentre(at.lat, at.lon);
                        owner.Later();
                        // From a region, go to the area just placed; close in, the map stays where it is.
                        if (span > 0.3) Go(at.lat, at.lon, 0.08);
                    }
                    Later();
                    break;
                case "sheet" when At(m) is { } at:
                    shown = new Picked("A laser file on this computer", [FinnishLidar.Describe(m)], at.lat, at.lon);
                    Later();
                    break;
                case "survey" when m.Int("index") is { } i && i >= 0 && i < App.Surveys.Count && App.Surveys[i].Box is { Count: 4 } b:
                    var survey = App.Surveys[i];
                    shown = new Picked(survey.Title, ["An open lidar survey flown for archaeology" + (survey.Collected.Length == 0 ? "" : $", in {survey.Collected}") + ". Its data is on OpenTopography."],
                        (b[1] + b[3]) / 2, (b[0] + b[2]) / 2, Survey: survey);
                    Later();
                    break;
                case "searched" when m.Int("index") is { } j && j >= 0 && j < clusters.Count:
                    var c = clusters[j];
                    shown = new Picked(c.Count == 1 ? "You searched here" : $"You searched {c.Count} areas here",
                        [.. c.Names.Take(4), .. c.Names.Count > 4 ? new[] { $"and {c.Names.Count - 4} more projects" } : []], c.Lat, c.Lon, c.Paths.Count == 1 ? c.Paths[0] : null);
                    Later();
                    break;
            }
        }

        /// The searched areas gathered into dots: zoomed out, a hundred areas a few kilometres apart are a handful of places.
        List<Cluster> Gather()
        {
            var cell = Math.Max(span / 26, 0.02);
            return spots.GroupBy(s => ((int)Math.Floor((s.Box[0] + s.Box[2]) / 2 / cell), (int)Math.Floor((s.Box[1] + s.Box[3]) / 2 / cell))).Select(g =>
            {
                List<string> names = [], paths = [];
                foreach (var spot in g) if (!paths.Contains(spot.Path)) { names.Add(spot.Name); paths.Add(spot.Path); }
                return new Cluster(g.Average(s => (s.Box[1] + s.Box[3]) / 2), g.Average(s => (s.Box[0] + s.Box[2]) / 2), names, paths, g.Count());
            }).ToList();
        }

        static string Hex(string name) { var c = Dighouse.Theme.Named(name); return $"#{c.R:X2}{c.G:X2}{c.B:X2}"; }
        static JsonArray Numbers(IEnumerable<double> list) => [.. list.Select(n => (JsonNode)n)];

        /// Tell the page what to draw now.
        void Send()
        {
            clusters = span > 3 ? Gather() : [];
            var most = gaps.Count == 0 ? 0 : gaps.Max(g => g.Sites);
            web.Send(new JsonObject
            {
                ["kind"] = "state",
                ["colours"] = new JsonObject { ["lidar"] = Lidar, ["clay"] = Hex("clay"), ["water"] = Hex("water"), ["accent"] = Hex("accent"), ["amber"] = Hex("amber") },
                ["shaded"] = Shaded,
                ["lidar"] = new JsonArray([Numbers(Reach.UnitedStates), .. Reach.National.Select(n => Numbers(n.Ring))]),
                ["registers"] = new JsonArray([.. Reach.Registers.Select(r => (JsonNode)new JsonObject { ["ring"] = Numbers(r.Ring), ["full"] = r.Full })]),
                ["sonar"] = new JsonArray([.. Reach.Sonar.Select(r => (JsonNode)Numbers(r))]),
                ["surveys"] = new JsonArray([.. App.Surveys.Select((s, i) => (s, i)).Where(x => x.s.Box.Count == 4)
                    .Select(x => (JsonNode)Numbers([(x.s.Box[0] + x.s.Box[2]) / 2, (x.s.Box[1] + x.s.Box[3]) / 2, x.i]))]),
                // Ground your own projects have searched: dots far out, their boxes close in.
                ["dots"] = new JsonArray([.. clusters.Select(c => (JsonNode)new JsonArray(c.Lon, c.Lat, c.Count > 1))]),
                ["searched"] = new JsonArray([.. (span > 3 ? [] : spots).Select(s => (JsonNode)Numbers(s.Box))]),
                ["area"] = owner.Numbers is { } n ? Numbers(n) : null,
                ["finnish"] = FinnishLidar.Layer(finnish, finnishOn),
                // Counts on a coarse grid, never a site's name or place. Cells without open lidar stay clear.
                ["gaps"] = new JsonArray([.. (gapsOn ? gaps : []).Select(g =>
                {
                    var fewest = g.Lidar && most > 0 ? 1 - Math.Log(1 + g.Sites) / Math.Log(1 + most) : g.Lidar ? 1 : 0;
                    return (JsonNode)new JsonObject
                    {
                        ["box"] = Numbers([g.West, g.South, g.East, g.North]), ["fill"] = 0.08 + 0.4 * fewest, ["label"] = g.Lidar ? $"{g.Sites}" : "no lidar",
                        ["tip"] = g.Lidar ? $"{g.Sites} site{(g.Sites == 1 ? "" : "s")} on open record in this cell" : "No open lidar the tools read covers this cell",
                    };
                })]),
            });
        }

        /// The search boxes of the person's projects, read off the window's thread. Blind tests are left out.
        void LoadSearched()
        {
            if (spotsFor == App.Store.Projects.Count) return;
            spotsFor = App.Store.Projects.Count;
            var refs = App.Store.Projects.ToList();
            _ = Task.Run(() => refs.SelectMany(r => ProjectStore.SearchedBoxes([r.Path]).Select(b => new Spot(r.Name, r.Path, b))).ToList())
                .ContinueWith(t => Dispatcher.UIThread.Post(() => { spots = t.Result; Later(); }), TaskScheduler.Default);
        }

        /// Count the sites on open record on a 4 by 4 grid around the middle of the map, at least a degree across, so a
        /// cell is tens of kilometres wide and points at no single place.
        async Task LoadGaps()
        {
            var key = gapsOn ? $"{(int)(lat * 2)},{(int)(lon * 2)},{Countable}" : "off";
            if (key == gapsFor) return;
            gapsFor = key;
            if (!gapsOn || !Countable || !App.Engine.ToolsReady) { gaps = []; Later(); return; }
            var side = Math.Min(2, Math.Max(1, span));
            (gapsBusy, gapsNote) = (true, null);
            Later();
            try
            {
                var reply = Json.Parse(await App.Engine.CallTool("find_gaps", new JsonObject { ["west"] = lon - side / 2, ["south"] = lat - side / 2, ["east"] = lon + side / 2, ["north"] = lat + side / 2 }));
                if (reply.At("cells") is not JsonArray cells) gapsNote = "The count did not come back. Try again in a moment.";
                else
                {
                    gaps = cells.Objs().Select(c => c.Num("west") is { } w && c.Num("south") is { } s && c.Num("east") is { } e && c.Num("north") is { } n
                        ? new Gap(w, s, e, n, c.Int("recorded_sites") ?? 0, (c.Int("open_lidar_datasets") ?? 0) > 0) : null).OfType<Gap>().ToList();
                    // Show the whole grid, so a person zoomed in on one field sees the cells around it.
                    if (span < side * 0.7) Go(lat, lon, side * 1.15);
                    gapsNote = "Brighter cells have fewer sites on open record. Few on record can mean few looked, or few wrote it down; it is not proof that nothing is there.";
                }
            }
            catch (EngineError error) { gapsNote = "The count failed: " + error.Message; }
            gapsBusy = false;
            Later();
        }

        static Border Pill(Control content) => Ui.Box(content, Dighouse.Theme.Black(0.7), 14, new Thickness(12, 0, 12, 0)).Size(height: 28);

        static Control Legend(string colour, string title) =>
            Ui.H(8, new Ellipse { Width = 8, Height = 8, Fill = Dighouse.Theme.Brush(colour) }, Ui.Text(title, 11.5, color: Dighouse.Theme.White(0.9)));

        /// A small switch, on or off, in white for the dark panel over the map.
        static Control Switch(bool on) =>
            Ui.Box(new Ellipse { Width = 12, Height = 12, Fill = Dighouse.Theme.White(), HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left },
                on ? Dighouse.Theme.Accent : Dighouse.Theme.White(0.25), 9, new Thickness(3)).Size(32, 18);

        protected override Control Build()
        {
            Watch(App, nameof(AppState.Surveys));
            Watch(App.Store, nameof(ProjectStore.Projects));
            LoadSearched();
            Send();
            var hint = ZoomedOut ? "The gold areas have open lidar. Click one to go there."
                : owner.Numbers is null ? "Click the map to place the search area" : "Click the map to move the search area";
            var top = new List<Control?> { Pill(Ui.Text(hint, 12.5, Ui.Medium, Dighouse.Theme.White()).Middle()) };
            if (!ZoomedOut)
            {
                // What the shading says about the middle of the map, in words, and the way back out.
                var here = Reach.Place(lon, lat);
                if (Shaded)
                    top.Add(Pill(Ui.H(6, Glyph.Make(here is null ? "xmark.circle" : "checkmark.circle.fill", 12 * Dighouse.Theme.Scale, color: here is null ? Dighouse.Theme.Amber : Dighouse.Theme.Green),
                        Ui.Text(here is null ? "No open lidar here" : $"Open lidar: {here}", 12.5, Ui.Medium, here is null ? Dighouse.Theme.Amber : Dighouse.Theme.Green)).Middle())
                        .Tip("From the rough outlines on the map. Open data here, beside the map, checks the live catalogs once an area is placed."));
                top.Add(new PlainButton(Pill(Ui.H(6, Glyph.Make("globe", 12 * Dighouse.Theme.Scale, color: Dighouse.Theme.White()), Ui.Text("The world", 12.5, Ui.Medium, Dighouse.Theme.White())).Middle()), () => Go(world: true))
                    .Tip("Zoom out to everywhere open lidar reaches").Named("The world"));
            }
            var corner = new List<Control?>();
            if (Shaded)
            {
                var outline = Ui.Box(null, null, 2, null, Dighouse.Theme.White()).Size(10, 8);
                outline.BorderThickness = new Thickness(2);
                var register = Ui.H(8, outline, Ui.Text("Site register open: finds can be checked", 11.5, color: Dighouse.Theme.White(0.9)))
                    .Tip("Norway, Denmark and Navarre list every recorded site; England's dashed outline lists scheduled monuments only. Elsewhere a find cannot be checked against the official record.");
                var legend = Ui.V(4,
                    Legend(Lidar, $"Open lidar: the United States and {Reach.National.Length} national ground models"),
                    Legend("clay", "Open surveys flown for archaeology: click a dot"),
                    Legend("water", "Sonar, the seafloor, for wrecks"),
                    register,
                    spots.Count == 0 ? null : Legend("#FFFFFF", "Your own projects' searches: click a dot"));
                corner.Add(Ui.Box(legend, Dighouse.Theme.Black(0.7), 10, new Thickness(10)).Left());
            }
            var counting = new List<Control?>
            {
                new PlainButton(Ui.H(8, Switch(gapsOn), Ui.Text("Show how much is on record", 12, Ui.Medium, Dighouse.Theme.White())), () => { gapsOn = !gapsOn; _ = LoadGaps(); Later(); })
                    .Tip("Counts the sites already on open record (Wikidata, OpenStreetMap and national registers) on a coarse grid. Brighter cells have fewer.")
                    .Named(gapsOn ? "Show how much is on record, on" : "Show how much is on record").Left(),
            };
            if (gapsOn)
            {
                var note = !Countable ? "Zoom in to a region, a couple of hundred kilometres across, to count what is on record there."
                    : gapsBusy ? "Counting the sites on record…" : gapsNote;
                if (note is not null) counting.Add(Ui.Text(note, 11.5, color: Dighouse.Theme.White(0.8), wrap: true).MaxWidth(300).Left());
            }
            corner.Add(FinnishPanel());
            corner.Add(Ui.Box(Ui.V(6, counting.ToArray()), Dighouse.Theme.Black(0.7), 10, new Thickness(10)).Left());
            words.Children.Clear();
            words.Children.Add(Ui.H(8, top.ToArray()).Left().Top().Margin(12));
            words.Children.Add(Ui.V(8, corner.ToArray()).Left().Bottom().Margin(12));
            if (shown is not null) words.Children.Add(Card(shown).Right().Top().Margin(0, 52, 12, 0));   // aligns under the hint
            return layers;
        }

        /// What a clicked dot stands for, and what can be done from it.
        Control Card(Picked dot)
        {
            var lines = new List<Control?>
            {
                Ui.H(8, VerticalAlignment.Top, new Ellipse { Width = 9, Height = 9, Fill = dot.Survey is null ? Dighouse.Theme.White() : Dighouse.Theme.Amber, Margin = new Thickness(0, 4, 0, 0) },
                    Ui.Text(dot.Title, 13.5, Ui.Semibold, Dighouse.Theme.White(), wrap: true).Fill(),
                    new IconButton("xmark", "Close this card", 22, action: () => { shown = null; Later(); }).Named("Close this card")),
            };
            lines.AddRange(dot.Lines.Select(l => (Control)Ui.Text(l, 12.5, color: Dighouse.Theme.White(0.85), wrap: true)));
            if (dot.Survey is null) lines.Add(Ui.Text("From the projects in your sidebar. Only this computer shows them.", 11.5, color: Dighouse.Theme.White(0.6), wrap: true));
            var buttons = new List<Control?> { new SecondaryButton("Go there", action: () => { Go(dot.Lat, dot.Lon, 0.6); shown = null; Later(); }) };
            if (dot.Project is { } path && App.Store.Projects.FirstOrDefault(p => p.Path == path) is { } project) buttons.Add(new SecondaryButton("Open the project", action: () => App.Open(project)));
            if (dot.Survey is { } survey) buttons.Add(new SecondaryButton("Start a project here", action: () => App.StartProject(survey)));
            lines.Add(Ui.H(8, buttons.ToArray()).Left());
            return Ui.Box(Ui.V(8, lines.ToArray()), Dighouse.Theme.Black(0.82), 12, new Thickness(12), Dighouse.Theme.White(0.14)).Size(width: 300);
        }
    }
}
