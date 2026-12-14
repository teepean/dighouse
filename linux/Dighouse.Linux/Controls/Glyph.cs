using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace Dighouse;

/// Dighouse's own pictures (Drawings.swift): six line drawings of the trade. Each stands for a part of a search.
/// The numbers are the Mac's, on a 24-point grid. Linux: the Windows app's Glyph.cs on Avalonia; the fonts and the
/// table of icons (Icons.Data.cs) are the Windows app's own files.
public static partial class Icons
{
    static readonly FontFamily Regular = new("avares://Dighouse/Assets/DighouseIcons-Regular.ttf#FluentSystemIcons-Regular");
    static readonly FontFamily Filled = new("avares://Dighouse/Assets/DighouseIcons-Filled.ttf#FluentSystemIcons-Filled");

    /// The lines of one drawing. A bar is the outline of a rounded handle; a dot is a grain.
    static Geometry Drawing(string icon)
    {
        var group = new GeometryGroup();
        Geometry Lines(string data) => Geometry.Parse(data);
        void Add(string data) => group.Children.Add(Lines(data));
        // A rectangle with rounded corners, as lines and arcs.
        Geometry Rounded(double x, double y, double w, double h, double r) => Lines(
            $"M {N(x + r)},{N(y)} H {N(x + w - r)} A {N(r)},{N(r)} 0 0 1 {N(x + w)},{N(y + r)} V {N(y + h - r)} A {N(r)},{N(r)} 0 0 1 {N(x + w - r)},{N(y + h)} " +
            $"H {N(x + r)} A {N(r)},{N(r)} 0 0 1 {N(x)},{N(y + h - r)} V {N(y + r)} A {N(r)},{N(r)} 0 0 1 {N(x + r)},{N(y)} Z");
        void Dot(double x, double y) => Add($"M {N(x)},{N(y)} L {N(x + 0.01)},{N(y)}");
        void Bar(double ax, double ay, double bx, double by, double width)
        {
            var (length, angle) = (Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay)), Math.Atan2(by - ay, bx - ax));
            var bar = Rounded(ax - width / 2, ay - width / 2, length + width, width, width / 2);
            // Turned about the bar's start, as WinUI's RotateTransform with a centre.
            bar.Transform = new MatrixTransform(Matrix.CreateTranslation(-ax, -ay) * Matrix.CreateRotation(angle) * Matrix.CreateTranslation(ax, ay));
            group.Children.Add(bar);
        }
        switch (icon)
        {
            case "trowel":
                // The blade points down and to the left; the tang cranks up to the handle.
                Add("M 3.4,20.6 L 6.2,10.4 L 13.6,17.8 Z M 9.9,14.1 L 12.6,11.4 L 14.2,11.4");
                Bar(15.4, 8.6, 19.6, 4.4, 3.4);
                break;
            case "brush":
                Bar(16.0, 8.0, 19.8, 4.2, 3.0);
                // The band that holds the bristles, then the bristles flaring to a soft edge.
                Add("M 13.0,7.6 L 16.4,11.0 L 14.4,13.0 L 11.0,9.6 Z M 11.0,9.6 L 4.6,13.6 Q 4.4,19.6 10.4,19.4 L 14.4,13.0 M 12.7,11.3 L 7.6,16.4");
                break;
            case "sieve":
                // A round sieve seen from a little above, with grains falling through.
                group.Children.Add(new EllipseGeometry { Center = new Point(12, 7.8), RadiusX = 8.5, RadiusY = 3.2 });
                Add("M 3.5,7.8 L 3.5,11.2 C 3.5,15.6 20.5,15.6 20.5,11.2 L 20.5,7.8 M 8.0,6.3 L 16.0,9.3 M 16.0,6.3 L 8.0,9.3");
                Dot(8.6, 18.0); Dot(12.0, 20.6); Dot(15.4, 18.0);
                break;
            case "layers":
                // A section cut through the soil: the frame of the trench face, three layers and a few stones.
                group.Children.Add(Rounded(3.5, 3.8, 17, 16.6, 2.2));
                Add("M 3.5,9.0 C 8.5,6.8 14.0,10.8 20.5,8.4 M 3.5,13.4 C 9.0,15.8 15.0,11.8 20.5,14.2 M 3.5,17.4 L 20.5,17.2");
                Dot(15.4, 6.6); Dot(8.0, 11.6); Dot(13.6, 15.6);
                break;
            case "mound":
                // A mound in section: the ground line, the mound on it, an earlier mound inside, and the subsoil.
                Add("M 2.5,16.4 L 21.5,16.4 M 5.6,16.4 C 8.8,16.4 9.2,6.6 12,6.6 C 14.8,6.6 15.2,16.4 18.4,16.4 M 8.6,16.4 C 10.4,16.4 10.4,11.2 12,11.2 C 13.6,11.2 13.6,16.4 15.4,16.4");
                Dot(6.0, 19.8); Dot(12.0, 20.4); Dot(18.0, 19.8);
                break;
            default:   // grid
                // A survey grid of nine squares, with the one being looked at marked.
                group.Children.Add(Rounded(4, 4, 16, 16, 1.4));
                Add("M 9.33,4 L 9.33,20 M 4,9.33 L 20,9.33 M 14.67,4 L 14.67,20 M 4,14.67 L 20,14.67 M 10.9,10.9 L 13.1,13.1 M 13.1,10.9 L 10.9,13.1");
                break;
        }
        return group;
    }

    static string N(double value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static bool IsDrawing(string name) => name.StartsWith("dig.");
}

/// An icon by name: one of Dighouse's drawings ("dig.trowel") or the Windows twin of a system symbol. Size is a type
/// size, as for a font.
public static class Glyph
{
    public static Control Make(string name, double size = 13, bool medium = false, IBrush? color = null)
    {
        color ??= Theme.Text;
        if (Icons.IsDrawing(name))
        {
            var side = size * 1.3;
            var path = new Avalonia.Controls.Shapes.Path
            {
                Data = Icons.DrawingFor(name[4..]), Stroke = color, StrokeThickness = Math.Max(1, size * (medium ? 0.092 : 0.074)) * 24 / side,
                StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round, Width = 24, Height = 24,
            };
            return new Viewbox { Child = path, Width = side, Height = side, Stretch = Stretch.Uniform };
        }
        var (code, filled) = Icons.Known.TryGetValue(name, out var found) ? found : Icons.Known["circle"];
        return new TextBlock
        {
            Text = char.ConvertFromUtf32(code), FontFamily = Icons.Font(filled), FontSize = size * 1.25, Foreground = color,
            FontWeight = FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center, Focusable = false,
        };
    }
}

public static partial class Icons
{
    public static Geometry DrawingFor(string icon) => Drawing(icon);
    public static FontFamily Font(bool filled) => filled ? Filled : Regular;
}
