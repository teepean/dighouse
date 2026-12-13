using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Dighouse;

/// Pictures from disk.
public static class Images
{
    /// Pictures read so far, by file and the time it was written: a redraw reuses them, a file drawn again is read again.
    /// WinUI keeps decoded pictures for the Windows app; here the app keeps them, at most this many.
    static readonly Dictionary<string, (double stamp, Bitmap picture)> read = [];
    static readonly Queue<string> order = new();
    const int Kept = 600;

    public static Bitmap? Load(string path)
    {
        if (ProjectStore.Modified(path) is not { } stamp) return null;
        if (read.TryGetValue(path, out var known) && known.stamp == stamp) return known.picture;
        try
        {
            var picture = new Bitmap(path);
            if (!read.ContainsKey(path)) order.Enqueue(path);
            read[path] = (stamp, picture);
            while (read.Count > Kept && order.TryDequeue(out var oldest)) read.Remove(oldest);
            return picture;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException) { return null; }
    }

    /// A picture that fills its box, cut at the sides, with rounded corners.
    public static Control Filling(IImage picture, double radius = 0) => new Border
    {
        CornerRadius = new CornerRadius(radius), Background = new ImageBrush((IImageBrushSource)picture) { Stretch = Stretch.UniformToFill }, ClipToBounds = true,
    };

    /// A picture drawn whole, no taller than this, with rounded corners.
    public static Control Whole(IImage picture, double maxHeight, double radius = 8)
    {
        var image = new Image { Source = picture, Stretch = Stretch.Uniform, MaxHeight = maxHeight, HorizontalAlignment = HorizontalAlignment.Left };
        return new Border { Child = image, CornerRadius = new CornerRadius(radius), HorizontalAlignment = HorizontalAlignment.Left, ClipToBounds = true };
    }

    /// A picture's ground around a point given as fractions (0,0 top left), the part shown a fraction of the picture
    /// across. Kept inside the picture, so a find near an edge sits off centre rather than beside an empty band.
    public static Control Around(IImage picture, double x, double y, double side, double radius = 0)
    {
        var half = Math.Clamp(side, 0.02, 1) / 2;
        var (cx, cy) = (Math.Clamp(x, half, 1 - half), Math.Clamp(y, half, 1 - half));
        var brush = new ImageBrush((IImageBrushSource)picture)
        {
            Stretch = Stretch.UniformToFill, SourceRect = new RelativeRect(cx - half, cy - half, 2 * half, 2 * half, RelativeUnit.Relative),
        };
        return new Border { CornerRadius = new CornerRadius(radius), Background = brush, ClipToBounds = true };
    }
}

/// Renders the Markdown agents write: paragraphs, headings, lists, code blocks and tables. Linux: links are small
/// buttons inside the text, since Avalonia's text has no hyperlink of its own.
public static class MarkdownText
{
    static readonly FontFamily Mono = new("Cascadia Mono, DejaVu Sans Mono, monospace");

    /// One line of words with its bold, italic, code and links.
    public static SelectableTextBlock Line(string text, double size = 14, IBrush? color = null, FontWeight? weight = null, Action<string>? follow = null)
    {
        var block = new SelectableTextBlock
        {
            FontSize = size * Theme.Scale, Foreground = color ?? Theme.Text, TextWrapping = TextWrapping.Wrap,
            LineHeight = size * Theme.Scale * 1.45, FontWeight = weight ?? Ui.Regular, Inlines = [],
        };
        foreach (var span in Markdown.Inline(text))
        {
            var run = new Run { Text = span.Text };
            if (span.Bold) run.FontWeight = Ui.Semibold;
            if (span.Italic) run.FontStyle = FontStyle.Italic;
            if (span.Code) { run.FontFamily = Mono; run.FontSize = size * Theme.Scale * 0.93; }
            if (span.Link is { } link && Uri.TryCreate(link, UriKind.Absolute, out var url) && url.Scheme is "http" or "https")
                block.Inlines.Add(Link(span.Text, size, () => App.OpenPage(url.ToString())));
            else if (span.Link is { Length: > 0 } local && follow is not null && !local.Contains("://"))
                // A link to one of the project's own files: the page that shows the text says where it goes.
                block.Inlines.Add(Link(span.Text, size, () => follow(local)));
            else block.Inlines.Add(run);
        }
        return block;
    }

    static InlineUIContainer Link(string words, double size, Action go)
    {
        var button = new Button
        {
            Content = new TextBlock { Text = words, Foreground = Theme.Accent, FontSize = size * Theme.Scale, TextDecorations = TextDecorations.Underline },
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0), Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
        };
        button.Click += (_, _) => go();
        return new InlineUIContainer { Child = button, BaselineAlignment = BaselineAlignment.TextBottom };
    }

    public static Control Make(string text, Action<string>? follow = null)
    {
        var parts = new StackPanel { Spacing = 10 };
        foreach (var block in Markdown.Parse(text))
        {
            switch (block.Kind)
            {
                case Markdown.Kinds.Paragraph: parts.Children.Add(Line(block.Text, follow: follow)); break;
                case Markdown.Kinds.Heading: parts.Children.Add(Line(block.Text, 15, weight: Ui.Semibold).Margin(0, 4, 0, 0)); break;
                case Markdown.Kinds.Bullet:
                    var mark = Ui.Text(block.Mark, 14, color: Theme.Dim).Top();
                    mark.MinWidth = 14;
                    mark.TextAlignment = TextAlignment.Right;
                    parts.Children.Add(Ui.H(8, VerticalAlignment.Top, mark, Line(block.Text, follow: follow).Fill()));
                    break;
                case Markdown.Kinds.Code:
                    var code = new SelectableTextBlock
                    {
                        Text = block.Text, FontFamily = Mono, FontSize = 12 * Theme.Scale, Foreground = Theme.Dim, TextWrapping = TextWrapping.Wrap,
                    };
                    parts.Children.Add(Ui.Box(code, Theme.Black(0.3), 8, new Thickness(10)));
                    break;
                case Markdown.Kinds.Table: parts.Children.Add(Table(block.Rows ?? [], follow)); break;
            }
        }
        return parts;
    }

    static Control Table(IReadOnlyList<IReadOnlyList<string>> rows, Action<string>? follow)
    {
        var grid = new Grid { ColumnSpacing = 14 };
        var columns = rows.Count == 0 ? 0 : rows.Max(r => r.Count);
        for (var c = 0; c < columns; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var r = 0; r < rows.Count; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            if (r > 0)
            {
                var line = Pieces.Hairline().Top();
                Grid.SetRow(line, r);
                Grid.SetColumnSpan(line, Math.Max(columns, 1));
                grid.Children.Add(line);
            }
            for (var c = 0; c < rows[r].Count; c++)
            {
                var cell = Line(rows[r][c], 13, r == 0 ? Theme.Text : Theme.Dim, r == 0 ? Ui.Semibold : Ui.Regular, follow).Margin(0, 8);
                Grid.SetRow(cell, r);
                Grid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }
        }
        return Pieces.Panel(grid.Margin(12, 0), radius: 10);
    }
}
