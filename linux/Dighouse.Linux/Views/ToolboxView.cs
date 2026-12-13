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
using System.Net.Http;

namespace Dighouse;

/// The Toolbox: what Dighouse can do, what it can read, and how a search works (EASE_LOOP E4). Doing comes first; each
/// tab is a picture to press or drag first, and words second.
public sealed class ToolboxView : View
{
    static AppState App => Dighouse.App.State;

    /// The three parts, by the names the Mac keeps in the setting toolboxPart.
    public const string Act = "Do something", Data = "What it can read", How = "How a search works";
    static readonly (string name, string icon)[] Tabs = [(Act, "bolt"), (Data, "map"), (How, "list.number")];

    static string Tab => App.ToolboxPart is { } part && Tabs.Any(t => t.name == part) ? part : Act;

    bool loaded;

    protected override Control Build()
    {
        Watch(App, nameof(AppState.ToolboxDetail));
        if (!loaded) { loaded = true; _ = App.Engine.LoadConnections(); }
        var tab = Tab;
        // Pressing a tab, even the one already open, goes to its first page.
        var pick = Segmented.Make(Tabs.Select(t => (t.name, t.name, (string?)t.icon)), tab, chosen => { App.ToolboxPart = chosen; App.ToolboxDetail = null; Later(); });
        Control body = tab switch { Data => new DataTab(), How => new HowTab(), _ => new ActTab() };
        var page = Ui.V(20,
            Ui.V(14, Ui.V(4, Ui.Text("Toolbox", 26, Ui.Bold),
                    Ui.Text($"Start a search or any step of one, see the open data the {ToolGuide.ToolCount} tools read, and how a search works.", 14, color: Dighouse.Theme.Dim, wrap: true)),
                pick.Left(), Pieces.Hairline()),
            body);
        // One column 940 wide in the middle of the page, as on Home. The columns hold it there: pictures drawn on a
        // canvas otherwise moved it sideways.
        var middle = new Grid { Margin = new Thickness(32, 24, 32, 32), ClipToBounds = true };
        middle.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        middle.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10000, GridUnitType.Star), MaxWidth = 940 });
        middle.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(page, 1);
        middle.Children.Add(page);
        return new Border { Background = Dighouse.Theme.Bg, Child = Ui.Scroll(middle) };
    }

    // MARK: pieces shared by the tabs

    /// A row of small pills, one of them chosen. Used wherever a picture has more than one side to show.
    internal static Control Chips(string[] names, int pick, Action<int> set) =>
        Ui.H(4, names.Select((name, i) => (Control)new Chip(name, pick == i, () => set(i))).ToArray()).Left();

    sealed class Chip : Pressable
    {
        readonly bool chosen;

        public Chip(string title, bool chosen, Action action)
        {
            this.chosen = chosen;
            Content = Ui.Text(title, 12.5, Ui.Medium, chosen ? Dighouse.Theme.Black() : Dighouse.Theme.Dim);
            Padding = new Thickness(12, 0, 12, 0);
            Height = 27;
            CornerRadius = new CornerRadius(13.5);
            this.Named(chosen ? $"{title}, chosen" : title);
            On(action);
        }

        protected override void Show() => Background = chosen ? Dighouse.Theme.Tan : Hovering ? Dighouse.Theme.Ink(0.1) : Dighouse.Theme.Ink(0.06);
    }

    /// A line that opens and closes what is under it.
    internal sealed class Disclosure(string title, Func<Control> content) : View
    {
        bool open;

        protected override Control Build() => Ui.V(10,
            new PlainButton(Ui.H(6, Glyph.Make(open ? "chevron.down" : "chevron.right", 8.5 * Dighouse.Theme.Scale, medium: true, Dighouse.Theme.Dim), Ui.Text(title, 12.5, Ui.Medium, Dighouse.Theme.Dim)),
                () => { open = !open; Later(); }).Left().Named(title),
            open ? content() : null);
    }

    internal static TextBlock Caption(string text) => Ui.Text(text, 12, color: Dighouse.Theme.Faint, wrap: true);

    internal static Control Framed(IImage? picture, double maxWidth = 640) => picture is null ? new Grid() :
        new Border { CornerRadius = new CornerRadius(12), BorderBrush = Dighouse.Theme.Line, BorderThickness = new Thickness(1), MaxWidth = maxWidth, HorizontalAlignment = HorizontalAlignment.Left,
            Child = new Image { Source = picture, Stretch = Stretch.Uniform } };
}

// MARK: - How a search works

/// One real search, stage by stage: Monks Mound at Cahokia, run as a test on a site everyone knows.
public sealed class HowTab : View
{
    static AppState App => Dighouse.App.State;

    static int Stage
    {
        get => Math.Clamp(Settings.Shared.Int("tourStage"), 0, ToolGuide.Packs.Length - 1);
        set => Settings.Shared.Set("tourStage", value);
    }

    protected override Control Build()
    {
        Watch(App.Setup, nameof(Setup.ToolsReady));
        var packs = ToolGuide.Packs;
        var at = Stage;
        var pack = packs[at];
        var flow = ToolGuide.Workflows.FirstOrDefault(w => w.Id == pack.Flow);
        void Go(int to) { Stage = to; Later(); }
        var parts = new List<Control?>();
        if (!App.Setup.ToolsReady) parts.Add(new SetupChecklist());
        parts.Add(Ui.Text("One real search, at Cahokia in Illinois. Step through it and try each picture.", 13.5, color: Dighouse.Theme.Dim, wrap: true));
        parts.Add(Rail(at, Go));
        var tools = new SecondaryButton($"{pack.Tools.Length} tools", "wrench.and.screwdriver").Tip("The tools the agent uses at this stage");
        tools.On(() => Menus.Popover(tools, _ => ToolList(pack)));
        var back = Ui.H(10, new SecondaryButton("Back", action: () => Go(at - 1)) { IsEnabled = at > 0 }, Ui.Text($"Stage {at + 1} of {packs.Length}", 12.5, color: Dighouse.Theme.Faint));
        var onward = new List<Control?> { tools };
        if (flow is not null && App.State(flow).ready)
            onward.Add(new SecondaryButton(flow.Id == "choose" ? "Pick a place on the map" : "Run this stage", action: () => App.Run(flow))
                .Tip(flow.Id == "choose" ? "Opens New project with the map." : flow.Scope == ToolGuide.Scope.Project ? "Runs on the open project." : "Starts a chat."));
        onward.Add(at < packs.Length - 1 ? new PrimaryButton($"Next: {packs[at + 1].Short}", action: () => Go(at + 1)).Tip(packs[at + 1].Title)
            : new PrimaryButton("Try it yourself", action: () => App.StartProject(StartingPoints.All[0])));
        // One row when it fits. In a narrow window or with large text, the two ends take a row each.
        builtWide = Bounds.Width == 0 || Bounds.Width >= 760;
        var foot = builtWide ? Ui.H(10, back, Ui.Spacer(10), Ui.H(10, onward.ToArray())) : Ui.V(8, back.Left(), new Flow(onward.ToArray()) { Gap = 10 });
        parts.Add(Pieces.Panel(Ui.V(0,
            Ui.V(14, Ui.V(4, Ui.Text(pack.Title, 20, Ui.Bold), Ui.Text(pack.Summary, 14, color: Dighouse.Theme.Brush("text", 0.86), wrap: true)), Art(at)).Margin(16),
            Pieces.Hairline(), ((Control)foot).Margin(16, 12))));
        parts.Add(new ToolboxView.Disclosure($"{ToolGuide.Rules.Length} rules the tools enforce", () => Pieces.Panel(Ui.V(10, ToolGuide.Rules.Select(rule => (Control)Ui.H(10, VerticalAlignment.Top,
            Glyph.Make("lock", 11 * Dighouse.Theme.Scale, color: Dighouse.Theme.Tan).Margin(0, 2, 0, 0), Ui.Text(rule, 13, color: Dighouse.Theme.Dim, wrap: true).Fill())).ToArray()), 14)));
        return Ui.V(20, parts.ToArray());
    }

    /// Whether the last drawing was laid out wide. Before the tab is measured it is taken as wide, as the Toolbox's
    /// column usually is, so the first layout does not draw it twice.
    bool builtWide = true;

    public HowTab() => SizeChanged += (_, e) => { if (e.NewSize.Width >= 760 != builtWide) Later(); };

    /// The tools of one stage, in a small panel.
    static Control ToolList(ToolGuide.Pack pack) => Ui.V(10, pack.Tools.Select(tool => (Control)Ui.V(1, Ui.Text(tool.Title, 13, Ui.Medium),
        Ui.Text(tool.Does, 12, color: Dighouse.Theme.Dim, wrap: true)).Tip($"The agent calls this tool {tool.Name}")).ToArray()).Margin(16).Size(width: 340);

    sealed class Stop : Pressable
    {
        public Stop(Control content, Action action) { Content = content; HorizontalContentAlignment = HorizontalAlignment.Stretch; On(action); }
        protected override void Show() => Opacity = Hovering ? 0.85 : 1;
    }

    /// The six stages as a row of numbered stops. Click one to go to it.
    static Control Rail(int stage, Action<int> pick)
    {
        var packs = ToolGuide.Packs;
        var row = new Grid();
        for (var index = 0; index < packs.Length; index++)
        {
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var pack = packs[index];
            // The line to the neighbouring stops runs behind the number.
            var lines = new Grid { Height = 2, VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true };
            lines.ColumnDefinitions.Add(new ColumnDefinition());
            lines.ColumnDefinitions.Add(new ColumnDefinition());
            var leftLine = new Rectangle { Fill = index == 0 ? Dighouse.Theme.Clear : index <= stage ? Dighouse.Theme.Tan : Dighouse.Theme.Line };
            var rightLine = new Rectangle { Fill = index == packs.Length - 1 ? Dighouse.Theme.Clear : index < stage ? Dighouse.Theme.Tan : Dighouse.Theme.Line };
            Grid.SetColumn(rightLine, 1);
            lines.Children.Add(leftLine);
            lines.Children.Add(rightLine);
            // Each stop carries its stage's drawing: dark on the current stop, tan on the ones behind it.
            var circle = new Border
            {
                Width = 34, Height = 34, CornerRadius = new CornerRadius(17), BorderThickness = new Thickness(1.5),
                Background = index == stage ? Dighouse.Theme.Tan : index < stage ? Dighouse.Theme.Raised : Dighouse.Theme.Bg, BorderBrush = index <= stage ? Dighouse.Theme.Tan : Dighouse.Theme.Line,
                Child = Glyph.Make(pack.Icon, 14 * Dighouse.Theme.Scale, medium: true, index == stage ? Dighouse.Theme.Black() : index < stage ? Dighouse.Theme.Tan : Dighouse.Theme.Faint).Centre().Middle(),
            };
            var stop = Ui.V(8, HorizontalAlignment.Center, Ui.Z(lines, circle).Size(height: 34),
                Ui.Text($"{index + 1}. {pack.Short}", 12, index == stage ? Ui.Semibold : Ui.Regular, index == stage ? Dighouse.Theme.Text : Dighouse.Theme.Dim));
            var at = index;
            var button = new Stop(stop, () => pick(at)).Tip(pack.Title).Named($"{index + 1}. {pack.Short}");
            Grid.SetColumn(button, index);
            row.Children.Add(button);
        }
        return row;
    }

    /// The picture for each stage, made from the Cahokia run and the open data behind it. Each has something to press or drag.
    static Control Art(int stage) => stage switch
    {
        0 => new ChooseArt(),
        1 => Ui.V(8, (RevealSlider.Forest() ?? new Grid()).MaxWidth(640).Left(), ToolboxView.Caption("Drag the handle. The same laser points at Serpent Mound, Ohio: first the treetops, then only the ground.")),
        2 => new TileBoard(),
        3 => new ChecksArt(),
        4 => new PapersArt().MaxWidth(640).Left(),
        _ => RecordArt().MaxWidth(640).Left(),
    };

    /// Where a search can go: the places open lidar reaches, and what is already on record at one of them.
    sealed class ChooseArt : View
    {
        int side;

        protected override Control Build()
        {
            Watch(App, nameof(AppState.Surveys));
            _ = App.LoadSurveys();
            var chips = ToolboxView.Chips(["Where lidar is open", "What is on record"], side, i => { side = i; Later(); });
            if (side == 0)
                return Ui.V(10, chips, new CoverageMap { Surveys = App.Surveys.Select(s => s.Box).ToList() },
                    ToolboxView.Caption("Shaded: lidar the tools can fetch with no account. Dots: surveys flown for archaeology. Click anywhere to start a project there."));
            return Ui.V(10, chips, ToolboxView.Framed(Tour.Image("data-wikidata")), ToolboxView.Caption("Each dot is a site already on record within about 24 km of Cahokia."));
        }
    }

    /// The six tiles of the Cahokia run. Click one to read what the agent wrote about it.
    sealed class TileBoard : View
    {
        string picked = "r001c001";

        static Brush Colour(string verdict) => verdict == "built" ? Dighouse.Theme.Accent : verdict == "possible" ? Dighouse.Theme.Amber : Dighouse.Theme.Faint;

        sealed class TileButton : Pressable
        {
            public TileButton(Control content, Action action) { Content = content; On(action); }
            protected override void Show() => Opacity = Hovering ? 0.9 : 1;
        }

        protected override Control Build()
        {
            var spot = ToolboxArt.Tiles.SelectMany(r => r).FirstOrDefault(s => s.Id == picked) ?? ToolboxArt.Tiles[0][0];
            const double width = 470, unit = (width - 6) / 1175;
            var board = Ui.V(4, ToolboxArt.Tiles.Select(row => (Control)Ui.H(4, row.Select(tile =>
            {
                var chosen = picked == tile.Id;
                var face = new Border
                {
                    Width = tile.Wide * unit, Height = 500 * unit, BorderBrush = chosen ? Dighouse.Theme.White() : Colour(tile.Verdict), BorderThickness = new Thickness(chosen ? 3 : 1.5),
                    Background = Tour.Image("tile-" + tile.Id) is { } image ? new ImageBrush { Source = (IImageBrushSource)image, Stretch = Stretch.Fill } : Dighouse.Theme.Side,
                };
                return (Control)new TileButton(face, () => { picked = tile.Id; Later(); }).Tip($"Tile {tile.Id}: {tile.Verdict}").Named($"Tile {tile.Id}");
            }).ToArray()).Left()).ToArray());
            var clipped = new Border { CornerRadius = new CornerRadius(12), Child = board, Width = width, HorizontalAlignment = HorizontalAlignment.Left };
            var note = Ui.V(10, ToolboxView.Caption("Press a tile to read the agent's note."),
                Pieces.Badge(spot.Verdict == "built" ? "Looks built" : char.ToUpperInvariant(spot.Verdict[0]) + spot.Verdict[1..], spot.Verdict == "built" ? "accent" : spot.Verdict == "possible" ? "amber" : "faint").Left(),
                Ui.Text($"“{spot.Note}”", 15, color: Dighouse.Theme.Brush("text", 0.92), wrap: true));
            return Bounds.Width >= 720 ? Ui.H(20, VerticalAlignment.Top, clipped, note.Fill()) : Ui.V(12, clipped, note);
        }

        public TileBoard() => SizeChanged += (_, e) => { if ((e.PreviousSize.Width >= 720) != (e.NewSize.Width >= 720)) Later(); };
    }

    /// The three tests on a find, one at a time.
    sealed class ChecksArt : View
    {
        int check;

        static Control Result(string title, string text) => Ui.H(10, VerticalAlignment.Top, Glyph.Make("checkmark.circle.fill", 14 * Dighouse.Theme.Scale, color: Dighouse.Theme.Green).Margin(0, 1, 0, 0),
            Ui.V(2, Ui.Text(title, 13, Ui.Semibold), Ui.Text(text, 12.5, color: Dighouse.Theme.Dim, wrap: true)).Fill());

        protected override Control Build()
        {
            var chips = ToolboxView.Chips(["Slice", "Second opinion", "Open maps"], check, i => { check = i; Later(); });
            Control body = check switch
            {
                0 => new SliceBoard(),
                1 => Ui.H(16, VerticalAlignment.Top,
                    Tour.Image("tile-r001c001") is { } tile ? new Border { CornerRadius = new CornerRadius(10), Width = 240, Child = new Image { Source = tile, Stretch = Stretch.Uniform } } : null,
                    Ui.V(12, Ui.Text("“…distinct rectilinear terraces, sharp artificial slope breaks, and flat platforms…”", 15, color: Dighouse.Theme.Brush("text", 0.92), wrap: true).Italic(),
                        Result("A different model agrees", "Claude Sonnet 5.5 saw the tile, and not the first model's note.")).Fill()),
                _ => Ui.V(10, ToolboxView.Framed(Tour.Image("data-osm"), 560), Result("Already on the map", "Open maps show 14 modern features within 150 m, and Monks Mound itself.")),
            };
            return Ui.V(12, chips, body);
        }
    }

    /// The record the run ended with.
    static Control RecordArt()
    {
        var lines = ToolboxArt.RecordLines.Select(line =>
        {
            var words = Ui.Text("", 12.5, wrap: true);
            words.Inlines.Add(new Run { Text = line.Title, FontWeight = Ui.Medium });
            words.Inlines.Add(new Run { Text = "  " + line.Text, Foreground = Dighouse.Theme.Dim });
            return (Control)Ui.H(8, VerticalAlignment.Top, Glyph.Make("checkmark.circle.fill", 13 * Dighouse.Theme.Scale, color: Dighouse.Theme.Green).Margin(0, 1, 0, 0), words.Fill());
        });
        var card = Ui.H(12, VerticalAlignment.Top,
            Tour.Image("record-relief") is { } relief ? new Border { CornerRadius = new CornerRadius(8), Width = 150, Child = new Image { Source = relief, Stretch = Stretch.Uniform } } : null,
            Ui.V(8, [Ui.Text("C-001 Large terraced platform mound", 15, Ui.Bold, wrap: true), Pieces.Badge("Already published", "tan").Left(), .. lines]).Fill());
        return Ui.V(8, Ui.Box(card.Margin(14), Dighouse.Theme.Side, 12, null, Dighouse.Theme.Line), ToolboxView.Caption("Finding a known site again is the right answer for a test run."));
    }
}

/// The ground at Monks Mound and the highest laser returns above it, on a 2 m grid, so a slice can be cut anywhere.
public static class SliceData
{
    public sealed record Grid(int Cols, int Rows, double Cell, double Base, ushort[] Ground, ushort[] Top);

    public static readonly Grid? Data = Load();

    static Grid? Load()
    {
        try
        {
            var bytes = File.ReadAllBytes(System.IO.Path.Combine(AppContext.BaseDirectory, "tour", "slice.bin"));
            if (bytes.Length <= 8) return null;
            var words = new ushort[bytes.Length / 2];
            for (var i = 0; i < words.Length; i++) words[i] = (ushort)(bytes[2 * i] | bytes[2 * i + 1] << 8);
            int cols = words[0], rows = words[1], n = cols * rows;
            if (words.Length < 4 + 2 * n) return null;
            return new Grid(cols, rows, words[2] / 100.0, words[3] / 10.0, words[4..(4 + n)], words[(4 + n)..(4 + 2 * n)]);
        }
        catch (IOException) { return null; }
    }

    /// Heights of the ground and of the highest return along a line, in metres above the lowest ground, and the line's length.
    public static (double[] ground, double[] top, double length)? Cut(Point a, Point b, int samples = 140)
    {
        if (Data is not { } g) return null;
        double At(ushort[] values, double x, double y)
        {
            int c = Math.Clamp((int)(x * (g.Cols - 1)), 0, g.Cols - 1), r = Math.Clamp((int)(y * (g.Rows - 1)), 0, g.Rows - 1);
            return values[r * g.Cols + c] / 100.0;
        }
        var ground = new double[samples];
        var top = new double[samples];
        for (var i = 0; i < samples; i++)
        {
            var t = (double)i / (samples - 1);
            double x = a.X + (b.X - a.X) * t, y = a.Y + (b.Y - a.Y) * t;
            (ground[i], top[i]) = (At(g.Ground, x, y), At(g.Top, x, y));
        }
        double dx = (b.X - a.X) * g.Cols * g.Cell, dy = (b.Y - a.Y) * g.Rows * g.Cell;
        return (ground, top, Math.Sqrt(dx * dx + dy * dy));
    }
}

/// Cut your own slice: drag a line across the mound, and the ground under it is drawn beside the picture.
public sealed class SliceBoard : Grid
{
    Point from = new(0.12, 0.52), to = new(0.9, 0.5);
    readonly Canvas marks = new() { IsHitTestVisible = false };
    readonly Grid picture = new() { Width = 400, Height = 400 * 711.0 / 747.0, ClipToBounds = true };
    readonly Border profile = new();

    public SliceBoard()
    {
        if (Tour.Image("slice-ground") is { } ground) picture.Background = new ImageBrush { Source = (IImageBrushSource)ground, Stretch = Stretch.Fill };
        picture.Children.Add(marks);
        picture.Named("Monks Mound from above. Drag across it to cut a slice.");
        Point Unit(Point p) => new(Math.Clamp(p.X / picture.Width, 0, 1), Math.Clamp(p.Y / picture.Height, 0, 1));
        var held = false;
        picture.PointerPressed += (_, e) => { held = true; e.Pointer.Capture(picture); from = to = Unit(e.GetCurrentPoint(picture).Position); Draw(); };
        picture.PointerMoved += (_, e) => { if (held) { to = Unit(e.GetCurrentPoint(picture).Position); Draw(); } };
        picture.PointerReleased += (_, e) => { held = false; e.Pointer.Capture(null); };
        Children.Add(Ui.H(20, VerticalAlignment.Top, picture, profile.Fill()));
        Draw();
    }

    void Draw()
    {
        marks.Children.Clear();
        double w = picture.Width, h = picture.Height;
        marks.Children.Add(new Line { StartPoint = new Point(from.X * w, from.Y * h), EndPoint = new Point(to.X * w, to.Y * h), Stroke = Dighouse.Theme.Tan, StrokeThickness = 2.5, StrokeLineCap = PenLineCap.Round });
        foreach (var end in new[] { from, to })
        {
            var dot = new Ellipse { Width = 11, Height = 11, Fill = Dighouse.Theme.White() };
            Canvas.SetLeft(dot, end.X * w - 5.5); Canvas.SetTop(dot, end.Y * h - 5.5);
            marks.Children.Add(dot);
        }
        profile.Child = Profile(SliceData.Cut(from, to));
    }

    static Control Key(string colour, string text) => Ui.H(6, new Ellipse { Width = 8, Height = 8, Fill = Dighouse.Theme.Brush(colour) }, Ui.Text(text, 12.5, color: Dighouse.Theme.Dim));

    static Control Profile((double[] ground, double[] top, double length)? cut)
    {
        if (cut is not { length: > 4 } c) return Ui.V(10, ToolboxView.Caption("Drag across the mound to cut a slice."), ToolboxView.Caption("That line is too short to measure."));
        double low = c.ground.Min(), high = c.ground.Max();
        var trees = c.top.Zip(c.ground).Count(p => p.First - p.Second > 2);
        const double width = 340, height = 170;
        var ceiling = Math.Max(high - low, 4) * 1.5;
        Point P(int i, double value) => new(width * i / (c.ground.Length - 1), height - 6 - (height - 12) * Math.Clamp(value - low, 0, ceiling) / ceiling);
        var canvas = new Canvas { Width = width, Height = height };
        // Treetops and anything else above the ground: dots, as the laser saw them.
        for (var i = 0; i < c.top.Length; i++)
        {
            if (c.top[i] - c.ground[i] <= 2) continue;
            var p = P(i, c.top[i]);
            var dot = new Ellipse { Width = 3, Height = 3, Fill = Dighouse.Theme.Brush("green", 0.8) };
            Canvas.SetLeft(dot, p.X - 1.5); Canvas.SetTop(dot, p.Y - 1.5);
            canvas.Children.Add(dot);
        }
        var line = new List<Point>();
        for (var i = 0; i < c.ground.Length; i++) line.Add(P(i, c.ground[i]));
        var fill = new List<Point>();
        foreach (var p in line) fill.Add(p);
        fill.Add(new Point(width, height)); fill.Add(new Point(0, height));
        canvas.Children.Add(new Polygon { Points = fill, Fill = Dighouse.Theme.Brush("tan", 0.16) });
        canvas.Children.Add(new Polyline { Points = line, Stroke = Dighouse.Theme.Tan, StrokeThickness = 2 });
        var chart = new Border { Child = canvas, Background = Dighouse.Theme.Side, CornerRadius = new CornerRadius(10), BorderBrush = Dighouse.Theme.Line, BorderThickness = new Thickness(1), Width = width, Height = height, HorizontalAlignment = HorizontalAlignment.Left };
        return Ui.V(10, ToolboxView.Caption("Drag across the mound to cut a slice."), chart,
            Ui.Text($"{(int)Math.Round(c.length)} m long. The ground rises {high - low:0.0} m.", 15, Ui.Semibold),
            Ui.H(14, Key("tan", "Ground"), Key("green", trees > 0 ? "Treetops" : "No trees on this line")).Left(),
            ToolboxView.Caption("A mound is in the ground line. A shape made of treetops is not."));
    }
}

/// What a literature search returns, drawn as the list the agent sees. Press a source to see what the agent does with it.
public sealed class PapersArt : View
{
    readonly (string Title, string By, bool Free)[] papers;
    readonly string yes, no;
    /// What happens to a source of each kind. Empty when the rows are not sources to open.
    readonly (string free, string closed) then;
    int? picked;

    public PapersArt() : this(ToolboxArt.Papers, "Free to read", "No free copy",
        ("The agent opens it, reads it and logs what it says about this place.", "Logged as could not open. You can open it yourself and hand the page over.")) { }

    public PapersArt((string, string, bool)[] papers, string yes, string no, (string, string) then) => (this.papers, this.yes, this.no, this.then) = (papers, yes, no, then);

    sealed class Row : Pressable
    {
        public Row(Control content, Action action) { Content = content; HorizontalContentAlignment = HorizontalAlignment.Stretch; On(action); }
        protected override void Show() => Background = Hovering && IsEnabled ? Dighouse.Theme.Ink(0.04) : Dighouse.Theme.Clear;
    }

    protected override Control Build()
    {
        var rows = new List<Control?>();
        for (var index = 0; index < papers.Length; index++)
        {
            var (title, by, free) = papers[index];
            if (index > 0) rows.Add(Pieces.Hairline());
            var mark = free ? yes : no;
            var words = Ui.V(2, Ui.Text(title, 13, Ui.Medium, wrap: true), Ui.Text(by, 11.5, color: Dighouse.Theme.Faint),
                mark.Length == 0 ? null : Ui.H(4, Glyph.Make(free ? "checkmark" : "minus", 11 * Dighouse.Theme.Scale, medium: true, free ? Dighouse.Theme.Brush("green", 0.85) : Dighouse.Theme.Faint),
                    Ui.Text(mark, 11, Ui.Medium, free ? Dighouse.Theme.Brush("green", 0.85) : Dighouse.Theme.Faint)).Left(),
                picked == index && then.free.Length > 0 ? Ui.Text(free ? then.free : then.closed, 12.5, color: Dighouse.Theme.Brush("text", 0.9), wrap: true).Margin(0, 4, 0, 0) : null).Fill();
            var at = index;
            rows.Add(new Row(Ui.H(10, VerticalAlignment.Top, Glyph.Make("doc.text", 13 * Dighouse.Theme.Scale, color: Dighouse.Theme.Tan).Margin(0, 2, 0, 0), words).Margin(12, 10),
                () => { picked = picked == at ? null : at; Later(); }) { IsEnabled = then.free.Length > 0 }.Named(title));
        }
        return Ui.V(8, then.free.Length > 0 ? ToolboxView.Caption("What the search returned for Monks Mound. Press a source.") : null,
            Ui.Box(Ui.V(0, rows.ToArray()), Dighouse.Theme.Side, 12, null, Dighouse.Theme.Line));
    }
}

static class TextExtras
{
    public static TextBlock Italic(this TextBlock block) { block.FontStyle = FontStyle.Italic; return block; }
}

// MARK: - What it can read

/// The open data the tools read: a map of where each kind reaches, and a page for each service with what Dighouse
/// takes from it and one thing to try.
public sealed class DataTab : View
{
    static AppState App => Dighouse.App.State;
    static readonly Dictionary<string, bool> online = [];
    /// Services whose main address answers while a second part some tools need does not.
    static readonly HashSet<string> partly = [];
    static DateTime? checkedAt;
    static bool checking;
    /// Told as each service answers, so the tab on screen shows it, whichever one started the check.
    static event Action? Probed;
    string? layer;
    /// A place clicked on the map: its name as the sources name where they reach, or "" for somewhere only the
    /// worldwide sources reach; with where it was, to start a project there.
    (string name, double lon, double lat)? picked;
    bool started;

    static string? Open { get => App.ToolboxDetail; set => App.ToolboxDetail = value; }

    /// The sources that reach the picked place: those named for it, and those that reach the whole world.
    IEnumerable<ToolGuide.DataSource> Shown()
    {
        if (picked is not { } p) return ToolGuide.AllSources;
        static string Norm(string s) => s.ToLowerInvariant().Replace("the ", "");
        return ToolGuide.AllSources.Where(s => Norm(s.Reach).StartsWith("worldwide") || (p.name.Length > 0 && Norm(s.Reach).StartsWith(Norm(p.name))));
    }

    protected override Control Build()
    {
        Watch(App, nameof(AppState.Surveys), nameof(AppState.ToolboxDetail));
        if (!started) { started = true; _ = App.LoadSurveys(); if (checkedAt is null) _ = Probe(); }
        return ToolGuide.AllSources.FirstOrDefault(s => s.Name == Open) is { } source ? Page(source) : Overview();
    }

    Control Overview()
    {
        var parts = new List<Control?>();
        dots.Clear();
        statusHost.Children.Clear();
        if (statusHost.Parent is Panel was) was.Children.Remove(statusHost);
        statusHost.Children.Add(StatusWords());
        parts.Add(Ui.H(12, Ui.Text("All of it is public and needs no account. Click a place on the map to see what reaches it, or press a source to see what Dighouse takes from it.", 13.5, color: Dighouse.Theme.Dim, wrap: true).Fill(), statusHost));
        var chips = ToolboxArt.Layers.Select(item => (Control)new LayerChip(Mark(item.Id), item.Name, layer == item.Id, () => { layer = layer == item.Id ? null : item.Id; Later(); })).ToArray();
        parts.Add(Ui.V(10, Coverage(),
            new Flow(chips), ToolboxView.Caption("Lidar is open in few places. Maps, site lists and papers are read worldwide.")));
        var shown = Shown().ToList();
        if (picked is { } p)
        {
            parts.Add(Pieces.Panel(Ui.H(10, Glyph.Make("mappin.circle.fill", 14 * Dighouse.Theme.Scale, color: Dighouse.Theme.Tan),
                Ui.Text(p.name.Length == 0 ? "No open lidar here. These sources reach everywhere: maps, site lists and papers." : $"{p.name}: {shown.Count} sources reach it.", 13.5, Ui.Medium, wrap: true).Fill(),
                p.name.Length == 0 ? null : new PrimaryButton("Start a project here", action: () => App.StartProject(p.lat, p.lon)),
                new SecondaryButton("Show all", action: () => { picked = null; Later(); })).Margin(12), radius: 12));
        }
        parts.Add(new CardGrid([.. shown.Select(Tile)]) { Least = 250, Gap = 10 });
        parts.Add(new ToolboxView.Disclosure($"Not read yet, and why ({ToolGuide.NotYet.Length})", () => Pieces.Panel(Ui.V(8, ToolGuide.NotYet.Select(item =>
        {
            var line = Ui.Text("", 12.5, wrap: true);
            line.Inlines.Add(new Run { Text = item.Item1, FontWeight = Ui.Medium, Foreground = Dighouse.Theme.Text });
            line.Inlines.Add(new Run { Text = "  " + item.Item2, Foreground = Dighouse.Theme.Dim });
            return (Control)line;
        }).ToArray()), 14)));
        return Ui.V(20, parts.ToArray());
    }

    /// The world map, kept while its layer and surveys stay the same: drawn anew each time the status check answered,
    /// it held the window up.
    ZoomableCoverage? coverage;
    (string? layer, int surveys) coverageFor = (null, -1);

    ZoomableCoverage Coverage()
    {
        var now = (layer, App.Surveys.Count);
        if (coverage is null || coverageFor != now)
        {
            coverage = new ZoomableCoverage(layer, App.Surveys.Select(s => s.Box).ToList(), (lon, lat) => { picked = (Reach.Place(lon, lat) ?? "", lon, lat); Later(); });
            coverageFor = now;
        }
        if (coverage.Parent is Panel holder) holder.Children.Remove(coverage);
        return coverage;
    }

    sealed class LayerChip : Pressable
    {
        readonly bool chosen;

        public LayerChip(Control mark, string title, bool chosen, Action action)
        {
            this.chosen = chosen;
            Content = Ui.H(6, mark, Ui.Text(title, 12, Ui.Medium, chosen ? Dighouse.Theme.Text : Dighouse.Theme.Dim));
            Padding = new Thickness(10, 0, 10, 0);
            Height = 26;
            CornerRadius = new CornerRadius(13);
            this.Named(chosen ? $"{title}, shown alone" : title);
            On(action);
        }

        protected override void Show() => Background = Dighouse.Theme.Ink(chosen ? 0.12 : Hovering ? 0.08 : 0.05);
    }

    static Control Mark(string id) => id switch
    {
        "us" => new Rectangle { Width = 10, Height = 10, RadiusX = 2, RadiusY = 2, Fill = Dighouse.Theme.Tan },
        "national" => new Rectangle { Width = 10, Height = 10, RadiusX = 2, RadiusY = 2, Fill = Dighouse.Theme.Green },
        "surveys" => new Ellipse { Width = 9, Height = 9, Fill = Dighouse.Theme.Amber },
        "sonar" => new Rectangle { Width = 10, Height = 10, RadiusX = 2, RadiusY = 2, Fill = Dighouse.Theme.Brush("water") },
        _ => new Rectangle { Width = 10, Height = 10, RadiusX = 2, RadiusY = 2, Stroke = Dighouse.Theme.Dim, StrokeThickness = 1.2, StrokeDashArray = [2.5, 1.7] },
    };

    static string Word(ToolGuide.DataSource s) => online.TryGetValue(s.Name, out var up) ? up && partly.Contains(s.Name) ? "Partly online" : up ? "Online" : "Not answering" : "Checking";

    /// The status of the check as the services answer. The dots and these words change in place: drawing the whole
    /// tab again for each answer held the window up.
    readonly List<(ToolGuide.DataSource source, Ellipse dot)> dots = [];
    readonly Grid statusHost = new();
    /// Whether a service's page was last laid out wide (taken as wide before the tab is measured).
    bool builtWide = true;

    static Control StatusWords()
    {
        var row = new List<Control?>();
        if (checkedAt is { } at)
        {
            var up = online.Count(o => o.Value && !partly.Contains(o.Key));
            var all = ToolGuide.AllSources.Count();
            row.Add(Ui.Text($"{up} of {all} online at {at:t}", 11.5, color: up == all ? Dighouse.Theme.Faint : Dighouse.Theme.Amber));
        }
        row.Add(new SecondaryButton(checking ? "Checking…" : "Check status", "arrow.clockwise", action: () => _ = Probe()) { IsEnabled = !checking }
            .Tip("Sends a small test request to each service from this computer."));
        return Ui.H(12, row.ToArray());
    }

    Control Dot(ToolGuide.DataSource s)
    {
        var dot = new Ellipse { Width = 8, Height = 8 };
        Paint(dot, s);
        dots.Add((s, dot));
        return dot;
    }

    static void Paint(Ellipse dot, ToolGuide.DataSource s)
    {
        var known = online.TryGetValue(s.Name, out var up);
        var part = known && up && partly.Contains(s.Name);
        dot.Fill = part || (known && !up) ? Dighouse.Theme.Amber : known ? Dighouse.Theme.Green : Dighouse.Theme.Faint;
        dot.Tip(part ? s.AlsoNote : known && !up ? "This service did not reply. Tools that use it will fail until it is back, or until this computer is online."
            : known ? "This service replied to a test request from this computer." : "Waiting for this service to reply to a test request.");
    }

    /// An answer came: the open service's page is small and drawn again; the overview changes its dots and words.
    void Told()
    {
        if (Open is not null) { Later(); return; }
        foreach (var (source, dot) in dots) Paint(dot, source);
        statusHost.Children.Clear();
        statusHost.Children.Add(StatusWords());
    }

    static IImage? Picture(ToolGuide.DataSource s) =>
        s.Image.StartsWith("start:") ? StartPictures.Of(s.Image[6..]) : s.Image.Length == 0 || s.Image is "papers" or "records" ? null : Tour.Image(s.Image);

    /// A picture read at the size of a thumbnail: a full picture read for each of the 33 tiles held the window up.
    static IImage? Small(IImage? picture)
    {
        return picture;
    }

    static Control Thumb(ToolGuide.DataSource s) => Small(Picture(s)) is { } image
        ? new Border { Width = 52, Height = 40, CornerRadius = new CornerRadius(6), Background = new ImageBrush { Source = (IImageBrushSource)image, Stretch = Stretch.UniformToFill } }
        : new Border { Width = 52, Height = 40, CornerRadius = new CornerRadius(6), Background = Dighouse.Theme.Side,
            Child = Glyph.Make(s.Image == "papers" ? "books.vertical" : s.Image == "records" ? "doc.text" : "building.columns", 16 * Dighouse.Theme.Scale, color: Dighouse.Theme.Brush("tan", 0.85)).Centre().Middle() };

    Control Tile(ToolGuide.DataSource s) =>
        new CardButton(Ui.H(10, Thumb(s), Ui.V(2, Ui.Text(s.Name, 12.5, Ui.Semibold, lines: 2), Ui.Text(s.Reach, 11, color: Dighouse.Theme.Faint, lines: 1)).Fill(), Dot(s)).Margin(10).MinHeight(58),
            12, () => { Open = s.Name; Later(); }).Named($"{s.Name}, {s.Reach}").Tip(Word(s));

    /// One service: a large picture made from its data, what Dighouse takes, where it reaches, and one thing to try.
    Control Page(ToolGuide.DataSource s)
    {
        Control art = s.Image switch
        {
            "papers" => new PapersArt(ToolboxArt.Papers, "Free to read", "No free copy", ("", "")),
            "records" => new PapersArt(ToolboxArt.Records, "Public record", "", ("", "")),
            "" => Ui.Box(Glyph.Make("building.columns", 54 * Dighouse.Theme.Scale, color: Dighouse.Theme.Brush("tan", 0.8)).Centre().Middle(), Dighouse.Theme.Side, 12).Size(height: 220),
            _ => ToolboxView.Framed(Picture(s), 440),
        };
        var artColumn = Ui.V(8, art, s.Caption.Length > 0 ? ToolboxView.Caption(s.Caption) : null);
        static Control Fact(string title, string text) => Ui.V(2, Ui.Text(title, 12, Ui.Semibold, Dighouse.Theme.Faint), Ui.Text(text, 13.5, color: Dighouse.Theme.Dim, wrap: true));
        var facts = new List<Control?>
        {
            Ui.V(4, Ui.Text(s.Name, 22, Ui.Bold, wrap: true), Ui.Text(s.What, 14, color: Dighouse.Theme.Brush("text", 0.86), wrap: true)),
            Ui.H(8, Dot(s), Ui.Text(Word(s), 12.5, color: Dighouse.Theme.Dim),
                online.GetValueOrDefault(s.Name) && partly.Contains(s.Name) ? Ui.Text(s.AlsoNote, 12, color: Dighouse.Theme.Faint, wrap: true).Fill() : null).Left(),
            Fact("Dighouse takes", s.Gives), Fact("It reaches", s.Reach), Fact("Used for", string.Join(", ", s.UsedFor.Split(" · "))),
        };
        if (s.Ask.Length > 0)
        {
            var ask = new PrimaryButton("Ask the agent…", "dig.trowel");
            ask.On(() => Menus.Popover(ask, close => Ui.V(12,
                Ui.Text($"Ask the agent about {s.Name}?", 14, Ui.Semibold, wrap: true),
                Ui.Text($"This starts a new chat that asks: \"{s.Ask}\" It uses your AI model.", 12.5, color: Dighouse.Theme.Dim, wrap: true),
                Ui.H(8, Ui.Spacer(), new SecondaryButton("Cancel", action: close), new PrimaryButton("Start a chat", action: () => { close(); App.AskGeneral(s.Ask); }))).Margin(16).Size(width: 360)));
            var host = Uri.TryCreate(s.Url, UriKind.Absolute, out var url) ? url.Host : s.Url;
            facts.Add(Ui.V(8, Ui.Text("Try it", 12, Ui.Semibold, Dighouse.Theme.Faint), Ui.Text($"“{s.Ask}”", 13.5, color: Dighouse.Theme.Brush("text", 0.9), wrap: true).Italic(),
                Ui.H(12, ask, url is null ? null : new PlainButton(Ui.H(4, Ui.Text(host, 12.5, color: Dighouse.Theme.Accent), Glyph.Make("arrow.up.right", 10 * Dighouse.Theme.Scale, color: Dighouse.Theme.Accent)),
                    () => Dighouse.App.OpenPage(s.Url)).Named(host)).Left()).Margin(0, 2, 0, 0));
        }
        var factColumn = Ui.V(14, facts.ToArray());
        var wide = builtWide = Bounds.Width == 0 || Bounds.Width >= 760;
        return Ui.V(16, new SecondaryButton("All open data", "chevron.left", action: () => { Open = null; Later(); }).Left(),
            wide ? Ui.H(24, VerticalAlignment.Top, artColumn.Size(width: 440), factColumn.Fill()) : Ui.V(16, artColumn.MaxWidth(440).Left(), factColumn));
    }

    public DataTab()
    {
        // Only a service's page lays out by width; the overview flows by itself.
        SizeChanged += (_, e) => { if (Open is not null && e.NewSize.Width >= 760 != builtWide) Later(); };
        Loaded += (_, _) => Probed += Told;
        Unloaded += (_, _) => Probed -= Told;
    }

    static readonly HttpClient web = new() { Timeout = TimeSpan.FromSeconds(12), DefaultRequestHeaders = { { "User-Agent", "dighouse/0.2 (https://github.com/chrissotraidis/dighouse)" } } };

    /// Whether an address answers a small request within twelve seconds.
    static async Task<bool> Answers(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var url)) return false;
        try { using var reply = await web.GetAsync(url, HttpCompletionOption.ResponseHeadersRead); return (int)reply.StatusCode is >= 200 and < 400; }
        catch (Exception) { return false; }   // any failure is a service not answering, whatever the reason
    }

    static async Task Probe()
    {
        if (checking) return;
        checking = true;
        online.Clear();
        partly.Clear();
        Probed?.Invoke();
        // Each service is asked at once, and says how it stands as soon as it answers.
        await Task.WhenAll(ToolGuide.AllSources.Select(async s =>
        {
            var main = Answers(s.Probe);
            // The second part is up when any of its addresses answers.
            var second = s.AlsoProbe is null || s.AlsoProbe.Length == 0;
            foreach (var address in s.AlsoProbe ?? []) if (!second) second = await Answers(address);
            var ok = await main;
            online[s.Name] = ok;
            if (ok && !second) partly.Add(s.Name);
            Probed?.Invoke();
        }));
        checkedAt = DateTime.Now;
        checking = false;
        Probed?.Invoke();
    }
}
