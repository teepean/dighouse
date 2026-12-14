using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;

namespace Dighouse.Linux.Tests;

/// What the translation of the Windows screens must keep (linux/tools/port.py, fixes.py), checked over the Linux files.
public class PortTests
{
    static readonly string Views = Path.Combine(Repo.Root, "linux", "Dighouse.Linux", "Views");
    static IEnumerable<(string name, string text)> Files() =>
        Directory.EnumerateFiles(Views, "*.cs").Select(f => (Path.GetFileName(f), File.ReadAllText(f)));

    [Fact]
    public void EveryTransformTurnsAboutTheTopLeft()
    {
        // WinUI scales and turns about a control's top left; Avalonia about its centre unless told.
        foreach (var (name, text) in Files())
        {
            var transforms = Regex.Matches(text, @"\bRenderTransform = ").Count;
            var origins = Regex.Matches(text, @"RenderTransformOrigin = RelativePoint\.TopLeft").Count;
            Assert.True(transforms == origins, $"{name}: {transforms} transforms, {origins} at the top left");
        }
    }

    [Fact]
    public void TextTheWindowsAppLetsPeopleSelectStaysSelectable()
    {
        var windows = Directory.EnumerateFiles(Path.Combine(Repo.Root, "windows", "Dighouse.App", "Views"), "*.cs")
            .Sum(f => Regex.Matches(File.ReadAllText(f), @"\.IsTextSelectionEnabled = true;").Count);
        var linux = Files().Sum(f => Regex.Matches(f.text, @"Ui\.Selectable\(").Count);
        Assert.Equal(windows, linux);
    }

    [Fact]
    public void TheSourcesPageDrawsOffscreen() =>
        Assert.Contains("WebPage.Offscreen", File.ReadAllText(Path.Combine(Views, "Workspace.Sources.cs")));

    [AvaloniaFact]
    public void SelectableKeepsTheLook()
    {
        var plain = Ui.Text("A citation to copy", 12.5, Ui.Semibold, Dighouse.Theme.Dim, wrap: true);
        plain.LineHeight = 20;
        var chosen = Ui.Selectable(plain);
        Assert.IsType<SelectableTextBlock>(chosen);
        Assert.Equal((plain.Text, plain.FontSize, plain.FontWeight, plain.Foreground, plain.TextWrapping, plain.LineHeight),
                     (chosen.Text, chosen.FontSize, chosen.FontWeight, chosen.Foreground, chosen.TextWrapping, chosen.LineHeight));
    }

    [AvaloniaFact]
    public void APictureIsReadOnceUntilItsFileChanges()
    {
        var file = Path.Combine(Path.GetTempPath(), $"dighouse-picture-{Guid.NewGuid():N}.png");
        File.Copy(Path.Combine(Repo.Root, "app", "Resources", "AppIcon-1024.png"), file);
        try
        {
            var first = Images.Load(file);
            Assert.NotNull(first);
            Assert.Same(first, Images.Load(file));                    // a redraw reuses it
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(1));
            Assert.NotSame(first, Images.Load(file));                 // drawn again: read again
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void NoWindowsWordsInWhatPeopleRead()
    {
        // A Linux person has neither a PC nor Git for Windows. (Comments and names may keep them.)
        var said = new Regex("\\$?\"(?:[^\"\\\\\\n]|\\\\.)*\"");
        foreach (var (name, text) in Files())
            foreach (Match m in said.Matches(text))
                Assert.False(Regex.IsMatch(m.Value, @"\b(the other|this|your) PC\b|Git for Windows|PowerShell|File Explorer|Recycle Bin"), $"{name}: {m.Value}");
    }

    [Fact]
    public void SlidersSnapToTheirSteps() =>
        Assert.DoesNotContain(Files(), f => f.text.Contains("SmallChange = 15,") && !f.text.Contains("IsSnapToTickEnabled = true"));

    [Fact]
    public void CodeIsDrawnInAMonospaceFontOnLinux() =>
        Assert.DoesNotContain(Files(), f => Regex.IsMatch(f.text, "\"Cascadia Mono, Consolas\""));

    [Fact]
    public void TheNewProjectMapCarriesTheFinnishFiles()
    {
        // Made by port_all.sh from the Windows file: the hooks come from fixes.py, so a fresh translation keeps them.
        var map = Files().Single(f => f.name == "NewProjectView.Map.cs").text;
        foreach (var hook in new[] { "partial class AreaMap", "FinnishLidar.Layer(finnish, finnishOn)", "case \"sheet\"", "FinnishPanel()", "FinnishLidarSettings.Changed -= FinnishChanged" })
            Assert.Contains(hook, map);
    }

    [Fact]
    public void EveryTextBoxStartsWithText()
    {
        // WinUI's TextBox.Text is "" until typed in; Avalonia's is null, and Avalonia will not change that default. The
        // screens call Text.Trim() and the like, so every text box is made with a Text (Choose another model crashed).
        var root = Path.GetFullPath(Path.Combine(Views, ".."));
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains("/obj/") && !f.Contains("/bin/")))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"(new TextBox\b|TextBox \w+ = new\()[^;]*;", RegexOptions.Singleline))
                Assert.True(m.Value.Contains("Text ="), $"{Path.GetFileName(file)}: {m.Value[..Math.Min(80, m.Value.Length)]}");
    }
}
