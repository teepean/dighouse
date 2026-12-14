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

/// A round button in the message box: Send, and Stop while a run is going.
sealed class RoundButton : Pressable
{
    readonly Func<Brush> fill;

    public RoundButton(string icon, double iconSize, string name, Func<Brush> fill, Action action)
    {
        this.fill = fill;
        Content = Glyph.Make(icon, iconSize * Dighouse.Theme.Scale, medium: true, Dighouse.Theme.Black());
        Width = Height = 30;
        CornerRadius = new CornerRadius(15);
        this.Named(name);
        On(action);
    }

    protected override void Show()
    {
        Background = fill();
        Opacity = Down ? 0.8 : 1;
    }
}

/// A quiet button in the message box: an icon, and words when there is room.
sealed class BoxButton : Pressable
{
    public BoxButton(Control content, Action action)
    {
        Content = content;
        Padding = new Thickness(8, 0, 8, 0);
        Height = 30;
        CornerRadius = new CornerRadius(8);
        On(action);
    }

    protected override void Show() => Background = Hovering ? Dighouse.Theme.Hover : Dighouse.Theme.Clear;
}

/// One pill for the model and how hard it thinks. It opens a slider for effort, with the model list behind the name.
public sealed class ModelControl : View
{
    static AppState App => Dighouse.App.State;
    Pressable? pill;

    sealed class Pill : Pressable
    {
        public Pill(Control content, Action action)
        {
            Content = content;
            Padding = new Thickness(12, 0, 12, 0);
            Height = 30;
            CornerRadius = new CornerRadius(15);
            On(action);
        }

        protected override void Show() => Background = Dighouse.Theme.Ink(Hovering ? 0.12 : 0.06);
    }

    protected override Control Build()
    {
        Watch(App, nameof(AppState.ModelID), nameof(AppState.Effort), nameof(AppState.ModelName));
        Watch(App, nameof(AppState.Models));
        Watch(App.Engine, nameof(Engine.Models), nameof(Engine.DefaultModel));
        Watch(App, "picker", Asked, nameof(AppState.PickerRequest));
        // The effort gives way first when the box is narrow, so the model's name stays whole.
        var face = Ui.H(6, Ui.Text(App.ModelName, 12.5, lines: 1), App.ActiveEffort is { } effort ? Ui.Text(EffortWords.Label(effort), 12.5, color: Dighouse.Theme.Faint, lines: 1) : null,
            Glyph.Make("chevron.down", 8.5 * Dighouse.Theme.Scale, medium: true, Dighouse.Theme.Dim));
        pill = new Pill(face, Open);
        pill.Tip($"Running on {App.ActiveHarnessName}. Choose the model and how hard it thinks.").Named("Model: " + App.ModelName);
        Dispatcher.UIThread.Post(Asked);
        return pill;
    }

    /// /model and /effort, and Choose another model after a failure, open the list.
    void Asked()
    {
        if (App.PickerRequest is null || pill is null || !IsLoaded) return;
        App.PickerRequest = null;
        Open();
    }

    void Open()
    {
        if (pill is null) return;
        Menus.Popover(pill, close =>
        {
            // The model list comes first; how hard the chosen model thinks is set at the top of the same panel.
            Control? thinking = null;
            if (App.Model is { } model && App.ActiveEffort is { } effort)
            {
                var label = Ui.Text(EffortWords.Label(effort), 13, Ui.Semibold, Dighouse.Theme.Accent);
                var note = Ui.Text(EffortWords.Note(effort, model), 11.5, color: Dighouse.Theme.Faint, wrap: true);
                var slider = StepSlider.Make(model.Efforts, effort, picked =>
                {
                    App.Effort = picked;
                    label.Text = EffortWords.Label(picked);
                    note.Text = EffortWords.Note(picked, model);
                });
                thinking = Ui.V(0, Ui.V(8, Ui.H(0, Ui.Text("Thinking", 13, color: Dighouse.Theme.Faint), Ui.Spacer(), label), slider, note).Margin(16, 14, 16, 10), Pieces.Hairline());
            }
            return Ui.V(0, thinking, ModelPicker.List(App.Models, App.Model?.Id, m => { App.PickModel(m); close(); }, App.RecentModels)).Size(width: 300);
        }, PlacementMode.Top);
    }
}

/// The message box: words for the agent, with / commands, @ mentions, attachments, the model and Send.
public sealed class Composer : View
{
    static AppState App => Dighouse.App.State;
    static ChatModel Chat => App.Chat;
    static ProjectStore Store => App.Store;

    TextBox box = new() { Text = "" };
    readonly Border top = new(), chips = new(), example = new(), controls = new();
    Border frame = new();
    /// The highlighted row in the command list, and the draft at which Escape closed it.
    int selected;
    string? dismissed;
    /// What "@" can point at in the open project, read when the list opens, and the mentions picked so far.
    List<Mention> pool = [], picked = [];
    bool syncing, couldSend, wide = true;

    public Composer()
    {
        SizeChanged += (_, e) =>
        {
            var now = e.NewSize.Width >= 560;
            if (now != wide) { wide = now; RefreshControls(); }
        };
    }

    List<SlashCommand> Commands => dismissed == Chat.Draft ? [] : SlashCommands.Matches(Chat.Draft);
    List<Mention> MentionList => dismissed != Chat.Draft && Mentions.Query(Chat.Draft) is { } query ? Mentions.Matches(query, pool) : [];
    /// How many rows the open list has, commands or mentions.
    int ListCount => Commands is { Count: > 0 } commands ? commands.Count : MentionList.Count;
    /// The mentions picked that are still in the draft, shown as chips.
    List<Mention> ShownMentions => picked.Where(m => Chat.Draft.Contains("@" + m.Label)).ToList();
    string? TypedPlace => App.Route == Route.Home ? Typed.Place(Chat.Draft) : null;
    bool CanSend => Chat.Draft.Trim().Length > 0 || Chat.Attachments.Count > 0;
    string Placeholder => Chat.Running ? "Steer the run" : Store.Current is null ? "Ask about a place, a survey, or what to search" : "Ask the agent to search, check or explain";

    static string Lines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    protected override Control Build()
    {
        box = new TextBox
        {
            Text = Chat.Draft.Replace('\n', '\r'), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, PlaceholderText = Placeholder, FontSize = 14 * Dighouse.Theme.Scale,
            BorderThickness = new Thickness(0), Background = Dighouse.Theme.Clear, Foreground = Dighouse.Theme.Text, Padding = new Thickness(4, 2, 4, 2), MinHeight = 0,
            MaxHeight = 8 * 20 * Dighouse.Theme.Scale,
        };
        foreach (var key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused", "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused" })
            box.Resources[key] = Dighouse.Theme.Clear;
        foreach (var key in new[] { "TextControlForeground", "TextControlForegroundPointerOver", "TextControlForegroundFocused" }) box.Resources[key] = Dighouse.Theme.Text;
        foreach (var key in new[] { "TextControlPlaceholderForeground", "TextControlPlaceholderForegroundPointerOver", "TextControlPlaceholderForegroundFocused" }) box.Resources[key] = Dighouse.Theme.Faint;
        box.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(0);
        box.Named("Message");
        box.TextChanged += (_, _) => { if (!syncing) Chat.Draft = Lines(box.Text); };
        box.Preview(Keys);
        // The page scrolls to the box only while you type in it, as on the Mac. Windows also asks for it whenever the box
        // takes the keyboard or the window is resized, which opened Home on a narrow window scrolled past its heading.
        var typed = DateTime.MinValue;
        box.TextChanged += (_, _) => typed = DateTime.Now;
        box.AddHandler(RequestBringIntoViewEvent, (_, e) => { if (DateTime.Now - typed > TimeSpan.FromSeconds(1)) e.Handled = true; });
        box.Loaded += (_, _) => box.Focus();

        Watch(Chat, "draft", DraftChanged, nameof(ChatModel.Draft));
        Watch(Chat, "chat", RefreshAll, nameof(ChatModel.Attachments), nameof(ChatModel.Example), nameof(ChatModel.Running), nameof(ChatModel.Active),
              nameof(ChatModel.Preparing), nameof(ChatModel.UsageLeft));
        Watch(App.Claude, "usage", RefreshControls, nameof(ClaudeHarness.UsageLeft), nameof(ClaudeHarness.Ready));
        Watch(App, "app", RefreshAll, nameof(AppState.ModelID), nameof(AppState.Models), nameof(AppState.PlaceBusy), nameof(AppState.PlaceProblem), nameof(AppState.Route));
        Watch(Store, "store", RefreshAll, nameof(ProjectStore.Current), nameof(ProjectStore.Projects), nameof(ProjectStore.SelectedTile), nameof(ProjectStore.SelectedCandidate));

        frame = new Border
        {
            Background = Dighouse.Theme.Raised, CornerRadius = new CornerRadius(24), BorderBrush = Dighouse.Theme.Line, BorderThickness = new Thickness(1), Padding = new Thickness(12, 12, 12, 10),
            Child = new StackPanel { Spacing = 10, Children = { top, chips, example, box, controls } },
        };
        Files.AcceptDrops(frame, on => frame.BorderBrush = on ? Dighouse.Theme.Accent : Dighouse.Theme.Line,
            paths => { foreach (var path in paths) Chat.Attach(path); return Task.CompletedTask; });
        couldSend = CanSend;
        RefreshAll();
        return frame;
    }

    // MARK: what changes as the person types

    void DraftChanged()
    {
        var draft = Chat.Draft;
        if (Lines(box.Text) != draft)
        {
            syncing = true;
            box.Text = draft.Replace('\n', '\r');
            box.SelectionStart = box.Text.Length;
            syncing = false;
        }
        if (App.PlaceProblem is not null) App.PlaceProblem = null;
        if (Mentions.Query(draft) is not null && pool.Count == 0) pool = Mentions.Pool(Store);
        var commands = Commands;
        if (Mentions.Query(draft) is null && commands.Count == 0) pool = [];
        // A command typed in full is the one Return runs, even when it can't run yet: it then says why. Otherwise the
        // first command that can run is highlighted.
        var typed = SlashCommands.Parse(draft)?.name;
        var exact = commands.FindIndex(c => c.Id == typed);
        var ready = commands.FindIndex(c => App.Unavailable(c) is null);
        selected = commands.Count == 0 ? 0 : exact >= 0 ? exact : Math.Max(ready, 0);
        if (dismissed != draft) dismissed = null;
        if (draft.Length == 0) picked = [];
        if (Chat.Example is { } shown && draft != shown.text) Chat.Example = null;
        RefreshTop();
        RefreshChips();
        if (CanSend != couldSend) { couldSend = CanSend; RefreshControls(); }
    }

    void RefreshAll()
    {
        box.PlaceholderText = Placeholder;
        couldSend = CanSend;
        RefreshTop();
        RefreshChips();
        RefreshExample();
        RefreshControls();
    }

    void Keys(object sender, KeyEventArgs e)
    {
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var count = ListCount;
        // While the command list is open, the arrow keys move through it, Tab fills in the name and Escape closes it.
        if (count > 0)
        {
            switch (e.Key)
            {
                case Key.Up: selected = Math.Max(0, selected - 1); RefreshTop(); e.Handled = true; return;
                case Key.Down: selected = Math.Min(count - 1, selected + 1); RefreshTop(); e.Handled = true; return;
                case Key.Escape: dismissed = Chat.Draft; RefreshTop(); e.Handled = true; return;
                case Key.Tab:
                    var commands = Commands;
                    if (selected < commands.Count) Chat.Draft = commands[selected].Name + " "; else RunSelected();
                    e.Handled = true;
                    return;
                case Key.Enter when !shift: RunSelected(); e.Handled = true; return;
            }
        }
        if (e.Key == Key.Enter && !shift)
        {
            e.Handled = true;
            Send();
        }
    }

    // MARK: the lists over the box

    void RefreshTop()
    {
        var commands = Commands;
        var mentions = commands.Count > 0 ? [] : MentionList;
        if (commands.Count > 0) top.Child = List(commands.Select((c, i) => CommandRow(c, i)).ToList());
        else if (mentions.Count > 0) top.Child = List(mentions.Select((m, i) => MentionRow(m, i)).ToList());
        else if (TypedPlace is { } place) top.Child = PlaceRow(place);
        else top.Child = null;
        top.IsVisible = !(top.Child is null);
    }

    Control List(List<Control> rows)
    {
        var stack = new StackPanel { Spacing = 1 };
        foreach (var row in rows) stack.Children.Add(row);
        var scroll = new ScrollViewer
        {
            Content = stack, MaxHeight = Math.Min(rows.Count * 31, 280), VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(0, 0, 0, 2),
        };
        if (selected < rows.Count) scroll.Loaded += (_, _) => rows[selected].BringIntoView();
        return scroll;
    }

    Control ListRow(Control content, int index, string name)
    {
        var row = new RowButton(content, index == selected, () => { selected = index; RunSelected(); }) { MinHeight = 30, Height = 30, IsTabStop = false };
        return row.Named(name);
    }

    Control CommandRow(SlashCommand c, int index)
    {
        var reason = App.Unavailable(c);
        var name = Ui.Text(c.Name, 13, Ui.Medium, reason is null ? Dighouse.Theme.Text : Dighouse.Theme.Faint);
        name.FontFamily = new FontFamily("Cascadia Mono, DejaVu Sans Mono, monospace");
        return ListRow(Ui.H(10, name, c.Argument is { } arg ? Ui.Text(arg, 12.5, color: Dighouse.Theme.Faint) : null,
            Ui.Text(c.Summary, 12.5, color: reason is null ? Dighouse.Theme.Dim : Dighouse.Theme.Faint, lines: 1).Fill(),
            reason is null ? null : Ui.Text(reason, 12, color: Dighouse.Theme.Faint, lines: 1)), index, c.Name);
    }

    Control MentionRow(Mention m, int index) =>
        ListRow(Ui.H(10, Glyph.Make(m.Icon, 12 * Dighouse.Theme.Scale, color: Dighouse.Theme.Tan).Size(width: 16), Ui.Text(m.Label, 13, Ui.Medium, lines: 1),
            Ui.Text(m.Detail, 12.5, color: Dighouse.Theme.Dim, lines: 1).Fill(), Ui.Text(m.Kind.ToString(), 12, color: Dighouse.Theme.Faint)), index, "@" + m.Label);

    /// On Home, short text that looks like a place can be searched in one press, or set up by hand first.
    Control PlaceRow(string place)
    {
        var busy = App.PlaceBusy is not null;
        Control mark = busy ? new DigIndicator(13) : Glyph.Make("mappin.and.ellipse", 12 * Dighouse.Theme.Scale, color: Dighouse.Theme.Tan);
        var words = Ui.Text(App.PlaceBusy is { } looking ? $"Looking up {looking}" : App.PlaceProblem ?? place, 13, Ui.Medium, App.PlaceProblem is null ? Dighouse.Theme.Text : Dighouse.Theme.Amber, lines: 2);
        var what = new SecondaryButton("What is this?", "eye", action: () => App.WhatIs(place)) { IsEnabled = !busy }
            .Tip($"A quick look at {place} in about a minute: the ground in two views and what is on open record. No project is made.");
        var choose = new SecondaryButton("Choose the area", action: () => { Chat.Draft = ""; App.StartProjectAt(place); }) { IsEnabled = !busy }
            .Tip($"Open the New project page at {place}, to set the area and the question yourself.");
        var find = new PrimaryButton("Find and report back", "dig.trowel", action: () => App.Investigate(place)) { IsEnabled = !busy }
            .Tip($"Starts a project at {place} and runs the whole search: the ground, every tile, the checks and what is published. It ends with a report. Enter asks the agent instead.");
        var buttons = Ui.H(8, what, choose, find);
        Control row = wide ? Ui.H(8, mark, words.Fill(), buttons) : Ui.V(6, Ui.H(8, mark, words.Fill()), buttons.Left());
        return Ui.Box(row, Dighouse.Theme.Ink(0.06), 10, new Thickness(10, 4, 4, 4));
    }

    void RunSelected()
    {
        var commands = Commands;
        if (commands.Count == 0)
        {
            var list = MentionList;
            if (selected >= list.Count) return;
            var m = list[selected];
            if (!picked.Contains(m)) picked.Add(m);
            Chat.Draft = Mentions.Insert(m, Chat.Draft);
            return;
        }
        if (selected >= commands.Count || SlashCommands.Parse(Chat.Draft) is not var (_, argument)) return;
        Run(commands[selected], argument);
    }

    /// Run a command, or say why it can't run, or ask for the text it needs.
    void Run(SlashCommand c, string argument)
    {
        if (App.Unavailable(c) is { } reason)
        {
            Chat.Draft = "";
            App.ExplainUnavailable(c, reason);
            return;
        }
        if (c.NeedsArgument && argument.Length == 0)
        {
            dismissed = c.Name + " ";
            Chat.Draft = c.Name + " ";
            return;
        }
        Chat.Draft = "";
        App.Perform(c, argument);
    }

    void Send()
    {
        if (!CanSend) return;
        // A command typed in full runs on Return even when its list was closed; a word after / that names no command
        // says so, rather than going to the model.
        if (SlashCommands.Parse(Chat.Draft) is var (name, argument) && name.Length > 0 && name.All(ch => char.IsLetter(ch) || ch == '-'))
        {
            if (SlashCommands.All.FirstOrDefault(c => c.Id == name) is { } command) { Run(command, argument); return; }
            Chat.Draft = "";
            App.Route = Route.Chat;
            Chat.Note($"There is no /{name} command. Type / to see them all, or /help for the list with shortcuts.");
            return;
        }
        var text = Mentions.Expand(Chat.Draft, picked);
        Chat.Draft = "";
        picked = [];
        App.Ask(text);
    }

    // MARK: chips

    void RefreshChips()
    {
        var mentions = ShownMentions;
        if (Chat.Attachments.Count == 0 && mentions.Count == 0) { chips.Child = null; chips.IsVisible = false; return; }
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var m in mentions)
        {
            var remove = new RowAction("xmark", "Keep the words, drop the link", () =>
            {
                picked.Remove(m);
                Chat.Draft = Chat.Draft.Replace("@" + m.Label, m.Label);
                RefreshChips();
            }) { Width = 16, Height = 16 };
            var chip = Ui.Box(Ui.H(6, Glyph.Make(m.Icon, 11 * Dighouse.Theme.Scale, color: Dighouse.Theme.Tan), Ui.Text("@" + m.Label, 12, lines: 1).MaxWidth(180), remove),
                              Dighouse.Theme.Brush("tan", 0.12), 15, new Thickness(10, 0, 10, 0), Dighouse.Theme.Brush("tan", 0.3)).Size(height: 30);
            row.Children.Add(chip.Tip(m.Reference));
        }
        foreach (var file in Chat.Attachments)
        {
            Control face = file.Kind == Attachment.Kinds.Image && Images.Load(file.Path) is { } picture
                ? Images.Filling(picture, 6).Size(30, 30)
                : Ui.Box(Glyph.Make(file.Icon, 13 * Dighouse.Theme.Scale, color: Dighouse.Theme.Tan), Dighouse.Theme.Ink(0.07), 6).Size(30, 30);
            var remove = new RowAction("xmark", "Remove", () => Chat.Detach(file)) { Width = 18, Height = 18 };
            row.Children.Add(Ui.Box(Ui.H(8, face, Ui.Text(file.Name, 12, lines: 1).MaxWidth(150), remove), Dighouse.Theme.Ink(0.05), 10, new Thickness(4, 0, 6, 0), Dighouse.Theme.Line).Size(height: 40));
        }
        chips.Child = new ScrollViewer
        {
            Content = row, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        chips.IsVisible = true;
    }

    void RefreshExample()
    {
        if (Chat.Example is not { } shown) { example.Child = null; example.IsVisible = false; return; }
        // A request placed here from a card: say what it is, and that nothing has been sent.
        example.Child = Ui.Box(Ui.H(8, Glyph.Make("lightbulb", 11.5 * Dighouse.Theme.Scale, color: Dighouse.Theme.Tan),
            Ui.Text($"{shown.about}. Change it if you like, then press Enter to send it.", 12.5, color: Dighouse.Theme.Dim, wrap: true).Fill(),
            new SecondaryButton("Clear", action: () => { Chat.Draft = ""; Chat.Example = null; })), Dighouse.Theme.Brush("tan", 0.08), 10, new Thickness(10, 4, 4, 4));
        example.IsVisible = true;
    }

    // MARK: the row under the words

    void RefreshControls()
    {
        var quiet = Dighouse.Theme.Dim;
        Pressable? attach = null, flows = null, where = null;
        // With nothing selected in the project there is one thing to attach, so the button goes straight to it.
        attach = new BoxButton(Glyph.Make("plus", 15 * Dighouse.Theme.Scale, medium: true, quiet), () =>
        {
            var choices = AttachChoices();
            if (choices.Count > 1) Menus.Show(attach!, choices, 280, PlacementMode.Top); else _ = AttachFiles();
        }) { Width = 30, Padding = new Thickness(0) };
        attach.Tip("Attach images, video, audio or any file. You can also drop files here.").Named("Attach");

        flows = new BoxButton(Ui.H(4, Glyph.Make("dig.trowel", 12.5 * Dighouse.Theme.Scale, color: quiet), wide ? Ui.Text("Workflows", 12.5, color: quiet) : null),
            () => Menus.Popover(flows!, close => Menus.Panel(WorkflowEntries(), 460, close, Math.Max(300, Math.Min(560, (Dighouse.App.Window?.Bounds ?? new Rect(0, 0, 1380, 880)).Height - 160))), PlacementMode.Top));
        flows.Tip("Run a workflow").Named("Workflows");

        // Before the first message, say where the chat will go and let the person move it.
        if (Chat.Active is null && !Chat.Running)
        {
            var current = Store.Current;
            // In a narrow box the icon alone says where; the model's name needs the room.
            where = new BoxButton(Ui.H(4, Glyph.Make(current is null ? "bubble.left" : "folder", 11.5 * Dighouse.Theme.Scale, color: quiet),
                wide ? Ui.Text(ChipName, 12.5, color: quiet, lines: 1) : null, Glyph.Make("chevron.down", 9 * Dighouse.Theme.Scale, medium: true, quiet)),
                () => Menus.Show(where!, WhereChoices(), 340, PlacementMode.Top));
            where.Tip(current is null ? "This chat belongs to no project. Choose one to start it there."
                                      : $"This chat starts in {current.Name}. Choose No project for a chat of its own.")
                 .Named("Project: " + (current?.Name ?? "No project"));
        }

        Control? dial = null;
        if ((App.ActiveHarnessName == "Claude Code" ? App.Claude.UsageLeft : Chat.UsageLeft) is { } left)
        {
            // How much of the plan is left, as a dial in the box rather than a line of its own under it.
            var button = new PlainButton(UsageDial.Make(left), () => { App.SettingsSection = SettingsSection.Account; App.Show(Route.Settings); }) { Width = 30, Height = 30 };
            var detail = App.ActiveHarnessName == "Claude Code" ? $"{left}% of your Claude usage window is left{(App.Claude.UsageWindow is { } window ? $" ({window})" : "")}" : $"{left}% of your ChatGPT plan's usage is left";
            dial = button.Tip(App.ActiveHarnessName == "Claude Code" ? $"Running on Claude Code ({App.Claude.Account ?? "signed in"}). Click to manage accounts. {detail}" : detail).Named(detail + ". Opens your account in Settings");
        }
        // A run can always be stopped, even with words in the box; the words then go to the agent with Send.
        var stop = Chat.Running ? new RoundButton("stop.fill", 11, "Stop the run", () => Dighouse.Theme.Primary, () => _ = Chat.Stop()).Tip("Stop the run").Margin(6, 0, 0, 0) : null;
        Pressable? send = null;
        if (!Chat.Running || CanSend)
        {
            send = new RoundButton("arrow.up", 13, "Send", () => CanSend ? Dighouse.Theme.White() : Dighouse.Theme.Ink(0.25), Send) { IsEnabled = CanSend };
            send.Tip(Chat.Running ? "Send this to the running agent" : "Send").Margin(6, 0, 0, 0);
        }
        controls.Child = Ui.H(2, attach, flows, where, Ui.Spacer(4), Chat.Preparing ? new DigIndicator().Tip("Reading the attachments").Margin(0, 0, 4, 0) : null, dial, new ModelControl(), stop, send);
    }

    /// The open project's name, short enough to sit beside Workflows.
    static string ChipName => Store.Current?.Name is not { } name ? "No project" : name.Length > 28 ? name[..27] + "…" : name;

    /// Where a new chat goes: no project, or one of the projects in the list, the open one ticked.
    static List<MenuEntry> WhereChoices()
    {
        var entries = new List<MenuEntry>
        {
            MenuEntry.Header("Start this chat in"),
            new("No project", "bubble.left", () => App.NewChat()) { Checked = Store.Current is null },
            new("A new project…", "plus", () => App.StartProject()),
            MenuEntry.Divider,
        };
        // Your own projects, newest first. Blind tests are the app's own checks, so they stay out of this list.
        foreach (var project in Store.Projects.Where(p => !Store.BlindTests.Contains(p.Path) || p == Store.Current).Take(12))
            entries.Add(new MenuEntry(project.Name, "folder", () => { if (project != Store.Current) App.Open(project); }) { Checked = project == Store.Current });
        return entries;
    }

    /// What the + button offers: files from this PC, and whatever is selected in the open project.
    List<MenuEntry> AttachChoices()
    {
        var entries = new List<MenuEntry> { new("Files from this computer…", "paperclip", () => _ = AttachFiles()) };
        if (Store.SelectedTile is { } tile && Store.Current?.Path is { } root)
            entries.Add(new MenuEntry("The selected tile", "dig.grid", () => Chat.Attach(System.IO.Path.Combine(root, "data", "tiles", tile + "-composite.png"))));
        if (Store.Candidate(Store.SelectedCandidate) is { } c) entries.Add(new MenuEntry($"The slice through {c.Id}", "chart.xyaxis.line", () => Chat.Attach(c.Section)));
        if (entries.Count > 1) { entries.Insert(0, MenuEntry.Header("Attach")); entries.Insert(2, MenuEntry.Divider); }
        return entries;
    }

    /// Images, video, audio, or any file the agent should read.
    static async Task AttachFiles()
    {
        foreach (var file in await Files.PickMany()) Chat.Attach(file);
    }

    /// The workflows that fit the open chat. Picking one starts it. Each says what it does on a second line, or why it
    /// cannot run; where it stands is on the right.
    static List<MenuEntry> WorkflowEntries()
    {
        var scope = Store.Current is null ? ToolGuide.Scope.General : ToolGuide.Scope.Project;
        var entries = new List<MenuEntry> { MenuEntry.Header(Store.Current is null ? "Workflows" : "Workflows for this project") };
        foreach (var flow in ToolGuide.Workflows.Where(w => w.Scope == scope))
        {
            var state = App.State(flow);
            var done = state.note is "Done" or "All decided";
            entries.Add(new MenuEntry(flow.Title, flow.Icon, () => App.Run(flow))
            {
                Detail = flow.Summary, Note = state.ready && state.note.Length > 0 ? state.note : null,
                Blocked = state.ready ? null : done ? "Nothing left to do." : state.note + ".",
            });
        }
        entries.Add(MenuEntry.Divider);
        entries.Add(new MenuEntry("Open the Toolbox", "wrench.and.screwdriver", () => App.Show(Route.Toolbox)));
        return entries;
    }
}
