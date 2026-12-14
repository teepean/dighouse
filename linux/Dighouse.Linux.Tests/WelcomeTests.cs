using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;

namespace Dighouse.Linux.Tests;

/// After windows/Dighouse.UITests/WelcomeTests.cs. The app is marked onboarded first, so the guide does not start
/// fetching the engine and the tools as it does on a real first run.
public class WelcomeTests
{
    static List<string?> Words(Control c) => c.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();

    static (Window window, AppState app) Open(Control content)
    {
        Settings.Shared.Set("onboarded", true);
        var app = App.State = new AppState(watch: false);
        var window = new Window { Content = content, Width = 1200, Height = 800 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, app);
    }

    [AvaloniaFact]
    public void TheGuideHasTheWindowsWords()
    {
        using var home = new TestHome();
        var (window, _) = Open(new WelcomeView());
        var words = Words(window);
        foreach (var expected in new[] { "Welcome", "Set up", "First search", "Dighouse", "Get started", "The agent searches", "You decide" })
            Assert.Contains(expected, words);
        Assert.Contains(words, w => w?.Contains("Locations stay on this computer") == true);   // Linux: a computer, not a PC
    }

    [AvaloniaFact]
    public void EnterPressesTheMainButton()
    {
        using var home = new TestHome();
        var (window, _) = Open(new WelcomeView());
        var main = window.GetLogicalDescendants().OfType<PrimaryButton>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Get started");
        Assert.Equal(new KeyGesture(Key.Enter), main.HotKey);
        main.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("Dighouse fetches what it runs on. Then you give it a model to think with: the ChatGPT or Claude account you already have.", Words(window));
    }

    [AvaloniaFact]
    public void ClosingTheGuideShowsTheApp()
    {
        using var home = new TestHome();
        var (window, app) = Open(new RootView());
        app.ShowWelcome = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("Welcome", Words(window));
        app.ShowWelcome = false;
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain("Welcome", Words(window));
    }

    [AvaloniaFact]
    public void TheClaudeStepSaysATerminal()
    {
        using var home = new TestHome();
        var page = new WelcomeView();
        Open(page);
        var source = File.ReadAllText(Path.Combine(Repo.Root, "linux", "Dighouse.Linux", "Views", "WelcomeView.cs"));
        Assert.Contains("In a terminal, type claude.", source);
        Assert.DoesNotContain("PowerShell", source);
    }
}
