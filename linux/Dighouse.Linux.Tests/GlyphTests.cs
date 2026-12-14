using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;

namespace Dighouse.Linux.Tests;

public class GlyphTests
{
    [AvaloniaFact]
    public void AFontIconDrawsItsCodePoint()
    {
        var icon = Assert.IsType<TextBlock>(Glyph.Make("archivebox", 13));
        Assert.Equal(char.ConvertFromUtf32(Icons.Known["archivebox"].code), icon.Text);
        Assert.Contains("FluentSystemIcons-Regular", icon.FontFamily.ToString());
        Assert.Equal(13 * 1.25, icon.FontSize, 6);
    }

    [AvaloniaFact]
    public void ADigDrawingIsAPath()
    {
        var box = Assert.IsType<Viewbox>(Glyph.Make("dig.trowel", 20));
        Assert.IsType<Avalonia.Controls.Shapes.Path>(box.Child);
        Assert.Equal(26, box.Width, 6);   // a type size: 20 × 1.3
    }

    [AvaloniaFact]
    public void AnUnknownIconFallsBackToCircle()
    {
        var icon = Assert.IsType<TextBlock>(Glyph.Make("no.such.icon"));
        Assert.Equal(char.ConvertFromUtf32(Icons.Known["circle"].code), icon.Text);
    }

    [AvaloniaFact]
    public void MarkdownLinksCallFollow()
    {
        string? followed = null;
        var line = MarkdownText.Line("see **this** and [the record](notes/a.md)", follow: f => followed = f);
        var link = line.Inlines!.OfType<InlineUIContainer>().Select(c => c.Child).OfType<Button>().Single();
        link.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("notes/a.md", followed);
        Assert.Contains(line.Inlines!.OfType<Run>(), r => r.Text == "this" && r.FontWeight == Avalonia.Media.FontWeight.SemiBold);
    }

    [AvaloniaFact]
    public void ABadgeSaysItsWords()
    {
        var badge = Pieces.Badge("Needs you", "amber");
        Assert.Equal("Needs you", Assert.IsType<TextBlock>(badge.Child).Text);
    }
}
