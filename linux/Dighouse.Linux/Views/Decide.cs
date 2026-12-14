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

/// Decide: the finds that wait for a person, one at a time, then the routine ones to agree with together, then what
/// was decided here with Undo. A person decides, never the agent.
public sealed class DecideView : View
{
    static AppState App => Dighouse.App.State;
    static ProjectStore Store => App.Store;

    enum Steps { Needs, Bulk, Done }

    /// One decision made here, so it can be shown under Done and taken back.
    sealed class Made(string id, string name, string status)
    {
        public string Id = id, Name = name, Status = status;
        public bool Undone;
    }

    static readonly (Key key, string status, string title, string prompt)[] Choices =
    [
        (Key.N, "natural", "Natural", "What makes it natural?"),
        (Key.M, "modern", "Modern", "What modern feature is it?"),
        (Key.P, "already_published", "Published", "Where is it published?"),
        (Key.R, "no_match_in_sources_read", "Worth reporting", "Why is it worth reporting?"),
    ];

    Steps step = Steps.Needs;
    /// Fixed when Decide opens, so a decision does not reorder what is left.
    List<string> needs = [], bulk = [];
    /// A short session's size: only the strongest finds that need a person, and nothing in bulk.
    int? shortSession;
    /// Finds an earlier short session in this sitting already put to the person, so the next one starts after them.
    readonly HashSet<string> shown = [], unticked = [];
    int index;
    readonly List<Made> made = [];
    /// A decision other than the suggestion, waiting for its reason.
    string? changing;
    string reason = "", progress = "";
    bool busy, started;
    string? problem, said;
    /// The card of the find shown now, kept while it is the same find, so a redraw keeps its pictures and its state.
    FindCard? card;
    /// What holds the card now. It is emptied before the card is placed again: Windows does not always say who holds it.
    ScrollViewer? cardHolder;

    static Candidate? Find(string id) => Store.Candidate(id);
    Candidate? Current => index >= 0 && index < needs.Count ? Find(needs[index]) : null;
    int NeedsLeft => needs.Select(Find).Count(c => c?.Waiting == true);
    List<Candidate> BulkLeft => bulk.Select(Find).OfType<Candidate>().Where(c => c.Waiting).ToList();
    List<Candidate> Chosen => BulkLeft.Where(c => !unticked.Contains(c.Id)).ToList();

    static void Close() => App.Reviewing = false;

    /// The keys work wherever the keyboard is while Decide is open, as the Mac's shortcuts do: they are heard at the
    /// window's root. A reason being typed keeps its letters (Keys returns while a reason is asked for).
    public DecideView()
    {
        TopLevel? keysFrom = null;
        AttachedToVisualTree += (_, _) =>
        {
            keysFrom = TopLevel.GetTopLevel(this);
            keysFrom?.AddHandler(KeyDownEvent, Keys, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        };
        DetachedFromVisualTree += (_, _) => { keysFrom?.RemoveHandler(KeyDownEvent, Keys); keysFrom = null; };
    }

    /// What still stands between a find and "no match in the sources read", in a person's words.
    static List<string> ReportBlockers(Candidate c)
    {
        var items = new List<string>();
        if (c.Checks.Obj("section").Bool("in_ground") != true) items.Add("No slice shows it in the ground.");
        if (c.Checks.Obj("second_look").Bool("agrees") != true) items.Add("No second model has called it built.");
        if (c.Checks.At("modern") is null) items.Add("Open maps have not been checked.");
        if (!c.Sources.Any(s => s.Status == "read")) items.Add("No source has been read.");
        var unread = c.Sources.Count(s => s.Status == "could_not_open");
        if (unread > 0) items.Add($"{unread} source{(unread == 1 ? "" : "s")} would not open; open {(unread == 1 ? "it" : "them")} in Sources.");
        return items;
    }

    // MARK: opening

    void Start()
    {
        // Within each group, the finds most checks agree on come first (rank A, then B, then C).
        var waiting = Store.Candidates.Where(c => c.Waiting && c.Group != Group.Layer).OrderBy(c => (int)c.Group).ThenByDescending(c => c.Agreement).ThenBy(c => c.Id, StringComparer.Ordinal).ToList();
        // The first project's tutorial decides its find on its own page, as the tutorial's words say.
        var tutorial = App.TutorialOn && App.TutorialProject == Store.Current?.Path;
        needs = waiting.Where(c => tutorial || !c.Group.Confirmable()).Select(c => c.Id).ToList();
        bulk = tutorial ? [] : waiting.Where(c => c.Group.Confirmable()).Select(c => c.Id).ToList();
        var limit = App.DecideLimit;
        shortSession = limit;
        App.DecideLimit = null;
        if (limit is { } most)
        {
            needs = waiting.Where(c => (tutorial || !c.Group.Confirmable()) && !shown.Contains(c.Id)).OrderByDescending(c => c.Agreement).Take(most).Select(c => c.Id).ToList();
            bulk = [];
        }
        if (App.DecideFocus is { } focus)
        {
            needs.Remove(focus);
            bulk.Remove(focus);
            needs.Insert(0, focus);
            App.DecideFocus = null;
        }
        if (limit is { } cap) needs = needs.Take(cap).ToList();
        index = 0;
        step = needs.Count > 0 ? Steps.Needs : bulk.Count > 0 ? Steps.Bulk : Steps.Done;
    }

    protected override Control Build()
    {
        Watch(Store, nameof(ProjectStore.Candidates));
        Watch(App, nameof(AppState.SecondLookBusy));
        if (!started) { started = true; Start(); }
        FollowWindow();
        var bounds = (Dighouse.App.Window?.Bounds ?? new Rect(0, 0, 1380, 880));
        Control body = Store.IsBlindTest ? Message("A blind test is scored against the published features, so none of its finds needs a decision.")
            : step switch { Steps.Needs => NeedsStep(), Steps.Bulk => BulkStep(), _ => DoneStep() };
        // As large as the window allows, and never larger: at the narrowest window Close is still on screen.
        return Ui.V(0, Header(), Pieces.Hairline(), ((Control)body).Fill()).Size(Math.Max(300, bounds.Width - 40), Math.Max(300, bounds.Height - SheetLayer.BelowTop - 40));
    }

    // MARK: header

    sealed class StepButton : Pressable
    {
        readonly bool chosen;

        public StepButton(string title, bool chosen, Action action)
        {
            this.chosen = chosen;
            Content = Ui.Text(title, 13, chosen ? Ui.Semibold : Ui.Regular, chosen ? Dighouse.Theme.Text : Dighouse.Theme.Dim);
            Padding = new Thickness(10, 4, 10, 4);
            CornerRadius = new CornerRadius(13);
            this.Named(title);
            On(action);
        }

        protected override void Show() => Background = chosen ? Dighouse.Theme.Ink(0.12) : Hovering ? Dighouse.Theme.Ink(0.05) : Dighouse.Theme.Clear;
    }

    Control Header()
    {
        void Go(Steps to) { step = to; changing = null; Later(); }
        Control? steps = Store.IsBlindTest ? null : Ui.H(4,
            new StepButton($"Needs you · {NeedsLeft}", step == Steps.Needs, () => Go(Steps.Needs)).Tip("Leads, finds where the agent and the second model disagree, and finds with no suggestion"),
            new StepButton($"Agree in bulk · {BulkLeft.Count}", step == Steps.Bulk, () => Go(Steps.Bulk)).Tip("Finds the agent calls modern, natural or already published, to agree with from their pictures"),
            new StepButton($"Done · {made.Count(m => !m.Undone)}", step == Steps.Done, () => Go(Steps.Done)).Tip("What you decided here, with Undo"));
        Control? second = null;
        if (ToolGuide.Workflows.FirstOrDefault(w => w.Id == "second") is { } flow)
        {
            var state = App.State(flow);
            if (state.ready || App.SecondLookBusy is not null)
            {
                second = new SecondaryButton(App.SecondLookBusy is not null ? "Asking…" : $"Ask for second opinions · {state.note}", "person.2", action: () => App.Run(flow)) { IsEnabled = App.SecondLookBusy is null }
                    .Tip("A different model looks at every find that has no second opinion yet.");
            }
            else
            {
                // Nothing to press, so the words say why, in place of a greyed button.
                var done = state.note == "Done";
                second = Ui.H(6, Glyph.Make(done ? "checkmark.circle.fill" : "person.2", 12.5 * Dighouse.Theme.Scale, color: done ? Dighouse.Theme.Dim : Dighouse.Theme.Amber),
                    Ui.Text(done ? "Every find has a second opinion" : state.note, 12.5, color: done ? Dighouse.Theme.Dim : Dighouse.Theme.Amber));
            }
        }
        // Close is always on screen. On a narrow window the second opinions follow the steps and show only if they fit.
        var wide = (Dighouse.App.Window?.Bounds ?? new Rect(0, 0, 1380, 880)).Width >= 900;
        var close = new SecondaryButton("Close", action: Close).Named("Close Decide").Tip("Escape");
        return new FitRow(14, Ui.Text("Decide", 17, Ui.Semibold), shortSession is { } n ? Ui.Text($"The strongest {n}", 12.5, color: Dighouse.Theme.Dim) : null, steps,
            wide ? null : second, Ui.Spacer(), wide ? second : null, close).Margin(24, 12);
    }

    static Control Message(string text, (string title, Action action)? button = null)
    {
        var words = Ui.Text(text, 15, Ui.Semibold, wrap: true).MaxWidth(460);
        words.TextAlignment = TextAlignment.Center;
        return Ui.V(12, HorizontalAlignment.Center, Pieces.EmptyDrawing("dig.brush", 76), words, button is var (title, action) ? new PrimaryButton(title, action: action) : null).Middle().Centre();
    }

    // MARK: needs you

    Control NeedsStep()
    {
        if (Current is { } c)
        {
            var position = $"{index + 1} of {needs.Count}";
            if (card?.Tag as string != c.Id + position) card = new FindCard(c, position) { Tag = c.Id + position };
            if (cardHolder is not null) cardHolder.Content = null;
            cardHolder = Ui.Scroll(card.Margin(24).MaxWidth(900));
            return Ui.V(0, cardHolder.Fill(), Pieces.Hairline(), DecisionBar(c).Margin(24, 12));
        }
        if (shortSession is { } size)
        {
            // A short session ends with what is left, not "nothing waits": the rest of the project still does.
            var left = Store.NeedsYou.Count(n => n.Waiting && !needs.Contains(n.Id) && !shown.Contains(n.Id));
            return Message($"That was the strongest {needs.Count}." + (left > 0 ? $" {left} more need{(left == 1 ? "s" : "")} you." : ""),
                left > 0 ? ($"The next {Math.Min(size, left)}", () => { shown.UnionWith(needs); App.DecideLimit = size; Start(); Later(); }) : ("Close", Close));
        }
        if (BulkLeft.Count > 0)
            return Message($"Nothing more needs you one at a time. {BulkLeft.Count} routine find{(BulkLeft.Count == 1 ? "" : "s")} to agree with.", ("Agree in bulk", () => { step = Steps.Bulk; Later(); }));
        return Ui.V(16, HorizontalAlignment.Center, Message(made.Count == 0 ? "Nothing waits for a decision." : "Every find here is decided.", ("Close", Close)), LayerOffer()).Middle();
    }

    /// Finds kept on the map that the second model calls built, one press away.
    Control? LayerOffer()
    {
        var built = Store.Candidates.Where(c => c.Group == Group.Layer && c.SecondSaysBuilt == true && !needs.Contains(c.Id)).ToList();
        var kept = Store.Candidates.Count(c => c.Group == Group.Layer);
        if (kept == 0) return null;
        var words = Ui.Text($"{kept} find{(kept == 1 ? " is" : "s are")} kept on the map: measured rises and shapes the bulk look pointed at that the second model did not call built, and rises whose shape ranks in the lower half here.",
            12.5, color: Dighouse.Theme.Dim, wrap: true).MaxWidth(460);
        words.TextAlignment = TextAlignment.Center;
        return Ui.V(8, HorizontalAlignment.Center, words, built.Count == 0 ? null : new SecondaryButton($"Look at the {built.Count} the second model calls built", action: () =>
        {
            needs.AddRange(built.Select(c => c.Id));
            index = needs.IndexOf(built[0].Id);
            step = Steps.Needs;
            Later();
        }));
    }

    static Control KeyCap(string key)
    {
        var cap = Ui.Text(key, 11, Ui.Bold, Dighouse.Theme.Faint).Centre().Middle();
        cap.FontFamily = new FontFamily("Cascadia Mono, DejaVu Sans Mono, monospace");
        return Ui.Box(cap, null, 4, null, Dighouse.Theme.Line).Size(18, 18);
    }

    /// What is still open on the record for this decision. A person may decide anyway; the tools write these beside the decision.
    static string? OpenItems(Candidate c, string status)
    {
        if (status != "no_match_in_sources_read") return null;
        var open = ReportBlockers(c);
        return open.Count == 0 ? null : "Still open, and written beside your decision: " + string.Join(" ", open);
    }

    Control Footnote()
    {
        if (problem is not null) return Ui.Text(problem, 12, color: Dighouse.Theme.Amber, wrap: true);
        if (said is not null && !busy) return Ui.H(6, Glyph.Make("checkmark.circle.fill", 12 * Dighouse.Theme.Scale, color: Dighouse.Theme.Green), Ui.Text(said, 12, color: Dighouse.Theme.Green, wrap: true).Fill());
        return Ui.Text(busy ? "Recording…" : $"A decision is written in the find's record, signed {App.UserName}. Nothing is sent to anyone: a report is a draft you make later, under Data.", 12, color: Dighouse.Theme.Faint, wrap: true);
    }

    Control DecisionBar(Candidate c)
    {
        var suggestion = c.Likely;
        if (changing is not null && Choices.FirstOrDefault(d => d.status == changing) is { status: not null } pick)
        {
            var field = Pieces.Field(pick.prompt);
            field.Text = reason;
            var record = new PrimaryButton("Record", action: () => _ = Record(c, pick.status, reason)) { IsEnabled = !busy && reason.Trim().Length > 0 };
            field.TextChanged += (_, _) => { reason = field.Text; record.IsEnabled = !busy && reason.Trim().Length > 0; };
            field.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) { e.Handled = true; _ = Record(c, pick.status, reason); }
                else if (e.Key == Key.Escape) { e.Handled = true; (changing, reason) = (null, ""); Later(); }   // Escape takes back the choice; it does not close Decide
            };
            field.Loaded += (_, _) => field.Focus();
            return Ui.V(8, Ui.Text($"{pick.title}: {pick.prompt}", 13, Ui.Medium),
                Ui.H(8, field.Fill(), new SecondaryButton("Cancel", action: () => { (changing, reason) = (null, ""); Later(); }), Coach.Ring(record, Tutorial.Target.Record)),
                OpenItems(c, pick.status) is { } open ? Ui.Text(open, 11.5, color: Dighouse.Theme.Amber, wrap: true) : null, Footnote());
        }
        var buttons = new List<Control?>();
        if (suggestion is not null && Choices.FirstOrDefault(d => d.status == suggestion.Status) is { status: not null } agreed)
        {
            buttons.Add(Coach.Ring(new PrimaryButton($"Agree: {agreed.title.ToLowerInvariant()}", "return", action: () => _ = Record(c, suggestion.Status, suggestion.Reason)) { IsEnabled = !busy }
                .Tip(OpenItems(c, suggestion.Status) ?? "Records the suggestion and its reason, with your name. Enter."), Tutorial.Target.Record));
        }
        foreach (var d in Choices.Where(d => d.status != suggestion?.Status))
        {
            var face = new SecondaryButton(d.title, action: () => { (reason, changing) = ("", d.status); Later(); }) { IsEnabled = !busy };
            face.Content = Ui.H(6, KeyCap(d.key.ToString()), Ui.Text(d.title, 13, Ui.Medium));
            buttons.Add(face.Tip(OpenItems(c, d.status) ?? (d.status == "no_match_in_sources_read"
                ? "Marks it as having no match in the sources read, ready for a report you send." : "Pick this, then give your reason.")));
        }
        // The choices wrap onto a second line on a narrow window; the way back, Skip and Undo keep their place.
        var moves = new List<Control?> { new Flow(buttons.ToArray()) { Gap = 8 }.Fill() };
        moves.Add(new IconButton("chevron.left", "The previous find", 30, action: () => Move(-1)) { IsEnabled = index > 0 });
        var skip = new SecondaryButton("Skip", action: () => Move(1));
        skip.Content = Ui.H(6, KeyCap("S"), Ui.Text("Skip", 13, Ui.Medium));
        moves.Add(skip.Tip("Leave it for later"));
        if (made.Any(m => !m.Undone)) moves.Add(new SecondaryButton("Undo", action: () => _ = UndoLast()) { IsEnabled = !busy }.Tip("Take back your last decision. Ctrl+Z"));
        return Ui.V(8, Ui.H(8, moves.ToArray()), suggestion is not null && OpenItems(c, suggestion.Status) is { } still ? Ui.Text(still, 11.5, color: Dighouse.Theme.Amber, wrap: true) : null, Footnote());
    }

    /// The keys of the review: N, M, P and R choose, Return agrees, S skips, the left arrow goes back, Ctrl+Z undoes;
    /// 1 to 9 draw the close view another way, and D turns the slice.
    void Keys(object? sender, KeyEventArgs e)
    {
        if (VisualRoot is null) return;   // closed: the keys are the window's
        // Escape takes back a choice waiting for its reason, else closes Decide, as on the Mac. A 3D view open over
        // Decide closes itself first.
        if (e.Key == Key.Escape && App.Turning is null)
        {
            e.Handled = true;
            if (changing is not null) { (changing, reason) = (null, ""); Later(); } else Close();
            return;
        }
        if (step != Steps.Needs || changing is not null || busy || Current is not { } c) return;
        var control = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (control && e.Key == Key.Z) { e.Handled = true; _ = UndoLast(); return; }
        if (control) return;
        if (card?.Key(e.Key) == true) { e.Handled = true; return; }
        if (Choices.FirstOrDefault(d => d.key == e.Key) is { status: not null } d && d.status != c.Likely?.Status) { e.Handled = true; (reason, changing) = ("", d.status); Later(); }
        else if (e.Key == Key.S) { e.Handled = true; Move(1); }
        else if (e.Key == Key.Left && index > 0) { e.Handled = true; Move(-1); }
        else if (e.Key == Key.Enter && c.Likely is { } s && Choices.Any(x => x.status == s.Status)) { e.Handled = true; _ = Record(c, s.Status, s.Reason); }
    }

    void Move(int by)
    {
        index = Math.Clamp(index + by, 0, needs.Count);
        (changing, reason, problem, said) = (null, "", null, null);
        Later();
    }

    async Task Record(Candidate c, string status, string why)
    {
        why = why.Trim();
        if (why.Length == 0 || busy) return;
        (busy, problem) = (true, null);
        Later();
        try
        {
            await App.Decide(c, status, why);
            made.Add(new Made(c.Id, c.Name, status));
            Move(1);
            said = $"{c.Id} is recorded as {(Candidate.Labels.GetValueOrDefault(status) ?? status).ToLowerInvariant()}, signed {App.UserName}. "
                + (status == "no_match_in_sources_read" ? "Nothing was sent. Draft a report under Data when you are ready." : "Nothing was sent.");
            if (index >= needs.Count && BulkLeft.Count > 0) step = Steps.Bulk;
        }
        catch (EngineError error) { problem = error.Message; }
        busy = false;
        Later();
    }

    Task UndoLast() => made.FindLastIndex(m => !m.Undone) is >= 0 and var i ? Undo(i) : Task.CompletedTask;

    async Task Undo(int i)
    {
        var m = made[i];
        busy = true;
        Later();
        try
        {
            await App.UndoDecision(m.Id);
            m.Undone = true;
            // It goes back where a person decides it alone, at the front if it was decided there.
            bulk.Remove(m.Id);
            if (needs.IndexOf(m.Id) is >= 0 and var at) index = at; else needs.Insert(Math.Min(index, needs.Count), m.Id);
            changing = null;
        }
        catch (EngineError error) { problem = error.Message; }
        busy = false;
        Later();
    }

    // MARK: agree in bulk

    Control BulkStep()
    {
        var left = BulkLeft;
        if (left.Count == 0)
        {
            var n = NeedsLeft;
            return Message(n > 0 ? $"Nothing routine left. {n} find{(n == 1 ? "" : "s")} need{(n == 1 ? "s" : "")} you one at a time." : "Nothing routine left to agree with.",
                n > 0 ? ("Needs you", () => { step = Steps.Needs; index = Math.Max(0, needs.FindIndex(id => Find(id)?.Waiting == true)); Later(); }) : ("Close", Close));
        }
        var parts = new List<Control?>
        {
            Ui.Text($"Each picture is {(int)ProjectStore.CloseMetres} m across, with the find ringed. Untick any that look wrong; they move to Needs you. The rest are recorded as suggested, each with its own reason.",
                    13, color: Dighouse.Theme.Dim, wrap: true),
        };
        foreach (var status in new[] { "already_published", "modern", "natural" })
        {
            var items = left.Where(c => c.Likely?.Status == status).ToList();
            if (items.Count == 0) continue;
            parts.Add(Ui.V(10, Ui.Text($"{Candidate.Labels.GetValueOrDefault(status) ?? status} · {items.Count}", 13.5, Ui.Semibold),
                new CardGrid(items.Select(c => (Control)Tile(c)).ToArray()) { Least = 168, Gap = 12 }));
        }
        var chosen = Chosen;
        var bar = Ui.H(10, new SecondaryButton(unticked.Count == 0 ? "Untick all" : "Tick all", action: () =>
            {
                if (unticked.Count == 0) unticked.UnionWith(left.Select(c => c.Id)); else unticked.Clear();
                Later();
            }) { IsEnabled = !busy },
            Ui.Text(busy ? progress : problem ?? $"Recorded as decided by {App.UserName}. {unticked.Count} unticked will move to Needs you.", 11.5, color: problem is null ? Dighouse.Theme.Faint : Dighouse.Theme.Amber, lines: 2).Fill(),
            new PrimaryButton(chosen.Count == 0 ? $"Move {unticked.Count} to Needs you" : $"Agree with {chosen.Count}", action: () => _ = AgreeInBulk()) { IsEnabled = !busy }).Margin(24, 12);
        return Ui.V(0, Ui.Scroll(Ui.V(16, parts.ToArray()).Margin(24)).Fill(), Pieces.Hairline(), bar);
    }

    sealed class TickTile : Pressable
    {
        readonly bool on;

        public TickTile(Control content, bool on, Action action)
        {
            this.on = on;
            Content = content;
            Padding = new Thickness(8);
            CornerRadius = new CornerRadius(10);
            BorderThickness = new Thickness(1);
            HorizontalContentAlignment = HorizontalAlignment.Stretch;
            VerticalContentAlignment = VerticalAlignment.Top;
            On(action);
        }

        protected override void Show()
        {
            Background = Dighouse.Theme.Raised;
            BorderBrush = on ? Dighouse.Theme.Line : Dighouse.Theme.Brush("amber", 0.6);
            Opacity = on ? 1 : 0.55;
        }
    }

    Control Tile(Candidate c)
    {
        var on = !unticked.Contains(c.Id);
        Control picture = Images.Load(c.Relief) is { } source ? Images.Around(source, c.X, c.Y, Store.CloseSide(c), 8)
            : Ui.Box(Ui.Text("No picture", 11, color: Dighouse.Theme.Faint).Centre().Middle(), Dighouse.Theme.Side, 8);
        picture.Height = 128;
        var tick = Ui.Box(Glyph.Make(on ? "checkmark.square.fill" : "square", 16 * Dighouse.Theme.Scale, color: on ? Dighouse.Theme.Accent : Dighouse.Theme.Faint), Dighouse.Theme.Brush("bg", 0.7), 14, new Thickness(4)).Left().Top().Margin(4);
        var label = (Candidate.Labels.GetValueOrDefault(c.Likely?.Status ?? "") ?? "").ToLowerInvariant();
        var tile = new TickTile(Ui.V(6, Ui.Z(picture, tick), Ui.Text($"{c.Id} {c.Name}", 12, Ui.Medium, lines: 1), Ui.Text(c.Likely?.Reason ?? "", 11.5, color: Dighouse.Theme.Dim, lines: 2)), on,
            () => { if (!unticked.Remove(c.Id)) unticked.Add(c.Id); Later(); });
        // A right click offers a closer look: the find moves to Needs you and opens there.
        var closer = new MenuItem { Header = "Look at it closer" };
        closer.Click += (_, _) => { MoveToNeeds([c.Id]); step = Steps.Needs; index = Math.Max(0, needs.IndexOf(c.Id)); Later(); };
        tile.ContextFlyout = new MenuFlyout { Items = { closer } };
        return tile.Tip(on ? $"Ticked: agree that it is {label}. Press to untick." : "Unticked: it will move to Needs you.")
            .Named($"{c.Id} {c.Name}, suggested {label}, {(on ? "ticked" : "unticked")}");
    }

    void MoveToNeeds(List<string> ids)
    {
        bulk.RemoveAll(ids.Contains);
        needs.AddRange(ids.Where(id => !needs.Contains(id)));
        unticked.ExceptWith(ids);
    }

    async Task AgreeInBulk()
    {
        var agree = Chosen;
        var away = BulkLeft.Where(c => unticked.Contains(c.Id)).Select(c => c.Id).ToList();
        if (agree.Count == 0) { MoveToNeeds(away); step = Steps.Needs; Later(); return; }
        (busy, problem, progress) = (true, null, $"Recording {agree.Count} decisions…");
        Later();
        try
        {
            await App.DecideMany(agree.Where(c => c.Likely is not null).Select(c => (c, c.Likely!.Status, c.Likely.Reason + $" (Agreed with the suggestion from {c.Likely.By}.)")).ToList());
            made.AddRange(agree.Select(c => new Made(c.Id, c.Name, c.Likely?.Status ?? "")));
            MoveToNeeds(away);
            step = NeedsLeft > 0 ? Steps.Needs : Steps.Done;
            index = needs.FindIndex(id => Find(id)?.Waiting == true) is >= 0 and var at ? at : needs.Count;
        }
        catch (EngineError error) { problem = error.Message; }
        busy = false;
        Later();
    }

    // MARK: done

    Control DoneStep()
    {
        if (made.Count == 0)
        {
            return Message("Nothing decided yet.", NeedsLeft > 0 ? ("Needs you", () => { step = Steps.Needs; Later(); }) : BulkLeft.Count == 0 ? null : ("Agree in bulk", () => { step = Steps.Bulk; Later(); }));
        }
        var kept = made.Count(m => !m.Undone);
        var waiting = NeedsLeft + BulkLeft.Count;
        var worth = made.Count(m => !m.Undone && m.Status == "no_match_in_sources_read");
        // Where the decisions went, and the step after them. Nothing leaves the PC from here.
        var next = Pieces.Panel(Ui.H(12, Pieces.IconTile("tray.full", 32), Ui.V(2, Ui.Text("Where these went", 13.5, Ui.Semibold),
            Ui.Text("Each decision is in its find's record in the project folder, with your name and reason. Nothing was sent to anyone."
                + (worth > 0 ? $" {worth} find{(worth == 1 ? " is" : "s are")} marked worth reporting: the next step is a draft report, which you read and send yourself." : ""), 12.5, color: Dighouse.Theme.Dim, wrap: true)).Fill(),
            worth > 0 ? new SecondaryButton("Go to the drafts", action: () => { App.Tab = WorkTab.Data; if (App.Layout == PaneLayout.Chat) App.Layout = PaneLayout.Split; Close(); })
                .Tip("Closes Decide and opens the project's Data tab, where a report and a letter to the records office are drafted.") : null), 12, 12);
        var rows = new List<Control?> { Ui.Text($"{kept} decided here{(waiting > 0 ? $", {waiting} still waiting" : "")}.", 15, Ui.Semibold).Margin(0, 0, 0, 10), next.Margin(0, 0, 0, 14) };
        for (var i = made.Count - 1; i >= 0; i--)
        {
            var (m, at) = (made[i], i);
            rows.Add(Ui.H(10, Ui.Text($"{m.Id} {m.Name}", 13, lines: 1).Fill(), Ui.Text(m.Undone ? "Undone" : Candidate.Labels.GetValueOrDefault(m.Status) ?? m.Status, 12.5, color: m.Undone ? Dighouse.Theme.Faint : Dighouse.Theme.Dim),
                m.Undone ? null : new SecondaryButton("Undo", action: () => _ = Undo(at)) { IsEnabled = !busy }.Named($"Undo {m.Id}")).Margin(0, 6));
            rows.Add(Pieces.Hairline());
        }
        if (problem is not null) rows.Add(Ui.Text(problem, 12, color: Dighouse.Theme.Amber, wrap: true).Margin(0, 8));
        return Ui.Scroll(Ui.V(0, rows.ToArray()).Margin(24).MaxWidth(720));
    }
}

/// The search report a whole search ends with, and the way into Decide for what waits on a person.
public sealed class ReportSheet(string file) : View
{
    static AppState App => Dighouse.App.State;

    protected override Control Build()
    {
        var store = App.Store;
        string text;
        // The file's first line is its title, which the header already shows.
        try { text = string.Join("\n", File.ReadAllText(file).Split('\n').Select(l => l.TrimEnd('\r')).SkipWhile(l => l.StartsWith("# ") || l.Length == 0)); } catch (IOException) { text = ""; }
        FollowWindow();
        var bounds = (Dighouse.App.Window?.Bounds ?? new Rect(0, 0, 1380, 880));
        var head = Ui.H(12, Glyph.Make("dig.trowel", 16 * Dighouse.Theme.Scale, color: Dighouse.Theme.Tan), Ui.Text("Search report", 17, Ui.Semibold), Ui.Text(store.Current?.Name ?? "", 13, color: Dighouse.Theme.Dim, lines: 1).Fill(),
            new IconButton("folder", "Show the report's file in the file manager", 28, action: () => Dighouse.App.RevealFile(file)), new SecondaryButton("Done", action: () => App.ReportShown = null)).Margin(24, 14);
        // A link to a find opens its record; the link to the research record opens it.
        var body = MarkdownText.Make(text, link =>
        {
            App.ReportShown = null;
            if (link.Contains("candidates/")) App.ShowRecords(System.IO.Path.GetFileNameWithoutExtension(link.Split('#')[0])); else App.ShowNotes("record");
        });
        var (needs, agree, kept) = (store.NeedsYou.Count, store.ToAgree.Count, store.OnMap);
        var stays = kept > 0 ? $" {kept} find{(kept == 1 ? " stays" : "s stay")} on the map." : "";
        Control foot = store.IsBlindTest
            ? Ui.Text("A blind test: its finds are scored against the published key, so none waits for your decision.", 13, color: Dighouse.Theme.Dim, wrap: true)
            // The same counts as Home and the project page: what needs a person, what to agree with, what stays on the map.
            : Ui.H(12, Ui.Text(needs + agree == 0 ? "Nothing is waiting for your decision." + stays
                    : string.Join(", ", new[] { needs > 0 ? $"{needs} need{(needs == 1 ? "s" : "")} you" : null, agree > 0 ? $"{agree} to agree with" : null }.OfType<string>()) + "." + stays,
                    13, needs + agree > 0 ? Ui.Medium : Ui.Regular, needs + agree > 0 ? Dighouse.Theme.Text : Dighouse.Theme.Dim, wrap: true).Fill(),
                needs + agree > 0 ? new PrimaryButton("Decide", action: () => { App.ReportShown = null; App.OpenDecide(); }) : null);
        // A blind test opens on its scorecard; the report follows.
        var card = store.Current?.Path is { } root ? Scorecard.Make(root) : null;
        var page = card is null ? body : Ui.V(16, card, Pieces.Hairline(), body);
        return Ui.V(0, head, Pieces.Hairline(), Ui.Scroll(page.Margin(24)).Fill(), Pieces.Hairline(), ((Control)foot).Margin(24, 14))
            .Size(Math.Min(760, Math.Max(480, bounds.Width - 40)), Math.Min(740, Math.Max(400, bounds.Height - SheetLayer.BelowTop - 40)));
    }
}
