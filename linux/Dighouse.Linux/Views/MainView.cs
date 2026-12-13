using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
namespace Dighouse;

/// The window: sidebar, top bar, and one page at a time.
public sealed class MainView : View
{
    static AppState App => Dighouse.App.State;
    bool narrow;

    public MainView()
    {
        SizeChanged += (_, e) =>
        {
            var now = e.NewSize.Width < 860;
            if (now != narrow) { narrow = now; Later(); }
        };
    }

    protected override Control Build()
    {
        Watch(App, nameof(AppState.SidebarVisible), nameof(AppState.SidebarPeek));
        narrow = Bounds.Width > 0 && Bounds.Width < 860;
        var sidebar = App.SidebarVisible && !narrow;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (sidebar)
        {
            var side = new Sidebar { Width = Math.Clamp(App.SidebarWidth, 200, 420) };
            var handle = new SplitHandle(() => side.Width, w => { side.Width = w; App.SidebarWidth = w; }, 200,
                                         () => Math.Min(420, Math.Max(Bounds.Width - 520, 200)), "Drag to resize the sidebar")
            { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, -3, 0) };
            var left = Ui.Z(side, handle);
            grid.Children.Add(left);
        }
        var content = Ui.V(0, new TopBar(narrow), new PageHost().Fill());   // Linux: the tutorial's coach bar comes with the tutorial (plan 3)
        Grid.SetColumn(content, 1);
        grid.Children.Add(content);
        if (narrow && App.SidebarPeek)
        {
            // On a narrow window the sidebar comes over the page, and a click beside it sends it away.
            var veil = new Border { Background = Theme.Black(0.45) };
            veil.Tapped += (_, _) => App.SidebarPeek = false;
            var over = Ui.Z(veil, new Sidebar { Width = 256, HorizontalAlignment = HorizontalAlignment.Left });
            Grid.SetColumnSpan(over, 2);
            grid.Children.Add(over);
        }
        // On the window, not the sidebar, so the sheets open when the sidebar is hidden too.
        var sheets = new SheetLayer();
        Grid.SetColumnSpan(sheets, 2);
        grid.Children.Add(sheets);
        return grid;
    }
}

/// The page the window shows now. Only this part is made again when the page changes.
public sealed class PageHost : View
{
    static AppState App => Dighouse.App.State;

    protected override Control Build()
    {
        Watch(App, nameof(AppState.Route), nameof(AppState.Starting), nameof(AppState.ModelReady), nameof(AppState.DraftProject));
        Watch(App.Engine, nameof(Engine.Ready), nameof(Engine.Problem));
        Watch(App.Setup, nameof(Setup.ToolsBusy), nameof(Setup.Codex), nameof(Setup.ToolsReady));
        Watch(App.Store, nameof(ProjectStore.Current));
        if (App.Route != Route.Settings && !App.Engine.Ready && !(App.Claude.Ready && App.Engine.ToolsReady)) return NotReady();
        return App.Route switch
        {
            // Linux: the pages not ported yet say so (plan 3).
            Route.Home => new Placeholder("Home", "HomeView.cs"),
            Route.NewProject => new Placeholder("New project", "NewProjectView.cs"),
            Route.Chat => App.Store.Current is null ? new Placeholder("Chat", "ChatView.cs") : new Placeholder($"The project {App.Store.Current.Name}", "Workspace.cs"),
            Route.Toolbox => new Placeholder("The toolbox", "ToolboxView.cs"),
            Route.Settings => new SettingsPage(),
            _ => new Placeholder("Home", "HomeView.cs"),
        };
    }

    Control NotReady()
    {
        var (setup, engine) = (App.Setup, App.Engine);
        var stopped = !App.Starting && setup.Codex is not null && setup.ToolsReady && engine.Problem is not null;
        var parts = new List<Control?>
        {
            Ui.Text(App.Starting ? "Starting Dighouse" : stopped ? "The engine stopped" : "Dighouse needs a few things", 22, Ui.Semibold),
        };
        if (stopped)
        {
            parts.Add(Ui.Text("The Codex engine is not running right now. Your projects, records and chats are safe on this computer. Restart it, or sign in with Claude Code in Settings.",
                              14, color: Theme.Dim, wrap: true));
            if (engine.Problem is { } problem && problem != "The Codex engine stopped.") parts.Add(Ui.Text(problem, 12.5, color: Theme.Faint, wrap: true));
            parts.Add(new PrimaryButton("Restart the engine", "arrow.clockwise", action: () => _ = App.Boot()).Left());
        }
        else if (App.Starting)
        {
            parts.Add(new DigIndicator().Left());
            if (setup.ToolsBusy)
                parts.Add(Ui.Text("Preparing the archaeology tools. This can take a few minutes the first time and after an update.", 13, color: Theme.Dim, wrap: true));
        }
        else parts.Add(new SetupChecklist());
        return Ui.Scroll(Ui.V(16, parts.ToArray()).Margin(24).MaxWidth(640));
    }
}

/// A page that is not built on Windows yet. It says so, in the app's own way of showing an empty place.
public sealed class ComingPage(string title, string icon, string words) : View
{
    protected override Control Build() =>
        Ui.V(14, HorizontalAlignment.Center, Pieces.EmptyDrawing(icon), Ui.Text(title, 19, Ui.Semibold), Ui.Text(words, 13.5, color: Theme.Dim, wrap: true).MaxWidth(420))
            .Middle().Centre();
}

/// Always on screen: where you are and, in a project, where its run stands.
public sealed class TopBar(bool narrow) : View
{
    static AppState App => Dighouse.App.State;

    bool InProject => App.Route == Route.Chat && App.Store.Current is not null;

    string Title => App.Route switch
    {
        Route.Home => "Home",
        Route.NewProject => "New project",
        // Where you are in the Toolbox: its tab, and the source open in it.
        Route.Toolbox => string.Join("  ›  ", new[] { "Toolbox", App.ToolboxPart, App.ToolboxDetail }.Where(p => !string.IsNullOrEmpty(p))),
        Route.Settings => "Settings",
        _ => App.Store.Current?.Name ?? App.Chat.Title,
    };

    protected override Control Build()
    {
        Watch(App, nameof(AppState.Route), nameof(AppState.Layout), nameof(AppState.ToolboxDetail), nameof(AppState.ToolboxPart), nameof(AppState.SizeNote));
        Watch(App, nameof(AppState.ReportAfterLooks), nameof(AppState.SecondLookBusy), nameof(AppState.Investigating));
        Watch(App.Store, nameof(ProjectStore.Current), nameof(ProjectStore.Status), nameof(ProjectStore.Candidates), nameof(ProjectStore.Downloading));
        Watch(App.Chat, nameof(ChatModel.Active), nameof(ChatModel.Threads), nameof(ChatModel.GeneralThreads), nameof(ChatModel.Running), nameof(ChatModel.Live), nameof(ChatModel.Goals));
        Watch(App.Engine, nameof(Engine.Problem));
        var s = App.Store.Status;
        var toggle = new IconButton("sidebar.left", "Show or hide the sidebar", action: () =>
        {
            if (narrow) App.SidebarPeek = !App.SidebarPeek; else App.SidebarVisible = !App.SidebarVisible;
        });
        Control? right = null, extra = null;
        if (App.Engine.Problem is { } problem)
        {
            right = new PlainButton(Pieces.Badge(problem, "amber"), () => { App.SettingsSection = SettingsSection.Account; App.Show(Route.Settings); }).Named(problem);
        }
        else if (InProject)
        {
            if (App.Chat.Running) extra = new DigIndicator().Margin(0, 0, 2, 0);
            // The same count the overview and Decide show. Pressed, it opens Decide, as on the Mac.
            var badge = App.Store.DecideWords.Length > 0
                ? new PlainButton(Pieces.Badge(App.Store.DecideWords, "accent"), () => App.OpenDecide()).Tip("Open Decide").Named(App.Store.DecideWords)
                : null;
            right = Ui.H(8, badge, LayoutSwitch());
        }
        // A new text size is named for a moment, since the change itself can be small.
        var note = App.SizeNote is { } said ? Pieces.Badge(said, "tan") : null;
        // The title and the run's state give way as the window narrows (the Mac's top bar drops the same pieces at the
        // same widths), so nothing runs under the window's own buttons.
        var middle = new List<Control?> { Ui.Text(Title, 14, Ui.Semibold, lines: 1) };
        if (InProject && Bounds.Width > 640) middle.AddRange(Stats(s));
        var bar = Ui.H(8, toggle, new FitRow(8, middle.ToArray()).Fill(), note, extra, right);
        bar.Margin = new Thickness(10, 0, 12 + Dighouse.App.CaptionButtons, 0);
        var line = Pieces.Hairline().Bottom();
        done = null;
        if (InProject && s.Progress > 0)
        {
            done = new Border { Background = Theme.Accent, Height = 2, HorizontalAlignment = HorizontalAlignment.Left, Width = Math.Max(0, Bounds.Width * s.Progress) }.Bottom();
            progress = s.Progress;
        }
        if (!sized)
        {
            // Drawn again when the width crosses where the Mac's top bar shows or hides a piece.
            sized = true;
            SizeChanged += (_, e) =>
            {
                static int Band(double w) => w > 900 ? 2 : w > 640 ? 1 : 0;
                if (Band(e.PreviousSize.Width) != Band(e.NewSize.Width)) Later();
                if (done is not null) done.Width = Math.Max(0, e.NewSize.Width * progress);
            };
        }
        return new Grid { Height = 48, Children = { bar, line, done ?? new Border() } };
    }

    Border? done;
    double progress;
    bool sized;

    List<Control?> Stats(RunStatus s)
    {
        var pieces = new List<Control?>();
        void Piece(string text) => pieces.Add(Ui.H(8, Ui.Text("·", 12.5, color: Theme.Faint), Ui.Text(text, 12.5, color: Theme.Dim)));
        if (App.RunningSearch is { } search)
        {
            // A whole search: the stage it is on, and a way to stop it.
            var stage = App.Stage(search);
            pieces.Add(Ui.H(8, Ui.Text("·", 12.5, color: Theme.Faint), new DigIndicator(13),
                Ui.Text($"Stage {stage.number} of {ToolGuide.Stages.Length}: {stage.title}", 12.5, Ui.Medium, Theme.Text, lines: 1)
                    .Named($"The search is on stage {stage.number} of {ToolGuide.Stages.Length}: {stage.title}"),
                new PlainButton("Stop", 12.5, Theme.Accent, () => _ = App.Chat.StopChat(search))
                    .Tip("Stop the search. What it has done is kept, and the research record says where it stopped.").Named("Stop the search")));
        }
        else if (App.ReportAfterLooks is { } waiting && waiting == App.Store.Current?.Path)
        {
            // The agent is done; a second model is being asked about each find before the report is shown.
            pieces.Add(Ui.H(8, Ui.Text("·", 12.5, color: Theme.Faint), new DigIndicator(13), Ui.Text("Asking a second model, then the report", 12.5, Ui.Medium, Theme.Text, lines: 1)));
        }
        if (App.Store.Downloading is { } d)
        {
            var name = d.Dataset.Split(':').Last();
            Piece(d.Total > 0 ? $"Downloading {name}: {d.Done} of {d.Total} parts" + (d.Left is { } left ? $", {left}" : "") : $"Downloading {name}");
            pieces.Add(new PlainButton("Cancel", 12.5, Theme.Accent, () =>
            {
                // The tools check for this file between parts, since stopping the agent does not stop a tool already running.
                if (App.Store.Current?.Path is { } root)
                    try { File.WriteAllBytes(System.IO.Path.Combine(root, "private", "state", "stop-download"), []); } catch (IOException) { }
                _ = App.Chat.StopAll();
            }).Tip("Stop the download and the agent. Nothing half-downloaded is added to the project.").Named("Cancel the download"));
        }
        else if (s.Tiles == 0)
        {
            Piece(App.Store.Terrains.Count == 0
                ? App.Store.ScreenedBefore is { } before ? $"Shared with you, {before} tile{(before == 1 ? "" : "s")} looked at before" : "No ground yet"
                : "Ground ready, not cut into tiles");
        }
        else
        {
            Piece($"{s.Screened} of {s.Readable} tiles looked at");
            // As on the Mac, these two go first when room is short: before the finds and the next step.
            if (s.Unreadable > 0 && Bounds.Width > 900) { Piece($"{s.Unreadable} unreadable"); pieces[^1] = FitRow.Optional(pieces[^1]!); }
            if (s.Controls > 0 && Bounds.Width > 900) { Piece($"{s.ControlsFound} of {s.Controls} known sites found again"); pieces[^1] = FitRow.Optional(pieces[^1]!); }
        }
        Piece($"{s.Candidates} find{(s.Candidates == 1 ? "" : "s")}");
        if (App.NextStep is { } next && App.Store.Downloading is null)
        {
            var button = new PlainButton(Ui.H(6, Glyph.Make(next.Icon, 12.5 * Theme.Scale, color: Theme.Accent), Ui.Text($"Next: {next.Title}", 12.5, Ui.Medium, Theme.Accent, lines: 1)),
                () => App.Run(next)).Tip(next.Summary).Named($"Next: {next.Title}");
            pieces.Add(button.Margin(6, 0, 0, 0));   // Linux: the tutorial's coach ring comes with the tutorial (plan 3)
        }
        return pieces;
    }

    /// Chat only, chat beside the workspace, or the workspace only.
    static Control LayoutSwitch()
    {
        var buttons = PaneLayouts.All.Select(layout =>
            (Control)new IconButton(layout.Icon(), layout.Name(), 28, App.Layout == layout, () => App.Layout = layout)).ToArray();
        return Ui.Box(Ui.H(2, buttons), Theme.Ink(0.05), 10, new Thickness(2));
    }
}

public sealed class Sidebar : View
{
    static AppState App => Dighouse.App.State;
    /// Projects whose fold the person flipped: the open project is unfolded unless flipped, any other folded unless flipped.
    static readonly HashSet<string> flipped = [];

    protected override Control Build()
    {
        var (store, chat, engine) = (App.Store, App.Chat, App.Engine);
        Watch(App, nameof(AppState.Route), nameof(AppState.Starting));
        Watch(App, nameof(AppState.SecondLookBusy), nameof(AppState.OpinionsWaiting));
        Watch(store, nameof(ProjectStore.Projects), nameof(ProjectStore.Current), nameof(ProjectStore.BlindTests));
        Watch(chat, nameof(ChatModel.Threads), nameof(ChatModel.GeneralThreads), nameof(ChatModel.Active), nameof(ChatModel.Live), nameof(ChatModel.Goals));
        Watch(engine, nameof(Engine.Ready));

        // The mark and the name are the way home, as a logo is on a website.
        var working = chat.Live.Count > 0 || App.Starting;
        var home = new PlainButton(Ui.H(10, new MoundMark(34, 15, working, lively: true), Ui.Text("Dighouse", 15, Ui.Bold)), App.GoHome)
            .Tip(chat.Live.Count == 0 ? "Go to Home" : "The agent is working. Go to Home").Named("Dighouse, go to Home");

        var list = new StackPanel { Spacing = 2 };
        // Projects first: a project is where work lives, with its chats folded under it.
        list.Children.Add(Ui.H(0, Header("Projects"), Ui.Spacer(),
            new IconButton("plus", "New project", 24, App.Route == Route.NewProject, () => App.StartProject())));
        foreach (var project in store.Projects.Where(p => !store.BlindTests.Contains(p.Path))) ProjectRows(list, project);
        if (store.Projects.Count == 0) list.Children.Add(Pieces.EmptyLine("dig.grid", "No projects yet. Start one from Home.").Margin(10, 0));
        if (chat.GeneralThreads.Count > 0)
        {
            list.Children.Add(Header("Chats"));
            foreach (var thread in chat.GeneralThreads) list.Children.Add(ChatRow(thread, null, 0));
        }
        BlindTestRows(list);

        var bottom = new List<Control?> { Pieces.Hairline().Margin(0, 6) };
        if (!engine.Ready && !App.ModelReady)
        {
            bottom.Add(new RowButton(Ui.H(8, Glyph.Make("exclamationmark.triangle", 13, color: Theme.Amber), Ui.Text("Engine not running", 13, color: Theme.Amber)),
                                     action: () => { App.SettingsSection = SettingsSection.Account; App.Show(Route.Settings); }).Named("Engine not running"));
        }
        // Work going on in the background, from every page: one quiet line with a count.
        if (App.SecondOpinionsLeft > 0)
        {
            Control mark = App.OpinionsWaiting is null ? new DigIndicator() : Glyph.Make("pause.circle", 13, color: Theme.Amber);
            bottom.Add(Ui.H(8, mark, Ui.Text($"Second opinions: {App.SecondOpinionsLeft} left", 12, color: Theme.Faint)).Left().Margin(12, 0, 12, 4)
                .Tip(App.OpinionsWaiting ?? "A second model is looking at each open find on its own. The records fill in as the answers come back."));
        }
        bottom.Add(Nav("gearshape", "Settings", App.Route == Route.Settings, App.ToggleSettings));

        var column = Ui.V(2,
            new Border { Height = 40 },   // the top of the sidebar moves the window
            home.Left().Margin(10, 0, 10, 8),
            Nav("square.and.pencil", "New chat", App.Route == Route.Chat && store.Current is null && chat.Active is null, () => App.NewChat()),
            Nav("house", "Home", App.Route == Route.Home, App.GoHome),
            Nav("wrench.and.screwdriver", "Toolbox", App.Route == Route.Toolbox, () => App.Show(Route.Toolbox)),
            Nav("magnifyingglass", "Find a chat", false, () => App.FindingChat = true),
            Ui.Scroll(list).Margin(0, 6, 0, 0).Fill(),
            Ui.V(2, bottom.ToArray()));
        return new Border { Background = Theme.Side, Padding = new Thickness(8, 0, 8, 10), Child = column };
    }

    static Control Header(string title) => Ui.Text(title, 12, Ui.Medium, Theme.Faint).Margin(10, 12, 0, 2);

    static RowButton Nav(string icon, string title, bool selected, Action action)
    {
        // The icons differ in width, so each sits in a column of its own and the words line up.
        var row = new RowButton(Ui.H(10, Glyph.Make(icon, 13.5 * Theme.Scale).Size(width: 20), Ui.Text(title, 13.5)), selected, action);
        return row.Named(title);
    }

    /// Gives a row its menu: a "…" button while the pointer is over it, and the same menu on a right-click.
    static Control WithMenu(RowButton row, string what, Func<IEnumerable<MenuEntry>> entries, double indent = 0)
    {
        var more = new IconButton("ellipsis", "More", 24) { IsVisible = false, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 4, 0) };
        more.Named($"More for {what}");
        var open = false;
        void Open(Control at)
        {
            open = true;
            var menu = Menus.Show(at, entries(), 220, PlacementMode.RightEdgeAlignedTop);
            menu.Closed += (_, _) => { open = false; more.IsVisible = false; };
        }
        more.On(() => Open(more));
        var both = Ui.Z(row, more).Margin(indent, 0, 0, 0);
        both.PointerEntered += (_, _) => more.IsVisible = true;
        both.PointerExited += (_, _) => { if (!open) more.IsVisible = false; };
        // A right click, the menu key or Shift+F10 on the row: Avalonia asks for the row's menu the same way for all three.
        row.ContextRequested += (_, e) => { more.IsVisible = true; Open(more); e.Handled = true; };
        return both;
    }

    static Control ChatRow(ChatThread thread, ProjectRef? project, double indent)
    {
        var chat = App.Chat;
        var selected = App.Route == Route.Chat && chat.Active == thread.Id;
        var label = Ui.Text(thread.Label, 13, color: selected ? Theme.Text : Theme.Dim, lines: 1).Fill();
        var row = new RowButton(Ui.H(6, label, chat.Live.ContainsKey(thread.Id) ? new DigIndicator(13) : null), selected, () => App.OpenChat(thread, project));
        row.Named(thread.Label);
        return WithMenu(row, thread.Title, () =>
        [
            new MenuEntry("Rename…", "pencil", () => _ = Rename(row, thread)),
            MenuEntry.Divider,
            new MenuEntry("Archive", "archivebox", () => _ = chat.Archive(thread)),
        ], indent);
    }

    /// The rename box for a chat, asked for by a chat's menu in the sidebar. Linux: a small popover at the row, with the
    /// Windows dialog's title, field and buttons (Avalonia has no ContentDialog); Enter renames, Escape cancels.
    public static Task Rename(Control at, ChatThread thread)
    {
        var name = Pieces.Field("Name");
        name.Text = thread.Title;
        Menus.Popover(at, close =>
        {
            void Done() { close(); _ = App.Chat.Rename(thread, name.Text ?? ""); }
            name.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Done(); e.Handled = true; } };
            name.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => { name.Focus(); name.SelectAll(); });
            return Ui.V(12, Ui.Text("Rename chat", 15, Ui.Semibold), name.Size(width: 280),
                Ui.H(8, Ui.Spacer(), new SecondaryButton("Cancel", action: close), new PrimaryButton("Rename", action: Done))).Margin(16);
        }, PlacementMode.RightEdgeAlignedTop);
        return Task.CompletedTask;
    }

    /// Blind tests, folded into one group under the chats: each is a known site scored against its key.
    void BlindTestRows(StackPanel list)
    {
        var store = App.Store;
        var tests = store.Projects.Where(p => store.BlindTests.Contains(p.Path)).ToList();
        if (tests.Count == 0) return;
        var open = Settings.Shared.Bool("sidebarTestsOpen") || tests.Any(t => t == store.Current);
        var chevron = Glyph.Make(open ? "chevron.down" : "chevron.right", 8, medium: true, Theme.Faint);
        var head = new PlainButton(Ui.H(6, Ui.Text("Blind tests", 12, Ui.Medium, Theme.Faint), Ui.Text($"{tests.Count}", 12, color: Theme.Brush("faint", 0.7)), chevron),
            () => { Settings.Shared.Set("sidebarTestsOpen", !Settings.Shared.Bool("sidebarTestsOpen")); Later(); });
        head.Tip(open ? "Hide the blind tests" : "Show the blind tests: known sites the method was scored on").Named("Blind tests");
        list.Children.Add(head.Left().Margin(10, 12, 0, 2));
        if (open) foreach (var project in tests) ProjectRows(list, project);
    }

    void ProjectRows(StackPanel list, ProjectRef project)
    {
        var (store, chat) = (App.Store, App.Chat);
        var current = project == store.Current;
        var open = current != flipped.Contains(project.Path);
        var threads = chat.Chats(project.Path);
        var working = threads.Any(t => chat.Live.ContainsKey(t.Id) || chat.Goals.Contains(t.Id));
        Control? state = working ? new DigIndicator(13).Tip("One of its chats is working")
            : !open && threads.Count > 0 ? Ui.Text($"{threads.Count}", 11.5, color: Theme.Faint).Tip($"{threads.Count} chat{(threads.Count == 1 ? "" : "s")}") : null;
        // The name opens the project's overview; only the arrow folds its chats away.
        var row = new RowButton(Ui.H(8, new Border { Width = 16, Height = 20 }, Ui.Text(project.Name, 13.5, lines: 1).Fill(), state),
            current && App.Route == Route.Chat && chat.Active is null,
            () => { if (current) App.NewChat(inProject: true); else App.Open(project); });
        row.Named(project.Name);
        // A button of its own, so the keyboard and Narrator can fold a project as well as a pointer can.
        var fold = new PlainButton(Glyph.Make(open ? "chevron.down" : "chevron.right", 9, medium: true, Theme.Faint), () =>
        {
            if (!flipped.Remove(project.Path)) flipped.Add(project.Path);
            if (!current && !open) _ = chat.ListChats(project.Path);
            Later();
        })
        { Width = 16, Height = 20, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(10, 0, 0, 0) };
        fold.Tip(open ? "Hide this project's chats" : "Show this project's chats").Named((open ? "Fold " : "Unfold ") + project.Name);
        var withMenu = (Grid)WithMenu(row, project.Name, () =>
        [
            new MenuEntry("Show in the file manager", "folder", () => Dighouse.App.Reveal(project.Path)),
            MenuEntry.Divider,
            new MenuEntry("Remove from list", "minus.circle", () => { if (current) App.GoHome(); store.Remove(project); }),
        ]);
        withMenu.Children.Add(fold);
        list.Children.Add(withMenu);
        if (open) foreach (var thread in threads) list.Children.Add(ChatRow(thread, project, 18));
    }
}
