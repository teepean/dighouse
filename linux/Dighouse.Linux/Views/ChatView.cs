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

/// A conversation with the agent: what it said and did, and the message box.
public sealed class ChatView : View
{
    static AppState App => Dighouse.App.State;
    bool empty;

    protected override Control Build()
    {
        var chat = App.Chat;
        Watch(chat, nameof(ChatModel.Loading), nameof(ChatModel.Active), nameof(ChatModel.Goals), nameof(ChatModel.Approval));
        Watch(App.Store, nameof(ProjectStore.Current));
        empty = chat.Items.Count == 0;
        Watch(chat, "empty", () => { if ((chat.Items.Count == 0) != empty) Later(); }, nameof(ChatModel.Items));
        Control body;
        if (chat.Loading) body = Ui.H(8, new DigIndicator(), Ui.Text("Opening the chat", 13, color: Dighouse.Theme.Faint)).Centre().Middle();
        else if (empty) body = new EmptyChat();
        else
        {
            var goal = chat.Active is { } id && (chat.Goals.Contains(id) || chat.Timed.Model(id) is not null) ? new GoalBar(chat.Objectives.GetValueOrDefault(id) ?? "") : null;
            body = Ui.V(0, goal, new Messages().Fill());
        }
        Control? approval = null;
        if (chat.Approval is { } asked)
        {
            var buttons = Ui.H(8, new PrimaryButton("Allow", action: () => chat.Answer(true)), new SecondaryButton("Decline", action: () => chat.Answer(false))).Left();
            approval = Pieces.Panel(Ui.V(10, Ui.Text(asked.Message, 13, wrap: true), buttons), 14).MaxWidth(760).Margin(16, 0, 16, 8);
        }
        var column = Ui.V(0, body.Fill(), new RecoveryBar(), approval,
            new Composer().MaxWidth(760).Margin(16, 4, 16, 4), new StatusLine().MaxWidth(760).Margin(24, 0, 24, 8));
        return new Border { Background = Dighouse.Theme.Bg, Child = column };
    }
}

/// A goal keeps the agent taking turn after turn, so while one runs it stays in view at the top of its chat, with Stop.
public sealed class GoalBar : View
{
    readonly string objective;
    readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromSeconds(30) };

    public GoalBar(string objective)
    {
        this.objective = objective;
        // A timed session says how long is left, so the line is read again as the time goes.
        tick.Tick += (_, _) => Later();
        Loaded += (_, _) => tick.Start();
        Unloaded += (_, _) => tick.Stop();
    }

    protected override Control Build()
    {
        var chat = App.State.Chat;
        var title = ToolGuide.WorkflowSentAs(objective)?.Title ?? objective;
        var status = chat.Active is { } id ? chat.Timed.Status(id) : null;
        var words = Ui.V(1, Ui.Text("Goal: " + title, 13, Ui.Semibold, lines: 1),
            Ui.Text(status ?? "The agent keeps working, turn after turn, until this is done or it needs you.", 12, color: Dighouse.Theme.Faint, lines: 1)).Fill();
        var stop = new SecondaryButton("Stop", "stop.fill", action: () => _ = chat.StopGoal()).Tip("Pause the goal and end the turn running now (Ctrl+.)");
        var bar = Ui.H(10, Glyph.Make("dig.trowel", 14 * Dighouse.Theme.Scale, color: Dighouse.Theme.Tan), words, stop).Margin(14, 10).MaxWidth(760);
        return Ui.Z(new Border { Background = Dighouse.Theme.Brush("tan", 0.07), Child = bar }, Pieces.Hairline().Bottom());
    }
}

/// When the engine has stopped, or the chat ended on a failure, say in plain words what happened and offer the next step.
public sealed class RecoveryBar : View
{
    static AppState App => Dighouse.App.State;
    bool wide = true;

    public RecoveryBar()
    {
        SizeChanged += (_, e) =>
        {
            var now = e.NewSize.Width >= 640;
            if (now != wide) { wide = now; Later(); }
        };
    }

    protected override Control Build()
    {
        var chat = App.Chat;
        Watch(chat, nameof(ChatModel.Items), nameof(ChatModel.Running));
        // When the engine stops, the whole page says so and offers a restart, so this bar only covers failures in the chat.
        if (chat.LastProblem is not { } failed) return new Border();
        var (title, advice) = Recovery.Explain(failed.Text);
        var words = Ui.H(12, VerticalAlignment.Top, Glyph.Make("exclamationmark.triangle.fill", 15 * Dighouse.Theme.Scale, color: Dighouse.Theme.Amber),
            Ui.V(2, Ui.Text(title, 13.5, Ui.Semibold), Ui.Text(advice, 12.5, color: Dighouse.Theme.Dim, wrap: true)).Fill());
        var buttons = Ui.H(8,
            chat.Items.Any(i => i.Kind == ChatItem.Kinds.User) ? new PrimaryButton("Try again", "arrow.clockwise", action: () => _ = chat.Retry()) : null,
            new SecondaryButton("Choose another model", "cpu", action: () => App.PickerRequest = PickerRequest.Model));
        // In a narrow chat the buttons go under the words, so the words are never squeezed into a thin column.
        Control both = wide ? Ui.H(12, words.Fill(), buttons) : Ui.V(10, words, buttons.Left().Margin(24, 0, 0, 0));
        return Pieces.Panel(both, 12).MaxWidth(760).Margin(16, 0, 16, 6);
    }
}

/// A quiet line under the message box: how full this chat is.
public sealed class StatusLine : View
{
    protected override Control Build()
    {
        var chat = App.State.Chat;
        Watch(chat, nameof(ChatModel.Usage), nameof(ChatModel.Active));
        if (chat.Active is not { } id || !chat.Usage.TryGetValue(id, out var use) || use.window is not > 0) return new Border { Height = 4 };
        var share = (double)use.used / use.window.Value;
        return Ui.Text($"Chat {(int)Math.Round(share * 100)}% full", 11.5, color: share > 0.8 ? Dighouse.Theme.Amber : Dighouse.Theme.Faint).Left()
            .Tip("How much of the model's memory this chat uses. Near full, /compact shortens it.");
    }
}

// MARK: - Messages

/// Words that are a button and brighten under the pointer: a step, or a folded run of steps.
sealed class QuietRow : Pressable
{
    readonly TextBlock[] words;
    readonly Brush rest;

    public QuietRow(Control content, Brush rest, Action action, params TextBlock[] words)
    {
        (this.words, this.rest) = (words, rest);
        Content = content;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        HorizontalContentAlignment = HorizontalAlignment.Left;
        On(action);
    }

    protected override void Show()
    {
        foreach (var block in words) block.Foreground = Hovering ? Dighouse.Theme.Text : rest;
    }
}

/// A small icon under a message: copy, edit, ask again.
sealed class RowAction : Pressable
{
    public RowAction(string icon, string help, Action action)
    {
        Content = Glyph.Make(icon, 11.5 * Dighouse.Theme.Scale, color: Dighouse.Theme.Faint);
        Width = 26;
        Height = 22;
        CornerRadius = new CornerRadius(6);
        this.Tip(help).Named(help);
        On(action);
    }

    protected override void Show() => Background = Hovering ? Dighouse.Theme.Hover : Dighouse.Theme.Clear;
}

/// The conversation. Rows are kept from one change to the next, so a new step draws one row and not the whole chat.
public sealed class Messages : View
{
    static AppState App => Dighouse.App.State;
    /// Steps and runs unfolded, and messages showing the instructions they sent: kept while the app runs.
    static readonly HashSet<string> open = [], instructions = [];

    Dictionary<string, (string signature, Control row)> rows = [];
    readonly Dictionary<string, Border> answers = [];
    StackPanel list = new();
    ScrollViewer scroll = new();
    string? lastUser, lastAgent;
    Dictionary<string, bool> endsTurn = [];

    public Messages()
    {
        Loaded += (_, _) => App.Chat.ItemGrew += Grew;
        Unloaded += (_, _) => App.Chat.ItemGrew -= Grew;
    }

    protected override Control Build()
    {
        rows = [];
        answers.Clear();
        list = new StackPanel { Spacing = 12, MaxWidth = 760, Margin = new Thickness(20, 16, 20, 10) };
        scroll = Ui.Scroll(new Grid { Children = { list } });
        Watch(App.Chat, "items", Refresh, nameof(ChatModel.Items), nameof(ChatModel.Running));
        Watch(App.Store, "project", Refresh, nameof(ProjectStore.Current), nameof(ProjectStore.Projects));
        Refresh();
        ToEnd();
        return scroll;
    }

    void ToEnd() => Dispatcher.UIThread.Post(() =>
    {
        scroll.UpdateLayout();
        scroll.Offset = new Vector(scroll.Offset.X, scroll.ScrollBarMaximum.Y);
    });

    /// What the agent is on now: the step running, or else the step its plan marks in progress.
    static string Working(ChatModel chat)
    {
        if (chat.Items.LastOrDefault(i => i.Kind == ChatItem.Kinds.Step && i.State == ChatItem.States.Running) is { } step) return step.Text;
        var plan = chat.Items.LastOrDefault(i => i.Kind == ChatItem.Kinds.Plan)?.Plan;
        var at = plan?.FindIndex(s => s.Status.Contains("progress", StringComparison.OrdinalIgnoreCase)) ?? -1;
        return at < 0 ? "Working" : $"Step {at + 1} of {plan!.Count}: {plan[at].Text}";
    }

    void Refresh()
    {
        var chat = App.Chat;
        var atEnd = scroll.ScrollBarMaximum.Y - scroll.Offset.Y < 80;
        lastUser = chat.Items.LastOrDefault(i => i.Kind == ChatItem.Kinds.User)?.Id;
        lastAgent = chat.Items.LastOrDefault(i => i.Kind == ChatItem.Kinds.Agent)?.Id;
        // The last answer of a turn, where Ask again and "Copy the chat up to here" make sense. Answers read back from the
        // engine carry their turn; one that does not is treated as ending its turn when no answer follows it before the next message.
        endsTurn = [];
        ChatItem? next = null;
        for (var i = chat.Items.Count - 1; i >= 0; i--)
        {
            var item = chat.Items[i];
            if (item.Kind == ChatItem.Kinds.Agent) endsTurn[item.Id] = next is null || next.Kind == ChatItem.Kinds.User || (item.Turn is not null && next.Turn != item.Turn);
            if (item.Kind is ChatItem.Kinds.User or ChatItem.Kinds.Agent) next = item;
        }
        var kept = new Dictionary<string, (string, Control)>();
        // A row can be in the list once. Two items with one id (the stand-in engine replays its saved chat with the same
        // ids every turn) each get a row of their own; putting one row in twice closed the app.
        var placed = new HashSet<Control>();
        list.Children.Clear();
        answers.Clear();
        foreach (var block in ChatBlock.Group(chat.Items, chat.Running))
        {
            var signature = block.Steps is { } steps ? Signature(block.Id, steps) : Signature(block.Item!);
            if (!rows.TryGetValue(block.Id, out var made) || made.signature != signature || placed.Contains(made.row))
                made = (signature, block.Steps is { } run ? StepGroup(block.Id, run) : Row(block.Item!));
            kept.TryAdd(block.Id, made);
            placed.Add(made.row);
            list.Children.Add(made.row);
        }
        rows = kept;
        if (chat.Running)
            list.Children.Add(Ui.H(8, new DigIndicator(), Ui.Text(Working(chat), 13, color: Dighouse.Theme.Faint, lines: 1).Fill()).Margin(0, 2, 0, 0));
        if (atEnd) ToEnd();
    }

    /// The agent's answer arrives in pieces: only its own words are drawn again.
    void Grew(ChatItem item)
    {
        if (item.Kind != ChatItem.Kinds.Agent || !rows.ContainsKey(item.Id)) { Refresh(); return; }
        var atEnd = scroll.ScrollBarMaximum.Y - scroll.Offset.Y < 80;
        if (FindAnswer(item.Id) is { } host) host.Child = MarkdownText.Make(item.Text);
        if (atEnd) ToEnd();
    }

    Border? FindAnswer(string id) => rows.TryGetValue(id, out var made) && made.row is Control { Tag: Border host } ? host : null;

    string Signature(ChatItem i)
    {
        var chat = App.Chat;
        var plan = string.Join(",", i.Plan.Select(s => s.Status));
        return string.Join("|", i.Kind, i.State, i.Text.Length, i.Text.GetHashCode(), i.Result?.Length, i.Images.Count, i.ShowsImage, plan, i.Id == lastUser, i.Id == lastAgent,
            chat.Running, endsTurn.GetValueOrDefault(i.Id), open.Contains(i.Id), instructions.Contains(i.Id), App.Store.Current?.Path, i.ProjectPath, i.Icon, Dighouse.Theme.Scale);
    }

    string Signature(string id, IReadOnlyList<ChatItem> steps)
    {
        var head = string.Join("|", steps.Count, steps.Count(s => s.State == ChatItem.States.Failed), steps[^1].Text, Dighouse.Theme.Scale);
        return open.Contains(id) ? head + "|open|" + string.Join("/", steps.Select(Signature)) : head;
    }

    void Toggle(HashSet<string> set, string id)
    {
        if (!set.Remove(id)) set.Add(id);
        Refresh();
    }

    static void Copy(string text)
    {
        Dighouse.Clip.Copy(text);
    }

    Control Row(ChatItem item) => item.Kind switch
    {
        ChatItem.Kinds.User => UserRow(item),
        ChatItem.Kinds.Agent => AgentRow(item),
        ChatItem.Kinds.Plan => PlanCard(item),
        ChatItem.Kinds.Note => NoteRow(item),
        _ => StepWithCard(item),
    };

    Control UserRow(ChatItem item)
    {
        var chat = App.Chat;
        var parts = new List<Control?>();
        var pictures = item.Images.Take(6).Select(Images.Load).OfType<IImage>().Select(p => (Control)Images.Filling(p, 10).Size(88, 88)).ToArray();
        if (pictures.Length > 0) parts.Add(Ui.H(6, pictures).Right());
        if (item.Files.Count > 0)
        {
            parts.Add(Ui.H(6, item.Files.Select(name => (Control)Ui.Box(
                Ui.H(6, Glyph.Make(new Attachment(name).Icon, 12 * Dighouse.Theme.Scale), Ui.Text(name, 12, lines: 1)), Dighouse.Theme.Ink(0.06), 14, new Thickness(10, 0, 10, 0)).Size(height: 28)).ToArray()).Right());
        }
        if (item.Text.Length > 0)
        {
            var words = Ui.Text(item.Text, 14, wrap: true);
            words = Ui.Selectable(words);
            words.LineHeight = 14 * Dighouse.Theme.Scale * 1.4;
            parts.Add(Ui.Box(words, Dighouse.Theme.Raised, 18, new Thickness(14, 10, 14, 10)).MaxWidth(520).Right());
        }
        if (item.Result is { } sent)
        {
            // A workflow: its name above, and the instructions it sent folded away.
            var shown = instructions.Contains(item.Id);
            parts.Add(new PlainButton(shown ? "Hide the instructions" : "Show the instructions", 12, Dighouse.Theme.Faint, () => Toggle(instructions, item.Id)).Right());
            if (shown)
            {
                var text = Ui.Text(sent, 12.5, color: Dighouse.Theme.Dim, wrap: true);
                text = Ui.Selectable(text);
                parts.Add(Ui.Box(text, null, 12, new Thickness(12), Dighouse.Theme.Line).MaxWidth(520).Right());
            }
        }
        var canChange = !chat.Running;
        var isLast = item.Id == lastUser;
        var actions = Ui.H(2, new RowAction("doc.on.doc", "Copy", () => Copy(item.Result ?? item.Text)),
            isLast && canChange && item.Result is null ? new RowAction("pencil", "Edit and send again", () => _ = App.TakeBack()) : null).Right();
        actions.Opacity = isLast ? 1 : 0;
        parts.Add(actions);
        var row = Ui.V(6, HorizontalAlignment.Right, parts.ToArray()).Margin(0, 4);
        // Under the person's own message, the actions show for the last one and while the pointer is over the others.
        row.Background = Dighouse.Theme.Clear;
        row.PointerEntered += (_, _) => actions.Opacity = 1;
        row.PointerExited += (_, _) => actions.Opacity = isLast ? 1 : 0;
        return row;
    }

    Control AgentRow(ChatItem item)
    {
        var chat = App.Chat;
        var host = new Border { Child = MarkdownText.Make(item.Text), Margin = new Thickness(0, 2, 0, 2) };
        Control? actions = null;
        // While the agent is still working, its latest message is not yet the end of the turn.
        if (endsTurn.GetValueOrDefault(item.Id) && !(chat.Running && item.Id == lastAgent))
        {
            var canChange = !chat.Running;
            var question = chat.Items.LastOrDefault(i => i.Kind == ChatItem.Kinds.User);
            actions = Ui.H(2, new RowAction("doc.on.doc", "Copy", () => Copy(item.Text)),
                canChange && item.Id == lastAgent && question is not null ? new RowAction("arrow.clockwise", "Ask again", () => _ = chat.Resend(question.Result ?? question.Text)) : null,
                canChange && item.Turn is { } turn ? new RowAction("arrow.triangle.branch", "Copy the chat up to here, to try something else", () => _ = chat.Fork(turn)) : null).Left();
        }
        var row = Ui.V(4, host, actions);
        row.Tag = host;
        return row;
    }

    static Control NoteRow(ChatItem item)
    {
        var words = Ui.H(10, VerticalAlignment.Top, Glyph.Make("info.circle", 13 * Dighouse.Theme.Scale, color: Dighouse.Theme.Tan).Margin(0, 2, 0, 0), MarkdownText.Make(item.Text).Fill());
        return Ui.Box(words, Dighouse.Theme.Ink(0.05), 12, new Thickness(12), Dighouse.Theme.Line);
    }

    /// The agent's plan for a run, ticked off as it goes.
    static Control PlanCard(ChatItem item)
    {
        var done = item.Plan.Count(s => s.Status == "completed");
        var parts = new List<Control?>
        {
            Ui.H(6, Glyph.Make("list.bullet.clipboard", 12.5 * Dighouse.Theme.Scale), Ui.Text("Plan", 12.5, Ui.Semibold), Ui.Spacer(), Ui.Text($"{done} of {item.Plan.Count} done", 12, color: Dighouse.Theme.Faint)),
        };
        foreach (var step in item.Plan)
        {
            var complete = step.Status == "completed";
            var going = step.Status.Contains("progress", StringComparison.OrdinalIgnoreCase);
            var mark = Glyph.Make(complete ? "checkmark.circle.fill" : going ? "circle.dotted.circle" : "circle", 13 * Dighouse.Theme.Scale,
                                  color: complete ? Dighouse.Theme.Green : going ? Dighouse.Theme.Accent : Dighouse.Theme.Faint).Size(width: 18).Top();
            parts.Add(Ui.H(10, VerticalAlignment.Top, mark, Ui.Text(step.Text, 13, color: complete ? Dighouse.Theme.Dim : Dighouse.Theme.Text, wrap: true).Fill()));
        }
        return Pieces.Panel(Ui.V(10, parts.ToArray()), 14, 12);
    }

    Control StepWithCard(ChatItem item)
    {
        if (item.ProjectPath is { } path) return Ui.V(12, StepRow(item), ProjectCard(path));
        if (item.Tool == "suggest_project" && item.State == ChatItem.States.Done && ProjectOffer.From(item.Result) is { } offer) return Ui.V(12, StepRow(item), OfferCard(offer));
        return StepRow(item);
    }

    /// Shown when the agent creates a project in a general chat.
    static Control ProjectCard(string path)
    {
        var store = App.Store;
        var project = store.Projects.FirstOrDefault(p => p.Path == path);
        var here = store.Current?.Path == path;
        var words = Ui.V(2, Ui.Text(project?.Name ?? System.IO.Path.GetFileName(path), 13.5, Ui.Semibold),
            Ui.Text(here ? "This chat is in this project now."
                    : store.Current is null ? "Project created. Open it and this chat moves in with it, as the project's first record."
                    : "Project created. Open it to work with its map and records beside the chat.", 12.5, color: Dighouse.Theme.Dim, wrap: true)).Fill();
        return Pieces.Panel(Ui.H(12, Pieces.IconTile("folder"), words, here ? null : new PrimaryButton("Open project", action: () => App.BringChat(path))), 12, 12);
    }

    /// Shown when the agent offers to make a project from a general chat. Only the person's press makes it.
    static Control OfferCard(ProjectOffer offer)
    {
        var store = App.Store;
        var lines = new List<Control?> { Ui.Text(offer.Name, 13.5, Ui.Semibold, wrap: true), Ui.Text(offer.Question, 12.5, color: Dighouse.Theme.Dim, wrap: true) };
        if (offer.Purpose.Length > 0)
        {
            lines.Add(Ui.Text(char.ToUpperInvariant(offer.Purpose[0]) + offer.Purpose[1..], 12.5, Ui.Medium, wrap: true));
            if (offer.WhyHere.Length > 0) lines.Add(Ui.Text(offer.WhyHere, 12.5, color: Dighouse.Theme.Dim, wrap: true));
            if (offer.Feasibility.Length > 0) lines.Add(Ui.Text("Data: " + offer.Feasibility, 12, color: Dighouse.Theme.Faint, wrap: true));
        }
        if (store.Current is null && offer.Folder.Length > 0)
        {
            lines.Add(Ui.H(6, Glyph.Make("folder", 12 * Dighouse.Theme.Scale, color: Dighouse.Theme.Dim),
                Ui.Text(Paths.Short(offer.Folder) + (offer.InGitHub ? ", in your GitHub folder as you asked" : ""), 12, color: Dighouse.Theme.Dim, wrap: true).Fill()));
        }
        lines.Add(Ui.Text(store.Current is null
            ? offer.SearchNow ? "One press makes the project, moves this chat into it, and runs the whole search. It ends with a report."
                              : "Make it a project and this chat moves into it, with its own folder and history."
            : "This chat is in a project now. Its records and history are in the project's folder.", 12, color: Dighouse.Theme.Faint, wrap: true));
        var make = store.Current is null ? new PrimaryButton(offer.SearchNow ? "Make it a project and search" : "Make this a project", action: () => App.MakeProject(offer)).Top() : null;
        return Pieces.Panel(Ui.H(12, VerticalAlignment.Top, Pieces.IconTile("folder.badge.plus"), Ui.V(4, lines.ToArray()).Fill(), make), 12, 12);
    }

    /// A finished run of steps, folded into one line.
    Control StepGroup(string id, IReadOnlyList<ChatItem> steps)
    {
        var isOpen = open.Contains(id);
        var failed = steps.Count(s => s.State == ChatItem.States.Failed);
        var count = Ui.Text($"{steps.Count} steps", 13, color: Dighouse.Theme.Dim);
        var head = new QuietRow(Ui.H(8, Glyph.Make("square.stack.3d.up", 13 * Dighouse.Theme.Scale, color: Dighouse.Theme.Dim).Size(width: 22), count,
            failed > 0 ? Ui.Text($"· {failed} did not work", 13, color: Dighouse.Theme.Amber) : null,
            !isOpen ? Ui.Text("· " + steps[^1].Text, 13, color: Dighouse.Theme.Faint, lines: 1).MaxWidth(420) : null,
            Glyph.Make(isOpen ? "chevron.down" : "chevron.right", 8.5 * Dighouse.Theme.Scale, medium: true, Dighouse.Theme.Faint)), Dighouse.Theme.Dim, () => Toggle(open, id), count);
        head.Tip("Show every step of this run").Named($"{steps.Count} steps");
        if (!isOpen) return head;
        var inner = Ui.V(10, steps.Select(StepRow).ToArray()).Margin(12, 0, 0, 0);
        return Ui.V(10, head, Ui.Z(new Border { Width = 1, Background = Dighouse.Theme.Line, HorizontalAlignment = HorizontalAlignment.Left }, inner));
    }

    /// One thing the agent did. Press it to see the tool, what it was given and what came back.
    Control StepRow(ChatItem item)
    {
        var expandable = item.Details.Count > 0 || !string.IsNullOrEmpty(item.Result) || item.Images.Count > 0;
        var isOpen = expandable && open.Contains(item.Id);
        var color = item.State == ChatItem.States.Failed ? Dighouse.Theme.Amber : Dighouse.Theme.Dim;
        Control icon = item.State == ChatItem.States.Running ? new DigIndicator(12) : Glyph.Make(item.Icon, 13 * Dighouse.Theme.Scale, color: color);
        var words = Ui.Text(item.Text, 13, color: color, lines: isOpen ? 3 : 1);
        var head = new QuietRow(Ui.H(8, Ui.Z(icon).Size(width: 22), words,
            expandable ? Glyph.Make(isOpen ? "chevron.down" : "chevron.right", 8.5 * Dighouse.Theme.Scale, medium: true, Dighouse.Theme.Faint) : null), color,
            () => { if (expandable) Toggle(open, item.Id); }, words);
        head.Named(item.Text);
        if (isOpen)
        {
            var mono = new FontFamily("Cascadia Mono, DejaVu Sans Mono, monospace");
            TextBlock Mono(string text, Brush brush, int lines)
            {
                var block = Ui.Text(text, 11.5, color: brush, lines: lines);
                block.FontFamily = mono;
                block.TextWrapping = TextWrapping.Wrap;
                block = Ui.Selectable(block);
                return block;
            }
            var parts = new List<Control?>();
            if (item.Tool is { } tool) parts.Add(Mono(tool, Dighouse.Theme.Green, 1));
            if (item.Details.Count > 0) parts.Add(Mono(string.Join("\n", item.Details), Dighouse.Theme.Dim, 14));
            if (item.Result is { Length: > 0 } result)
            {
                parts.Add(Pieces.Hairline());
                parts.Add(Mono(result.Length > 1400 ? result[..1400] : result, Dighouse.Theme.Dim, 18));
            }
            foreach (var path in item.Images) if (Images.Load(path) is { } picture) parts.Add(Images.Whole(picture, 280));
            return Ui.V(8, head, Pieces.Panel(Ui.V(8, parts.ToArray()), 12, 10).Margin(26, 0, 0, 0));   // aligns under an icon
        }
        if (item.ShowsImage && item.Images.FirstOrDefault() is { } first && Images.Load(first) is { } shown)
        {
            var under = item.Tool == "quick_look" ? QuickLookCard(item, shown) : Images.Whole(shown, 150);
            return Ui.V(8, head, under.Margin(26, 0, 0, 0));   // aligns under an icon
        }
        return head;
    }

    /// What a quick look found: the ground in two views, and one button to search the place properly.
    static Control QuickLookCard(ChatItem item, IImage picture)
    {
        var info = Json.ParseObject(item.Result);
        var box = (info.At("box") as System.Text.Json.Nodes.JsonArray)?.Select(n => n.Num()).OfType<double>().ToList() ?? [];
        var asked = item.Details.FirstOrDefault(d => d.StartsWith("place: "))?[7..] ?? "";
        var name = asked.Length > 0 ? asked : (info.Str("place") ?? "Quick look").Split(',')[0];
        var source = info.Obj("data").Str("source") ?? "open lidar";
        var count = info.Int("on_record_count") ?? 0;
        var caption = $"{source} · {(count == 0 ? "nothing on open record within 1 km" : $"{count} on open record within 1 km")} · {info.Int("seconds") ?? 0} s";
        var search = box.Count == 4
            ? new SecondaryButton("Search this properly", "dig.trowel", action: () => App.SearchHere(name, box))
                .Tip("Make a project here and run the whole search: every tile, the checks, what is published, and a report.")
            : null;
        return Ui.V(8, Images.Whole(picture, 280, 10), Ui.H(10, Ui.Text(caption, 12, color: Dighouse.Theme.Faint, lines: 2).Fill(), search));
    }
}

// MARK: - Empty chat

/// What a new chat shows: the workflows that make sense right now, and a few questions to try.
public sealed class EmptyChat : View
{
    static AppState App => Dighouse.App.State;

    /// Questions that show what the tools can answer before there is a project.
    static readonly (string icon, string text)[] Questions =
    [
        ("dig.mound", "Is there open lidar over the Newark Earthworks in Ohio?"),
        ("dig.grid", "Which open surveys cover the Maya lowlands, and what is recorded near each?"),
        ("dig.layers", "Which open archives do archaeologists use, and how big are they?"),
        ("dig.sieve", "What has been published about Angel Mounds in Indiana?"),
    ];

    List<ToolGuide.Workflow> Flows
    {
        get
        {
            var ready = ToolGuide.Workflows.Where(w => w.Scope == ToolGuide.Scope.Project && App.State(w).ready).ToList();
            if (App.Store.Status.Tiles == 0) return ready.Where(w => w.Id is "full" or "terrain").ToList();
            return ready.Where(w => w.Id is not ("full" or "terrain")).Take(4).ToList();
        }
    }

    (string, string) Heading
    {
        get
        {
            var store = App.Store;
            if (store.Current is null)
                return ("What are you looking for?", "Every chat has the archaeology tools, so the agent can look things up in the open data as it answers.");
            if (store.Status.Tiles == 0 && store.Terrains.Count > 0)
                return ("Where should we start?", "The bare ground is built but not cut into tiles yet. Cut it from the map, or run the whole search.");
            if (store.Status.Tiles == 0)
                return ("Where should we start?", "This project has no ground yet. The agent can find open lidar for its area and build the bare ground.");
            return ("What next?", "Tell the agent what to do, or run the next part of the search.");
        }
    }

    protected override Control Build()
    {
        var store = App.Store;
        Watch(store, nameof(ProjectStore.Current));
        // A project leads with its own page: what was found, the next step, and how far the search has got.
        if (store.Current is not null) return new ProjectOverview();
        var (title, words) = Heading;
        var caption = Ui.Text(words, 14, color: Dighouse.Theme.Dim, wrap: true).MaxWidth(520);
        caption.TextAlignment = TextAlignment.Center;
        var head = Ui.V(8, HorizontalAlignment.Center, store.Current is null ? new MoundMark(64, 28, lively: true).Margin(0, 0, 0, 4) : null, Ui.Text(title, 26, Ui.Semibold), caption);
        var body = store.Current is null ? General() : Project();
        var page = Ui.V(24, head, body.MaxWidth(640)).Margin(24).Middle();
        return Ui.Scroll(page);
    }

    /// One main action, then four equal choices in two even columns: nothing hangs on its own.
    static Control General()
    {
        var rows = new List<Control?>();
        for (var i = 0; i < Questions.Length; i++)
        {
            var (icon, text) = Questions[i];
            if (i > 0) rows.Add(Pieces.Hairline().Margin(40, 0, 0, 0));   // aligns under an icon
            var tint = new[] { "tan", "sky", "green", "clay" }[i % 4];
            var row = new RowButton(Ui.H(12, Glyph.Make(icon, 13 * Dighouse.Theme.Scale, color: Dighouse.Theme.Brush(tint)).Size(width: 18), Ui.Text(text, 13.5, wrap: true).Fill(),
                Glyph.Make("arrow.right", 10 * Dighouse.Theme.Scale, medium: true, Dighouse.Theme.Faint)), action: () => App.Ask(text)) { Padding = new Thickness(10, 4, 10, 4) };
            rows.Add(row.Named(text));
        }
        return Ui.V(16, StartChoices.Make(),
            Ui.V(4, Ui.Text("Or ask a question", 12, Ui.Semibold, Dighouse.Theme.Faint).Margin(10, 0, 0, 0), Pieces.Panel(Ui.V(0, rows.ToArray()), 4, 12)));
    }

    /// In a project: the parts of the search that can run now. The project's own page comes with W4 of the Windows loop.
    Control Project()
    {
        // The tutorial's ring goes on the step it asks for: getting the ground, then looking at the tiles.
        var tiles = Flows.Select(flow =>
        {
            Control tile = new StartTile(flow.Icon, flow.Title, flow.Summary, () => App.Run(flow));
            return (Control)(flow.Id == "terrain" ? Coach.Ring(tile, Tutorial.Target.GetTerrain, 14) : flow.Id == "screen" ? Coach.Ring(tile, Tutorial.Target.Screen, 14) : tile);
        }).ToArray();
        return new CardGrid(tiles) { Count = 2, Gap = 10 };
    }
}

/// Find something as the main card, and four equal ways to start under it. The same on the empty chat and the Toolbox.
public static class StartChoices
{
    /// A colour for each way to start, so the four are told apart at a glance.
    public static readonly Dictionary<string, string> Tints = new() { ["research"] = "clay", ["choose"] = "sky", ["place"] = "green", ["surveys"] = "amber" };

    public static Control Make()
    {
        var app = App.State;
        var all = ToolGuide.Workflows;
        var main = all.FirstOrDefault(w => w.Id == "timed-research");
        var four = new[] { "research", "choose", "place", "surveys" }.Select(id => all.FirstOrDefault(w => w.Id == id)).OfType<ToolGuide.Workflow>()
            .Select(flow => (Control)new StartTile(flow.Icon, flow.Title, flow.Summary, () => app.Preview(flow), tint: Tints.GetValueOrDefault(flow.Id) ?? "tan")).ToArray();
        return Ui.V(10, main is null ? null : new StartTile(main.Icon, main.Title, main.Summary, () => app.Preview(main), strong: true), new CardGrid(four) { Count = 2, Gap = 10 });
    }
}
