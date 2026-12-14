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

/// The Toolbox's first part: everything Dighouse can do, each one a card that runs it (EASE_LOOP E4). Starting a search,
/// then the steps of a search in the open project, then what the person's other apps add.
public sealed class ActTab : View
{
    static AppState App => Dighouse.App.State;
    static readonly string[] ProjectSteps = ["full", "terrain", "screen", "check", "second", "prior", "decide", "report", "records"];

    static Control Section(string title, string caption, Control content) =>
        Ui.V(12, Ui.V(4, Ui.Text(title, 17, Ui.Semibold), Ui.Text(caption, 13, color: Dighouse.Theme.Dim, wrap: true)), content);

    protected override Control Build()
    {
        var store = App.Store;
        Watch(store, nameof(ProjectStore.Current), nameof(ProjectStore.Projects), nameof(ProjectStore.Candidates), nameof(ProjectStore.Tiles));
        Watch(App.Chat, nameof(ChatModel.Live), nameof(ChatModel.Goals));
        var steps = ProjectSteps.Select(id => ToolGuide.Workflows.FirstOrDefault(w => w.Id == id)).OfType<ToolGuide.Workflow>().ToList();
        Control inProject;
        if (store.Current is null)
        {
            // No project is open: the steps as a short row to read, and a way to open a project, in place of nine cards
            // that can do nothing.
            var row = new Flow([.. steps.Select(flow => (Control)Ui.Box(Ui.H(6, Glyph.Make(flow.Icon, 12 * Dighouse.Theme.Scale, color: Dighouse.Theme.Tan), Ui.Text(flow.Title, 12.5)),
                Dighouse.Theme.Ink(0.05), 14, new Thickness(10, 0, 10, 0)).Size(height: 28).Tip(flow.Summary))]);
            var open = store.Projects.Count == 0 ? null : new PillMenu("Open a project", () => store.Projects.Where(p => !store.BlindTests.Contains(p.Path)).Take(14)
                .Select(p => new MenuEntry(p.Name, action: () => App.Open(p))), width: 300);
            inProject = Pieces.Panel(Ui.V(12, row, Pieces.Hairline(), Ui.H(12,
                Ui.Text(store.Projects.Count == 0 ? "No project yet. Start a search above, and its steps show here." : "Open a project to see where it stands on each step.", 13, color: Dighouse.Theme.Dim, wrap: true).Fill(),
                open)), 14);
        }
        else inProject = new CardGrid([.. steps.Select(flow => (Control)StepCard(flow, App.NextStep?.Id == flow.Id))]) { Count = 2, Gap = 10 };
        return Ui.V(24,
            Section("Start a search", "The agent chooses the ground, or you do.", StartChoices.Make()),
            Section("In a project", store.Current is { } current ? $"Each step of a search in {current.Name}. Steps that are done or waiting say so." : "The steps of a search, in order. They run on the open project.", inProject),
            Section("With your other apps", "The agent can also use the apps connected in Codex on this computer.", new MoreTools()));
    }

    /// One step of a search: what it does, where the open project stands on it, and Run.
    static Control StepCard(ToolGuide.Workflow flow, bool next)
    {
        var (ready, note) = App.State(flow);
        var done = note is "Done" or "All decided" or "Prepared";
        var status = note.Length == 0 ? null : Ui.H(4, done ? Glyph.Make("checkmark", 10 * Dighouse.Theme.Scale, medium: true, Dighouse.Theme.Green) : null, Ui.Text(note, 12, Ui.Medium, done ? Dighouse.Theme.Green : Dighouse.Theme.Faint));
        var run = new SecondaryButton("Run", action: () => App.Run(flow)) { IsEnabled = ready }.Tip(ready ? "Run it now" : note).Named($"Run {flow.Title}");
        var words = Ui.V(4, Ui.H(8, Ui.Text(flow.Title, 14, Ui.Semibold), next ? Pieces.Badge("Next", "tan") : null).Left(),
            Ui.Text(flow.Summary, 12.5, color: Dighouse.Theme.Dim, wrap: true), Ui.H(8, status, Ui.Spacer(6), run).Margin(0, 4, 0, 0)).Fill();
        var card = Pieces.Surface(Ui.H(12, VerticalAlignment.Top, Pieces.IconTile(flow.Icon, 34), words).Margin(14));
        // The step the project is waiting on wears a tan edge and says so.
        if (next) { card.BorderBrush = Dighouse.Theme.Brush("tan", 0.55); card.BorderThickness = new Thickness(1); }
        return card;
    }
}

/// The coverage map in a frame that zooms and moves like the project's map: the wheel zooms toward the pointer, a drag
/// moves it, and the buttons zoom and fit. A click picks the place under the pointer.
public sealed class ZoomableCoverage : Grid
{
    readonly CoverageMap map;
    readonly Grid frame = new() { ClipToBounds = true };
    readonly IconButton zoomOut, zoomIn, whole;
    double zoom = 1, panX, panY;
    Point? dragFrom;
    (double x, double y) panFrom;
    bool moved;

    public ZoomableCoverage(string? highlight, List<IReadOnlyList<double>> surveys, Action<double, double> pick)
    {
        map = new CoverageMap { Highlight = highlight, Surveys = surveys, EuropeInset = false, Shapes = false, OnPick = (lon, lat) => { if (!moved) pick(lon, lat); } };
        map.HorizontalAlignment = HorizontalAlignment.Left;
        map.VerticalAlignment = VerticalAlignment.Top;
        frame.Children.Add(map);
        this.Shaped(133.0 / 348.0);
        Children.Add(frame);
        zoomOut = new IconButton("minus", "Zoom out", 26, action: () => Zoom(zoom / 1.6, Middle));
        zoomIn = new IconButton("plus", "Zoom in. The scroll wheel zooms toward the pointer.", 26, action: () => Zoom(zoom * 1.6, Middle));
        whole = new IconButton("arrow.down.right.and.arrow.up.left", "The whole world", 26, action: () => { zoom = 1; panX = panY = 0; Lay(); });
        Children.Add(Ui.Box(Ui.H(2, zoomOut, zoomIn, whole), Dighouse.Theme.Brush("raised", 0.92), 9, new Thickness(4)).Right().Top().Margin(8));
        SizeChanged += (_, _) => Lay();
        PointerWheelChanged += (_, e) =>
        {
            var point = e.GetCurrentPoint(this);
            var step = Math.Pow(1.15, (e.Delta.Y * 120) / 120.0);
            // Zoomed all the way out, scrolling on goes to the page, so the map never traps it.
            if (zoom <= 1 && step < 1) return;
            Zoom(zoom * step, point.Position);
            e.Handled = true;
        };
        PointerPressed += (_, e) => { dragFrom = e.GetCurrentPoint(this).Position; panFrom = (panX, panY); moved = false; };
        PointerMoved += (_, e) =>
        {
            if (dragFrom is not { } start || zoom <= 1) return;
            var now = e.GetCurrentPoint(this).Position;
            if (!moved && Math.Abs(now.X - start.X) + Math.Abs(now.Y - start.Y) < 4) return;
            moved = true;
            (panX, panY) = (panFrom.x + now.X - start.X, panFrom.y + now.Y - start.Y);
            Lay();
        };
        PointerReleased += (_, _) => dragFrom = null;
        PointerCaptureLost += (_, _) => dragFrom = null;
    }

    Point Middle => new(Bounds.Width / 2, Bounds.Height / 2);

    void Zoom(double to, Point at)
    {
        var next = Math.Clamp(to, 1, 12);
        if (next == zoom) return;
        // Keep the place under the pointer where it is.
        var k = next / zoom;
        (panX, panY) = (at.X - (at.X - panX) * k, at.Y - (at.Y - panY) * k);
        zoom = next;
        Lay();
    }

    void Lay()
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (w <= 0 || h <= 0) return;
        panX = Math.Min(0, Math.Max(w - w * zoom, panX));
        panY = Math.Min(0, Math.Max(h - h * zoom, panY));
        map.Width = w * zoom;
        map.Height = h * zoom;
        map.Margin = new Thickness(panX, panY, 0, 0);
        frame.Clip = new RectangleGeometry { Rect = new Rect(0, 0, w, h) };
        zoomOut.IsEnabled = whole.IsEnabled = zoom > 1;
        zoomIn.IsEnabled = zoom < 12;
    }
}

/// What the person's other apps add: the plugins connected in Codex, each with a request to try, and tool servers
/// added here.
public sealed class MoreTools : View
{
    static AppState App => Dighouse.App.State;

    protected override Control Build()
    {
        var engine = App.Engine;
        Watch(engine, nameof(Engine.Plugins), nameof(Engine.Connections), nameof(Engine.ConnectionsRead));
        Watch(App, nameof(AppState.ToolServers));
        var known = engine.Plugins.Where(id => ToolGuide.Addons.ContainsKey(id)).Select(id => (id, addon: ToolGuide.Addons[id])).ToList();
        var others = engine.Plugins.Where(id => !ToolGuide.Addons.ContainsKey(id)).ToList();
        var parts = new List<Control?>();
        if (!engine.ConnectionsRead) parts.Add(Ui.H(8, new DigIndicator(), Ui.Text("Reading your Codex setup", 13, color: Dighouse.Theme.Dim)).Left());
        else if (known.Count == 0) parts.Add(Ui.Text("Nothing else is connected in Codex on this computer.", 13, color: Dighouse.Theme.Faint));
        else
        {
            parts.Add(Ui.Text("Ask in any chat and the agent uses the app, with the access you gave it in Codex. Each card has a request to try.", 13, color: Dighouse.Theme.Dim, wrap: true));
            // The Mac shows each app's own icon from its plugin; here each has the drawn icon the list names.
            parts.Add(new CardGrid([.. known.Select(k => (Control)Pieces.Panel(Ui.V(10,
                Ui.H(12, Pieces.IconTile(k.addon.Icon, 32), Ui.V(2, Ui.Text(k.addon.Title, 13.5, Ui.Semibold), Ui.Text(k.addon.Use, 12.5, color: Dighouse.Theme.Dim, wrap: true)).Fill()),
                new CardButton(Ui.H(8, Ui.Text($"“{k.addon.TryIt}”", 12.5, wrap: true).Fill(),
                    Ui.H(4, Ui.Text("Try in a chat", 12, Ui.Medium, Dighouse.Theme.Tan), Glyph.Make("arrow.right", 10 * Dighouse.Theme.Scale, medium: true, Dighouse.Theme.Tan))).Margin(10, 8), 9,
                    () => App.Draft(k.addon.TryIt, $"A request to try with {k.addon.Title}"))
                    .Tip("Opens a new chat with this request in the message box. Nothing is sent until you press Enter.").Named($"Try in a chat: {k.addon.TryIt}")).Margin(12), radius: 12))])
                { Least = 300, Gap = 10 });
        }
        foreach (var server in App.ToolServers)
        {
            var found = engine.Connections.FirstOrDefault(c => c.Name == server.Key);
            parts.Add(Pieces.Panel(Ui.H(12, Ui.V(2, Ui.Text(server.Name, 13, Ui.Medium), Mono(server.Command)).Fill(),
                found is null ? null : Pieces.Badge(found.Tools == 0 ? "No tools found" : $"{found.Tools} tools", found.Tools == 0 ? "amber" : "green"),
                new SecondaryButton("Remove", action: () => { App.ToolServers = App.ToolServers.Where(s => s != server).ToList(); _ = App.Boot(); }).Named($"Remove {server.Name}")), 12, 12));
        }
        var add = new SecondaryButton("Add a tool server…", "plus");
        add.On(() => Menus.Popover(add, close => AddForm(close)));
        var row = new List<Control?> { add };
        if (engine.Connections.Count > 0 || others.Count > 0)
        {
            row.Add(new ToolboxView.Disclosure($"{others.Count} other plugins, {engine.Connections.Count} tool servers", () =>
            {
                var list = new List<Control?>();
                foreach (var (server, i) in engine.Connections.Select((s, i) => (s, i)))
                {
                    if (i > 0) list.Add(Pieces.Hairline());
                    list.Add(Ui.H(12, Mono(server.Name, 12.5, Dighouse.Theme.Text), Ui.Spacer(), Ui.Text(server.Tools == 0 ? "Starts when used" : $"{server.Tools} tools", 12.5, color: Dighouse.Theme.Dim)).Margin(14, 10));
                }
                return Ui.V(8, others.Count == 0 ? null : Ui.Text(string.Join(", ", others), 12.5, color: Dighouse.Theme.Dim, wrap: true), Pieces.Panel(Ui.V(0, list.ToArray()), radius: 10));
            }).Fill());
        }
        parts.Add(Ui.H(12, VerticalAlignment.Top, row.ToArray()));
        return Ui.V(12, parts.ToArray());
    }

    static TextBlock Mono(string text, double size = 12, Brush? colour = null)
    {
        var block = Ui.Text(text, size, color: colour ?? Dighouse.Theme.Dim, lines: 1);
        block.FontFamily = new FontFamily("Cascadia Mono, DejaVu Sans Mono, monospace");
        return block;
    }

    /// A tool server's name and the command that starts it.
    static Control AddForm(Action close)
    {
        var name = Pieces.Field("Name", 13);
        var command = Pieces.Field("Command, such as: uvx my-gis-server", 13);
        var add = new PrimaryButton("Add", action: () =>
        {
            App.ToolServers = [.. App.ToolServers, new ToolServer(name.Text.Trim(), command.Text.Trim())];
            close();
            _ = App.Boot();
        }) { IsEnabled = false };
        void Check() => add.IsEnabled = name.Text.Trim().Length > 0 && command.Text.Trim().Length > 0 && !App.ToolServers.Any(s => s.Name == name.Text.Trim());
        name.TextChanged += (_, _) => Check();
        command.TextChanged += (_, _) => Check();
        return Ui.V(10, Ui.Text("A tool server is a small program that gives the agent a new ability. Adding one restarts the engine, which stops running work.", 12.5, color: Dighouse.Theme.Dim, wrap: true),
            name, command, Ui.H(0, Ui.Spacer(), add)).Margin(16).Size(width: 380);
    }
}
