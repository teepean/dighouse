using System.Diagnostics;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace Dighouse;

/// The app (App.xaml.cs on Windows). Linux: the desktop draws the window's title bar and buttons, so nothing is reserved
/// for them; the window keeps its frame in the same settings as on Windows.
public sealed class App : Application
{
    /// What the whole app is doing. Every screen reads it from here.
    public static AppState State { get; internal set; } = null!;
    public static Window Window { get; private set; } = null!;

    /// How much of the top bar's right end the window's own buttons take: none, the desktop draws them above the page.
    public static double CaptionButtons => 0;

    public static string CrashLog => Path.Combine(Paths.Support, "crash.log");

    public static void Crashed(Exception? error)
    {
        if (error is null) return;
        try
        {
            Directory.CreateDirectory(Paths.Support);
            File.AppendAllText(CrashLog, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {error}\n\n");
        }
        catch (IOException) { }
    }

    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        Styles.Add(new FluentTheme());
        // Menus and popovers draw their own surface (Menus.Popover): the presenter around them is plain.
        Styles.Add(new Style(x => Selectors.Class(Selectors.OfType(x, typeof(FlyoutPresenter)), "dighouse"))
        {
            Setters =
            {
                new Setter(Avalonia.Controls.Primitives.TemplatedControl.BackgroundProperty, Avalonia.Media.Brushes.Transparent),
                new Setter(Avalonia.Controls.Primitives.TemplatedControl.BorderThicknessProperty, new Thickness(0)),
                new Setter(Avalonia.Controls.Primitives.TemplatedControl.PaddingProperty, new Thickness(0)),
                new Setter(Avalonia.Layout.Layoutable.MinWidthProperty, 0.0),
                new Setter(Avalonia.Layout.Layoutable.MaxWidthProperty, 760.0),
            },
        });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.MainWindow = Launch();
        base.OnFrameworkInitializationCompleted();
    }

    Window Launch()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Crashed(e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => Crashed(e.Exception);
        Dispatcher.UIThread.UnhandledException += (_, e) => Crashed(e.Exception);
        Engine.Version = typeof(App).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : Engine.Version;
        Updates.Current = Engine.Version;
        State = new AppState();
        Window = new Window { Title = "Dighouse", MinWidth = 560, MinHeight = 520, Background = Theme.Bg, Content = new RootView() };
        try { Window.Icon = new WindowIcon(new Bitmap(Avalonia.Platform.AssetLoader.Open(new Uri("avares://Dighouse/Assets/AppIcon.png")))); } catch (Exception e) when (e is IOException or FileNotFoundException) { }
        RestoreFrame();
        Shortcuts(Window);
        Theme.Look = Looks.Named(State.Look);
        State.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppState.Look)) Theme.Look = Looks.Named(State.Look);
            if (e.PropertyName == nameof(AppState.TextSize)) Theme.SetScale(State.TextSize);
        };
        // Projects made outside the app (from Claude Code, or the tools in another harness) are listed when it comes forward.
        Window.Activated += (_, _) => { InFront = true; State.Store.AdoptNew(); };
        Window.Deactivated += (_, _) => InFront = false;
        Window.Closing += (_, _) =>
        {
            KeepFrame();
            Awake.Set(false);
            State.Claude.Close();
            State.Engine.Close();
        };
        Export = DataView.Export;
        Notifications.Start();
        // The computer stays awake while work runs, and a person who is elsewhere hears when second opinions are in,
        // as on Windows: looked at every few seconds on the window's own thread.
        var opinionsLeft = 0;
        watcher = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        watcher.Tick += (_, _) =>
        {
            Awake.Set(State.Working);
            var left = State.SecondOpinionsLeft;
            if (opinionsLeft > 0 && left == 0) Notify.Say("Second opinions are in", "Every find that was waiting has its second opinion.");
            opinionsLeft = left;
        };
        watcher.Start();
        _ = State.Boot();
        _ = Updates.Shared.Check();
        return Window;
    }

    /// Whether the window is the one in front, so a notification is shown only to someone elsewhere.
    public static bool InFront { get; private set; } = true;

    static DispatcherTimer? watcher;

    // MARK: the window

    /// The window reopens where it was closed, on any attached screen; a frame on a screen no longer attached comes back
    /// on the primary one. "windowSize" (a check's own size, as on Windows) wins.
    static void RestoreFrame()
    {
        if (Settings.Shared.String("windowSize")?.Split('x').Select(n => double.TryParse(n, out var d) ? d : 0).ToArray() is { Length: 2 } asked && asked.All(n => n > 0))
        {
            (Window.Width, Window.Height) = (asked[0], asked[1]);
            return;
        }
        var screens = Window.Screens.All.Select(s => s.WorkingArea).ToList();
        var primary = Window.Screens.Primary?.WorkingArea ?? screens.FirstOrDefault();
        if (screens.Count == 0) { (Window.Width, Window.Height) = (1380, 880); return; }
        var scale = Window.Screens.Primary?.Scaling ?? 1;
        var kept = Settings.Shared.Strings("windowFrame").Select(n => int.TryParse(n, out var i) ? i : 0).ToArray();
        var frame = Frames.Restore(kept, screens, primary, scale);
        Window.Position = frame.Position;
        (Window.Width, Window.Height) = (frame.Width / scale, frame.Height / scale);
        if (kept.Length == 4 && Settings.Shared.Bool("windowMaximized")) Window.WindowState = WindowState.Maximized;
    }

    static void KeepFrame()
    {
        if (Settings.Shared.String("windowSize") is not null) return;   // a check's own size is not kept
        if (Window.WindowState == WindowState.FullScreen) return;      // the frame from before full screen is kept
        var maximized = Window.WindowState == WindowState.Maximized;
        Settings.Shared.Set("windowMaximized", maximized);
        if (maximized || Window.WindowState == WindowState.Minimized) return;
        var scale = Window.RenderScaling;
        Settings.Shared.Encode("windowFrame", new[] { Window.Position.X, Window.Position.Y, (int)(Window.Bounds.Width * scale), (int)(Window.Bounds.Height * scale) }.Select(n => n.ToString()).ToArray());
    }

    // MARK: the keyboard

    sealed class Run(Action action) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => action();
    }

    /// Set by the Data tab when it is on Linux: Ctrl+Shift+E saves the project as a zip there, as on Windows.
    public static Action? Export;

    /// The Mac's ⌘ shortcuts, with Ctrl and the same letters, as on Windows.
    public static void Shortcuts(InputElement root)
    {
        void Add(Key key, Action action, KeyModifiers with = KeyModifiers.Control) =>
            root.KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(key, with), Command = new Run(action) });
        bool Ready() => State is { } app && app.Onboarded && !app.ShowWelcome;
        Add(Key.OemComma, () => { if (Ready()) State.ToggleSettings(); });
        Add(Key.N, () => { if (Ready()) State.NewChat(); });
        Add(Key.N, () => { if (Ready()) State.StartProject(); }, KeyModifiers.Control | KeyModifiers.Shift);
        Add(Key.O, () => { if (Ready()) _ = ChooseProjectFolder(); });
        // Ctrl+. stops the run: a goal is paused, and the turn running now ends.
        Add(Key.OemPeriod, () => { if (State.Chat.Active is { } id && State.Chat.Goals.Contains(id)) _ = State.Chat.StopGoal(); else if (State.Chat.Running) _ = State.Chat.Stop(); });
        Add(Key.Oem2, () => { if (Ready() && SlashCommands.All.FirstOrDefault(c => c.Id == "help") is { } help) State.Perform(help, ""); });   // Ctrl+/
        Add(Key.K, () => { if (Ready()) State.Jumping = true; });
        Add(Key.F, () => { if (Ready()) State.FindingChat = true; }, KeyModifiers.Control | KeyModifiers.Shift);
        Add(Key.D0, () => { if (Ready()) State.GoHome(); });
        Add(Key.T, () => { if (Ready()) State.Show(Route.Toolbox); });
        Add(Key.D1, () => State.Layout = PaneLayout.Chat);
        Add(Key.D2, () => State.Layout = PaneLayout.Split);
        Add(Key.D3, () => State.Layout = PaneLayout.Workspace);
        Add(Key.R, () => { if (Ready() && State.Store.Candidates.Count > 0) State.OpenDecide(); });
        Add(Key.R, () => { if (Ready() && State.Store.Current is not null) State.ShowNotes("record"); }, KeyModifiers.Control | KeyModifiers.Shift);
        Add(Key.E, () => { if (Ready()) Export?.Invoke(); }, KeyModifiers.Control | KeyModifiers.Shift);
        Add(Key.OemPlus, () => State.StepTextSize(1));   // Ctrl+= and Ctrl++
        Add(Key.Add, () => State.StepTextSize(1));
        Add(Key.OemMinus, () => State.StepTextSize(-1));
        Add(Key.Subtract, () => State.StepTextSize(-1));
        Add(Key.S, () => State.SidebarVisible = !State.SidebarVisible, KeyModifiers.Control | KeyModifiers.Alt);
        Add(Key.F11, ToggleFullScreen, KeyModifiers.None);
    }

    public static void ToggleFullScreen()
    {
        if (Window is null) return;
        if (Window.WindowState == WindowState.FullScreen) Window.WindowState = WindowState.Normal;
        else { KeepFrame(); Window.WindowState = WindowState.FullScreen; }
    }

    // MARK: the system

    static void Start(string program, params string[] args)
    {
        try { Process.Start(new ProcessStartInfo(program, args) { UseShellExecute = false })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { }
    }

    /// Show a folder in the file manager.
    public static void Reveal(string folder) => Start("xdg-open", folder);

    /// Show a file in the file manager, selected in its folder: the freedesktop file-manager service where there is one
    /// (Dolphin, Files, Nemo answer it), else its folder. Asked off the window's thread, since a file manager can be slow
    /// to answer.
    public static void RevealFile(string file)
    {
        if (Environment.GetEnvironmentVariable("DIGHOUSE_ENGINE") is not null) return;   // a check with the stand-in engine opens no windows
        _ = Task.Run(() => RevealFileNow(file));
    }

    /// Asks the file-manager service over D-Bus and gives its exit code (0: it answered). Tests stand in for it.
    public static Func<string[], int> AskFileManager = args =>
    {
        try
        {
            using var asked = Process.Start(new ProcessStartInfo("dbus-send", args) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true });
            if (asked is null) return -1;
            if (!asked.WaitForExit(5000)) { try { asked.Kill(); } catch (InvalidOperationException) { } return -1; }
            return asked.ExitCode;
        }
        catch (System.ComponentModel.Win32Exception) { return -1; }
    };

    /// Opens a folder in the file manager. Tests stand in for it.
    public static Action<string> OpenFolder = Reveal;

    internal static void RevealFileNow(string file)
    {
        var whole = Path.GetFullPath(file);
        // --print-reply: without it dbus-send says it succeeded when no file manager answered.
        var answered = AskFileManager(["--session", "--print-reply", "--dest=org.freedesktop.FileManager1", "/org/freedesktop/FileManager1",
                                       "org.freedesktop.FileManager1.ShowItems", $"array:string:{new Uri(whole).AbsoluteUri}", "string:"]) == 0;
        if (!answered) OpenFolder(Path.GetDirectoryName(whole) ?? whole);
    }

    /// Choose a Dighouse project folder (one that contains PROJECT.md) and open it.
    public static async Task ChooseProjectFolder()
    {
        if (Window is null) return;
        var chosen = await Window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Open a project folder", AllowMultiple = false });
        if (chosen.FirstOrDefault()?.TryGetLocalPath() is { } path) State.OpenFolder(path);
    }

    /// Open a web page in the person's own browser.
    public static void OpenPage(string url) => Start("xdg-open", url);
}

/// Where a window is put back: the frame kept last time ([x, y, width, height] in pixels) on the screen that holds its
/// middle, fitted to it; else the first size (the Mac's 1380 by 880 points) in the middle of the primary screen.
public static class Frames
{
    public static PixelRect Restore(int[] kept, IReadOnlyList<PixelRect> screens, PixelRect primary, double scale = 1)
    {
        if (kept.Length == 4 && kept[2] > 200 && kept[3] > 200)
        {
            var middle = new PixelPoint(kept[0] + kept[2] / 2, kept[1] + kept[3] / 2);
            if (screens.FirstOrDefault(s => s.Contains(middle)) is { Width: > 0 } fit)
            {
                var (width, height) = (Math.Min(kept[2], fit.Width), Math.Min(kept[3], fit.Height));
                return new PixelRect(Math.Clamp(kept[0], fit.X, fit.Right - width), Math.Clamp(kept[1], fit.Y, fit.Bottom - height), width, height);
            }
        }
        var (w, h) = ((int)Math.Min(1380 * scale, primary.Width), (int)Math.Min(880 * scale, primary.Height));
        return new PixelRect(primary.X + (primary.Width - w) / 2, primary.Y + (primary.Height - h) / 2, w, h);
    }
}

/// The whole window: the welcome guide on a first run or when asked for, else the app.
public sealed class RootView : View
{
    protected override Control Build()
    {
        var app = App.State;
        Watch(app, nameof(AppState.Onboarded), nameof(AppState.ShowWelcome));
        return new Border { Background = Theme.Bg, Child = !app.Onboarded || app.ShowWelcome ? new WelcomeView() : new MainView() };
    }
}
