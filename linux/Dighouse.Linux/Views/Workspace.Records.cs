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
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Dighouse;

/// Each find's record: its pictures, what it probably is, the checks on it, its sources and the decisions made.
public sealed class RecordsView : View
{
    static AppState App => Dighouse.App.State;
    static ProjectStore Store => App.Store;
    /// Tiles whose folded measured rises are open in the list, and finds showing all their evidence or what the maps show.
    static readonly HashSet<string> openTiles = [], openNotes = [];
    static readonly Group[] Groups = Enum.GetValues<Group>();
    bool wide = true;

    public RecordsView()
    {
        SizeChanged += (_, e) =>
        {
            var now = e.NewSize.Width >= 760;
            if (now != wide) { wide = now; Later(); }
        };
    }

    /// The chosen find, or else the first that needs a person, in the order the list shows them.
    static Candidate? Current => Store.Candidate(Store.SelectedCandidate)
        ?? Groups.Select(g => Store.Candidates.FirstOrDefault(c => c.Group == g)).FirstOrDefault(c => c is not null);

    static string First(string text) => text.Length == 0 ? text : char.ToUpper(text[0]) + text[1..];

    /// An error from a model's provider, cut to what a person needs.
    public static string ShortReason(string text)
    {
        var t = text;
        if (t.IndexOf("Provider error ", StringComparison.Ordinal) is >= 0 and var at) t = t[(at + "Provider error ".Length)..];
        if (t.IndexOf(", url", StringComparison.Ordinal) is >= 0 and var end) t = t[..end];
        t = Regex.Replace(t, @"^\d{3}:?\s*", "");
        return (t.Length > 220 ? t[..220] : t).Trim();
    }

    protected override Control Build()
    {
        Watch(Store, nameof(ProjectStore.Candidates), nameof(ProjectStore.SelectedCandidate), nameof(ProjectStore.Current));
        Watch(App, nameof(AppState.SecondLookBusy), nameof(AppState.SecondLookProblem), nameof(AppState.SecondModelID));
        if (Store.Candidates.Count == 0)
        {
            return new EmptyPane("dig.brush", "No finds yet", "When the agent marks something that looks built, its record appears here with its pictures and checks.",
                App.NextStep is { } next ? new PrimaryButton(next.Title, action: () => App.Run(next)) : null);
        }
        var current = Current;
        var parts = new List<Control?>();
        if (!wide && current is not null)
        {
            // In the list's groups and order, so the finds that need a person come first.
            parts.Add(new PillMenu($"{current.Id} {current.Name}", () =>
            {
                var entries = new List<MenuEntry>();
                foreach (var group in Store.IsBlindTest ? [null] : Groups.Cast<Group?>())
                {
                    var finds = Store.Candidates.Where(c => group is null || c.Group == group).ToList();
                    if (finds.Count == 0) continue;
                    if (group is { } g) entries.Add(MenuEntry.Header($"{g.Title()} · {finds.Count}"));
                    entries.AddRange(finds.Select(other => new MenuEntry($"{other.Id} {other.Name}", "mappin", () => Store.SelectedCandidate = other.Id) { Checked = other.Id == current.Id }));
                }
                return entries;
            }, width: 340).Left().Margin(0, 0, 0, 16));
        }
        if (current is not null) parts.Add(Record(current));
        var record = Ui.Scroll(Ui.V(0, parts.ToArray()).Margin(24).MaxWidth(720));
        if (!wide) return record;
        var list = Ui.Scroll(List(current).Margin(8)).Size(width: 256);
        return Ui.H(0, VerticalAlignment.Stretch, list, Pieces.Hairline(vertical: true), record.Fill());
    }

    // MARK: the list

    /// The finds, grouped by what they probably are. A blind test lists them plainly, since it is scored, not decided.
    Control List(Candidate? current)
    {
        var rows = new StackPanel { Spacing = 2 };
        if (Store.IsBlindTest)
        {
            rows.Children.Add(Ui.Text("A blind test. Its finds are scored against the published features, so none needs a decision.", 11.5, color: Dighouse.Theme.Faint, wrap: true).Margin(10, 6));
            foreach (var c in Store.Candidates) rows.Children.Add(ListRow(c, current));
            return rows;
        }
        foreach (var group in Groups)
        {
            var items = Store.Candidates.Where(c => c.Group == group).ToList();
            if (items.Count == 0) continue;
            rows.Children.Add(GroupHeader(group, items.Count));
            if (group is Group.NotAncient or Group.Layer) RoutineRows(rows, items, current);
            else foreach (var c in items) rows.Children.Add(ListRow(c, current));
        }
        return rows;
    }

    static Control GroupHeader(Group group, int count)
    {
        // The title keeps its whole line, so its count always shows; the group's button sits under it.
        Control? button = null;
        if (group.Confirmable())
        {
            button = new PlainButton("Agree in bulk", 11.5, Dighouse.Theme.Tan, () => App.OpenDecide())
                .Tip("Look over their pictures in Decide and agree with them together. Your name and each find's reason go into its record.").Left();
        }
        else if (group == Group.Open && ToolGuide.Workflows.FirstOrDefault(w => w.Id == "decide") is { } flow && App.State(flow).ready)
        {
            button = new PlainButton("Suggest", 11.5, Dighouse.Theme.Tan, () => App.Run(flow))
                .Tip("The agent reads each record and its sources and says what each find probably is, and why.").Left();
        }
        return Ui.V(4, Ui.Text($"{group.Title()} · {count}", 11.5, Ui.Semibold, Dighouse.Theme.Faint, lines: 1), button).Margin(10, 12, 10, 4);
    }

    /// The routine group: finds a model marked, one row each, then the measured rises folded into one row per tile.
    void RoutineRows(StackPanel rows, List<Candidate> items, Candidate? current)
    {
        foreach (var c in items.Where(c => !c.FlaggedBy.StartsWith("measured"))) rows.Children.Add(ListRow(c, current));
        foreach (var tile in items.Where(c => c.FlaggedBy.StartsWith("measured")).GroupBy(c => c.Tile).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var group = tile.ToList();
            if (group.Count == 1) { rows.Children.Add(ListRow(group[0], current)); continue; }
            var open = openTiles.Contains(tile.Key);
            var words = Ui.V(2, Ui.Text($"{group.Count} measured rises", 13, lines: 1), Ui.Text($"Tile {tile.Key.Split('-').Last()}", 11.5, color: Dighouse.Theme.Faint, lines: 1));
            var fold = new RowButton(Ui.H(10, Glyph.Make(open ? "chevron.down" : "chevron.right", 9 * Dighouse.Theme.Scale, medium: true, Dighouse.Theme.Faint).Size(width: 7), words),
                action: () => { if (!openTiles.Remove(tile.Key)) openTiles.Add(tile.Key); Later(); }) { Padding = new Thickness(10, 4, 10, 4) };
            rows.Children.Add(fold.Named($"{group.Count} measured rises, tile {tile.Key.Split('-').Last()}"));
            if (open) foreach (var c in group) rows.Children.Add(ListRow(c, current).Margin(12, 0, 0, 0));
        }
    }

    static Control ListRow(Candidate c, Candidate? current)
    {
        var dot = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5), Background = Dighouse.Theme.Brush(c.StatusColor) };
        var words = Ui.V(2, Ui.Text($"{c.Id} {c.Name}", 13, lines: 1), Ui.Text(c.StatusLabel, 11.5, color: Dighouse.Theme.Faint, lines: 1));
        var row = new RowButton(Ui.H(10, dot, words.Fill()), current?.Id == c.Id, () => Store.SelectedCandidate = c.Id) { Padding = new Thickness(10, 4, 10, 4) };
        return row.Named($"{c.Id} {c.Name}");
    }

    // MARK: one record

    static Control Section(string title, params Control?[] content) => Ui.V(8, [Ui.Text(title, 14, Ui.Semibold), .. content]).Margin(0, 4, 0, 0);

    static TextBlock Words(string text, double size = 13, bool faint = false)
    {
        var block = Ui.Text(text, size, color: faint ? Dighouse.Theme.Faint : Dighouse.Theme.Dim, wrap: true);
        block = Ui.Selectable(block);
        return block;
    }

    Control Record(Candidate c)
    {
        var mono = Ui.Text($"candidates/{c.Id}.md", 11.5, color: Dighouse.Theme.Faint);
        mono.FontFamily = new FontFamily("Cascadia Mono, DejaVu Sans Mono, monospace");
        mono.TextTrimming = TextTrimming.CharacterEllipsis;
        var parts = new List<Control?>
        {
            new FitRow(8, mono, Ui.Spacer(), Glyph.Make("lock", 11.5 * Dighouse.Theme.Scale, color: Dighouse.Theme.Faint), Ui.Text("Location kept on this computer", 11.5, color: Dighouse.Theme.Faint)),
        };
        var decide = Store.IsBlindTest ? null
            : Coach.Ring(new SecondaryButton("Decide", action: () => App.OpenDecide(c.Id)).Tip("Decide this find, then the others that wait for you"), Tutorial.Target.Review);
        // On a line of its own, so a narrow pane wraps it rather than cutting it to "Marke…".
        var marked = $"Marked {c.FlaggedOn}" + (c.FlaggedBy.StartsWith("seen in bulk") || c.FlaggedBy.StartsWith("measured") ? ", " : " by ") + c.FlaggedBy;
        parts.Add(Ui.V(8, Ui.Text($"{c.Id} {c.Name}", 24, Ui.Bold, wrap: true), new FitRow(8, Pieces.Badge(c.StatusLabel, c.StatusColor), Ui.Spacer(), decide), Words(marked, 12.5)));
        var figures = new[] { Figure(c.Relief, "Bare-ground relief"), Figure(c.Section, "Slice through the feature") }.Where(f => f is not null).ToArray();
        if (figures.Length > 0) parts.Add(new CardGrid(figures) { Count = 2 });
        parts.Add(Summary(c));
        if (c.Evidence.Count > 0)
        {
            var evidence = new List<Control?> { Words(c.Evidence[0], 13.5) };
            if (c.Evidence.Count > 1)
            {
                var key = "evidence:" + c.Id;
                var open = openNotes.Contains(key);
                evidence.Add(Fold($"All the evidence ({c.Evidence.Count} notes)", key, open));
                if (open) evidence.Add(Ui.V(8, c.Evidence.Skip(1).Select(line => (Control)Words(line)).ToArray()).Margin(0, 6, 0, 0));
            }
            parts.Add(Section("Evidence", evidence.ToArray()));
        }
        parts.Add(Section("Checks", Checks(c)));
        if (c.Sources.Count > 0)
        {
            parts.Add(Section("Sources", c.Sources.Select(s =>
            {
                var words = Ui.V(2, Ui.Text(s.Title, 13, wrap: true), Ui.Text($"{s.StatusLabel}{(s.Host.Length == 0 ? "" : " · " + s.Host)} · {s.Finding}", 12.5, color: Dighouse.Theme.Dim, lines: 3));
                return (Control)new PlainButton(words, () => Open(s)) { IsEnabled = s.Link.Length > 0, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left }
                    .Tip(s.Link.Length == 0 ? "No address was logged for this source." : "Open it in the Sources tab").Named(s.Title);
            }).ToArray()));
        }
        if (c.Decisions.Count > 0) parts.Add(Section("Decisions", c.Decisions.Select(d => (Control)Words(d, 12.5)).ToArray()));
        if (!Store.IsBlindTest && c.Status is "no_match_in_sources_read" or "reported") parts.Add(Section("What happened next", LeadProgress(c)));
        if (!Store.IsBlindTest && !c.Waiting)
        {
            parts.Add(Section("Change the decision", Ui.H(8, new SecondaryButton("Change it", action: () => App.OpenDecide(c.Id)),
                new SecondaryButton("Show file", action: () => Dighouse.App.Reveal(c.Folder))).Left()));
        }
        return Ui.V(16, parts.ToArray());
    }

    string leadNote = "";
    string? leadProblem;
    bool leadBusy;

    /// A lead after its letter: what the person did and what the office answered, each step dated and named on the record.
    Control LeadProgress(Candidate c)
    {
        var done = c.Progress.Select(p => p.Step).ToHashSet();
        var steps = new List<(string id, string label)>();
        if (!done.Contains("sent")) steps.Add(("sent", "Sent to the office"));
        if (done.Contains("sent") && !done.Contains("answered_known") && !done.Contains("answered_new"))
            steps.AddRange([("answered_known", "They have it on record"), ("answered_new", "They recorded it as new")]);
        if (!done.Contains("visited")) steps.Add(("visited", "Visited"));
        if (c.Progress.Count > 0) steps.Add(("undo", "Take back the last"));

        async Task Record(string step)
        {
            (leadBusy, leadProblem) = (true, null);
            Later();
            try { await App.LeadProgress(c.Id, step, step == "undo" ? "" : leadNote); leadNote = ""; }
            catch (EngineError error) { leadProblem = error.Message; }
            leadBusy = false;
            Later();
        }

        var parts = new List<Control?>();
        if (c.Progress.Count == 0)
            parts.Add(Words("Once the letter goes, mark each step here, so the record keeps the answer. Only the office can say a place is new.", 12.5));
        foreach (var e in c.Progress)
            parts.Add(Words($"{e.Date} · {Candidate.ProgressWords.GetValueOrDefault(e.Step) ?? e.Step}, recorded by {e.By}" + (e.Note.Length == 0 ? "" : $". {e.Note}"), 12.5));
        var note = Pieces.Field("A note, such as who answered (optional)");
        note.Text = leadNote;
        note.TextChanged += (_, _) => leadNote = note.Text;
        parts.Add(note);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var (id, label) in steps) buttons.Children.Add(new SecondaryButton(label, action: () => _ = Record(id)) { IsEnabled = !leadBusy });
        parts.Add(buttons);
        if (leadProblem is not null) parts.Add(Ui.Text(leadProblem, 12, color: Dighouse.Theme.Amber, wrap: true));
        return Ui.V(8, parts.ToArray());
    }

    PlainButton Fold(string title, string key, bool open)
    {
        var words = Ui.Text(title, 12.5, color: Dighouse.Theme.Faint);
        var button = new PlainButton(Ui.H(6, Glyph.Make(open ? "chevron.down" : "chevron.right", 9 * Dighouse.Theme.Scale, medium: true, Dighouse.Theme.Faint), words),
            () => { if (!openNotes.Remove(key)) openNotes.Add(key); Later(); });
        return button.Left().Named(title);
    }

    static Control? Figure(string path, string caption)
    {
        if (Images.Load(path) is not { } picture) return null;
        return Ui.V(4, Images.Whole(picture, 230), Ui.Text(caption, 11.5, color: Dighouse.Theme.Faint));
    }

    /// Open a source in the Sources tab.
    static void Open(Source s)
    {
        if (!Uri.TryCreate(s.Link, UriKind.Absolute, out _)) return;
        App.BrowserUrl = s.Link;
        App.Tab = WorkTab.Sources;
    }

    /// The two sentences a record starts with: what the find probably is, and why, with the one step that settles it.
    static Control? Summary(Candidate c)
    {
        if (Store.IsBlindTest)
            return Pieces.Panel(Words("Part of a blind test. It is scored against the published features when the test ends."), 14, 12);
        if (c.InLayer)
        {
            var why = c.FlaggedBy.StartsWith("seen in bulk")
                ? "A shape the bulk look pointed at, which the agent did not mark on its closer look and the second model did not call built, so it is not put to you. It stays on the map and counts in blind tests."
                : c.SecondSaysBuilt == true
                ? "A measured rise. The second model calls it built, but its shape ranks in the lower half of this project's rises, so it is not put to you."
                : "A measured rise the second model did not call built, so it is not put to you. It stays on the map and counts in blind tests.";
            var raise = new SecondaryButton("Raise it", action: async () =>
            {
                try { await App.RaiseRise(c.Id); } catch (EngineError) { }
                App.OpenDecide(c.Id);
            }).Tip("Put it with the finds you decide, and open it in Decide").Left().Margin(0, 4, 0, 0);
            return Pieces.Panel(Ui.V(6, Ui.Text("Kept on the map", 15, Ui.Semibold), Words(why), raise), 14, 12);
        }
        if (!c.Waiting) return null;
        var lines = new List<Control?>();
        if (c.Likely is { } likely && Candidate.Labels.GetValueOrDefault(likely.Status) is { } label)
        {
            lines.Add(Ui.Text($"Probably {label.ToLowerInvariant()}", 15, Ui.Semibold, wrap: true));
            var reason = Words(likely.Reason);
            reason.MaxLines = 5;
            lines.Add(reason);
            lines.Add(Ui.Text($"Suggested by {likely.By}. Look at the pictures, then agree or decide yourself.", 12, color: Dighouse.Theme.Faint, wrap: true));
            lines.Add(new PrimaryButton("Decide", action: () => App.OpenDecide(c.Id)).Left().Margin(0, 4, 0, 0));
        }
        else
        {
            lines.Add(Ui.Text("No suggestion yet", 15, Ui.Semibold));
            lines.Add(Words("The agent reads the record and its sources, then says what the find probably is and why."));
            if (ToolGuide.Workflows.FirstOrDefault(w => w.Id == "decide") is { } flow && App.State(flow).ready)
                lines.Add(new PrimaryButton("Suggest decisions", action: () => App.Run(flow)).Left().Margin(0, 4, 0, 0));
        }
        return Ui.Box(Ui.V(6, lines.ToArray()), Dighouse.Theme.Brush("tan", 0.08), 12, new Thickness(14), Dighouse.Theme.Brush("tan", 0.25));
    }

    /// One check on a record: whether it passed, what it found, and the action that runs it.
    static Control CheckRow(bool? done, string title, string detail, Control? action = null)
    {
        var mark = Glyph.Make(done == true ? "checkmark.circle.fill" : done == false ? "exclamationmark.circle.fill" : "circle", 16 * Dighouse.Theme.Scale,
                              color: done == true ? Dighouse.Theme.Green : done == false ? Dighouse.Theme.Amber : Dighouse.Theme.Faint).Size(width: 20).Top().Margin(0, 1, 0, 0);
        var words = Ui.V(4, Ui.Text(title, 13.5, Ui.Medium), Words(detail, 12.5), action is Control a ? a.Left().Margin(0, 8, 0, 0) : null).Fill();
        return Ui.H(12, VerticalAlignment.Top, mark, words).Margin(14);
    }

    /// What a second opinion is worth, from testing the reviewers on known ground: a "no" was right nine times in ten,
    /// a "yes" only four in ten, since they call much plain or modern ground built.
    public static string SecondMeaning(bool agrees) =>
        agrees ? "A yes is a weak check: on known ground these models also said yes to much that was not built."
               : "A no counts: on known ground these models were right nine times in ten when they said no.";

    /// What the open-maps check means for a person, in one or two sentences.
    public static string MapMeaning(JsonObject modern)
    {
        var summary = modern.Str("summary") ?? "";
        var known = "";
        const string marker = "historic places mapped within 2 km:";
        if (summary.IndexOf(marker, StringComparison.Ordinal) is >= 0 and var at)
        {
            var names = summary[(at + marker.Length)..].Trim(' ', '\n', '\r', '\t', '.');
            if (names.Length > 0) known = $" Known places mapped within 2 km: {names}.";
        }
        return (modern.Bool("likely_modern") == true ? "Roads or buildings are on or beside it, so it may be modern. The slice and the sources settle it." : "Nothing modern is mapped on it.") + known;
    }

    Control Checks(Candidate c)
    {
        var (cut, look, modern) = (c.Checks.Obj("section"), c.Checks.Obj("second_look"), c.Checks.Obj("modern"));
        var read = c.Sources.Count(s => s.Status == "read");
        var unread = c.Sources.Count(s => s.Status == "could_not_open");
        var rows = new List<Control?>();
        void Add(Control row) { if (rows.Count > 0) rows.Add(Pieces.Hairline()); rows.Add(row); }

        string ground;
        if (cut is null) ground = "A slice, straight down through the laser points, shows whether the shape is ground or treetops.";
        else
        {
            var height = First(Candidate.HeightWords(c.Checks));
            ground = cut.Bool("in_ground") != true ? $"{height}. The slice shows no clear rise in the ground, so it may be trees, a gap in the data, or nothing."
                : cut.Bool("from_ground_model_only") == true ? $"{height}, measured on a ready-made ground model. That shows the shape but has no treetops to compare."
                : $"{height}. {cut.At("ground_returns_within_5m_of_peak")?.ToString() ?? "?"} laser points reached the ground at its top, so it is a shape in the ground, not trees.";
        }
        Add(CheckRow(cut.Bool("in_ground"), "In the ground", ground, new SecondaryButton(cut is null ? "Cut a slice" : "Cut again",
            action: () => App.Ask($"Cut a slice through {c.Id}, starting and ending on the ground around it, and file it on its record."))));

        var second = App.SecondLookProblem.GetValueOrDefault(c.Id) is { } problem
            ? "The second opinion did not run: " + ShortReason(problem) + " Choose another model in Settings, Account and models."
            : look is not null ? $"{look.Str("model") ?? ""}: {look.Str("note") ?? ""} " + SecondMeaning(look.Bool("agrees") == true)
            : c.Checks.Obj("second_look_tried") is { } tried ? $"{tried.Str("model") ?? "The second model"} could not answer: {tried.Str("reason") ?? ""}. Choose another in Settings, Account and models."
            : "A different model looks at the tile without seeing the first opinion.";
        Add(CheckRow(look.Bool("agrees"), "Second opinion", second, Ui.H(6, App.SecondLookBusy == c.Id ? new DigIndicator() : null,
            ModelPicker.Pill(App.SecondModelName, App.OpinionChoices, App.SecondModelID, m => App.SecondModelID = m.Id),
            new SecondaryButton("Ask", action: () => App.SecondLook(c)) { IsEnabled = App.SecondLookBusy is null && App.SecondOpinionModels.Count > 0 })));

        var maps = new List<Control?>();
        if (modern.Str("summary") is { Length: > 0 } shows)
        {
            var key = "maps:" + c.Id;
            var open = openNotes.Contains(key);
            maps.Add(Fold("What the maps show", key, open));
            if (open) maps.Add(Words(First(shows), 12));
        }
        maps.Add(new SecondaryButton(modern is null ? "Check" : "Check again", action: () => App.Ask($"Check open maps for modern features near {c.Id} and tell me what they show.")).Left());
        Add(CheckRow(modern is null ? null : modern.Bool("likely_modern") != true, "Open maps", modern is null ? "Roads, buildings and sites already mapped nearby." : MapMeaning(modern), Ui.V(6, maps.ToArray())));

        if (c.Checks.Obj("old_maps") is { } old && old.Str("finding") is { } finding)
        {
            var explains = old.Bool("explains") == true;
            Add(CheckRow(!explains, "Old maps", (explains ? "Explained by old maps: " : "Old maps show nothing here that explains it. ") + finding));
        }
        if (c.Checks.Obj("shape") is { } shape && shape.At("rise_m") is not null)
        {
            var hints = shape.Strs("hints");
            Add(CheckRow(hints is ["a coherent, round rise"], "Shape",
                $"Rises {shape.At("rise_m")} m above the ground around it, {shape.At("width_ew_m")?.ToString() ?? "?"} by {shape.At("width_ns_m")?.ToString() ?? "?"} m: " + string.Join("; ", hints) + ". This ranks finds; it rules none out."));
        }
        // What the open records hold here, and which were read: a register where one is open, the open lists elsewhere.
        if (c.Checks.Obj("records") is { } records && records.Str("summary") is { } recorded)
        {
            var near = records.Objs("near").ToList();
            var link = near.FirstOrDefault().Str("record");
            Add(CheckRow(near.Count == 0, near.Count == 0 ? "Not on the records read" : "On record", First(recorded),
                link is not null && link.StartsWith("http") ? new SecondaryButton("Open the record", action: () => Dighouse.App.OpenPage(link)) : null));
        }
        var first = c.Sources.FirstOrDefault(s => s.Status == "could_not_open" && s.Link.Length > 0);
        Add(CheckRow(c.Sources.Count == 0 ? null : read > 0 && unread == 0, "What is published",
            c.Sources.Count == 0 ? "Books, papers and site records, each logged as read or not opened."
                : unread == 0 ? $"{read} read. Each says what it shows about this find, below."
                : $"{read} read. {unread} would not open for the agent. Publishers often let a person in: open {(unread == 1 ? "it" : "them")} yourself, then press Give this page to the agent.",
            Ui.H(8, first is null ? null : new PrimaryButton(unread == 1 ? "Open the page" : "Open the first page", action: () => Open(first)),
                new SecondaryButton(c.Sources.Count == 0 ? "Search" : "Search again",
                    action: () => App.Ask($"Search the literature for {c.Id}, starting with studies of this dataset. Read what you find and log every source on its record.")))));
        return Pieces.Panel(Ui.V(0, rows.ToArray()));
    }
}
