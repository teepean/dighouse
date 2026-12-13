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
namespace Dighouse;

/// A small map of the land around a place, drawn from the app's own outlines: nothing is asked of a map service, so
/// showing where a project is tells nobody.
public sealed class Locator : Grid
{
    readonly double lon, lat;
    /// How many degrees of longitude the map shows, where no country frames the place.
    public double Span = 50;
    readonly Canvas canvas = new();

    public Locator(double lon, double lat)
    {
        (this.lon, this.lat) = (lon, lat);
        ClipToBounds = true;   // Linux: a Grid has no rounded border of its own
        Background = Dighouse.Theme.Side;
        Children.Add(canvas);
        SizeChanged += (_, _) => Draw();
        this.Named("A small map with a ring where this ground is");
    }

    void Draw()
    {
        canvas.Children.Clear();
        double w = Bounds.Width, h = Bounds.Height;
        if (w < 4 || h < 4) return;
        Clip = new RectangleGeometry { Rect = new Rect(0, 0, w, h) };
        // Where the open data names a country here, the map shows that whole country, so the ring reads as a place in
        // it. Elsewhere it is centred on the ring.
        var whole = Reach.Frame(lon, lat);
        var (midLon, midLat) = whole is { } f ? (f.Lon, f.Lat) : (lon, lat);
        // A degree of latitude is drawn longer than one of longitude, as it is on the ground this far from the equator.
        var stretch = Math.Max(Math.Cos(midLat * Math.PI / 180), 0.2);
        var wide = whole is { } g ? Math.Max(g.Width, g.Height * (w / h) / stretch) * 1.2 : Span;
        double perLon = w / Math.Max(wide, 6), perLat = perLon / stretch;
        double west = midLon - w / perLon / 2, north = midLat + h / perLat / 2;
        Point P(double x, double y) => new((x - west) * perLon, (north - y) * perLat);
        void Ring(double[] ring, Brush fill)
        {
            var points = new List<Point>();
            for (var i = 0; i + 1 < ring.Length; i += 2) points.Add(P(ring[i], ring[i + 1]));
            canvas.Children.Add(new Polygon { Points = points, Fill = fill });
        }
        foreach (var ring in CoverageMap.Land) Ring(ring, Dighouse.Theme.Ink(0.17));
        // Where open lidar reaches, faintly, as on the other maps.
        Ring(Reach.UnitedStates, Dighouse.Theme.Brush("tan", 0.3));
        foreach (var country in Reach.National) Ring(country.Ring, Dighouse.Theme.Brush("green", 0.22));
        var here = P(lon, lat);
        void Dot(double r, Brush? fill, Brush? stroke = null)
        {
            var e = new Ellipse { Width = r * 2, Height = r * 2, Fill = fill, Stroke = stroke, StrokeThickness = 2 };
            Canvas.SetLeft(e, here.X - r); Canvas.SetTop(e, here.Y - r);
            canvas.Children.Add(e);
        }
        Dot(13, Dighouse.Theme.Brush("accent", 0.18));
        Dot(7, null, Dighouse.Theme.Accent);
        Dot(2.5, Dighouse.Theme.White());
    }
}

/// Where a find's tile sits among the tiles of its area, and the find inside it.
public sealed class TileGrid : Grid
{
    readonly List<Tile> tiles;
    readonly string current;
    readonly double x, y;
    readonly Canvas canvas = new();

    public TileGrid(List<Tile> tiles, string current, double x, double y)
    {
        (this.tiles, this.current, this.x, this.y) = (tiles, current, x, y);
        Children.Add(canvas);
        SizeChanged += (_, _) => Draw();
        this.Named("The tiles of this area, with the find's tile marked");
    }

    void Draw()
    {
        canvas.Children.Clear();
        if (tiles.Count == 0) return;
        int left = tiles.Min(t => t.Col), top = tiles.Min(t => t.Row), right = tiles.Max(t => t.Col + t.Cols), bottom = tiles.Max(t => t.Row + t.Rows);
        if (right <= left || bottom <= top) return;
        var scale = Math.Min(Bounds.Width / (right - left), Bounds.Height / (bottom - top));
        double dx = (Bounds.Width - (right - left) * scale) / 2, dy = (Bounds.Height - (bottom - top) * scale) / 2;
        Rect Place(Tile t) => new(dx + (t.Col - left) * scale, dy + (t.Row - top) * scale, t.Cols * scale, t.Rows * scale);
        void Box(Rect r, Brush fill, Brush? stroke)
        {
            var shape = new Rectangle { Width = r.Width, Height = r.Height, Fill = fill, Stroke = stroke, StrokeThickness = 0.5 };
            Canvas.SetLeft(shape, r.X); Canvas.SetTop(shape, r.Y);
            canvas.Children.Add(shape);
        }
        // Tiles overlap, so each is an outline over a faint fill: the grid shows, and unlooked-at tiles stay darker.
        foreach (var tile in tiles.Where(t => t.Id != current)) Box(Place(tile), Dighouse.Theme.Ink(tile.Status == "unscreened" ? 0.02 : 0.05), Dighouse.Theme.Ink(0.2));
        if (tiles.FirstOrDefault(t => t.Id == current) is { } mine)
        {
            var r = Place(mine);
            Box(r, Dighouse.Theme.Brush("tan", 0.85), null);
            var (px, py) = (r.X + r.Width * x, r.Y + r.Height * y);
            foreach (var (radius, fill) in new[] { (3.5, Dighouse.Theme.Black(0.7)), (2.5, Dighouse.Theme.Accent) })
            {
                var dot = new Ellipse { Width = radius * 2, Height = radius * 2, Fill = fill };
                Canvas.SetLeft(dot, px - radius); Canvas.SetTop(dot, py - radius);
                canvas.Children.Add(dot);
            }
        }
    }
}

/// A cut through the ground at a find, drawn from the grid of heights kept for the 3D view: west to east or north to
/// south, through the find. Point at it to read how far along and how high.
public sealed class SliceChart : Grid
{
    readonly double[] values;
    readonly double length, low, high;
    readonly bool northSouth;
    readonly Canvas canvas = new(), pointer = new() { IsHitTestVisible = false };
    double? at;

    public SliceChart(Surface surface, bool northSouth)
    {
        this.northSouth = northSouth;
        var (v, l) = surface.Profile(northSouth);
        (values, length) = (v, Math.Max(l, 1));
        (low, high) = (values.Length > 0 ? values.Min() : 0, values.Length > 0 ? values.Max() : 1);
        var chart = new Grid { Height = 204, Background = Dighouse.Theme.Side, ClipToBounds = true };
        chart.Children.Add(canvas);
        chart.Children.Add(pointer);
        chart.SizeChanged += (_, _) => { chart.Clip = new RectangleGeometry { Rect = new Rect(0, 0, chart.Bounds.Width, chart.Bounds.Height) }; Draw(); };
        chart.PointerMoved += (_, e) => { at = e.GetCurrentPoint(chart).Position.X; Point(); };
        chart.PointerExited += (_, _) => { at = null; Point(); };
        var words = Ui.Text($"Point at the slice to read a height. The ground {(northSouth ? "north to south" : "west to east")} through the find, the same {(int)(Math.Round(length / 10) * 10)} m as the close view. The white figure is a person 1.70 m tall.",
            11.5, color: Dighouse.Theme.Faint, wrap: true);
        Children.Add(Ui.V(4, chart, words));
        this.Named($"A slice {(northSouth ? "north to south" : "west to east")} through the find, {(int)length} metres long. The ground rises {high - low:0.0} metres along it.");
    }

    double Px => canvas.Bounds.Width / length;
    /// Heights are stretched by a whole number when a true scale would draw a low rise as a flat line.
    double Stretch => Math.Max(1, Math.Min(10, Math.Floor(canvas.Bounds.Height * 0.5 / (Math.Max(high - low, 0.3) * Px))));

    Point At(int i) => new(canvas.Bounds.Width * i / (values.Length - 1), canvas.Bounds.Height - 30 - (values[i] - low) * Px * Stretch);

    void Draw()
    {
        canvas.Children.Clear();
        double w = canvas.Bounds.Width, h = canvas.Bounds.Height;
        if (values.Length < 2 || w < 10) return;
        var line = new List<Point>();
        for (var i = 0; i < values.Length; i++) line.Add(At(i));
        var fill = new List<Point>();
        foreach (var p in line) fill.Add(p);
        fill.Add(new Point(w, h)); fill.Add(new Point(0, h));
        var gradient = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative) };
        gradient.GradientStops.Add(new GradientStop { Color = Dighouse.Theme.Brush("tan", 0.3).Color, Offset = 0 });
        gradient.GradientStops.Add(new GradientStop { Color = Dighouse.Theme.Brush("tan", 0.04).Color, Offset = 1 });
        canvas.Children.Add(new Polygon { Points = fill, Fill = gradient });
        canvas.Children.Add(new Polyline { Points = line, Stroke = Dighouse.Theme.Tan, StrokeThickness = 2 });
        // A person 1.70 m tall, standing near the start of the slice, clear of the find in the middle.
        var here = At(values.Length / 10);
        var tall = 1.7 * Px * Stretch;
        canvas.Children.Add(new Line { StartPoint = new Point(here.X, here.Y), EndPoint = new Point(here.X, here.Y - tall), Stroke = Dighouse.Theme.White(0.9), StrokeThickness = 1.5 });
        var head = new Ellipse { Width = 5, Height = 5, Fill = Dighouse.Theme.White(0.9) };
        Canvas.SetLeft(head, here.X - 2.5); Canvas.SetTop(head, here.Y - tall - 5);
        canvas.Children.Add(head);
        // Ten metres along the ground, and which end is which.
        var bar = new Rectangle { Width = 10 * Px, Height = 2, Fill = Dighouse.Theme.Dim };
        Canvas.SetLeft(bar, 10); Canvas.SetTop(bar, h - 12);
        canvas.Children.Add(bar);
        void Label(string text, double x, double y, bool right = false, bool strong = false)
        {
            var t = Ui.Text(text, 10.5, strong ? Ui.Semibold : Ui.Regular, strong ? Dighouse.Theme.Faint : Dighouse.Theme.Dim);
            t.Measure(new Size(400, 100));
            Canvas.SetLeft(t, right ? x - t.DesiredSize.Width : x); Canvas.SetTop(t, y - t.DesiredSize.Height / 2);
            canvas.Children.Add(t);
        }
        Label("10 m", 16 + 10 * Px, h - 11);
        Label(northSouth ? "N" : "W", 8, 10, strong: true);
        Label(northSouth ? "S" : "E", w - 8, 10, right: true, strong: true);
        if (Stretch > 1) Label($"Heights drawn ×{(int)Stretch}", w - 10, h - 11, right: true);
        Point();
    }

    /// Under the pointer: a line, a dot on the ground, and the two numbers.
    void Point()
    {
        pointer.Children.Clear();
        double w = canvas.Bounds.Width, h = canvas.Bounds.Height;
        if (at is not { } x || x < 0 || x > w || values.Length < 2) return;
        var i = Math.Clamp((int)Math.Round(x / w * (values.Length - 1)), 0, values.Length - 1);
        var p = At(i);
        pointer.Children.Add(new Line { StartPoint = new Point(p.X, 20), EndPoint = new Point(p.X, h), Stroke = Dighouse.Theme.Ink(0.35), StrokeThickness = 1, StrokeDashArray = [3, 3] });
        var dot = new Ellipse { Width = 8, Height = 8, Fill = Dighouse.Theme.Accent };
        Canvas.SetLeft(dot, p.X - 4); Canvas.SetTop(dot, p.Y - 4);
        pointer.Children.Add(dot);
        var metres = length * i / (values.Length - 1);
        var words = Ui.Text($"{(int)Math.Round(metres)} m along · {values[i] - low:0.0} m up", 11.5, Ui.Semibold);
        words.Measure(new Size(400, 100));
        Canvas.SetLeft(words, Math.Clamp(p.X, 70, w - 70) - words.DesiredSize.Width / 2); Canvas.SetTop(words, 2);
        pointer.Children.Add(words);
    }
}

/// Where the open project's ground is: a small map, the region, its areas and their size, read from its private folder.
public sealed class WherePanel : View
{
    static AppState App => Dighouse.App.State;
    /// The last reading of each project, so the panel shows at once when the page is drawn again.
    internal static readonly Dictionary<string, Whereabouts> Read = [];
    Whereabouts place = new();
    bool naming, unnamed;

    protected override Control Build()
    {
        Watch(App.Store, nameof(ProjectStore.Current), nameof(ProjectStore.Terrains));
        Watch(App, nameof(AppState.Layout), nameof(AppState.Tab));
        var key = $"{App.Store.Current?.Path} {App.Store.Terrains.Count}";
        if (Read.TryGetValue(key, out var known)) place = known;
        else if (App.Store.Current?.Path is { } root)
        {
            Read[key] = place = new Whereabouts();
            _ = Task.Run(() => Whereabouts.Read(root)).ContinueWith(t => Dispatcher.UIThread.Post(() => { Read[key] = place = t.Result; Later(); }), TaskScheduler.Default);
        }
        if (place.IsEmpty) return new Grid();
        var terrains = App.Store.Terrains;
        var areas = terrains.Select(t => t.Area).OfType<string>().Distinct().Order(StringComparer.Ordinal).ToList();
        // The state comes from the survey's own name, and the town only once the person asks for it.
        var named = string.Join(", ", new[] { Whereabouts.UsState(terrains.Select(t => t.Dataset)), place.Region }.OfType<string>());
        var size = string.Join(" · ", new[] { place.Boxes.Count > 1 ? $"{place.Boxes.Count} areas" : null, Whereabouts.SquareKm(place.Km2) }.OfType<string>()
            .Concat(areas.Count == 0 ? [] : [string.Join(", ", areas.Take(3)) + (areas.Count > 3 ? $" and {areas.Count - 3} more" : "")]));
        var details = Ui.V(4, Ui.Text("Where", 12, Ui.Semibold, Dighouse.Theme.Faint), Ui.Text(named.Length == 0 ? "Its own ground" : named, 16, Ui.Semibold, wrap: true),
            place.Near is { } near ? Ui.Text($"Near {near}", 13, Ui.Medium, wrap: true) : null,
            Ui.Text(size, 12.5, color: Dighouse.Theme.Dim, wrap: true),
            Ui.H(6, Glyph.Make("lock", 11 * Dighouse.Theme.Scale, color: Dighouse.Theme.Faint), Ui.Text("Shown on this computer only", 11.5, color: Dighouse.Theme.Faint).Fill())).Fill();
        var actions = new List<Control?>();
        // Offered only while the map is out of sight: beside the map it would change nothing.
        if (App.Layout == PaneLayout.Chat || App.Tab != WorkTab.Map)
            actions.Add(new SecondaryButton("The project's map", "map", action: () => { App.Tab = WorkTab.Map; App.Route = Route.Chat; if (App.Layout == PaneLayout.Chat) App.Layout = PaneLayout.Split; })
                .Tip("The ground, the tiles and every find, on the project's own map."));
        if (place.Near is null)
        {
            actions.Add(new SecondaryButton(naming ? "Asking…" : unnamed ? "No town found" : "Name the nearest town", "mappin.and.ellipse", action: () =>
            {
                if (App.Store.Current?.Path is not { } root) return;
                naming = true;
                Later();
                _ = Name(root);
            }) { IsEnabled = !naming && !unnamed }
                .Tip("Asks OpenStreetMap for the town nearest the middle of this ground, and keeps the answer in the project. OpenStreetMap then sees where this ground is."));
        }
        actions.Add(new SecondaryButton("Open in Maps", "arrow.up.right", action: () => Dighouse.App.OpenPage(place.MapLink()))
            .Tip("Opens OpenStreetMap at the middle of this ground, in your browser. OpenStreetMap then sees where you look."));
        // The buttons sit beside the words where the column is wide, and under them where it is narrow.
        var wide = Bounds.Width >= 560;
        var map = new Locator(place.Lon, place.Lat).Size(Bounds.Width >= 380 ? 190 : null, 104);
        Control body = wide
            ? Ui.H(14, map, details, Ui.V(6, HorizontalAlignment.Right, actions.ToArray()))
            : Ui.V(12, Bounds.Width >= 380 ? Ui.H(14, map, details) : Ui.V(12, map.Size(null, 104), details), new Flow(actions.ToArray()));
        return Pieces.Panel(((Control)body).Margin(12));
    }

    public WherePanel() => SizeChanged += (_, e) => { if ((e.PreviousSize.Width >= 560) != (e.NewSize.Width >= 560) || (e.PreviousSize.Width >= 380) != (e.NewSize.Width >= 380)) Later(); };

    async Task Name(string root)
    {
        var near = await Whereabouts.NameNearest(place, root);
        if (near is not null)
        {
            place = place with { Near = near };
            Read[$"{root} {App.Store.Terrains.Count}"] = place;
        }
        else unnamed = true;
        naming = false;
        Later();
    }
}

/// Where a find is, in two small pictures and a few words: its project and region, its area, and its tile among the
/// area's tiles. Then what the pictures under it are.
public sealed class FindWhere(Candidate c) : View
{
    static AppState App => Dighouse.App.State;
    Whereabouts place = new();

    protected override Control Build()
    {
        var store = App.Store;
        var key = $"{store.Current?.Path} {store.Terrains.Count}";
        if (WherePanel.Read.TryGetValue(key, out var known)) place = known;
        else if (store.Current?.Path is { } root)
        {
            WherePanel.Read[key] = place;
            _ = Task.Run(() => Whereabouts.Read(root)).ContinueWith(t => Dispatcher.UIThread.Post(() => { WherePanel.Read[key] = place = t.Result; Later(); }), TaskScheduler.Default);
        }
        var tile = store.Tiles.FirstOrDefault(t => t.Id == c.Tile);
        var ground = store.Terrains.FirstOrDefault(t => t.Id == tile?.Terrain);
        var neighbours = store.Tiles.Where(t => t.Terrain == tile?.Terrain).ToList();
        // The area's own box where it was kept, or else the whole project's.
        var spot = ground?.LonLat.Count == 4 ? new Whereabouts { Boxes = [ground.LonLat.ToArray()] } : place;
        var number = neighbours.FindIndex(t => t.Id == c.Tile) is >= 0 and var at ? at + 1 : (int?)null;
        var words = Ui.V(2,
            Ui.Text(string.Join(" · ", new[] { store.Current?.Name, place.Near is { } near ? $"near {near}" : Whereabouts.UsState(store.Terrains.Select(t => t.Dataset)), spot.Region }.OfType<string>()), 13.5, Ui.Semibold, wrap: true),
            Ui.Text(string.Join(" · ", new[] { ground?.Area is { } area ? $"Area {area}" : null, number is { } n ? $"tile {n} of {neighbours.Count}" : null, ground?.Source is { Length: > 0 } s ? s : null }.OfType<string>()),
                12.5, color: Dighouse.Theme.Dim, wrap: true),
            Ui.Text("A shape marked in the bare ground. Below: the same spot close up, its whole tile, and a cut through it. Its place shows on this computer only.", 12, color: Dighouse.Theme.Faint, wrap: true)).Fill();
        var buttons = new List<Control?>
        {
            new SecondaryButton("Show on the map", "map", action: () =>
            {
                store.SelectedCandidate = c.Id;
                App.Tab = WorkTab.Map;
                if (App.Layout == PaneLayout.Chat) App.Layout = PaneLayout.Split;
                App.Reviewing = false;
            }).Tip("Closes Decide and shows this find on the project's map."),
        };
        if (!spot.IsEmpty) buttons.Add(new SecondaryButton("Open in Maps", "arrow.up.right", action: () => Dighouse.App.OpenPage(spot.MapLink()))
            .Tip("Opens OpenStreetMap at the middle of this area, in your browser. OpenStreetMap then sees where you look."));
        // On a narrow sheet the buttons go under the words, which would otherwise be left no room at all.
        // Compared with what was drawn: the first drawing comes before the panel has a width at all.
        if (!sized) { sized = true; SizeChanged += (_, e) => { if (e.NewSize.Width < 640 != narrow) Later(); }; }
        narrow = Bounds.Width > 0 && Bounds.Width < 640;
        return Pieces.Panel(Ui.H(12,
            spot.IsEmpty ? null : new Locator(spot.Lon, spot.Lat).Size(112, 60).Tip("Where this area is. Drawn by Dighouse, so no map service is asked."),
            neighbours.Count > 1 ? new TileGrid(neighbours, c.Tile, c.X, c.Y).Size(76, 60).Tip("The tiles of this area. The find's tile is tan, and the dot is the find.") : null,
            narrow ? Ui.V(8, words, new Flow(buttons.ToArray())).Fill() : words, narrow ? null : Ui.H(6, buttons.ToArray())).Margin(8), radius: 12);
    }

    bool sized, narrow;
}
