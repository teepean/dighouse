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

/// The terrain as a mosaic of its tiles, with what was found on each and where the finds sit.
public sealed class MapView : View
{
    static AppState App => Dighouse.App.State;
    static ProjectStore Store => App.Store;

    public static readonly (string id, string name, string icon)[] Styles =
    [
        ("composite", "Composite", "square.3.layers.3d"), ("hillshade", "Hillshade", "sun.max"),
        ("local_relief", "Local relief", "water.waves"), ("sky_view", "Sky view", "circle.dotted"),
    ];

    /// The most tiles one marked area asks the agent to look at closely, as many as a timed session's close look.
    public const int AreaLimit = 24;

    /// One area of the project's ground: everything fetched under one area name, or else one survey's ground that lies
    /// close together. Areas far apart are shown one at a time, so neither shrinks to specks.
    sealed record Area(string Id, string Name, List<Terrain> Terrains);

    /// Where each tile sits, in metres from the top-left corner of everything shown.
    sealed record Placed(Tile Tile, double X, double Y, double W, double H);

    sealed record Cut(string Image, string Text);
    sealed record Level(double Height, double Low, double High, double Share, string? Datum);

    /// The area picked from the menu; none shows the first area with tiles.
    string? areaChoice;
    double zoom = 1;
    /// How far the map is moved from where it starts, in screen points.
    Point pan;
    /// How the tiles are drawn, and whether their outlines and the finds show.
    string style = Settings.Shared.String("mapStyle") ?? "composite";
    bool rendering, showTiles = true, showPins = true;
    /// Drawing a line to cut a slice: the mode, the line in metres on the ground shown, and the result.
    bool drawing, cutting;
    (Point a, Point b)? line;
    Cut? cut;
    /// The last slice asked for, to cut again at another stretch; 0 is Auto.
    JsonObject? lastCut;
    double stretch;
    /// Following a height: the ground below it is shaded on every tile.
    bool following, levelBusy;
    Level? level;
    string? levelError;
    /// Marking a spot by hand: the mode, the place clicked (a tile and where on it), the note, and what is happening.
    bool marking;
    (string tile, double x, double y)? markAt;
    string markNote = "";
    string? markBusy;
    /// Or an area dragged out while marking: the box in metres, and the tiles it covers.
    (Point a, Point b)? markBox;
    List<string> markTiles = [];

    // What is on screen now, so moving and zooming change places and sizes without drawing the tiles again.
    List<Placed> spots = [];
    double groundWidth = 1, groundHeight = 1, fit = 1;
    Point origin;
    readonly MatrixTransform move = new();   // Linux: scale, then move, as WinUI's CompositeTransform
    readonly List<Border> outlines = [];
    readonly List<(Control view, double x, double y, double dx, double dy)> placedOver = [];
    readonly Line drawn = new() { StrokeThickness = 2.5, StrokeLineCap = PenLineCap.Round, IsHitTestVisible = false };
    readonly Ellipse endA = new() { Width = 9, Height = 9, IsHitTestVisible = false }, endB = new() { Width = 9, Height = 9, IsHitTestVisible = false };
    readonly Rectangle boxed = new() { StrokeThickness = 2, StrokeDashArray = [3, 2], IsHitTestVisible = false };
    Pressable? zoomOut, fitAll;
    Point? pressed;
    Point panAtPress;
    bool moved;
    string shownKey = "";

    public MapView() => SizeChanged += (_, _) => Later();

    // MARK: what is shown

    static bool Near(Terrain a, Terrain b) => a.Epsg == b.Epsg && a.Box.Count == 4 && b.Box.Count == 4 && Math.Abs(a.Box[0] - b.Box[0]) < 5000 && Math.Abs(a.Box[1] - b.Box[1]) < 5000;

    /// Two pieces of ground that cover much the same place, such as two flights over one site: shown apart, never on top
    /// of each other.
    static bool Overlap(Terrain a, Terrain b)
    {
        if (a.Box.Count != 4 || b.Box.Count != 4) return false;
        double w = Math.Min(a.Box[2], b.Box[2]) - Math.Max(a.Box[0], b.Box[0]), h = Math.Min(a.Box[3], b.Box[3]) - Math.Max(a.Box[1], b.Box[1]);
        if (w <= 0 || h <= 0) return false;
        var smaller = Math.Min((a.Box[2] - a.Box[0]) * (a.Box[3] - a.Box[1]), (b.Box[2] - b.Box[0]) * (b.Box[3] - b.Box[1]));
        return w * h > 0.25 * smaller;
    }

    static List<Area> Areas()
    {
        var areas = new List<Area>();
        foreach (var t in Store.Terrains)
        {
            if (t.Area is { Length: > 0 } name)
            {
                if (areas.FirstOrDefault(a => a.Id == "named:" + name) is { } named) named.Terrains.Add(t); else areas.Add(new Area("named:" + name, name, [t]));
            }
            else if (areas.FirstOrDefault(a => a.Id.StartsWith("ground:") && Near(a.Terrains[0], t) && !a.Terrains.Any(o => Overlap(o, t) && o.Dataset != t.Dataset)) is { } close)
                close.Terrains.Add(t);
            else areas.Add(new Area("ground:" + t.Id, t.Name, [t]));
        }
        return areas;
    }

    /// A name short enough for the map's controls; the menu shows it whole.
    static string ShortName(string name) => name.Length > 22 ? name[..21] + "…" : name;

    static bool Tiled(Terrain t) => Store.Tiles.Any(tile => tile.Terrain == t.Id);

    Area? CurrentArea(List<Area> all) => all.FirstOrDefault(a => a.Id == areaChoice) ?? all.FirstOrDefault(a => a.Terrains.Any(Tiled)) ?? all.FirstOrDefault();

    static List<Placed> Place(Area? area)
    {
        var shown = area?.Terrains.Where(Tiled).ToDictionary(t => t.Id) ?? [];
        var raw = Store.Tiles.Where(tile => shown.ContainsKey(tile.Terrain)).Select(tile =>
        {
            var t = shown[tile.Terrain];
            double left = t.Box.Count == 4 ? t.Box[0] : 0, top = t.Box.Count == 4 ? t.Box[3] : 0;
            return new Placed(tile, left + tile.Col * t.Res, top - tile.Row * t.Res, tile.Cols * t.Res, tile.Rows * t.Res);
        }).ToList();
        if (raw.Count == 0) return raw;
        double minX = raw.Min(p => p.X), maxY = raw.Max(p => p.Y);
        return raw.Select(p => p with { X = p.X - minX, Y = maxY - p.Y }).ToList();
    }

    /// An area's name in the menu: its name, its size, and whether it has been cut into tiles yet.
    static string Label(Area a) => $"{a.Name}, {a.Terrains.Sum(t => t.AreaKm2):F1} sq km" + (a.Terrains.Any(Tiled) ? "" : ", not cut into tiles");

    /// The ground's size in metres, the scale that fits it in the pane, and where it sits at that scale, under the controls.
    void Frame()
    {
        groundWidth = Math.Max(spots.Count == 0 ? 1 : spots.Max(s => s.X + s.W), 1);
        groundHeight = Math.Max(spots.Count == 0 ? 1 : spots.Max(s => s.Y + s.H), 1);
        fit = Math.Max(0.0001, Math.Min((Bounds.Width - 32) / groundWidth, (Bounds.Height - 72) / groundHeight));
        origin = new Point((Bounds.Width - groundWidth * fit) / 2, 56 + Math.Max(0, (Bounds.Height - 72 - groundHeight * fit) / 2));
    }

    double Scale => fit * zoom;

    /// A place on the ground, in metres, as a place in the pane.
    Point OnScreen(double x, double y) => new(origin.X + pan.X + x * Scale, origin.Y + pan.Y + y * Scale);

    /// A place in the pane as a place on the ground, in metres.
    Point OnGround(Point at) => new((at.X - origin.X - pan.X) / Scale, (at.Y - origin.Y - pan.Y) / Scale);

    // MARK: moving and zooming

    /// Keep some of the ground in view, however far it is dragged.
    Point Clamped(Point offset)
    {
        double w = groundWidth * Scale, h = groundHeight * Scale, keep = 80.0;
        return new Point(Math.Min(Math.Max(offset.X, keep - origin.X - w), Bounds.Width - keep - origin.X),
                         Math.Min(Math.Max(offset.Y, keep - origin.Y - h), Bounds.Height - keep - origin.Y));
    }

    /// Zoom to a level between the whole area and eight times closer, keeping the ground under the pointer (or the
    /// middle of the pane) where it is.
    void Zoom(double to, Point? at)
    {
        var next = Math.Min(8, Math.Max(1, to));
        if (next == zoom) return;
        var p = at ?? new Point(Bounds.Width / 2, Bounds.Height / 2);
        var k = next / zoom;
        var crossed = (zoom < 2) != (next < 2);
        pan = next == 1 ? new Point() : new Point(p.X - origin.X - (p.X - origin.X - pan.X) * k, p.Y - origin.Y - (p.Y - origin.Y - pan.Y) * k);
        zoom = next;
        pan = Clamped(pan);
        // With many finds, their labels show once zoomed in, so the pins are drawn again as that line is crossed.
        if (crossed) Later(); else Arrange();
    }

    /// Put everything where the zoom and the move say, without drawing any of it again.
    void Arrange()
    {
        move.Matrix = Matrix.CreateScale(zoom, zoom) * Matrix.CreateTranslation(origin.X + pan.X, origin.Y + pan.Y);
        if (zoomOut is not null) zoomOut.IsEnabled = zoom > 1;
        if (fitAll is not null) fitAll.IsEnabled = zoom != 1 || pan != new Point();
        foreach (var outline in outlines) outline.BorderThickness = new Thickness((double)outline.Tag / zoom);
        foreach (var (view, x, y, dx, dy) in placedOver)
        {
            var at = OnScreen(x, y);
            Canvas.SetLeft(view, at.X + dx);
            Canvas.SetTop(view, at.Y + dy);
        }
        var shows = line is not null;
        drawn.IsVisible = endA.IsVisible = endB.IsVisible = shows;
        if (line is var (a, b))
        {
            var (from, to) = (OnScreen(a.X, a.Y), OnScreen(b.X, b.Y));
            (drawn.StartPoint, drawn.EndPoint) = (new Point(from.X, from.Y), new Point(to.X, to.Y));
            drawn.StrokeDashArray = cutting ? [2.4, 1.6] : null;
            Canvas.SetLeft(endA, from.X - 4.5); Canvas.SetTop(endA, from.Y - 4.5);
            Canvas.SetLeft(endB, to.X - 4.5); Canvas.SetTop(endB, to.Y - 4.5);
        }
        boxed.IsVisible = !(markBox is null);
        if (markBox is var (c, d))
        {
            var (from, to) = (OnScreen(Math.Min(c.X, d.X), Math.Min(c.Y, d.Y)), OnScreen(Math.Max(c.X, d.X), Math.Max(c.Y, d.Y)));
            Canvas.SetLeft(boxed, from.X); Canvas.SetTop(boxed, from.Y);
            (boxed.Width, boxed.Height) = (Math.Max(0, to.X - from.X), Math.Max(0, to.Y - from.Y));
        }
    }

    Placed? SpotAt(Point ground) => spots.FirstOrDefault(s => ground.X >= s.X && ground.X <= s.X + s.W && ground.Y >= s.Y && ground.Y <= s.Y + s.H);

    void Pressed(object sender, PointerEventArgs e)
    {
        var surface = (Control)sender;
        pressed = e.GetCurrentPoint(this).Position;
        (panAtPress, moved) = (pan, false);
        e.Pointer.Capture(surface);
    }

    void Moved(object sender, PointerEventArgs e)
    {
        if (pressed is not { } start) return;
        var now = e.GetCurrentPoint(this).Position;
        if (!moved && Math.Abs(now.X - start.X) + Math.Abs(now.Y - start.Y) < 4) return;
        moved = true;
        if (drawing) line = (OnGround(start), OnGround(now));
        else if (marking) (markBox, markAt, markTiles) = ((OnGround(start), OnGround(now)), null, []);
        // Drag the ground to move it. While drawing a slice or marking, the drag draws instead.
        else pan = Clamped(new Point(panAtPress.X + now.X - start.X, panAtPress.Y + now.Y - start.Y));
        Arrange();
    }

    void Released(object sender, PointerEventArgs e)
    {
        e.Pointer.Capture(null);
        if (pressed is not { } start) return;
        pressed = null;
        var now = e.GetCurrentPoint(this).Position;
        // A quick drag can end before any of its moves arrive: where it ended still says what was drawn.
        if (!moved && Distance(start, now) >= 4)
        {
            moved = true;
            if (drawing) line = (OnGround(start), OnGround(now));
            else if (marking) (markBox, markAt, markTiles) = ((OnGround(start), OnGround(now)), null, []);
            else pan = Clamped(new Point(panAtPress.X + now.X - start.X, panAtPress.Y + now.Y - start.Y));
            Arrange();
        }
        if (drawing)
        {
            if (moved) CutSection(OnGround(start), OnGround(now));
            return;
        }
        if (marking)
        {
            if (moved && markBox is var (a, b))
            {
                // A drag boxes an area: the tiles it covers.
                var box = new Rect(new Point(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y)), new Point(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)));
                markTiles = spots.Where(s => s.X < box.Right && s.X + s.W > box.Left && s.Y < box.Bottom && s.Y + s.H > box.Top).Select(s => s.Tile.Id).ToList();
                if (markTiles.Count == 0) markBox = null;
            }
            else
            {
                // One click: the place becomes a tile and a point on it.
                (markBox, markTiles) = (null, []);
                var ground = OnGround(now);
                if (SpotAt(ground) is { } spot) markAt = (spot.Tile.Id, (ground.X - spot.X) / spot.W, (ground.Y - spot.Y) / spot.H);
            }
            Later();
            return;
        }
        if (moved) return;
        // A press near a find kept on the map selects it; a press elsewhere selects the tile.
        var at = OnGround(now);
        var near = showPins ? Store.Candidates.Where(c => c.InLayer).Select(c => (c, spot: spots.FirstOrDefault(s => s.Tile.Id == c.Tile))).Where(p => p.spot is not null)
            .Select(p => (p.c, far: Distance(OnScreen(p.spot!.X + p.c.X * p.spot.W, p.spot.Y + p.c.Y * p.spot.H), now))).OrderBy(p => p.far).FirstOrDefault() : default;
        if (near.c is not null && near.far < 9) (Store.SelectedCandidate, Store.SelectedTile) = (near.c.Id, near.c.Tile);
        else if (SpotAt(at) is { } spot) (Store.SelectedTile, Store.SelectedCandidate) = (spot.Tile.Id, null);
    }

    static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// The wheel zooms toward the pointer; a wheel turned sideways moves the map.
    void Wheel(object? sender, PointerWheelEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        var delta = (e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X) * 120;
        if (delta == 0) return;
        if ((e.Delta.Y == 0 && e.Delta.X != 0)) { pan = Clamped(new Point(pan.X - delta / 10.0, pan.Y)); Arrange(); }
        else Zoom(zoom * Math.Pow(1.15, delta / 120.0), point.Position);
        e.Handled = true;
    }

    // MARK: the page

    protected override Control Build()
    {
        Watch(Store, nameof(ProjectStore.Tiles), nameof(ProjectStore.Terrains), nameof(ProjectStore.Candidates), nameof(ProjectStore.Points), nameof(ProjectStore.SelectedTile),
              nameof(ProjectStore.SelectedCandidate), nameof(ProjectStore.Current), nameof(ProjectStore.Fresh), nameof(ProjectStore.Watching));
        if (Store.Tiles.Count == 0) return Empty();
        // Before the pane has a size there is nothing to fit the ground to; the size's arrival draws it.
        if (Bounds.Width < 1 || Bounds.Height < 1) return new Border();
        var all = Areas();
        var area = CurrentArea(all);
        spots = Place(area);
        // Another area, or another project, starts whole and centred.
        var key = $"{Store.Current?.Path} {area?.Id}";
        if (key != shownKey) (shownKey, zoom, pan) = (key, 1, new Point());
        if (spots.Count == 0)
        {
            // A terrain picked from the menu that has not been cut yet.
            var id = (area?.Terrains.FirstOrDefault())?.Id ?? "";
            return Ui.Z(new EmptyPane("dig.grid", "Not cut into tiles yet", "This ground is built but has no tiles, so there is nothing to show here yet.",
                new PrimaryButton("Cut into tiles", action: () => App.Ask($"Cut {id} into tiles with make_tiles, then tell me how many tiles there are and how many have too little ground data to read."))),
                Controls(all, area).Left().Top().Margin(12));
        }
        Frame();
        pan = Clamped(pan);

        var root = Store.Current?.Path ?? "";
        var tiles = new Canvas { RenderTransform = move, RenderTransformOrigin = RelativePoint.TopLeft, IsHitTestVisible = false };
        outlines.Clear();
        foreach (var spot in spots)
        {
            var view = TileView(spot.Tile, System.IO.Path.Combine(root, "data", "tiles", spot.Tile.Id + "-"), Store.SelectedTile == spot.Tile.Id);
            (view.Width, view.Height) = (spot.W * fit, spot.H * fit);
            Canvas.SetLeft(view, spot.X * fit);
            Canvas.SetTop(view, spot.Y * fit);
            // Tiles overlap a little, so the chosen one is drawn last and its outline shows whole.
            if (Store.SelectedTile == spot.Tile.Id) view.ZIndex = 1;
            tiles.Children.Add(view);
        }

        // While a line is drawn or a spot is marked, the drag belongs to the ground, whatever find it starts on.
        var over = new Canvas { IsHitTestVisible = !drawing && !marking };
        placedOver.Clear();
        void Put(Control view, double x, double y, double dx, double dy)
        {
            placedOver.Add((view, x, y, dx, dy));
            over.Children.Add(view);
        }
        if (showPins)
        {
            // With many finds, labels show on the one chosen, or once zoomed in.
            var quiet = Store.Candidates.Count(c => !c.InLayer) > 15 && zoom < 2;
            // Looked up by tile once, not searched for each pin: a sweep leaves over a thousand finds.
            var byTile = spots.GroupBy(s => s.Tile.Id).ToDictionary(g => g.Key, g => g.First());
            // Only the finds on the area shown: a sweep's other areas can hold thousands more.
            foreach (var c in Store.Candidates)
            {
                if (!byTile.TryGetValue(c.Tile, out var spot)) continue;
                var chosen = Store.SelectedCandidate == c.Id;
                Put(Pin(c, chosen, quiet), spot.X + c.X * spot.W, spot.Y + c.Y * spot.H, -8, -8);
            }
        }
        // The person's own points, a diamond and a name each, on the tiles shown.
        foreach (var point in Store.Points)
        {
            if (spots.FirstOrDefault(s => s.Tile.Id == point.Tile) is not { } spot) continue;
            var diamond = new Border { Width = 8, Height = 8, Background = Dighouse.Theme.Text, BorderBrush = Dighouse.Theme.Black(0.6), BorderThickness = new Thickness(1), RenderTransform = new RotateTransform { Angle = 45, CenterX = 4, CenterY = 4 }, RenderTransformOrigin = RelativePoint.TopLeft };
            var mark = Ui.H(5, diamond, Ui.Box(Ui.Text(point.Name, 11, Ui.Medium), Dighouse.Theme.Brush("bg", 0.85), 4, new Thickness(4, 1, 4, 1)));
            mark.IsHitTestVisible = false;
            Put(mark.Named($"Your point {point.Name}"), spot.X + point.X * spot.W, spot.Y + point.Y * spot.H, -4, -8);
        }
        if (markAt is var (tile, mx, my) && spots.FirstOrDefault(s => s.Tile.Id == tile) is { } marked)
        {
            Put(new Ellipse { Width = 18, Height = 18, Stroke = Dighouse.Theme.Accent, StrokeThickness = 2.5, IsHitTestVisible = false }, marked.X + mx * marked.W, marked.Y + my * marked.H, -9, -9);
        }
        drawn.Stroke = endA.Fill = endB.Fill = boxed.Stroke = Dighouse.Theme.Accent;
        foreach (var shape in new Control[] { drawn, endA, endB, boxed })
        {
            (shape.Parent as Canvas)?.Children.Remove(shape);
            over.Children.Add(shape);
        }

        var surface = new Grid { Background = Dighouse.Theme.Clear, Children = { tiles, over } };
        surface.PointerPressed += Pressed;
        surface.PointerMoved += Moved;
        surface.PointerReleased += Released;
        surface.PointerWheelChanged += Wheel;
        surface.SizeChanged += (_, e) => surface.Clip = new RectangleGeometry { Rect = new Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
        Arrange();

        // The key sits beside the controls when there is room, and under them when the pane is narrow.
        var wide = Bounds.Width >= 700;
        Control top = wide ? Ui.H(12, VerticalAlignment.Top, Controls(all, area), Ui.Spacer(), Legend()) : Ui.V(8, HorizontalAlignment.Left, Controls(all, area, shortNames: true), Legend());
        Control? card = markAt is not null || markTiles.Count > 0 ? MarkPanel() : cut is not null || cutting ? CutCard() : following ? LevelCard() : Selection();
        Control? hint = null;
        if (drawing && line is null && !cutting)
        {
            hint = Ui.Box(Ui.Text(Store.SelectedCandidate is { } on ? $"Drag a line across the ground. The slice goes on {on}'s record."
                : "Drag a line across the ground, starting and ending on the ground around the shape.", 12.5).Middle(), Dighouse.Theme.Raised, 15, new Thickness(12, 0, 12, 0), Dighouse.Theme.Line)
                .Size(height: 30).Centre().Top().Margin(0, 56, 0, 0);   // aligns under the map's controls
        }
        // While an agent works in the project, the search shows as it goes.
        var live = Store.Watching ? LiveSearch().Right().Bottom().Margin(12) : null;
        return Ui.Z(surface, ((Control)top).Top().Margin(12), hint, card?.Left().Bottom().Margin(12), live);
    }

    Control Empty()
    {
        if (Store.Terrains.OrderByDescending(t => t.AreaKm2).FirstOrDefault() is { } ready)
        {
            return new EmptyPane("dig.mound", "The ground is ready", ready.GroundPerM2 > 0
                ? $"The bare ground is built: {ready.AreaKm2:F1} sq km at {ready.GroundPerM2:F1} ground returns per square metre. Cut it into tiles to look at it here."
                : $"The bare ground is built: {ready.AreaKm2:F1} sq km from a national agency's ready-made ground model. Cut it into tiles to look at it here.",
                new PrimaryButton("Cut into tiles", action: () => App.Ask($"Cut {ready.Id} into tiles with make_tiles, then tell me how many tiles there are and how many have too little ground data to read.")));
        }
        if (Store.ScreenedBefore is not null)
        {
            // A shared project: nothing to draw, and the record is the place to look.
            return new EmptyPane("dig.mound", "The ground stayed on the other computer",
                "A shared project comes without its downloads and locations. The research record says what the ground showed, tile by tile. Get the ground again only if you want to look at it yourself.",
                new PrimaryButton("Research record", action: () => App.ShowNotes("record")));
        }
        // One control wears the tutorial's ring: the overview's button, or this one when only the workspace shows.
        Control get = new PrimaryButton("Get the ground", action: () => App.RunWorkflow("terrain"));
        return new EmptyPane("dig.mound", "No ground yet", "Ask the agent to find open lidar for the project's area. The bare ground appears here as it is fetched.",
            App.Layout == PaneLayout.Workspace ? Coach.Ring(get, Tutorial.Target.GetTerrain) : get);
    }

    /// One tile: its picture in the chosen style, dimmed while nobody has looked at it, outlined in its verdict's colour.
    Control TileView(Tile tile, string stem, bool selected)
    {
        var view = new Grid();
        if ((Images.Load(stem + style + ".png") ?? Images.Load(stem + "composite.png")) is { } picture) view.Children.Add(new Image { Source = picture, Stretch = Stretch.Fill });
        else view.Children.Add(new Border { Background = Dighouse.Theme.Side });
        // While a height is followed, the tile draws its shading of the ground below it.
        if (following && level is not null && Images.Load(stem + "below.png") is { } below) view.Children.Add(new Image { Source = below, Stretch = Stretch.Fill });
        if (tile.Status == "unreadable")
        {
            view.Children.Add(new Border { Background = Dighouse.Theme.Black(0.5) });
            view.Children.Add(Glyph.Make("eye.slash", 14, color: Dighouse.Theme.Dim).Centre().Middle());
        }
        else if (tile.Status == "unscreened" && showTiles) view.Children.Add(new Border { Background = Dighouse.Theme.Black(0.3) });
        if (showTiles || selected)
        {
            // Not the accent for built, which is tan in Canopy and too close to "possible".
            var color = selected ? Dighouse.Theme.White() : tile.Verdict == "built" ? Dighouse.Theme.Green : tile.Verdict == "possible" ? Dighouse.Theme.Amber : Dighouse.Theme.White(0.1);
            var outline = new Border { BorderBrush = color, Tag = selected ? 2.0 : tile.Verdict is "built" or "possible" ? 1.5 : 0.5 };
            outlines.Add(outline);
            view.Children.Add(outline);
        }
        return view;
    }

    /// A find on the map: a dot and its name. A measured rise kept on the map is a small dot with no name, so it does
    /// not crowd the finds put to a person.
    sealed class PinButton : Pressable
    {
        public PinButton(Control face) => Content = face;
        protected override void Show() => Opacity = Hovering ? 0.85 : 1;
    }

    static Control Pin(Candidate c, bool selected, bool quiet)
    {
        static Ellipse Dot(double size, Brush fill, double edge) => new() { Width = size, Height = size, Fill = fill, Stroke = Dighouse.Theme.Black(0.55), StrokeThickness = edge };
        Control face;
        if (c.InLayer && !selected) face = Ui.Z(Dot(7, Dighouse.Theme.White(0.75), 1).Centre().Middle()).Size(16, 16);
        else if (quiet && !selected) face = Ui.Z(Dot(12, Dighouse.Theme.White(), 1.5).Centre().Middle()).Size(16, 16);
        else
        {
            face = Ui.H(4, Dot(16, selected ? Dighouse.Theme.Accent : Dighouse.Theme.White(), 1.5),
                Ui.Box(Ui.Text(c.Id, 11, Ui.Semibold, Dighouse.Theme.White()).Middle(), selected ? Dighouse.Theme.Accent : Dighouse.Theme.Black(0.78), 9, new Thickness(6, 0, 6, 0)).Size(height: 18));
        }
        var pin = new PinButton(face);
        if (c.InLayer && !selected) pin.IsHitTestVisible = false;   // hundreds of these would each be one more thing for Narrator to read
        pin.On(() => (Store.SelectedCandidate, Store.SelectedTile) = (c.Id, c.Tile));
        pin.DoubleTapped += (_, _) => App.ShowRecords(c.Id);
        return pin.Tip("Click to see it, double-click to open its record").Named(c.Id);
    }

    // MARK: the controls

    Control Controls(List<Area> all, Area? area, bool shortNames = false)
    {
        zoomOut = new IconButton("minus", "Zoom out. The scroll wheel zooms too.", 28, action: () => Zoom(zoom / 1.5, null)) { IsEnabled = zoom > 1 }.Named("Zoom out");
        fitAll = new IconButton("arrow.down.right.and.arrow.up.left", "Fit the whole area", 28, action: () => { (zoom, pan) = (1, new Point()); Later(); }) { IsEnabled = zoom != 1 || pan != new Point() };
        var row = new List<Control?>
        {
            zoomOut,
            new IconButton("plus", "Zoom in. The scroll wheel zooms toward the pointer.", 28, action: () => Zoom(zoom * 1.5, null)).Named("Zoom in"),
            fitAll,
            new PillMenu(shortNames ? "View" : Styles.FirstOrDefault(s => s.id == style).name ?? "View", () =>
                [MenuEntry.Header("How the ground is drawn"), .. Styles.Select(s => new MenuEntry(s.name, s.icon, () => _ = Draw(s.id)) { Checked = s.id == style })], quiet: true, width: 200)
                .Tip("How the ground is drawn: sky view shows low banks and ditches best"),
            rendering ? new DigIndicator().Margin(4, 0) : null,
            new IconButton("dig.grid", showTiles ? "Hide the tile outlines" : "Show the tile outlines", 28, showTiles, () => { showTiles = !showTiles; Later(); }),
            new IconButton("mappin", showPins ? "Hide the finds" : "Show the finds", 28, showPins, () => { showPins = !showPins; Later(); }),
            new IconButton("line.diagonal", "Draw a line to cut a slice through the ground", 28, drawing, () =>
            {
                drawing = !drawing;
                (marking, line, cut, lastCut) = (false, null, null, null);
                Later();
            }),
            new IconButton("water.waves", "Follow a height: shade the ground below it, as an old lake level or a flood would reach", 28, following, () =>
            {
                following = !following;
                if (following) _ = FollowHeight(null); else level = null;
                Later();
            }),
            new IconButton("mappin.and.ellipse", "Mark what you see: click a spot and it gets the usual checks, or drag a box and the agent looks closely at that area", 28, marking, () =>
            {
                marking = !marking;
                (drawing, markAt, markBox, markTiles) = (false, null, null, []);
                Later();
            }),
        };
        if (all.Count > 1)
        {
            row.Add(new PillMenu((shortNames ? "" : "Show: ") + ShortName(area?.Name ?? "Ground"), () =>
                [MenuEntry.Header($"{all.Count} areas in this project"), .. all.Select(a => new MenuEntry(Label(a), "dig.mound", () => { areaChoice = a.Id; Later(); }) { Checked = a.Id == area?.Id })],
                quiet: true, width: 340).Tip("Which area of the project the map shows"));
        }
        var bar = Ui.Box(Ui.H(2, row.ToArray()), Dighouse.Theme.Brush("bg", 0.92), 11, new Thickness(4), Dighouse.Theme.Line);
        bar.HorizontalAlignment = HorizontalAlignment.Left;
        return bar;
    }

    static Control Legend()
    {
        static Control Key(Brush color, string label) =>
            Ui.H(4, new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(2), BorderBrush = color, BorderThickness = new Thickness(1.5) }, Ui.Text(label, 11.5, color: Dighouse.Theme.Dim));
        // The keys go onto a second line when even the narrow layout has no room for them, as at the largest text size.
        var legend = Ui.Box(new Flow(Key(Dighouse.Theme.Green, "Looks built"), Key(Dighouse.Theme.Amber, "Possible"), Key(Dighouse.Theme.Faint, "Not looked at")) { Gap = 10 }.Middle(), Dighouse.Theme.Brush("bg", 0.92), 9, new Thickness(10, 4, 10, 4), Dighouse.Theme.Line);
        legend.MinHeight = 28;
        return legend;
    }

    /// Render every tile in the chosen style, once, through the tools.
    async Task Draw(string chosen)
    {
        style = chosen;
        Settings.Shared.Set("mapStyle", chosen);
        if (chosen != "composite" && Store.Current?.Path is { } root)
        {
            rendering = true;
            Later();
            try { await App.Engine.CallTool("render_tiles", new JsonObject { ["project"] = root, ["style"] = chosen }); } catch (EngineError) { }
            rendering = false;
        }
        Later();
    }

    static Border Card(Control content, double width) => new()
    {
        Child = content, Padding = new Thickness(12), MaxWidth = width, Background = Dighouse.Theme.Raised, CornerRadius = new CornerRadius(14), BorderBrush = Dighouse.Theme.Line, BorderThickness = new Thickness(1),
    };

    /// The window has a Close of its own, so Narrator hears which one this is.
    static IconButton Close(Action action) => new IconButton("xmark", "Close", 22, action: action).Named("Close this card");

    // MARK: a slice

    /// Turn a line drawn on the map into a slice through the tile under its start, filed on a find's record when one
    /// is selected or sits close to the line.
    void CutSection(Point a, Point b)
    {
        if (Store.Current?.Path is not { } root || Distance(a, b) * Scale <= 8) { line = null; Arrange(); return; }
        if (SpotAt(a) is not { } spot)
        {
            cut = new Cut("", "Start the line on a tile.");
            Later();
            return;
        }
        // The record it belongs to: the selected find, or one whose pin is within 25 m of the line's middle.
        var mid = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);
        var near = Store.Candidates.FirstOrDefault(c => spots.FirstOrDefault(s => s.Tile.Id == c.Tile) is { } s && Distance(new Point(s.X + c.X * s.W, s.Y + c.Y * s.H), mid) < 25);
        var asked = new JsonObject
        {
            ["project"] = root, ["tile"] = spot.Tile.Id, ["x1"] = (a.X - spot.X) / spot.W, ["y1"] = (a.Y - spot.Y) / spot.H, ["x2"] = (b.X - spot.X) / spot.W, ["y2"] = (b.Y - spot.Y) / spot.H,
        };
        if ((Store.SelectedCandidate ?? near?.Id) is { } candidate) asked["candidate"] = candidate;
        _ = RunCut(asked);
    }

    /// Cut the slice the tools are asked for, at the stretch chosen on the card, and say what it shows.
    async Task RunCut(JsonObject asked)
    {
        if (asked.Str("project") is not { } root || asked.Str("tile") is not { } tile) return;
        var candidate = asked.Str("candidate");
        var args = (JsonObject)asked.DeepClone();
        args["stretch"] = stretch;
        (lastCut, cutting, cut) = (asked, true, null);
        Later();
        try
        {
            var reply = Json.Parse(await App.Engine.CallTool("cut_section", args));
            var info = reply as JsonObject ?? (reply as JsonArray)?.OfType<JsonObject>().FirstOrDefault() ?? [];
            static string Two(double n) => n.ToString("F2", CultureInfo.CurrentCulture);
            var words = new List<string>();
            if (info.Num("length_m") is { } length) words.Add($"{(int)Math.Round(length)} m long");
            if (info.Num("feature_height_m") is { } height) words.Add($"rises {Two(height)} m above the line between its ends");
            if (info.Bool("in_ground") is { } inGround) words.Add(inGround ? "in the ground returns" : "not dense in the ground returns");
            var heights = "";
            if (info.Num("ground_at_start_m") is { } start && info.Num("ground_at_end_m") is { } end && info.Num("highest_ground_m") is { } top)
            {
                var above = info.Str("heights_above") is { } datum ? $"m above {datum}" : "m, measured from a datum the data does not state";
                heights = $"Ground {Two(start)} {above} at the start, {Two(end)} at the end, {Two(top)} at the highest. ";
            }
            if (info.Num("heights_stretched") is { } times)
                heights += times == 1 ? "Heights are drawn to the same scale as lengths. " : $"Heights are drawn {Words.Number(times)} times taller than lengths. ";
            var by = info.Objs("points_near").Select(m => m.Str("name") is { } name && m.Num("at_m") is { } at && m.Num("height_m") is { } h
                ? $"{name} at {(int)Math.Round(at)} m, {Two(h)} m from {(m.Str("height_from") == "your elevation" ? "your elevation" : "the ground there")}" : null).OfType<string>().ToList();
            if (by.Count > 0) heights += $"Your points by the line: {string.Join("; ", by)}. ";
            var filed = candidate is null ? "Not filed on a record; select a find first to file it." : $"Filed on {candidate}'s record.";
            var image = candidate is null ? System.IO.Path.Combine(root, "data", "tiles", tile + "-section.png") : System.IO.Path.Combine(root, "candidates", "img", candidate + "-section.png");
            var said = string.Join(", ", words);
            cut = new Cut(image, (said.Length == 0 ? "" : char.ToUpper(said[0]) + said[1..] + ". ") + heights + filed);
            Store.ReloadIfChanged();
        }
        catch (EngineError error) { cut = new Cut("", $"Could not cut the slice: {error.Message}"); }
        (cutting, drawing) = (false, false);
        Later();
    }

    Control CutCard()
    {
        var parts = new List<Control?>
        {
            Ui.H(8, Ui.Text(cutting ? "Cutting the slice…" : "Slice", 13.5, Ui.Semibold), cutting ? new DigIndicator() : null, Ui.Spacer(), Close(() => { (cut, line, lastCut) = (null, null, null); Later(); })),
        };
        if (cut is not null)
        {
            if (cut.Image.Length > 0 && Images.Load(cut.Image) is { } picture)
            {
                // Pressed, the slice opens across the window, so it reads on a shared screen.
                parts.Add(new PlainButton(Images.Whole(picture, 200, 6), () => _ = LargeCut()).Tip("Open the slice large").Named("Open the slice large"));
            }
            if (lastCut is not null)
            {
                // Auto fits the strip; a fixed stretch draws every slice alike, so they can be set side by side.
                var pick = Segmented.Make(new[] { (0.0, "Auto"), (1.0, "×1"), (2.0, "×2"), (5.0, "×5"), (10.0, "×10") }, stretch, chosen =>
                {
                    stretch = chosen;
                    if (lastCut is not null && !cutting) _ = RunCut(lastCut);
                }, compact: true);
                parts.Add(pick.Named("Heights"));
            }
            var words = Ui.Text(cut.Text, 12.5, color: Dighouse.Theme.Dim, wrap: true);
            words = Ui.Selectable(words);
            parts.Add(words);
            // The picture and its table of distances and heights, to open in a spreadsheet or share. Neither holds a coordinate.
            if (cut.Image.Length > 0) parts.Add(new SecondaryButton("Show the picture and table", action: () => Dighouse.App.RevealFile(cut.Image)).Left());
        }
        return Card(Ui.V(8, parts.ToArray()), 360);
    }

    /// The slice across most of the window, with what it says under it.
    async Task LargeCut()
    {
        if (cut is null || Images.Load(cut.Image) is not { } picture) return;
        var bounds = (Dighouse.App.Window?.Bounds ?? new Rect(0, 0, 1380, 880));
        var image = new Image { Source = picture, Stretch = Stretch.Uniform, MaxHeight = Math.Max(240, bounds.Height - 320) };
        var dialog = new Window
        {
            Title = "Slice", Content = new Border { Padding = new Thickness(20), Child = Ui.V(12, image, Ui.Text(cut.Text, 13.5, color: Dighouse.Theme.Dim, wrap: true)).Size(width: Math.Min(1300, Math.Max(600, bounds.Width - 120))) },
            SizeToContent = SizeToContent.WidthAndHeight, Background = Dighouse.Theme.Bg, WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        await dialog.ShowDialog(Dighouse.App.Window);
    }

    // MARK: following a height

    /// Shade the ground below a height through the tools; with none, they choose the ground's median.
    async Task FollowHeight(double? height)
    {
        if (Store.Current?.Path is not { } root) return;
        (levelBusy, levelError) = (true, null);
        Later();
        var args = new JsonObject { ["project"] = root };
        if (height is { } h) args["height_m"] = h;
        try
        {
            var info = Json.ParseObject(await App.Engine.CallTool("follow_height", args));
            if (info.Num("height_m") is { } at && info.Num("low_m") is { } low && info.Num("high_m") is { } high)
                level = new Level(at, low, high, info.Num("share_below") ?? 0, info.Str("heights_above"));
        }
        catch (EngineError error) { levelError = error.Message; }
        levelBusy = false;
        Later();
    }

    Control LevelCard()
    {
        var parts = new List<Control?>
        {
            Ui.H(8, Ui.Text("Follow a height", 13.5, Ui.Semibold), levelBusy ? new DigIndicator() : null, Ui.Spacer(), Close(() => { (following, level) = (false, null); Later(); })),
        };
        if (level is not { } now)
        {
            parts.Add(Ui.Text(levelError is null ? "Shading the ground…" : $"Could not shade the ground: {levelError}", 12.5, color: Dighouse.Theme.Dim, wrap: true));
            return Card(Ui.V(8, parts.ToArray()), 360);
        }
        var above = now.Datum is null ? "m (the data does not state its datum)" : $"m above {now.Datum}";
        parts.Add(Ui.Text($"Ground below {now.Height:F2} {above} is shaded, {(int)Math.Round(now.Share * 100)}% of this ground. Drag to follow another height.", 12.5, color: Dighouse.Theme.Dim, wrap: true));
        var slider = new Slider { Minimum = now.Low, Maximum = now.High, Value = now.Height, SmallChange = 0.01, TickFrequency = 0.01, IsSnapToTickEnabled = true };
        slider.Named("Height to shade below");
        var shown = Ui.Text($"{now.Height:F2} m", 12.5, Ui.Medium);
        slider.ValueChanged += (_, e) => shown.Text = $"{e.NewValue:F2} m";
        // The ground is shaded again when the handle is let go, not at every step of the drag.
        slider.PointerCaptureLost += (_, _) => _ = FollowHeight(slider.Value);
        slider.KeyUp += (_, e) => { if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down) _ = FollowHeight(slider.Value); };
        parts.Add(Ui.H(8, Ui.Text($"{now.Low:F1}", 11.5, color: Dighouse.Theme.Faint), slider.Fill(), Ui.Text($"{now.High:F1}", 11.5, color: Dighouse.Theme.Faint)));
        // Fine steps for a shoreline: a slider across the whole range moves tens of centimetres a pixel.
        // A height typed exactly, such as a shoreline read from a survey.
        var typed = Pieces.Field("Type a height", 12.5);
        typed.Width = 120;
        typed.Padding = new Thickness(8, 3, 8, 3);
        typed.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || !double.TryParse(typed.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var height)) return;
            e.Handled = true;
            _ = FollowHeight(height);
        };
        typed.Named("Type a height in metres");
        parts.Add(Ui.H(6, new IconButton("minus", "10 cm lower", 22, action: () => _ = FollowHeight(Math.Max(now.Low, now.Height - 0.1))) { IsEnabled = !levelBusy }, shown,
            new IconButton("plus", "10 cm higher", 22, action: () => _ = FollowHeight(Math.Min(now.High, now.Height + 0.1))) { IsEnabled = !levelBusy }, Ui.Spacer(8), typed));
        return Card(Ui.V(8, parts.ToArray()), 360);
    }

    // MARK: marking a spot

    bool MarksArea => markAt is null && markTiles.Count > 0;
    bool TooBig => MarksArea && markTiles.Count > AreaLimit;

    /// What a person says about a spot they clicked, before it becomes a find.
    Control MarkPanel()
    {
        var area = MarksArea;
        var note = Pieces.Field(area ? "Banks along the ridge, maybe an enclosure" : "A low round mound by the stream", 13);
        note.Text = markNote;
        var go = new PrimaryButton(area ? "Ask the agent to look" : "Mark it and check", action: () => { if (area) MarkArea(); else _ = MarkSpot(); });
        void Ready() => go.IsEnabled = markBusy is null && !TooBig && markNote.Trim().Length > 0 && App.Engine.ToolsReady;
        note.TextChanged += (_, _) => { markNote = note.Text; Ready(); };
        note.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || markNote.Trim().Length == 0 || TooBig) return;
            e.Handled = true;
            if (area) MarkArea(); else _ = MarkSpot();
        };
        Ready();
        var words = !area ? "Say what you see. It becomes a find in your name; a slice and the open maps are checked now, and the agent adds a second opinion and the records."
            : TooBig ? $"{markTiles.Count} tiles. Draw a smaller box, at most {AreaLimit} tiles, so the agent can look at each closely."
            : $"{markTiles.Count} {(markTiles.Count == 1 ? "tile" : "tiles")}. Say what you see. The agent looks closely at each in two views, marks what it finds, checks it and suggests what it is.";
        return Card(Ui.V(8, Ui.H(8, Ui.Text(area ? "Mark an area" : "Mark a spot", 13.5, Ui.Semibold), Ui.Spacer(), Close(() => { (markAt, markBox, markTiles) = (null, null, []); Later(); })),
            Ui.Text(words, 12.5, color: Dighouse.Theme.Dim, wrap: true), note,
            Ui.H(8, go, markBusy is null ? null : new DigIndicator(12), markBusy is null ? null : Ui.Text(markBusy, 12, color: Dighouse.Theme.Faint)).Left()), 340);
    }

    /// Ask the agent to look closely at the tiles under a box the person drew, by their names (no places).
    void MarkArea()
    {
        var (note, tiles) = (markNote.Trim(), markTiles);
        (markBox, markTiles, marking, markNote) = (null, [], false, "");
        Later();
        App.Ask($"A person marked an area of {tiles.Count} {(tiles.Count == 1 ? "tile" : "tiles")} by hand: \"{note}\". "
            + "Look closely at each in two views (view_tile), record a verdict and mark every feature you see; then add_measured_rises "
            + $"and check_finds once, and suggest a decision on each new find. Tiles: {string.Join(", ", tiles)}.", "A look at a marked area");
    }

    /// Open a find at the clicked spot in the person's name, slice it and check open maps, then ask the agent for the
    /// checks that need a model: a second opinion, the records, the literature and a suggested decision.
    async Task MarkSpot()
    {
        if (Store.Current?.Path is not { } root || markAt is not var (tile, x, y)) return;
        var note = markNote.Trim();
        var who = App.UserName.Length == 0 ? "a person" : $"a person, {App.UserName}";
        markBusy = "Marking…";
        Later();
        try
        {
            var reply = Json.Parse(await App.Engine.CallTool("flag_candidate", new JsonObject
            {
                ["project"] = root, ["tile"] = tile, ["x"] = x, ["y"] = y, ["name"] = "Marked by hand: " + (note.Length > 48 ? note[..48] : note), ["note"] = note, ["model"] = who,
            }));
            var info = reply as JsonObject ?? (reply as JsonArray)?.OfType<JsonObject>().FirstOrDefault();
            if (info.Str("candidate") is not { } id) return;
            markBusy = "Cutting a slice and checking open maps…";
            Later();
            try { await App.Engine.CallTool("check_finds", new JsonObject { ["project"] = root, ["candidates"] = id }); } catch (EngineError) { }
            (markAt, marking, markNote) = (null, false, "");
            Store.ReloadIfChanged();
            (Store.SelectedCandidate, Store.SelectedTile) = (id, tile);
            App.Ask($"A person marked {id} by hand: \"{note}\". Its slice and the open maps are checked. Add the checks still missing: a second opinion from a different model, the records check and a literature search, then suggest a decision. Leave its place and name as they are.",
                $"Checks for {id}");
        }
        catch (EngineError) { }
        finally
        {
            markBusy = null;
            Later();
        }
    }

    /// The search as it goes, on the map while an agent works: how much ground has been looked at, how many finds, and
    /// the strongest leads so far, which move up as checks come in. A lead selects its find on the map.
    static Control LiveSearch()
    {
        var tiles = Store.Tiles;
        var looked = tiles.Count(t => t.Status != "unscreened");
        var finds = Store.Candidates.Where(c => !c.InLayer).ToList();
        var leads = Store.Strongest(3, finds, Store.Fresh);
        var bar = new ProgressBar { Minimum = 0, Maximum = Math.Max(tiles.Count, 1), Value = looked, Height = 4, Foreground = Dighouse.Theme.Green, Background = Dighouse.Theme.Ink(0.1), CornerRadius = new CornerRadius(2) };
        var parts = new List<Control?>
        {
            Ui.H(8, new DigIndicator(12), Ui.Text("Searching", 13, Ui.Semibold), Ui.Spacer(), Ui.Text($"{looked} of {tiles.Count} tiles", 12, color: Dighouse.Theme.Dim)),
            bar,
            Ui.Text(finds.Count == 0 ? "No finds yet" : $"{finds.Count} find{(finds.Count == 1 ? "" : "s")}" + (Store.OnMap > 0 ? $", {Store.OnMap} more kept on the map" : ""), 12, color: Dighouse.Theme.Dim),
        };
        if (leads.Count > 0)
        {
            var rows = new List<Control?> { Ui.Text("Strongest so far", 11.5, Ui.Semibold, Dighouse.Theme.Faint) };
            foreach (var c in leads)
            {
                var rank = Ui.Box(Ui.Text(c.Rank, 10.5, Ui.Bold, Dighouse.Theme.Black()).Centre().Middle(), c.Rank == "A" ? Dighouse.Theme.Green : c.Rank == "B" ? Dighouse.Theme.Tan : Dighouse.Theme.Ink(0.45), 9).Size(18, 18);
                var fresh = Store.Fresh.Contains(c.Id) ? new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Background = Dighouse.Theme.Green }.Tip("Just found") : null;
                rows.Add(new PlainButton(Ui.H(8, rank, Ui.Text(c.Id, 12, Ui.Semibold), Ui.Text(c.Name, 12, color: Dighouse.Theme.Dim, lines: 1).Fill(), fresh),
                    () => (Store.SelectedCandidate, Store.SelectedTile) = (c.Id, c.Tile)) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch }.Named($"{c.Id} {c.Name}"));
            }
            parts.Add(Ui.V(4, rows.ToArray()));
        }
        var card = Card(Ui.V(10, parts.ToArray()), 270 * Dighouse.Theme.Scale);
        card.Width = 270 * Dighouse.Theme.Scale;
        return card;
    }

    // MARK: what is selected

    /// A find's ground turned in 3D: its views are drawn first if they are not yet, as Decide does.
    async Task Turn(Candidate c)
    {
        await App.EnsureViews(c);
        if (File.Exists(AppState.SurfacePath(c))) App.Turning = ($"{c.Id} {c.Name}", AppState.SurfacePath(c));
    }

    Control? Selection()
    {
        var tile = Store.Tiles.FirstOrDefault(t => t.Id == Store.SelectedTile);
        var candidate = Store.Candidate(Store.SelectedCandidate);
        if (tile is null && candidate is null) return null;
        var close = Close(() => (Store.SelectedTile, Store.SelectedCandidate) = (null, null));
        var parts = new List<Control?>();
        if (candidate is not null)
        {
            parts.Add(Ui.H(8, Ui.Text($"{candidate.Id} {candidate.Name}", 13.5, Ui.Semibold, lines: 1).Fill(), Pieces.Badge(candidate.StatusLabel, candidate.StatusColor), close));
            if (Images.Load(candidate.Section) is { } section) parts.Add(Images.Whole(section, 200, 6));
            // The views a person checks a find with, one press from the map: Decide has the slice, the nine close views,
            // the old maps and the two flights; 3D opens here.
            parts.Add(Ui.H(8, candidate.Waiting && !candidate.InLayer
                    ? new PrimaryButton("Look closely", action: () => App.OpenDecide(candidate.Id)).Tip("Decide on this find, with its close views, the old maps and the two flights beside it.") : null,
                new SecondaryButton("3D", action: () => _ = Turn(candidate)) { IsEnabled = App.Engine.ToolsReady }.Tip("The ground 120 m around the find in 3D, with a person for scale."),
                new SecondaryButton("Record", action: () => App.ShowRecords(candidate.Id))).Left());
        }
        else if (tile is not null)
        {
            var verdict = tile.Verdict is { Length: > 0 } said ? Pieces.Badge(char.ToUpper(said[0]) + said[1..], said == "built" ? "accent" : "dim") : null;
            parts.Add(Ui.H(8, Ui.Text($"Tile {tile.Short}", 13.5, Ui.Semibold), verdict, Ui.Spacer(4), close));
            parts.Add(Ui.Text(tile.Status == "unreadable" ? "Unreadable: the laser did not reach the ground here." : tile.Status == "screened" ? tile.Note ?? "" : "Nobody has looked at this tile yet.",
                              12.5, color: Dighouse.Theme.Dim, lines: 4));
            if (tile.Status != "unreadable")
            {
                parts.Add(new SecondaryButton("Ask the agent", "dig.trowel", action: () => App.Ask($"Look at tile {tile.Id} in two renderings and tell me what you see. Record your verdict."))
                    .Tip("Starts a chat in which the agent looks at this tile in two renderings and records a verdict.").Left());
            }
        }
        return Card(Ui.V(8, parts.ToArray()), 340);
    }
}
