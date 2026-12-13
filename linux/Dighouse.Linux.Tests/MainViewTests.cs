using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;

namespace Dighouse.Linux.Tests;

/// After windows/Dighouse.UITests (LayoutTests, ResizeTests, WorkspaceTests): the window, its sidebar and its sheets.
public class MainViewTests
{
    static List<string?> Words(Control c) => c.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();

    static string SharedProject(string home)
    {
        var from = Path.Combine(Repo.Root, "tests", "fixtures", "shared", "project");
        var to = Path.Combine(home, "Dighouse", "shared");
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        return to;
    }

    static Window Open(string home, double width = 1300)
    {
        Settings.Shared.Set("onboarded", true);
        App.State = new AppState(watch: false);
        App.State.Store.Register(SharedProject(home));
        var window = new Window { Content = new MainView(), Width = width, Height = 820 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    [AvaloniaFact]
    public void TheSidebarListsTheProjects()
    {
        using var home = new TestHome();
        var window = Open(home.Folder);
        Assert.Contains("Shared fixture", Words(window));
        Assert.NotEmpty(window.GetLogicalDescendants().OfType<Sidebar>());
    }

    [AvaloniaFact]
    public void ANarrowWindowHidesTheSidebarUntilPeeked()
    {
        using var home = new TestHome();
        var window = Open(home.Folder, width: 800);
        Assert.Empty(window.GetLogicalDescendants().OfType<Sidebar>());
        App.State.SidebarPeek = true;
        Dispatcher.UIThread.RunJobs();
        Assert.NotEmpty(window.GetLogicalDescendants().OfType<Sidebar>());
    }

    [AvaloniaFact]
    public void EscapeClosesASheet()
    {
        using var home = new TestHome();
        var window = Open(home.Folder);
        App.State.Jumping = true;
        Dispatcher.UIThread.RunJobs();
        Assert.NotEmpty(window.GetLogicalDescendants().OfType<CommandPalette>());
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.False(App.State.Jumping);
    }

    [AvaloniaFact]
    public void SettingsOpensFromTheShortcut()
    {
        using var home = new TestHome();
        var window = Open(home.Folder);
        App.Shortcuts(window);
        window.KeyPressQwerty(PhysicalKey.Comma, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Route.Settings, App.State.Route);
        Assert.Contains("How it looks", Words(window));
    }
}
