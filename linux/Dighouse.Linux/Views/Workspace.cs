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

/// A project: the chat beside the workspace, or either alone.
public sealed class ProjectSplit : View
{
    static AppState App => Dighouse.App.State;
    bool narrow;

    public ProjectSplit()
    {
        SizeChanged += (_, e) =>
        {
            var now = e.NewSize.Width < 720;
            if (now != narrow) { narrow = now; Later(); }
        };
    }

    protected override Control Build()
    {
        Watch(App, nameof(AppState.Layout));
        narrow = Bounds.Width > 0 && Bounds.Width < 720;
        var mode = App.Layout == PaneLayout.Split && narrow ? PaneLayout.Chat : App.Layout;
        if (mode == PaneLayout.Chat) return new ChatView();
        if (mode == PaneLayout.Workspace) return new WorkspaceView();
        double Most() => Math.Max(Bounds.Width - 300, 320);
        var chat = new ChatView { Width = Math.Min(Math.Max(App.ChatWidth, 320), Bounds.Width > 0 ? Most() : 2000) };
        var handle = new SplitHandle(() => chat.Width, w => { chat.Width = w; App.ChatWidth = w; }, 320, Most, "Drag to resize the chat")
        { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, -3, 0) };
        // Anything wider than the column is cut at its edge, never drawn over the sidebar or the map.
        var left = Ui.Z(chat, Pieces.Hairline(vertical: true).Right(), handle);
        return Ui.H(0, VerticalAlignment.Stretch, left, new WorkspaceView().Fill());
    }
}

/// The archaeology side of the window: the terrain, the candidate records, and the project's notes.
/// A page is made when its tab is chosen and kept while the project's files change under it, so a slice on the map
/// or a message on Data is not lost when the agent writes a record.
public sealed class WorkspaceView : View
{
    static AppState App => Dighouse.App.State;

    protected override Control Build()
    {
        Watch(App, nameof(AppState.Tab));
        Watch(App.Store, nameof(ProjectStore.Current));
        Control page = App.Tab switch
        {
            WorkTab.Map => new MapView(),
            WorkTab.Records => new RecordsView(),
            WorkTab.Notes => new NotesView(),
            WorkTab.Sources => new SourcesView(),
            _ => new DataView(),
        };
        return new Border { Background = Dighouse.Theme.Bg, Child = Ui.V(0, new WorkTabs(), Pieces.Hairline(), page.Fill()) };
    }
}

/// The workspace's tabs, with how many finds and sources there are.
public sealed class WorkTabs : View
{
    static AppState App => Dighouse.App.State;
    bool icons;

    static readonly Dictionary<WorkTab, string> Icons = new()
    {
        [WorkTab.Map] = "map", [WorkTab.Records] = "list.bullet.rectangle", [WorkTab.Notes] = "doc.text", [WorkTab.Sources] = "books.vertical", [WorkTab.Data] = "externaldrive",
    };

    sealed class Tab : Pressable
    {
        readonly bool chosen;

        public Tab(Control content, bool chosen, bool icons, Action action)
        {
            this.chosen = chosen;
            Content = content;
            Padding = new Thickness(icons ? 9 : 12, 0, icons ? 9 : 12, 0);
            Height = 30;
            CornerRadius = new CornerRadius(15);
            On(action);
        }

        protected override void Show() => Background = chosen ? Dighouse.Theme.Ink(0.1) : Hovering ? Dighouse.Theme.Ink(0.05) : Dighouse.Theme.Clear;
    }

    public WorkTabs()
    {
        // Words when there is room; icons with their counts when the workspace is narrow, never "M… N…".
        SizeChanged += (_, e) =>
        {
            var now = e.NewSize.Width < 430;
            if (now != icons) { icons = now; Later(); }
        };
    }

    static int? Count(WorkTab tab)
    {
        var store = App.Store;
        if (tab == WorkTab.Records && store.Candidates.Count > 0) return store.Candidates.Count;
        if (tab == WorkTab.Sources && store.AllSources.Count > 0) return store.AllSources.Count;
        return null;
    }

    protected override Control Build()
    {
        Watch(App, nameof(AppState.Tab));
        Watch(App.Store, nameof(ProjectStore.Candidates), nameof(ProjectStore.ProjectSources), nameof(ProjectStore.Current));
        var tabs = Enum.GetValues<WorkTab>().Select(tab =>
        {
            var chosen = App.Tab == tab;
            var color = chosen ? Dighouse.Theme.Text : Dighouse.Theme.Dim;
            var face = Ui.H(4, icons ? Glyph.Make(Icons[tab], 13 * Dighouse.Theme.Scale, medium: true, color) : Ui.Text(tab.ToString(), 13, Ui.Medium, color),
                            Count(tab) is { } n ? Ui.Text($"{n}", 13, Ui.Medium, Dighouse.Theme.Faint) : null);
            Control button = new Tab(face, chosen, icons, () => App.Tab = tab).Tip(tab.ToString()).Named(tab + (Count(tab) is { } count ? $", {count}" : ""));
            return (Control)(tab == WorkTab.Records ? Coach.Ring(button, Tutorial.Target.Records, 15) : tab == WorkTab.Notes ? Coach.Ring(button, Tutorial.Target.Notes, 15) : button);
        }).ToArray();
        return Ui.H(4, tabs).Left().Margin(12, 0).Size(height: 46);
    }
}

/// A centred message for a pane with nothing in it yet.
public sealed class EmptyPane(string icon, string title, string text, Control? action = null) : View
{
    protected override Control Build()
    {
        var words = Ui.Text(text, 13.5, color: Dighouse.Theme.Dim, wrap: true).MaxWidth(380);
        words.TextAlignment = TextAlignment.Center;
        return Ui.V(12, HorizontalAlignment.Center, Pieces.EmptyDrawing(icon, 76), Ui.Text(title, 18, Ui.Semibold).Margin(0, 4, 0, 0), words, action).Margin(24).Middle().Centre();
    }
}

/// The project's notes in four parts: the research record, the run summaries, the method the agent follows, and the running log.
public sealed class NotesView : View
{
    static AppState App => Dighouse.App.State;
    string? picked;

    static List<string> Files(string part)
    {
        if (App.Store.Current?.Path is not { } root) return [];
        static List<string> Markdown(string folder) =>
            Directory.Exists(folder) ? Directory.GetFiles(folder, "*.md").Select(f => System.IO.Path.GetFileName(f)!).Order(StringComparer.Ordinal).ToList() : [];
        var notes = Markdown(System.IO.Path.Combine(root, "notes"));
        notes.Reverse();
        bool There(string file) => File.Exists(System.IO.Path.Combine(root, file));
        switch (part)
        {
            case "record": return new[] { "RESEARCH.md" }.Where(There).ToList();
            case "method": return new[] { "METHODOLOGY.md", "PROJECT.md" }.Where(There).ToList();
            case "runs": return notes.Where(n => n.Contains("-run-")).Select(n => "notes/" + n).ToList();
            default:
                return [.. notes.Where(n => !n.Contains("-run-") && n != "INDEX.md").Select(n => "notes/" + n), .. new[] { "sources/read-log.md" }.Where(There),
                        .. Markdown(System.IO.Path.Combine(root, "reports")).Select(r => "reports/" + r)];
        }
    }

    static string Label(string file)
    {
        var name = System.IO.Path.GetFileNameWithoutExtension(file);
        switch (name)
        {
            case "METHODOLOGY": return "Method";
            case "RESEARCH": return "Research record";
            case "PROJECT": return "Question and rules";
            case "read-log": return "Sources read";
        }
        if (!name.Contains("-run-")) return name;
        var p = name.Split("-run-");
        return p[0] + " " + (p.Length > 1 && p[1].Length == 4 ? p[1][..2] + ":" + p[1][2..] : "");
    }

    /// A link to a candidate opens its record; a link to another of the project's files opens that file here.
    void Follow(string link, string root)
    {
        var path = Uri.UnescapeDataString(link.Split('#')[0]).TrimStart('.', '/');
        if (path.StartsWith("candidates/") && path.EndsWith(".md")) App.ShowRecords(System.IO.Path.GetFileNameWithoutExtension(path));
        else if (path.StartsWith("reports/") && path.EndsWith("-search-report.md")) App.ReportShown = System.IO.Path.Combine(root, path);
        else if (File.Exists(System.IO.Path.Combine(root, path)))
        {
            picked = path;
            var part = path.StartsWith("notes/") ? path.Contains("-run-") ? "runs" : "log" : path == "RESEARCH.md" ? "record" : "method";
            if (App.NotesPart == part) Later(); else App.NotesPart = part;
        }
    }

    protected override Control Build()
    {
        Watch(App, nameof(AppState.NotesPart), nameof(AppState.NotesFile));
        Watch(App.Store, nameof(ProjectStore.Current));
        var part = App.NotesPart;
        var list = Files(part);
        var file = picked is not null && list.Contains(picked) ? picked : App.NotesFile is { } asked && list.Contains(asked) ? asked : list.FirstOrDefault();
        var root = App.Store.Current?.Path ?? "";
        (string id, string title)[] parts = [("record", "Record"), ("runs", "Runs"), ("method", "Method"), ("log", "Log")];
        var bar = Ui.H(8, Segmented.Make(parts.Select(p => (p.id, p.title)), part, chosen => { picked = null; App.NotesPart = chosen; }, compact: true),
            list.Count > 1 ? new PillMenu(file is null ? "" : Label(file), () => list.Select(f => new MenuEntry(Label(f), "doc.text", () => { picked = f; Later(); }) { Checked = f == file }), quiet: true) : null,
            Ui.Spacer(),
            new IconButton("folder", "Show the file in the file manager", 26, action: () => Dighouse.App.Reveal(file is null ? root : System.IO.Path.GetDirectoryName(System.IO.Path.Combine(root, file.Replace('/', System.IO.Path.DirectorySeparatorChar)))!)))
            .Margin(12, 0).Size(height: 44);
        var body = new List<Control?>();
        // The record introduces itself, so it needs no line from the app above it.
        if (part != "record")
        {
            body.Add(Ui.Text(part == "runs" ? "What each run did and found, newest first."
                : file == "PROJECT.md" ? "The project's question, why this area, the rules agents follow, and how the folder is kept."
                : part == "method" ? "How searches in this project are done. The agent reads this before every run and follows it; edit it to change the method."
                : "The running log the tools write as work happens, the sources read, and report drafts.", 12.5, color: Dighouse.Theme.Faint, wrap: true));
        }
        if (file is not null && File.Exists(System.IO.Path.Combine(root, file))) body.Add(new FileMarkdown(System.IO.Path.Combine(root, file), link => Follow(link, root)));
        else if (part == "record")
            body.Add(Pieces.EmptyLine("dig.layers", "The record is written the next time this project opens, when a run ends, or when a decision is recorded."));
        else if (part == "method")
        {
            body.Add(Ui.Text("This project was made before projects had a method file.", 13, color: Dighouse.Theme.Dim));
            body.Add(new SecondaryButton("Ask the agent to write it", "dig.trowel", action: () => App.Ask(
                "Write METHODOLOGY.md for this project: the order of work Dighouse follows (read, get the ground, look at the tiles, mark finds, check, search what is published, suggest decisions, summarise), the rules, and a Lessons section with anything the notes so far have taught. No coordinates.")).Left());
        }
        else body.Add(Pieces.EmptyLine("dig.layers", part == "runs" ? "No run summaries yet. A run writes one when it ends." : "Nothing logged yet."));
        return Ui.V(0, bar, Pieces.Hairline(), Ui.Scroll(Ui.V(12, body.ToArray()).Margin(24).MaxWidth(720)).Fill());
    }
}

/// A Markdown file on disk, shown formatted. It is read off the window's thread, with a line saying so, so opening a
/// long record never stalls the window, and it is read again when the file changes.
public sealed class FileMarkdown(string path, Action<string>? follow = null) : View
{
    string? text;
    string shown = "";
    readonly DispatcherTimer watch = new() { Interval = TimeSpan.FromSeconds(2) };
    bool wired;

    string Stamp => $"{path}@{ProjectStore.Modified(path) ?? 0}";

    async Task Read()
    {
        var stamp = Stamp;
        if (stamp == shown) return;
        shown = stamp;
        try { text = await Task.Run(() => File.ReadAllText(path)); } catch (IOException) { return; }
        if (IsLoaded) Later();
    }

    protected override Control Build()
    {
        if (!wired)
        {
            wired = true;
            watch.Tick += (_, _) => _ = Read();
            Unloaded += (_, _) => watch.Stop();
        }
        watch.Start();
        _ = Read();
        if (text is null) return Ui.H(8, new DigIndicator(12), Ui.Text("Reading the record…", 13, color: Dighouse.Theme.Faint)).Left();
        return MarkdownText.Make(text, follow);
    }
}
