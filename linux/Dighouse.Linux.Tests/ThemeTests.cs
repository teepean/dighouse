using System.Text.RegularExpressions;
using Avalonia.Headless.XUnit;
using Avalonia.Media;

namespace Dighouse.Linux.Tests;

public class ThemeTests
{
    static readonly string Xaml = File.ReadAllText(Path.Combine(Repo.Root, "windows", "Dighouse.App", "Themes", "Theme.xaml"));

    /// The Windows file's colours, read here without the app's own reader: look ("" for the shared ones) -> key -> colour.
    static Dictionary<string, Dictionary<string, Color>> FromTheFile()
    {
        var out_ = new Dictionary<string, Dictionary<string, Color>>();
        string look = "";
        foreach (var line in Xaml.Split('\n'))
        {
            if (Regex.Match(line, "<ResourceDictionary x:Key=\"(\\w+)\"") is { Success: true } start) look = start.Groups[1].Value;
            else if (line.Contains("</ResourceDictionary>")) look = "";
            else if (Regex.Match(line, "<Color x:Key=\"(\\w+)\">#([0-9A-Fa-f]{6,8})</Color>") is { Success: true } c)
                (out_.TryGetValue(look, out var d) ? d : out_[look] = [])[c.Groups[1].Value] = Color.Parse("#" + c.Groups[2].Value);
        }
        return out_;
    }

    [AvaloniaFact]
    public void EveryLookHasEveryColourOfTheWindowsFile()
    {
        var file = FromTheFile();
        Assert.Equal(3, file.Count(k => k.Key != ""));
        foreach (var look in Looks.All)
        {
            foreach (var (key, colour) in file[look.ToString()]) Assert.Equal(colour, Theme.ColourIn(look, key));
            foreach (var (key, colour) in file[""]) Assert.Equal(colour, Theme.ColourIn(look, key));
        }
        Assert.Equal(Color.Parse("#261E17"), Theme.ColourIn(Look.Earth, "bg"));
    }

    [AvaloniaFact]
    public void ALookChangeRecolorsLiveBrushes()
    {
        var before = Theme.Look;
        try
        {
            Theme.Look = Look.Earth;
            var bg = Theme.Bg;
            Theme.Look = Look.Canopy;
            Assert.Same(bg, Theme.Bg);
            Assert.Equal(Theme.ColourIn(Look.Canopy, "bg"), bg.Color);
        }
        finally { Theme.Look = before; }
    }

    [AvaloniaFact]
    public void FindReadsOpacity()
    {
        Assert.Equal((byte)Math.Round(255 * 0.07), Theme.Ink(0.07).Color.A);
        Assert.Equal(Color.FromArgb(76, 0, 0, 0), Theme.Black(0.3).Color);   // 76.5 rounds to even, as on Windows
    }

    [AvaloniaFact]
    public void TextSizesAreTheWindowsOnes()
    {
        Assert.Equal(["small", "standard", "large", "larger", "largest"], TextSize.All.Select(s => s.id));
        Assert.Equal(1.3, TextSize.Scale("largest"));
        Assert.Equal(1, TextSize.Scale("nonsense"));
    }
}
