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

/// The world, with the places each kind of open data reaches, and Europe drawn larger beside it. Drawn from the app's
/// own outlines (Reach, and tour/world.json for the land), so showing it asks nothing of a map service.
public sealed class CoverageMap : Grid
{
    /// The layer to bring forward: "us", "national", "surveys", "sonar" or "ancient". Null shows all of them alike.
    public string? Highlight;
    /// The boxes of the open surveys flown for archaeology, as west, south, east, north.
    public IReadOnlyList<IReadOnlyList<double>> Surveys = [];
    /// The ground the person's own projects searched, as west, south, east, north: drawn as rings, kept on this PC.
    public IReadOnlyList<IReadOnlyList<double>> Searched = [];
    /// Clicking a spot opens New project with its map on that region.
    public bool Pickable = true;
    /// Europe drawn larger at the right. A map that zooms leaves it out: zooming in shows Europe better.
    public bool EuropeInset = true;
    /// What a click does instead of opening New project: the place clicked, as longitude and latitude.
    public Action<double, double>? OnPick;
    /// Keep the map's own shape. Off where a frame around it sets its size, as the map that zooms does.
    public bool Shapes = true;

    readonly Canvas drawing = new(), pointer = new() { IsHitTestVisible = false };
    Size drawn;

    static double[][]? land;
    /// The land, as rings of longitude and latitude pairs (app/Resources/tour/world.json, shared with the Mac).
    public static double[][] Land => land ??= LoadLand();

    static double[][] LoadLand()
    {
        try { return Json.Parse(File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "tour", "world.json"))) is System.Text.Json.Nodes.JsonArray rings
            ? rings.Select(r => r is System.Text.Json.Nodes.JsonArray ring ? ring.Select(n => n.Num() ?? 0).ToArray() : []).ToArray() : []; }
        catch (IOException) { return []; }
    }

    sealed record Frame(double West, double East, double South, double North, Rect Rect)
    {
        public Point Point(double lon, double lat) => new(Rect.X + Rect.Width * (lon - West) / (East - West), Rect.Y + Rect.Height * (North - lat) / (North - South));
        public (double lon, double lat) Place(Point p) => (West + (East - West) * (p.X - Rect.X) / Rect.Width, North - (North - South) * (p.Y - Rect.Y) / Rect.Height);
    }

    /// The world, and Europe drawn larger at the right.
    static (Frame world, Frame? europe) Frames(Size size, bool inset)
    {
        if (!inset) return (new Frame(-168, 180, -57, 76, new Rect(0, 0, size.Width, size.Height)), null);
        double gap = 10, side = size.Height * 1.05;
        return (new Frame(-168, 180, -57, 76, new Rect(0, 0, Math.Max(0, size.Width - side - gap), size.Height)),
                new Frame(-12, 33, 41.5, 66, new Rect(size.Width - side, 0, side, size.Height)));
    }

    (double lon, double lat)? PlaceAt(Point p)
    {
        var (world, europe) = Frames(drawn, EuropeInset);
        foreach (var frame in new[] { europe, world }) if (frame is not null && frame.Rect.Contains(p)) return frame.Place(p);
        return null;
    }

    public CoverageMap()
    {
        Children.Add(drawing);
        Children.Add(pointer);
        SizeChanged += (_, e) =>
        {
            drawn = e.NewSize;
            var high = e.NewSize.Width * (EuropeInset ? 1 / 3.7 : 133.0 / 348.0);
            if (Shapes && (double.IsNaN(Height) || Math.Abs(Height - high) > 1)) Height = high;
            Draw();
        };
        Loaded += (_, _) =>
        {
            this.Named($"A map of the world showing where open lidar reaches: the United States, {string.Join(", ", Reach.National.Select(n => n.Name))}, and {Surveys.Count} surveys flown for archaeology."
                + (Pickable ? " Click a spot to start a project there." : ""));
            if (Pickable) this.Tip(OnPick is null ? "Click to start a project here" : "Click a place to see what is open there");
        };
        PointerMoved += (_, e) => Hover(e.GetCurrentPoint(this).Position);
        PointerExited += (_, _) => Hover(null);
        Tapped += (_, e) =>
        {
            if (!Pickable || PlaceAt(e.GetPosition(this)) is not { } spot) return;
            if (OnPick is not null) { OnPick(spot.lon, spot.lat); return; }
            Dighouse.App.State.StartProject(spot.lat, spot.lon);
        };
    }

    /// Where a click would start a project: a ring under the pointer, and the hand.
    void Hover(Point? at)
    {
        pointer.Children.Clear();
        var over = Pickable && at is { } p && PlaceAt(p) is not null;
        Cursor = over ? new Cursor(StandardCursorType.Hand) : null;
        if (!over) return;
        var ring = new Ellipse { Width = 18, Height = 18, Stroke = Dighouse.Theme.Text, StrokeThickness = 1.5 };
        var dot = new Ellipse { Width = 4, Height = 4, Fill = Dighouse.Theme.Text };
        Canvas.SetLeft(ring, at!.Value.X - 9); Canvas.SetTop(ring, at.Value.Y - 9);
        Canvas.SetLeft(dot, at.Value.X - 2); Canvas.SetTop(dot, at.Value.Y - 2);
        pointer.Children.Add(ring);
        pointer.Children.Add(dot);
    }

    public void Draw()
    {
        drawing.Children.Clear();
        if (drawn.Width < 10 || drawn.Height < 10) return;
        var (world, europe) = Frames(drawn, EuropeInset);
        double Shade(string id) => Highlight is null || Highlight == id ? 1 : 0.18;
        foreach (var frame in new[] { world, europe })
        {
            if (frame is null) continue;
            var layer = new Canvas { Width = frame.Rect.Width, Height = frame.Rect.Height };
            Polygon Ring(double[] ring, Brush? fill, Brush? stroke = null, double thickness = 1)
            {
                var points = new List<Point>();
                for (var i = 0; i + 1 < ring.Length; i += 2)
                {
                    var p = frame.Point(ring[i], ring[i + 1]);
                    points.Add(new Point(p.X - frame.Rect.X, p.Y - frame.Rect.Y));
                }
                var shape = new Polygon { Points = points, Fill = fill, Stroke = stroke, StrokeThickness = stroke is null ? 0 : thickness };
                layer.Children.Add(shape);
                return shape;
            }
            void Dot(IReadOnlyList<double> box, double radius, Brush? fill, Brush stroke, double thickness)
            {
                var p = frame.Point((box[0] + box[2]) / 2, (box[1] + box[3]) / 2);
                var dot = new Ellipse { Width = radius * 2, Height = radius * 2, Fill = fill, Stroke = stroke, StrokeThickness = thickness };
                Canvas.SetLeft(dot, p.X - frame.Rect.X - radius); Canvas.SetTop(dot, p.Y - frame.Rect.Y - radius);
                layer.Children.Add(dot);
            }
            foreach (var ring in Land) Ring(ring, Dighouse.Theme.Ink(0.16));
            // Ancient places on record: a region, drawn as an outline so the lidar shows through it.
            Ring(Reach.Ancient, null, Dighouse.Theme.Brush("dim", 0.9 * Shade("ancient")), 1.2).StrokeDashArray = [4 / 1.2, 3 / 1.2];
            Ring(Reach.UnitedStates, Dighouse.Theme.Brush("tan", 0.75 * Shade("us")));
            foreach (var country in Reach.National) Ring(country.Ring, Dighouse.Theme.Brush("green", 0.8 * Shade("national")), Dighouse.Theme.Brush("green", Shade("national")));
            foreach (var ring in Reach.Sonar) Ring(ring, Dighouse.Theme.Brush("water", 0.7 * Shade("sonar")), Dighouse.Theme.Brush("water", Shade("sonar")));
            foreach (var box in Surveys.Where(b => b.Count == 4)) Dot(box, 3.5, Dighouse.Theme.Brush("amber", Shade("surveys")), Dighouse.Theme.Black(0.5 * Shade("surveys")), 0.8);
            // A searched square km is too small to see across a continent, so each area is a ring at its middle.
            foreach (var box in Searched.Where(b => b.Count == 4)) Dot(box, 4, null, Dighouse.Theme.White(0.9), 1.6);
            var card = new Border
            {
                Width = frame.Rect.Width, Height = frame.Rect.Height, CornerRadius = new CornerRadius(10), Background = Dighouse.Theme.Side,
                BorderBrush = Dighouse.Theme.Line, BorderThickness = new Thickness(1), Child = layer,
            };
            Canvas.SetLeft(card, frame.Rect.X);
            drawing.Children.Add(card);
        }
        // Where the larger picture of Europe sits on the world.
        if (europe is not null)
        {
            var (a, b) = (world.Point(europe.West, europe.North), world.Point(europe.East, europe.South));
            var outline = new Rectangle { Width = b.X - a.X, Height = b.Y - a.Y, Stroke = Dighouse.Theme.Faint, StrokeThickness = 0.8, IsHitTestVisible = false };
            Canvas.SetLeft(outline, a.X); Canvas.SetTop(outline, a.Y);
            drawing.Children.Add(outline);
        }
    }
}
