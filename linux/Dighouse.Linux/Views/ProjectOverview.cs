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

/// What a project shows before a chat is opened: its question, how far the search has got, what the last run
/// found, and the next step explained for someone new to archaeology.
public sealed class ProjectOverview : View
{
    static AppState App => Dighouse.App.State;
    static ProjectStore Store => App.Store;
    bool wide = true;
    bool roomy = true;

    sealed record Stage(string Id, string Icon, string Title, string Plain, bool Done, string Detail);

    /// The card at the top of a project: what happens next, what comes after it, and the button that does it.
    /// Other is a smaller choice beside the main button, such as doing one step alone.
    sealed record Next(string Title, string What, string After, string Icon, string Label, Action Action,
                       (string label, string help, Action action)? Other = null, Tutorial.Target? Coach = null);

    public ProjectOverview()
    {
        SizeChanged += (_, e) =>
        {
            var now = e.NewSize.Width >= 480;
            if (now != wide) { wide = now; Later(); }
            // What was found's title and its two buttons need more room than a row of the rest.
            var room = e.NewSize.Width >= 640;
            if (room != roomy) { roomy = room; Later(); }
        };
    }

    static string Read(string file)
    {
        try { return File.ReadAllText(file); } catch (IOException) { return ""; }
    }

    static string Question
    {
        get
        {
            if (Store.Current?.Path is not { } root) return "";
            var text = Read(System.IO.Path.Combine(root, "PROJECT.md"));
            var at = text.IndexOf("## Question", StringComparison.Ordinal);
            if (at < 0) return "";
            // The first line under the heading, unless the section is empty and the next heading comes first.
            var line = text[(at + "## Question".Length)..].Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
            return line.StartsWith('#') ? "" : line;
        }
    }

    /// What a search here can do, worked out by the tools when the area was set: find and check, find only, or nothing yet.
    static (string kind, string words)? Shade
    {
        get
        {
            if (Store.Current?.Path is not { } root) return null;
            var info = Json.ParseObject(Read(System.IO.Path.Combine(root, "private", "state", "project.json")));
            return info.Str("shade") is { } kind && info.Str("shade_words") is { } words ? (kind, words) : null;
        }
    }

    /// The newest run summary's first lines.
    static (string date, string text)? LastRun
    {
        get
        {
            if (Store.Current?.Path is not { } root || !Directory.Exists(System.IO.Path.Combine(root, "notes"))) return null;
            var newest = Directory.GetFiles(System.IO.Path.Combine(root, "notes"), "*-run-*.md").Select(f => System.IO.Path.GetFileName(f)!).Order(StringComparer.Ordinal).LastOrDefault();
            if (newest is null) return null;
            var lines = Read(System.IO.Path.Combine(root, "notes", newest)).Split('\n').Select(l => l.TrimEnd('\r')).Where(l => !l.StartsWith('#') && l.Trim().Length > 0);
            // A short excerpt, so Markdown marks are taken out rather than drawn: bold, code and list bullets.
            var body = string.Join(" ", lines.Take(4).Select(l => l.StartsWith("- ") ? l[2..] : l)).Replace("**", "").Replace("`", "");
            // "2026-11-13-run-1430.md" reads "2026-11-13 at 14:30".
            var parts = newest.Replace(".md", "").Split("-run-");
            var time = parts.Length > 1 && parts[1].Length == 4 ? parts[1][..2] + ":" + parts[1][2..] : parts.Length > 1 ? parts[1] : "";
            return (parts[0] + (time.Length == 0 ? "" : " at " + time), body.Length > 520 ? body[..520] + "…" : body);
        }
    }

    static List<Stage> Stages()
    {
        var (s, all, t) = (Store.Status, Store.Candidates, Store.Tally);
        var decided = all.Count - t.Open;
        // A shared project: its ground was fetched and looked at on the PC it came from.
        var before = Store.Terrains.Count == 0 ? Store.ScreenedBefore : null;
        var finds = $"{all.Count} find{(all.Count == 1 ? "" : "s")}";
        const string none = "No finds yet";
        return
        [
            new("terrain", "dig.mound", "Bare ground", "The laser scans, with the trees taken away.", Store.Terrains.Count > 0 || before is not null,
                before is not null ? "Done on the other computer" : Store.Terrains.Count == 0 ? "Not yet" : (Store.AreaCount > 1 ? $"{Store.AreaCount} areas, " : "") + $"{s.Tiles} tile{(s.Tiles == 1 ? "" : "s")}"),
            new("screen", "dig.grid", "A first look", "The agent looks at every tile for shapes people built.", (s.Tiles > 0 && s.Unscreened == 0) || before is not null,
                before is { } b ? $"{b} tile{(b == 1 ? "" : "s")} on the other computer, {finds}" : s.Tiles == 0 ? "Waiting for the ground" : $"{s.Screened} of {s.Readable} tiles, {finds}"),
            new("check", "dig.layers", "Checks", "Is each find in the ground, and is it a road or a building?", all.Count > 0 && t.Checked == all.Count, all.Count == 0 ? none : $"{t.Checked} of {all.Count} checked"),
            new("second", "person.2", "Second opinion", "A different AI model looks at each find on its own.", all.Count > 0 && t.Seconded == all.Count, all.Count == 0 ? none : $"{t.Seconded} of {all.Count}"),
            new("prior", "dig.sieve", "What is published", "Books, papers and site records searched for each find.", all.Count > 0 && t.Sourced == all.Count, all.Count == 0 ? none : $"{t.Sourced} of {all.Count} searched"),
            new("decide", "dig.brush", "Your decisions", "You decide what each find is.", all.Count > 0 && decided == all.Count - Store.OnMap,
                all.Count == 0 ? none : $"{decided} of {all.Count - Store.OnMap} decided" + (Store.OnMap > 0 ? $", {Store.OnMap} on the map" : "")),
        ];
    }

    /// What one step of a search does, in words a newcomer has, and what is left after it.
    public static (string title, string what, string after) Step(string id, int tiles, int finds)
    {
        var f = $"{finds} find{(finds == 1 ? "" : "s")}";
        return id switch
        {
            "terrain" => ("get the ground", "The agent downloads the open laser scans for this area and takes the trees away, leaving the bare ground.",
                          "After that it looks at the ground, checks what it marks and reports back. About 5 to 15 minutes in all."),
            "screen" => ($"look at {tiles} tile{(tiles == 1 ? "" : "s")}", "The ground is cut into squares called tiles. The agent looks at each one and marks any shape that looks built.",
                         "After that it checks each find and reports back. About 5 to 15 minutes in all."),
            "check" => ($"check {f}", "The agent cuts a slice, straight down through the laser points, to see if each find is in the ground or only in the treetops. It also looks on open maps for roads and buildings.",
                        "After that: a second opinion, what is published, and a report. About 5 minutes in all."),
            "second" => ("get a second opinion", "A different AI model looks at each find without seeing the first opinion. Two that agree are harder to fool.",
                         "After that: what is published, and a report. A few minutes."),
            "prior" => ("see what is published", "The agent searches books, papers and site records for each find. Most turn out to be known already, and that is a result too.",
                        "After that: a report, and the decisions are yours. A few minutes."),
            _ => ("get the agent's suggestions", "The agent reads each find's record and suggests what it is, with a reason you can check.", "After that the decisions are yours. A minute or two."),
        };
    }

    static void ReportOrRecord()
    {
        if (App.LatestReport is { } report) App.ReportShown = report; else App.ShowNotes("record");
    }

    static Next? NextCard()
    {
        var all = Store.Candidates;
        var open = all.Where(c => c.Status is "flagged" or "ground_confirmed").ToList();
        var finds = $"{open.Count} find{(open.Count == 1 ? "" : "s")}";
        var whole = ToolGuide.Workflows.FirstOrDefault(w => w.Id == "full");
        // A scored blind test is finished: it shows its score, and asks for no second opinion or decision.
        if (Store.IsBlindTest && Store.Current?.Path is { } root && Json.ParseObject(Read(System.IO.Path.Combine(root, "private", "state", "score.json"))) is { } score)
        {
            var site = score.Obj("key").Str("name") ?? score.Str("site") ?? "a known site";
            return new($"Blind test scored: {score.Int("found") ?? 0} of {score.Int("known") ?? 0} found",
                $"It was {site}. Each find is scored against the published features, so none waits for your decision.",
                "The scorecard shows what was missed, where it was lost, and what was found that the key does not list.", "dig.grid", "See the scorecard", ReportOrRecord,
                ("Test another site", "Pick another known site to test on.", () => App.TestPicking = true));
        }
        // A project someone shared: the ground was looked at on their PC, and what is left needs no download.
        if (Store.Terrains.Count == 0 && Store.ScreenedBefore is { } before)
        {
            return new("Pick up where it was left", "This project was shared with you. The agent reads its research record, tells you what was done, and does what is left.",
                $"{before} tile{(before == 1 ? " was" : "s were")} looked at on the other computer. Nothing needs downloading.", "dig.layers", "Carry on",
                () => App.Ask(ToolGuide.CarryOn.Prompt, ToolGuide.CarryOn.Title));
        }
        var suggested = open.Count > 0 && open.All(c => c.Likely is not null);
        var decide = new Next($"Your turn{(App.FirstName.Length == 0 ? "" : ", " + App.FirstName)}: {(Store.DecideWords.Length == 0 ? $"decide {finds}" : Store.DecideWords)}",
            suggested ? "The agent checked each find and suggests what it is, with its reason. Look at the pictures, then agree or change it." : "Look at each find and decide what it is.",
            $"About {Store.DecideMinutes} minute{(Store.DecideMinutes == 1 ? "" : "s")}. Nothing is final until you decide." + (Store.OnMap > 0 ? $" {Store.OnMap} find{(Store.OnMap == 1 ? " stays" : "s stay")} on the map." : ""),
            "dig.brush", "Decide", () => App.OpenDecide(),
            Store.NeedsYou.Count > AppState.ShortSession
                ? ($"The strongest {AppState.ShortSession}", $"Decide only the {AppState.ShortSession} finds most checks agree on, then stop.", () => App.OpenDecide(limit: AppState.ShortSession)) : null);
        // The second model refuses: asking again would fail the same way, so the card says why and offers the way out.
        if (App.RefusedSecondModel is { } refusal && App.SecondOpinionModels.Count == 0 && open.Any(c => c.Checks.At("second_look") is null) && App.Chat.Live.Count == 0
            && (App.NextStep is null || App.NextStep.Id == "decide"))
        {
            return new("The second model is refused", $"{App.SecondModelName} answered the last request with: {AppState.ShortReason(refusal)}",
                "Choose a model from a different maker in Settings, then ask again. Or decide without a second opinion.", "person.2", "Choose another model",
                () => { App.SettingsSection = SettingsSection.Account; App.Show(Route.Settings); }, (decide.Label, "Go to the review without a second opinion.", decide.Action));
        }
        if (App.NextStep is { } flow)
        {
            var unchecked_ = open.Count(c => c.Checks.At("section") is null || c.Checks.At("modern") is null);
            var words = Step(flow.Id, Store.Status.Unscreened, unchecked_);
            if (flow.Id == "second")
            {
                // The second opinion is asked by Dighouse itself, of another model, so the whole search is not the way to get it.
                return new($"Next: {words.title}", words.what, suggested ? "After that the decisions are yours. About a minute a find." : words.after, flow.Icon, flow.Title,
                    () => App.Run(flow), suggested ? (decide.Label, "Go to the review without a second opinion.", decide.Action) : null);
            }
            if (flow.Id == "decide")
            {
                // Only the suggestions are left, so the step itself is the main button, and going straight to the review is the other.
                return new($"Next: {words.title}", words.what, words.after, flow.Icon, flow.Title, () => App.Run(flow), (decide.Label, "Go to the review without the agent's suggestions.", decide.Action));
            }
            // In the tutorial the steps are taken one at a time. Otherwise the agent carries the search to its end,
            // and doing one step alone is the smaller choice.
            if (App.TutorialStep is null && whole is not null && App.State(whole).ready)
            {
                var first = Store.Terrains.Count == 0;
                return new(first ? "Start the search" : $"Next: {words.title}",
                    first ? "The agent downloads the open laser scans for this area, takes the trees away, and looks over the bare ground for shapes people built." : words.what,
                    first ? "You get a short report and the finds to decide. About 5 to 15 minutes for a small area." : words.after,
                    first ? whole.Icon : flow.Icon, whole.Title, () => App.Run(whole), ($"Only {words.title}", "Do this one step and stop.", () => App.Run(flow)));
            }
            return new($"Next: {words.title}", words.what, "", flow.Icon, flow.Title, () => App.Run(flow),
                Coach: flow.Id == "terrain" && App.Layout != PaneLayout.Workspace ? Tutorial.Target.GetTerrain : flow.Id == "screen" ? Tutorial.Target.Screen : null);
        }
        if (Store.NeedsYou.Count > 0 || Store.ToAgree.Count > 0) return decide;
        if (Store.Status.Tiles == 0 || App.Chat.Live.Count > 0 || App.Chat.Goals.Count > 0) return null;
        (string label, string help, Action action) widen = ("Widen the search", "Fetch the ground around this area and look at it too.", () => App.Ask(ToolGuide.Widen, "Widen the search"));
        if (all.Count == 0)
        {
            return new("Nothing here looked built", "The agent looked at every tile and marked nothing. That is a result too: it saves the next person the same search.",
                "", "dig.grid", widen.label, widen.action);
        }
        return new("This search is finished",
            "Every find put to you is decided" + (Store.OnMap > 0 ? $", and {Store.OnMap} find{(Store.OnMap == 1 ? " stays" : "s stay")} on the map" : "") + ". The report says what was found, and the research record keeps the detail.",
            "", "dig.trowel", App.LatestReport is null ? "Research record" : "Read the report", ReportOrRecord, widen);
    }

    protected override Control Build()
    {
        Watch(Store, nameof(ProjectStore.Current), nameof(ProjectStore.Status), nameof(ProjectStore.Candidates), nameof(ProjectStore.Tiles), nameof(ProjectStore.Terrains), nameof(ProjectStore.ScreenedBefore), nameof(ProjectStore.SpendStamp));
        Watch(App, nameof(AppState.SpendCap), nameof(AppState.Layout), nameof(AppState.SecondLookBusy), nameof(AppState.SecondModelRefusal), nameof(AppState.TutorialOn), nameof(AppState.TutorialReached), nameof(AppState.UserName));
        Watch(App.Chat, nameof(ChatModel.Live), nameof(ChatModel.Goals));
        var parts = new List<Control?>();
        if (Store.Current is { } project && Json.ParseObject(Read(System.IO.Path.Combine(project.Path, "private", "state", "spend.json"))) is { } spend && spend.Int("calls") is > 0)
        {
            var usd = spend.Num("usd") ?? 0;
            int cap = App.SpendCap, calls = spend.Int("calls") ?? 0;
            string total = "$" + usd.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + (cap > 0 ? $" of ${cap} limit" : "");
            parts.Add(SettingsPage.Row(cap > 0 && usd >= cap ? $"API spend cap reached ({total} · {calls} calls)" : $"API spend: {total} · {calls} call{(calls == 1 ? "" : "s")}", "",
                new SecondaryButton("Raise limit", action: () => { App.SettingsSection = SettingsSection.Account; App.Show(Route.Settings); })));
        }
        var head = new List<Control?> { Ui.Text(Store.Current?.Name ?? "", 26, Ui.Bold, wrap: true) };
        if (Question is { Length: > 0 } question) head.Add(Ui.Text(question, 15, color: Dighouse.Theme.Brush("text", 0.8), wrap: true));
        if (Shade is var (kind, shadeWords))
        {
            var color = kind == "find_and_check" ? Dighouse.Theme.Green : Dighouse.Theme.Dim;
            head.Add(Ui.H(6, VerticalAlignment.Top, Glyph.Make(kind == "find_and_check" ? "checkmark.seal" : kind == "find" ? "eye" : "exclamationmark.triangle", 12.5 * Dighouse.Theme.Scale, color: color),
                Ui.Text(shadeWords, 12.5, color: color, wrap: true).Fill())
                .Tip("Where a site register is open, each find is checked against it. Elsewhere the open lists hold only part of what is known, so a find cannot be called unrecorded."));
        }
        parts.Add(Ui.V(6, head.ToArray()));
        parts.Add(new WherePanel());

        if (NextCard() is { } next)
        {
            var words = Ui.H(14, VerticalAlignment.Top, Pieces.IconTile(next.Icon, 38), Ui.V(4, Ui.Text(next.Title, 16, Ui.Semibold, wrap: true),
                Ui.Text(next.What, 13.5, color: Dighouse.Theme.Brush("text", 0.86), wrap: true), next.After.Length > 0 ? Ui.Text(next.After, 12.5, color: Dighouse.Theme.Faint, wrap: true) : null).Fill());
            Control main = new PrimaryButton(next.Label, action: next.Action);
            if (next.Coach is { } target) main = Coach.Ring(main, target);
            var other = next.Other is var (label, help, action) ? new SecondaryButton(label, action: action).Tip(help) : null;
            // Side by side under the words where there is room, one above the other in a narrow chat.
            Control buttons = wide ? Ui.H(8, main, other).Left().Margin(52, 0, 0, 0) : Ui.V(8, HorizontalAlignment.Left, main, other);   // aligns under an icon
            parts.Add(Ui.Box(Ui.V(14, words, buttons), Dighouse.Theme.Brush("tan", 0.08), 14, new Thickness(16), Dighouse.Theme.Brush("tan", 0.3)));
        }
        if (Store.Candidates.Count > 0) parts.Add(FoundStrip(roomy));
        parts.Add(new ProjectChats());

        var rows = new List<Control?>();
        foreach (var (stage, i) in Stages().Select((stage, i) => (stage, i)))
        {
            if (i > 0) rows.Add(Pieces.Hairline());
            // Each stage has its own drawing; a finished one is in colour with a tick at the end of its row.
            var mark = Ui.Box(Glyph.Make(stage.Icon, 15 * Dighouse.Theme.Scale, color: stage.Done ? Dighouse.Theme.Tan : Dighouse.Theme.Faint).Centre().Middle(), Dighouse.Theme.Ink(stage.Done ? 0.07 : 0.03), 8).Size(30, 30);
            var detail = Ui.Text(stage.Detail, 12.5, color: Dighouse.Theme.Dim, wrap: true).MaxWidth(120);
            detail.TextAlignment = TextAlignment.Right;
            var tick = Glyph.Make("checkmark", 11 * Dighouse.Theme.Scale, medium: true, Dighouse.Theme.Green);
            tick.Opacity = stage.Done ? 1 : 0;
            rows.Add(Ui.H(12, mark, Ui.V(1, Ui.Text(stage.Title, 13.5, Ui.Medium), Ui.Text(stage.Plain, 12, color: Dighouse.Theme.Faint, wrap: true)).Fill(), detail, tick.Named(stage.Done ? "Done" : "Not done yet")).Margin(14, 10));
        }
        parts.Add(Ui.V(8, Ui.Text("The search so far", 14, Ui.Semibold), Pieces.Panel(Ui.V(0, rows.ToArray())),
            Ui.H(12, App.LatestReport is { } report ? new SecondaryButton("Search report", "dig.trowel", action: () => App.ReportShown = report).Tip("The short report of what the last whole search found.") : null,
                new SecondaryButton("Research record", "book.closed", action: () => App.ShowNotes("record")).Tip("Everything looked at, read and decided in this project.")).Left().Margin(0, 4, 0, 0)));

        if (LastRun is var (date, text))
        {
            parts.Add(Ui.V(6, Ui.Text($"The last run, {date}", 14, Ui.Semibold), Ui.Text(text, 13, color: Dighouse.Theme.Dim, wrap: true),
                new SecondaryButton("Read the run summaries", action: () => App.ShowNotes("runs")).Left()));
        }
        if (Store.Current?.Path is { } folder) parts.Add(Folder(folder));
        parts.Add(Ui.Text("Or ask the agent anything about this project, below. Type / for commands.", 12.5, color: Dighouse.Theme.Faint, wrap: true));
        return Ui.Scroll(Ui.V(20, parts.ToArray()).Margin(24).MaxWidth(640));
    }

    /// The project's folder: what each of its documents holds, with live counts, then its history and publishing it.
    Control Folder(string root)
    {
        static int Files(string folder, string pattern) => Directory.Exists(folder) ? Directory.GetFiles(folder, pattern).Length : 0;
        static string Count(int c, string one, string many) => c == 0 ? "none yet" : $"{c} {(c == 1 ? one : many)}";
        var record = ProjectStore.Modified(System.IO.Path.Combine(root, "RESEARCH.md"));
        var age = record is { } at ? DateTimeOffset.Now - DateTimeOffset.FromUnixTimeMilliseconds((long)(at * 1000)) : (TimeSpan?)null;
        // A file written a moment ago can carry a time a little ahead of the clock; it reads "just now", never "in 0 seconds".
        var updated = age is not { } ago ? "not written yet" : ago.TotalSeconds < 60 ? "updated just now"
            : ago.TotalMinutes < 60 ? $"updated {(int)ago.TotalMinutes} minute{((int)ago.TotalMinutes == 1 ? "" : "s")} ago"
            : ago.TotalHours < 24 ? $"updated {(int)ago.TotalHours} hour{((int)ago.TotalHours == 1 ? "" : "s")} ago"
            : $"updated {(int)ago.TotalDays} day{((int)ago.TotalDays == 1 ? "" : "s")} ago";
        (string name, string what, string detail, Action open)[] docs =
        [
            ("PROJECT.md", "The question, why this area, and how the folder is kept", "", () => App.ShowNotes("method", "PROJECT.md")),
            ("METHODOLOGY.md", "How searches are done here. The agent follows it", "", () => App.ShowNotes("method", "METHODOLOGY.md")),
            ("RESEARCH.md", "Everything looked at, read and decided, and what is left", updated, () => App.ShowNotes("record")),
            ("candidates/", "A page for each find, with its pictures, checks and decision", Count(Store.Candidates.Count, "find", "finds"), () => App.ShowRecords()),
            ("notes/", "A summary of each run, and a dated log of every step", Count(Files(System.IO.Path.Combine(root, "notes"), "*-run-*.md"), "run", "runs"), () => App.ShowNotes("runs")),
            ("sources/", "Every source, read or could not be opened", Count(Store.AllSources.Count, "source", "sources"),
                () => { App.Tab = WorkTab.Sources; App.Route = Route.Chat; if (App.Layout == PaneLayout.Chat) App.Layout = PaneLayout.Split; }),
            ("reports/", "The search report, and drafts only you send", Count(Files(System.IO.Path.Combine(root, "reports"), "*.md"), "report", "reports"),
                () => { if (App.LatestReport is { } report) App.ReportShown = report; else App.ShowNotes("log"); }),
        ];
        var rows = new List<Control?>();
        foreach (var (doc, i) in docs.Select((doc, i) => (doc, i)))
        {
            if (i > 0) rows.Add(Pieces.Hairline());
            var name = Ui.Text(doc.name, 12.5, Ui.Medium);
            name.FontFamily = new FontFamily("Cascadia Mono, DejaVu Sans Mono, monospace");
            var what = Ui.Text(doc.what, 12.5, color: Dighouse.Theme.Dim, wrap: true);
            var detail = Ui.Text(doc.detail, 12, color: Dighouse.Theme.Faint);
            // Name, what it holds and its count in a row; in a narrow chat the name sits above the rest.
            Control face = wide ? Ui.H(12, name.Size(width: 128), what.Fill(), detail) : Ui.V(2, Ui.H(8, name, Ui.Spacer(8), detail), what);
            rows.Add(new RowButton(face, action: doc.open) { Padding = new Thickness(14, 8, 14, 8) }.Tip($"Open {doc.name} in the workspace").Named(doc.name));
        }
        return Ui.V(8, Ui.Text("The project folder", 14, Ui.Semibold),
            Ui.Text($"Everything this project does is written here, at {Paths.Short(root)}, with its own history. Anyone, person or agent, can open the folder and carry on.", 12.5, color: Dighouse.Theme.Faint, wrap: true),
            Pieces.Panel(Ui.V(0, rows.ToArray())),
            new FolderFoot(root));
    }

    /// What the search found, best first: the finds waiting for a person, then the strongest of the rest, each with its
    /// picture and where it stands. A press opens it in Decide, or its record once it is decided or kept on the map.
    /// What was found: its counts, the buttons, and the strongest finds' pictures. In a narrow column the buttons go
    /// under the counts, so the title is never cut.
    static Control FoundStrip(bool roomy)
    {
        var all = Store.Candidates;
        var needs = Store.NeedsYou;
        var waiting = needs.Select(c => c.Id).ToHashSet();
        var best = Store.Strongest(4, first: waiting);
        var decided = all.Count(c => !c.Waiting);
        var counts = new[] { $"{needs.Count} need{(needs.Count == 1 ? "s" : "")} you", $"{Store.ToAgree.Count} to agree with", $"{Store.OnMap} kept on the map", $"{decided} decided" }.Where(p => !p.StartsWith("0 ")).ToList();
        var n = Math.Min(AppState.ShortSession, needs.Count);
        var words = Ui.V(2, Ui.Text("What was found", 14, Ui.Semibold),
            Ui.Text($"{all.Count} find{(all.Count == 1 ? "" : "s")}" + (counts.Count == 0 ? "" : ": " + string.Join(", ", counts)) + ". The strongest first.", 12.5, color: Dighouse.Theme.Dim, wrap: true));
        Control?[] buttons =
        [
            needs.Count > 0 ? new SecondaryButton($"Decide the strongest {n}", "dig.brush", action: () => App.OpenDecide(limit: AppState.ShortSession))
                .Tip($"The {n} finds most checks agree on, one at a time, then stop. Ten minutes or so.") : null,
            new SecondaryButton("On the map", "map", action: () => { App.Tab = WorkTab.Map; App.Route = Route.Chat; if (App.Layout == PaneLayout.Chat) App.Layout = PaneLayout.Split; })
                .Tip("Every find on the map of the project."),
        ];
        var head = roomy ? Ui.H(8, VerticalAlignment.Top, [words.Fill(), .. buttons]) : Ui.V(8, words, new Flow(buttons) { Gap = 8 });
        var cards = best.Select(c => (Control)Card(c, waiting.Contains(c.Id))).ToArray();
        return Ui.V(10, head, new CardGrid(cards) { Least = 128 * Dighouse.Theme.Scale, Gap = 10 });
    }

    static Control Card(Candidate c, bool waiting)
    {
        Control picture = Images.Load(c.Relief) is { } source ? Images.Around(source, c.X, c.Y, Store.CloseSide(c), 9)
            : Ui.Box(Glyph.Make("dig.mound", 18, color: Dighouse.Theme.Faint).Centre().Middle(), Dighouse.Theme.Ink(0.06), 9);
        var rank = Ui.Box(Ui.Text(c.Rank, 11, Ui.Bold, Dighouse.Theme.Black()).Centre().Middle(), c.Rank == "A" ? Dighouse.Theme.Green : c.Rank == "B" ? Dighouse.Theme.Tan : Dighouse.Theme.Ink(0.5), 10).Size(20, 20).Left().Top().Margin(6)
            .Tip(c.Rank == "A" ? "The shape, the agent's eye and the second opinion all say built." : c.Rank == "B" ? "Two of the three checks say built." : "One check or none says built.");
        // In a project of several areas, each find says which one it is in.
        var area = Store.AreaCount > 1 ? Store.Terrains.FirstOrDefault(g => Store.Tiles.FirstOrDefault(t => t.Id == c.Tile)?.Terrain == g.Id)?.Area : null;
        var words = Ui.V(1, Ui.H(6, Ui.Text(c.Id, 12.5, Ui.Semibold), area is null ? null : Ui.Text(area, 11.5, color: Dighouse.Theme.Faint, lines: 1)).Left(),
            Ui.Text(c.Name, 12, color: Dighouse.Theme.Dim, lines: 1).Tip(c.Name),
            Ui.Text(waiting ? "Needs you" : c.InLayer ? "Kept on the map" : c.StatusLabel, 12, color: waiting ? Dighouse.Theme.Accent : Dighouse.Theme.Dim, lines: 1));
        var card = new SurfaceButton(Ui.V(8, Ui.Z(picture, rank).Shaped(1), words).Margin(8), action: () => { if (waiting) App.OpenDecide(c.Id); else App.ShowRecords(c.Id); });
        return card.Named($"{c.Id}, {c.Name}, rank {c.Rank}, {(waiting ? "needs you" : c.StatusLabel)}");
    }
}

/// The project's chats, newest first: each opens with a press, and says when its agent is at work.
public sealed class ProjectChats : View
{
    static AppState App => Dighouse.App.State;
    bool all;

    /// What a chat is doing, in a few words, or nothing when it is resting.
    static string? State(ChatThread thread)
    {
        var chat = App.Chat;
        if (chat.Timed.Status(thread.Id) is { } timed) return timed.Contains("Ends at") ? "Searching on its own · ends " + timed.Split("Ends at ").Last() : timed;
        if (chat.Goals.Contains(thread.Id)) return "Working on its goal";
        return chat.Live.ContainsKey(thread.Id) ? "Working" : null;
    }

    protected override Control Build()
    {
        var chat = App.Chat;
        Watch(chat, nameof(ChatModel.Threads), nameof(ChatModel.Live), nameof(ChatModel.Goals));
        var threads = chat.Threads;
        var head = Ui.H(8, Ui.Text(threads.Count == 0 ? "Chats" : $"Chats · {threads.Count}", 14, Ui.Semibold), Ui.Spacer(), Ui.Text("Type below to start another", 12, color: Dighouse.Theme.Faint));
        if (threads.Count == 0)
        {
            return Ui.V(8, head, Ui.Text("No chats yet. Anything you ask below becomes a chat here, and each one starts from the research record.", 12.5, color: Dighouse.Theme.Faint, wrap: true));
        }
        var rows = new List<Control?>();
        foreach (var (thread, i) in (all ? threads : threads.Take(5)).Select((thread, i) => (thread, i)))
        {
            if (i > 0) rows.Add(Pieces.Hairline());
            var state = State(thread);
            var face = Ui.H(10, Glyph.Make("bubble.left", 12 * Dighouse.Theme.Scale, color: Dighouse.Theme.Faint).Size(width: 18), Ui.Text(thread.Label, 13, lines: 1).Fill(),
                state is not null && chat.Live.ContainsKey(thread.Id) ? new DigIndicator(12) : null, state is null ? null : Ui.Text(state, 12, color: Dighouse.Theme.Dim, lines: 1),
                Glyph.Make("chevron.right", 9 * Dighouse.Theme.Scale, medium: true, Dighouse.Theme.Faint));
            rows.Add(new RowButton(face, action: () => App.OpenChat(thread, App.Store.Current)) { Padding = new Thickness(14, 10, 14, 10) }.Tip("Open this chat").Named(thread.Label));
        }
        return Ui.V(8, head, Pieces.Panel(Ui.V(0, rows.ToArray())),
            threads.Count > 5 ? new PlainButton(all ? "Show fewer" : $"Show all {threads.Count}", 12.5, Dighouse.Theme.Tan, () => { all = !all; Later(); }).Left() : null);
    }
}

/// Under the project folder: its last changes, where it is published, and publishing it, one step at a time in place.
public sealed class FolderFoot(string root) : View
{
    static AppState App => Dighouse.App.State;
    List<(string what, string when)> changes = [];
    string remote = "";
    bool read;

    string? WebUrl
    {
        get
        {
            if (remote.Length == 0) return null;
            var url = remote.Replace("git@github.com:", "https://github.com/").Replace(".git", "");
            return url.StartsWith("https://") ? url : null;
        }
    }

    async Task Read()
    {
        (changes, remote) = await AppState.History(root);
        Later();
    }

    protected override Control Build()
    {
        Watch(App, nameof(AppState.Publishing));
        var step = App.Publishing is var (path, s) && path == root ? s : null;
        if (!read || step?.Kind == "done") { read = true; _ = Read(); }
        var parts = new List<Control?>();
        if (changes.Count > 0)
        {
            var rows = new List<Control?>();
            foreach (var (change, i) in changes.Select((c, i) => (c, i)))
            {
                if (i > 0) rows.Add(Pieces.Hairline());
                rows.Add(Ui.H(10, Ui.Text(change.what, 12.5, lines: 2).Fill(), Ui.Text(change.when, 12, color: Dighouse.Theme.Faint)).Margin(14, 8));
            }
            parts.Add(Ui.Text("History", 12.5, Ui.Semibold, Dighouse.Theme.Dim).Margin(0, 6, 0, 0));
            parts.Add(Pieces.Panel(Ui.V(0, rows.ToArray())));
        }
        var buttons = new List<Control?>
        {
            new SecondaryButton("Show in the file manager", "folder", action: () => Dighouse.App.Reveal(root)),
            new SecondaryButton(remote.Length == 0 ? "Publish to GitHub…" : "Push changes", "arrow.up.circle", action: () => _ = App.BeginPublish()) { IsEnabled = step is null || step.Finished }
                .Tip(remote.Length == 0 ? "Makes a private repository on your GitHub account, after checking that no location leaves this computer." : "Sends the new history to GitHub. private/ and data/ stay on this computer."),
        };
        if (WebUrl is { } web) buttons.Add(new PlainButton("Open on GitHub", 12.5, Dighouse.Theme.Accent, () => Dighouse.App.OpenPage(web)));
        parts.Add(new Flow(buttons.ToArray()) { Gap = 8 });
        if (AppState.Git is null) parts.Add(Ui.Text("Git is not on this computer, so the project has no history. Install Git to keep one.", 12, color: Dighouse.Theme.Faint, wrap: true));
        if (step is not null) parts.Add(Panel(step));
        return Ui.V(8, parts.ToArray());
    }

    /// Publishing, one step at a time, in place on the overview: nothing pops up over the app.
    Control Panel(PublishStep step)
    {
        static Control Close() => new SecondaryButton("Close", action: () => App.Publishing = null).Named("Close publishing").Left();
        static Control Warn(string text) => Ui.H(6, VerticalAlignment.Top, Glyph.Make("exclamationmark.triangle", 12.5 * Dighouse.Theme.Scale, color: Dighouse.Theme.Amber), Ui.Text(text, 12.5, color: Dighouse.Theme.Amber, wrap: true).Fill());
        var unpublished = App.Store.Candidates.Count(c => c.Status is not ("already_published" or "modern" or "natural"));
        var body = step.Kind switch
        {
            "checking" => Ui.H(8, new DigIndicator(), Ui.Text("Checking that no location would leave this computer", 12.5, color: Dighouse.Theme.Dim)).Left(),
            "working" => Ui.H(8, new DigIndicator(), Ui.Text(step.Text, 12.5, color: Dighouse.Theme.Dim)).Left(),
            "blocked" => Ui.V(10, Warn("Not published. These need fixing first, so that no location leaves this computer:"),
                Ui.V(4, (step.Problems ?? []).Select(p => (Control)Ui.Text("• " + p, 12.5, color: Dighouse.Theme.Dim, wrap: true)).ToArray()), Close()),
            "confirm" => Ui.V(10, Ui.Text("Publish privately to GitHub?", 13.5, Ui.Semibold),
                Ui.Text($"This makes a private repository called {step.Name} on your GitHub account" + (step.Name == System.IO.Path.GetFileName(root.TrimEnd('/', '\\')) ? "" : " (the folder's own name is already taken there)")
                    + " and sends the project's history: the question, the method, the research record, the finds, notes, sources and reports. private/ and data/, which hold the locations and the downloads, stay on this computer. Nobody else can see it unless you change that on GitHub.",
                    12.5, color: Dighouse.Theme.Dim, wrap: true),
                unpublished > 0 ? Ui.Text($"The finds' pictures go too, and a picture of the ground can be matched to a place. {unpublished} {(unpublished == 1 ? "find is" : "finds are")} not on any published record; keep the repository private until they are reported.",
                    12.5, color: Dighouse.Theme.Amber, wrap: true) : null,
                Ui.H(8, new PrimaryButton("Publish privately", action: () => _ = App.ConfirmPublish()), new SecondaryButton("Cancel", action: () => App.Publishing = null).Named("Cancel publishing")).Left()),
            "done" => Ui.V(10, Ui.H(6, Glyph.Make("checkmark.circle.fill", 12.5 * Dighouse.Theme.Scale, color: Dighouse.Theme.Green), Ui.Text(step.Text, 12.5, color: Dighouse.Theme.Green, wrap: true).Fill()), Close()),
            _ => Ui.V(10, Warn("Not published: " + step.Text), Close()),
        };
        return Pieces.Panel(((Control)body).Margin(14), radius: 12);
    }
}
