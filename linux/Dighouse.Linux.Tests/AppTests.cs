using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;

namespace Dighouse.Linux.Tests;

public class AppTests
{
    static readonly string[] WindowsTable =
    [
        // Ctrl+OemQuestion is the / key (Oem2), as on Windows.
        "Ctrl+OemComma", "Ctrl+N", "Ctrl+Shift+N", "Ctrl+O", "Ctrl+OemPeriod", "Ctrl+OemQuestion", "Ctrl+K", "Ctrl+Shift+F", "Ctrl+D0",
        "Ctrl+T", "Ctrl+D1", "Ctrl+D2", "Ctrl+D3", "Ctrl+R", "Ctrl+Shift+R", "Ctrl+Shift+E", "Ctrl+OemPlus", "Ctrl+Add",
        "Ctrl+OemMinus", "Ctrl+Subtract", "Ctrl+Alt+S", "F11",
    ];

    [AvaloniaFact]
    public void TheShortcutsAreTheWindowsOnes()
    {
        var root = new Border();
        App.Shortcuts(root);
        Assert.Equal(WindowsTable.Order(), root.KeyBindings.Select(b => b.Gesture.ToString()).Order());
    }

    [AvaloniaFact]
    public void AShortcutWaitsUntilTheAppIsReady()
    {
        using var home = new TestHome();
        App.State = new AppState(watch: false);
        var root = new Border();
        App.Shortcuts(root);
        var jump = root.KeyBindings.Single(b => b.Gesture.ToString() == "Ctrl+K");
        jump.Command.Execute(null);
        Assert.False(App.State.Jumping);   // the welcome guide is still showing
        Settings.Shared.Set("onboarded", true);
        App.State = new AppState(watch: false);
        jump.Command.Execute(null);
        Assert.True(App.State.Jumping);
    }

    [AvaloniaFact]
    public void ShortcutsFireFromATextBox()
    {
        using var home = new TestHome();
        Settings.Shared.Set("onboarded", true);
        App.State = new AppState(watch: false);
        var box = new TextBox();
        var window = new Window { Content = box };
        App.Shortcuts(window);
        window.Show();
        box.Focus();
        window.KeyPressQwerty(PhysicalKey.K, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.True(App.State.Jumping);
        window.KeyTextInput("a");   // plain keys still go to the box
        Assert.Equal("a", box.Text);
    }

    [Fact]
    public void AFrameOffEveryScreenComesBackOnThePrimary()
    {
        var primary = new PixelRect(0, 0, 1920, 1080);
        var screens = new[] { primary, new PixelRect(1920, 0, 2560, 1440) };
        // Kept on the second screen: put back there, fitted.
        Assert.Equal(new PixelRect(2000, 100, 1200, 800), Frames.Restore([2000, 100, 1200, 800], screens, primary));
        // Kept on a screen that is gone: the first size, centred on the primary screen.
        Assert.Equal(new PixelRect(270, 100, 1380, 880), Frames.Restore([-3000, 100, 1200, 800], screens, primary));
        // Larger than the screen it is on: fitted to it.
        Assert.Equal(new PixelRect(0, 0, 1920, 1080), Frames.Restore([100, 50, 3000, 2000], screens, primary));
    }

    [Fact]
    public void NotificationsAreQuietWhenTheAppIsInFront()
    {
        var said = new List<string[]>();
        var before = Notifications.Run;
        Notifications.Run = args => said.Add(args);
        try
        {
            Notifications.Show("Second opinions are in", "Every find…", inFront: true);
            Assert.Empty(said);
            Notifications.Show("Second opinions are in", "Every find…", inFront: false);
            Assert.Equal(["--app-name=Dighouse", "Second opinions are in", "Every find…"], said.Single());
        }
        finally { Notifications.Run = before; }
    }

    [Fact]
    public void StayingAwakeIsHeldAndLetGo()
    {
        var started = new List<string[]>();
        var stopped = 0;
        var before = Awake.Hold;
        Awake.Hold = args => { started.Add(args); return () => stopped++; };
        try
        {
            Awake.Set(true);
            Awake.Set(true);   // held once
            Assert.Single(started);
            Assert.Contains("--what=idle:sleep", started[0]);
            Assert.True(Awake.Holding);
            Awake.Set(false);
            Assert.Equal(1, stopped);
            Assert.False(Awake.Holding);
        }
        finally { Awake.Hold = before; }
    }
}
