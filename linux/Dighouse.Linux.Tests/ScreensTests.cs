using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;

namespace Dighouse.Linux.Tests;

/// Every screen opens on the shared test project (tests/fixtures/shared/project: nine finds, a terrain, notes), shows
/// its content and survives a redraw. After the screens of windows/Dighouse.UITests.
public class ScreensTests
{
    static List<string> Words(Control c) => c.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").Where(t => t.Length > 0).ToList();

    static (Window window, AppState app) Open(Func<Control> screen, bool project = true)
    {
        Settings.Shared.Set("onboarded", true);
        var app = App.State = new AppState(watch: false);
        if (project)
        {
            var from = Path.Combine(Repo.Root, "tests", "fixtures", "shared", "project");
            var to = Path.Combine(Paths.ProjectsHome, "shared");
            foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(to, Path.GetRelativePath(from, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }
            app.Store.Register(to);
            app.Store.Open(app.Store.Projects.Single());
        }
        var window = new Window { Content = screen(), Width = 1380, Height = 880 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, app);
    }

    static void Shows(Window window, params string[] words)
    {
        var shown = Words(window);
        Assert.NotEmpty(shown);
        foreach (var w in words) Assert.Contains(shown, s => s.Contains(w));
    }

    [AvaloniaFact] public void Home() { using var h = new TestHome(); Shows(Open(() => new HomeView(), project: false).window); }
    [AvaloniaFact] public void NewProject() { using var h = new TestHome(); var (w, a) = Open(() => new NewProjectView(App.State.DraftProject), project: false); Shows(w); }
    [AvaloniaFact] public void Chat() { using var h = new TestHome(); Shows(Open(() => new ChatView(), project: false).window); }
    [AvaloniaFact] public void Toolbox() { using var h = new TestHome(); Shows(Open(() => new ToolboxView(), project: false).window); }
    [AvaloniaFact] public void CommandPalette() { using var h = new TestHome(); Shows(Open(() => new CommandPalette()).window, "Shared fixture"); }
    [AvaloniaFact] public void FindChat() { using var h = new TestHome(); Shows(Open(() => new FindChatSheet()).window); }
    [AvaloniaFact] public void BlindTestPicker() { using var h = new TestHome(); Shows(Open(() => new TestPicker(), project: false).window); }
    [AvaloniaFact] public void Decide() { using var h = new TestHome(); Shows(Open(() => new DecideView()).window); }

    [AvaloniaFact]
    public void EveryTabOfTheProject()
    {
        using var h = new TestHome();
        var (window, app) = Open(() => new ProjectSplit());
        foreach (var tab in Enum.GetValues<WorkTab>())
        {
            app.Tab = tab;
            Dispatcher.UIThread.RunJobs();
            Shows(window);
        }
    }

    [AvaloniaFact]
    public void DecidesKeysWorkAsOnWindows()
    {
        // S skips, the left arrow goes back, and 1 to 9 draw the close view another way: pressed as keys on the window.
        using var h = new TestHome();
        var (w, _) = Open(() => new DecideView());
        Assert.Contains("1 of 5", Words(w));
        var caption = Words(w).First(t => t.StartsWith("Shading and local relief"));
        w.KeyPressQwerty(Avalonia.Input.PhysicalKey.S, Avalonia.Input.RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("2 of 5", Words(w));
        w.KeyPressQwerty(Avalonia.Input.PhysicalKey.ArrowLeft, Avalonia.Input.RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("1 of 5", Words(w));
        w.KeyPressQwerty(Avalonia.Input.PhysicalKey.Digit3, Avalonia.Input.RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(caption, Words(w));   // the close view is drawn as sky view now
    }

    [AvaloniaFact]
    public void DecideLetsGoOfTheKeysWhenClosed()
    {
        // Decide takes keys on their way in while it is open; closed, they reach the rest of the window again.
        using var h = new TestHome();
        var (w, _) = Open(() => new Border { Child = new DecideView() });
        var host = (Border)w.Content!;
        var box = new TextBox();
        var seen = new List<Avalonia.Input.Key>();
        box.KeyDown += (_, e) => seen.Add(e.Key);
        host.Child = box;   // Decide closes
        Dispatcher.UIThread.RunJobs();
        box.Focus();
        w.KeyPressQwerty(Avalonia.Input.PhysicalKey.S, Avalonia.Input.RawInputModifiers.None);
        w.KeyPressQwerty(Avalonia.Input.PhysicalKey.Enter, Avalonia.Input.RawInputModifiers.None);
        Assert.Equal([Avalonia.Input.Key.S, Avalonia.Input.Key.Enter], seen);
    }

    [AvaloniaFact]
    public void DecidesEscapeCloses()
    {
        // Return agrees through the tool server, which a headless test does not run (the Windows UI tests cover it with
        // a stand-in engine); Escape closes Decide here.
        using var h = new TestHome();
        var (w, app) = Open(() => new DecideView());
        app.Reviewing = true;
        w.KeyPressQwerty(Avalonia.Input.PhysicalKey.Escape, Avalonia.Input.RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.False(app.Reviewing);
    }

    [AvaloniaFact]
    public void SettingsShowTheFinnishFolder()
    {
        using var h = new TestHome();
        var asked = new List<string>();
        FinnishLidarSettings.Ask = folder =>
        {
            asked.Add(folder);
            return Task.FromResult("""{"folder": "/data/5p", "folder_missing": false, "files": 12, "sheets": 4, "skipped": 1}""");
        };
        try
        {
            var (w, _) = Open(() => new FinnishLidarSettings());
            for (var i = 0; i < 50 && !Words(w).Contains("12 files on 4 sheets"); i++) { Thread.Sleep(20); Dispatcher.UIThread.RunJobs(); }
            var words = Words(w);
            Assert.Contains("Finnish lidar", words);
            Assert.Contains("12 files on 4 sheets · 1 could not be read", words);
            Assert.Contains("Forget", words);
            Assert.Equal([""], asked);
        }
        finally { FinnishLidarSettings.Ask = null; }
    }

    [AvaloniaFact]
    public void SettingsSayWhenTheFinnishFolderIsGone()
    {
        using var h = new TestHome();
        FinnishLidarSettings.Ask = _ => Task.FromResult("""{"folder": "/data/5p", "folder_missing": true, "files": 0, "sheets": 0, "skipped": 0}""");
        try
        {
            var (w, _) = Open(() => new FinnishLidarSettings());
            for (var i = 0; i < 50 && !Words(w).Contains("not there"); i++) { Thread.Sleep(20); Dispatcher.UIThread.RunJobs(); }
            Assert.Contains("The folder is not there any more", Words(w));
        }
        finally { FinnishLidarSettings.Ask = null; }
    }

    const string LocalLaser = """
        {"five": [{"kind": "5p", "sheet": "K3143F1", "file": "/data/5p/west.laz", "points_per_m2": 5.1, "year": 2024,
                   "ring": [[21.7, 59.5], [21.71, 59.5], [21.71, 59.51], [21.7, 59.51], [21.7, 59.5]]}],
         "half": [{"kind": "0.5p", "sheet": "K3143F2", "file": "/cache/files/ab/K3143F2.laz", "points_per_m2": null, "year": null,
                   "ring": [[21.72, 59.5], [21.73, 59.5], [21.73, 59.51], [21.72, 59.51], [21.72, 59.5]]}]}
        """;

    [Fact]
    public void TheMapCarriesTheFinnishFiles()
    {
        var layer = FinnishLidar.Layer(Json.ParseObject(LocalLaser), shown: true)!;
        Assert.Equal("K3143F1", layer["five"]![0]!["sheet"]!.GetValue<string>());
        Assert.Equal("#34c759", layer["green"]!.GetValue<string>());
        Assert.Equal("#3d8bfd", layer["blue"]!.GetValue<string>());
        Assert.Single(layer["half"]!.AsArray());
        Assert.Null(FinnishLidar.Layer(Json.ParseObject(LocalLaser), shown: false));
    }

    [Fact]
    public void TheSheetMessageIsDescribed()
    {
        var m = Json.ParseObject("""{"kind": "sheet", "sheet": "K3143F1", "density": "5p", "ppm": 5.1, "year": 2024, "file": "/data/5p/west.laz"}""");
        Assert.Equal("K3143F1 · 5 p/m² · 2024 · west.laz", FinnishLidar.Describe(m));
        var half = Json.ParseObject("""{"kind": "sheet", "sheet": "K3143F2", "density": "0.5p", "file": "/cache/files/ab/K3143F2.laz"}""");
        Assert.Equal("K3143F2 · 0.5 p/m², downloaded · K3143F2.laz", FinnishLidar.Describe(half));
    }

    [Fact]
    public void TheFinnishSwitchHidesWithoutFiles()
    {
        Assert.False(FinnishLidar.Any(Json.ParseObject("""{"five": [], "half": []}""")));
        Assert.False(FinnishLidar.Any(null));
        Assert.True(FinnishLidar.Any(Json.ParseObject(LocalLaser)));
    }

    sealed class Flag : Observable
    {
        bool on;
        public bool On { get => on; set => Set(ref on, value); }
    }

    [Fact]
    public void TheFinnishFilesAreAskedForOnceTheToolsAreReady()
    {
        // New project can open before the engine's tools are ready, just after the app starts: the map asks then.
        var tools = new Flag();
        var asked = 0;
        FinnishLidar.WhenReady(tools, nameof(Flag.On), () => tools.On, () => asked++);
        Assert.Equal(0, asked);
        tools.On = true;
        Assert.Equal(1, asked);
        tools.On = false;
        tools.On = true;
        Assert.Equal(1, asked);   // once, then it lets go
        FinnishLidar.WhenReady(tools, nameof(Flag.On), () => tools.On, () => asked++);
        Assert.Equal(2, asked);   // already ready: at once
    }
}
