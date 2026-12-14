using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace Dighouse;

/// The small pieces every page uses (Controls.swift): a status label, an icon on a tile, a hairline, a titled block.
public static class Pieces
{
    /// A short coloured status label.
    public static Border Badge(string text, string color = "dim")
    {
        var label = Ui.Text(text, 11.5, Ui.Medium, Theme.Brush(color), lines: 1);
        label.VerticalAlignment = VerticalAlignment.Center;
        return new Border { Child = label, Padding = new Thickness(8, 0, 8, 0), Height = 22, CornerRadius = new CornerRadius(11), Background = Theme.Brush(color, 0.14) };
    }

    /// An icon on a small rounded tile: one of Dighouse's drawings or a system symbol. Tan unless the tile stands for one
    /// of several choices, each with its own colour.
    public static Border IconTile(string name, double size = 34, string tint = "tan")
    {
        var mark = Glyph.Make(name, size * 0.44, medium: true, Theme.Brush(tint));
        mark.HorizontalAlignment = HorizontalAlignment.Center;
        mark.VerticalAlignment = VerticalAlignment.Center;
        return new Border { Child = mark, Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.32), Background = Theme.Brush(tint, 0.15) };
    }

    public static Rectangle Hairline(bool vertical = false)
    {
        var line = new Rectangle { Fill = Theme.Line };
        if (vertical) line.Width = 1; else line.Height = 1;
        return line;
    }

    /// A grouped surface: a soft shade from top to bottom and a hairline edge, so it reads as a raised surface rather
    /// than a flat box.
    public static Border Surface(Control child, double radius = 14, double padding = 0) => new()
    {
        Child = child, CornerRadius = new CornerRadius(radius), Background = Theme.Surface(false), BorderBrush = Theme.Line,
        BorderThickness = new Thickness(1), Padding = new Thickness(padding),
    };

    /// A grouped surface with a hairline edge.
    public static Border Panel(Control child, double padding = 0, double radius = 14) => Surface(child, radius, padding);

    /// A titled block on a page.
    public static Grid PageSection(string title, string caption, params Control?[] content)
    {
        Control? head = null;
        if (title.Length > 0 || caption.Length > 0)
        {
            head = Ui.V(4, title.Length > 0 ? Ui.Text(title, 16, Ui.Semibold) : null,
                           caption.Length > 0 ? Ui.Text(caption, 13, color: Theme.Dim, wrap: true) : null);
        }
        return Ui.V(12, [head, .. content]);
    }

    /// The drawing at the head of a place with nothing in it yet: one of the six, large, on a round of bare ground.
    public static Border EmptyDrawing(string name, double size = 64)
    {
        var mark = Glyph.Make(name, size * 0.5, color: Theme.Tan);
        mark.HorizontalAlignment = HorizontalAlignment.Center;
        mark.VerticalAlignment = VerticalAlignment.Center;
        return new Border
        {
            Child = mark, Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = Theme.Ink(0.05),
            BorderBrush = Theme.Ink(0.09), BorderThickness = new Thickness(1),
        };
    }

    /// A place in a list with nothing in it yet: a small drawing and one line of words.
    public static Grid EmptyLine(string icon, string text)
    {
        var words = Ui.Text(text, 13, color: Theme.Faint, wrap: true).Fill();
        return Ui.H(10, EmptyDrawing(icon, 34), words).Margin(0, 6);
    }

    /// A text field that matches the dark surface.
    public static TextBox Field(string placeholder, double size = 13.5)
    {
        var box = new TextBox
        {
            Text = "",   // Avalonia's TextBox starts with null; WinUI's, and the screens, expect ""
            PlaceholderText = placeholder, FontSize = size * Theme.Scale, Padding = new Thickness(12, 8, 12, 8), CornerRadius = new CornerRadius(9),
            Background = Theme.Ink(0.05), BorderBrush = Theme.Line, BorderThickness = new Thickness(1), Foreground = Theme.Text,
        };
        // The system's own field turns white when it has the keyboard; this one keeps the dark surface (Fluent's keys).
        foreach (var key in new[] { "TextControlBackgroundPointerOver", "TextControlBackgroundFocused" }) box.Resources[key] = Theme.Ink(0.07);
        foreach (var key in new[] { "TextControlForegroundPointerOver", "TextControlForegroundFocused" }) box.Resources[key] = Theme.Text;
        foreach (var key in new[] { "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused" }) box.Resources[key] = Theme.Ink(0.2);
        box.PlaceholderForeground = Theme.Faint;
        return box.Named(placeholder);
    }
}
