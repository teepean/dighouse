using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;

namespace Dighouse.Linux.Tests;

/// After windows/Dighouse.UITests/SettingsTests.cs.
public class SettingsTests
{
    static List<string?> Words(Control c) => c.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();

    static Window Open()
    {
        Settings.Shared.Set("onboarded", true);
        App.State = new AppState(watch: false);
        var window = new Window { Content = new SettingsPage(), Width = 1300, Height = 900 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    [AvaloniaFact]
    public void EverySectionOpens()
    {
        using var home = new TestHome();
        var window = Open();
        foreach (var section in SettingsSections.All)
        {
            App.State.SettingsSection = section;
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(section.Title(), Words(window));
        }
    }

    [AvaloniaFact]
    public void ALookIsChosenFromItsCard()
    {
        using var home = new TestHome();
        var window = Open();
        App.State.SettingsSection = SettingsSection.Look;
        Dispatcher.UIThread.RunJobs();
        var canopy = window.GetLogicalDescendants().OfType<SurfaceButton>().First(b => b.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text == "Canopy"));
        canopy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("Canopy", App.State.Look);
    }

    [Fact]
    public void AProjectGoesToTheTrashThroughGio()
    {
        var asked = new List<string[]>();
        var before = Trash.Run;
        Trash.Run = args => { asked.Add(args); return 0; };
        try
        {
            Assert.True(Trash.Move("/home/someone/Dighouse/hill"));
            Assert.Equal(["trash", "/home/someone/Dighouse/hill"], asked.Single());
            Trash.Run = _ => 2;
            Assert.False(Trash.Move("/nowhere"));
        }
        finally { Trash.Run = before; }
    }

    [Fact]
    public void NothingWindowsOnlyIsCalled()
    {
        var parts = File.ReadAllText(Path.Combine(Repo.Root, "linux", "Dighouse.Linux", "Views", "SettingsView.Parts.cs"));
        Assert.DoesNotContain("Microsoft.VisualBasic", parts);   // its Recycle Bin is Windows only
        Assert.Contains("Trash.Move(", parts);
    }
}
