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

/// One find, laid out to be read at a glance: what the agent and the second model say, the pictures, and the checks.
public sealed class FindCard : View
{
    static AppState App => Dighouse.App.State;
    static ProjectStore Store => App.Store;

    readonly string id, position;
    readonly Candidate first;
    Surface? surface;
    bool started, gone, comparing, cuttingMaps, flightsOpen = true, mapsOpen = true;

    /// The view last chosen, kept from find to find and between launches.
    static string Style { get => Settings.Shared.String("decideView") ?? "composite"; set => Settings.Shared.Set("decideView", value); }
    /// The slice last chosen: west to east, or north to south.
    static bool NorthSouth { get => Settings.Shared.Bool("sliceNorthSouth"); set => Settings.Shared.Set("sliceNorthSouth", value); }
    /// The slice as the laser points drawn straight down, where there are any, in place of the ground line to point at.
    static bool SlicePoints { get => Settings.Shared.Bool("slicePoints"); set => Settings.Shared.Set("slicePoints", value); }

    public FindCard(Candidate c, string position = "")
    {
        (first, id, this.position) = (c, c.Id, position);
        Unloaded += (_, _) => gone = true;
        Loaded += (_, _) => gone = false;
    }

    /// The record as it is now: checks arrive while the card is open.
    Candidate C => Store.Candidate(id) ?? first;

    /// The keys of the card: 1 to 9 choose how the close view is drawn, D turns the slice.
    public bool Key(Key key)
    {
        var digit = (int)key - (int)Avalonia.Input.Key.D1;
        if (digit is >= 0 and < 9 && digit < CloseViews.All.Length) { Style = CloseViews.All[digit].Style; Later(); return true; }
        if (key == Avalonia.Input.Key.D) { NorthSouth = !NorthSouth; Later(); return true; }
        return false;
    }

    /// Draw the views and read the ground's heights; then, after a moment on the card, the two flights and the old
    /// maps for a find that waits for a person, so going through cards quickly does not queue them (EASE_LOOP E8).
    async Task Prepare(Candidate c)
    {
        await App.EnsureViews(c);
        if (gone) return;
        var grid = AppState.SurfacePath(c);
        surface = await Task.Run(() => Surface.Load(grid));
        Later();
        await Task.Delay(1200);
        if (gone || !c.Waiting || c.InLayer || !App.Engine.ToolsReady) return;
        var datasets = Store.Terrains.Select(t => t.Dataset).ToList();
        if (C.Checks.At("flights") is null && datasets.Any(d => d.StartsWith("usgs:") || d.StartsWith("us:")) && !comparing)
        {
            comparing = true;
            Later();
            await App.CompareFlights(c);
            comparing = false;
            Later();
        }
        if (gone) return;
        if (!File.Exists(OldMapsFile(c)) && datasets.Any(d => d.StartsWith("us:") || d.StartsWith("usgs:") || d.StartsWith("fr:")) && !cuttingMaps)
        {
            cuttingMaps = true;
            Later();
            await App.OldMapViews(c);
            cuttingMaps = false;
            Later();
        }
    }

    static string Root(Candidate c) => System.IO.Path.GetDirectoryName(c.Folder.TrimEnd('/', '\\')) ?? "";
    static string OldMapsFile(Candidate c) => System.IO.Path.Combine(Root(c), "data", "views", $"{c.Id}-oldmaps.json");

    protected override Control Build()
    {
        Watch(Store, nameof(ProjectStore.Candidates), nameof(ProjectStore.Terrains));
        Watch(App, nameof(AppState.SecondLookBusy), nameof(AppState.TutorialReached));
        var c = C;
        if (!started) { started = true; _ = Prepare(c); }
        var parts = new List<Control?>();
        if (App.TutorialStep is { Target: Tutorial.Target.Record } step)
        {
            var words = Ui.Text("", 13, wrap: true);
            words.Inlines.Add(new Run { Text = $"First project · Step {step.Number} of {Tutorial.Count}. ", FontWeight = Ui.Semibold, Foreground = Dighouse.Theme.Tan });
            words.Inlines.Add(new Run { Text = "Look at the pictures and the checks, then agree or pick what you think the find is. Serpent Mound is in every textbook, so Published fits." });
            parts.Add(words);
        }
        var head = new List<Control?> { Ui.Text($"{c.Id} {c.Name}", 21, Ui.Bold, lines: 2) };
        if (c.Waiting)
        {
            head.Add(Pieces.Badge(c.Group.Title(), c.Group == Group.Closer ? "accent" : "amber"));
            head.Add(Ui.Text($"Rank {c.Rank}", 12, Ui.Semibold, Dighouse.Theme.Dim).Tip($"{c.Agreement} of 3 checks point to something built: the shape, a model's eye, the second model")
                .Named($"Rank {c.Rank}: {c.Agreement} of 3 checks point to something built"));
        }
        else head.Add(Pieces.Badge(Candidate.Labels.GetValueOrDefault(c.Status) ?? c.Status, c.StatusColor));
        head.Add(Ui.Spacer());
        if (position.Length > 0) head.Add(Ui.Text(position, 12.5, color: Dighouse.Theme.Faint));
        parts.Add(new FitRow(10, head.ToArray()));
        parts.Add(new FindWhere(c));
        parts.Add(Verdict(c));
        if (c.Likely is { } s)
        {
            var why = Ui.Text("", 13, color: Dighouse.Theme.Dim, wrap: true);
            why.Inlines.Add(new Run { Text = s.Reason });
            why.Inlines.Add(new Run { Text = $"  From {s.By}.", FontSize = 11.5 * Dighouse.Theme.Scale, Foreground = Dighouse.Theme.Faint });
            parts.Add(why);
        }
        parts.Add(Unsure(c));
        parts.Add(Picker());
        parts.Add(Pictures(c));
        parts.Add(Ui.Text(string.Join("  ·  ", Numbers(c)), 13, color: Dighouse.Theme.Dim, wrap: true));
        parts.Add(TheCase(c));
        parts.Add(Details(c));
        return Ui.V(14, parts.ToArray());
    }

    // MARK: the pictures

    sealed class ViewPill : Pressable
    {
        readonly bool chosen;

        public ViewPill(int number, string title, bool chosen, Action action)
        {
            this.chosen = chosen;
            var digit = Ui.Text($"{number}", 10.5, Ui.Bold, chosen ? Dighouse.Theme.Black(0.55) : Dighouse.Theme.Faint);
            digit.FontFamily = new FontFamily("Cascadia Mono, DejaVu Sans Mono, monospace");
            Content = Ui.H(6, digit, Ui.Text(title, 12, chosen ? Ui.Semibold : Ui.Regular, chosen ? Dighouse.Theme.Black() : Dighouse.Theme.Brush("text", 0.9)));
            Padding = new Thickness(10, 0, 10, 0);
            Height = 26;
            CornerRadius = new CornerRadius(13);
            BorderThickness = new Thickness(1);
            On(action);
        }

        protected override void Show()
        {
            Background = chosen ? Dighouse.Theme.Tan : Hovering ? Dighouse.Theme.Ink(0.12) : Dighouse.Theme.Ink(0.08);
            BorderBrush = chosen ? Dighouse.Theme.Clear : Dighouse.Theme.Ink(0.14);
        }
    }

    /// The nine ways of drawing the close view as named buttons, on the keys 1 to 9.
    Control Picker()
    {
        var items = new List<Control?> { Ui.Text("Draw the close view as", 12, color: Dighouse.Theme.Faint).Size(height: 26).Middle() };
        for (var i = 0; i < CloseViews.All.Length; i++)
        {
            var v = CloseViews.All[i];
            var chosen = Style == v.Style;
            items.Add(new ViewPill(i + 1, v.Title, chosen, () => { Style = v.Style; Later(); }).Tip($"{v.Title}: {v.Shows} ({i + 1})").Named(chosen ? $"{v.Title}, chosen" : v.Title));
        }
        return new Flow(items.ToArray());
    }

    /// A picture with its name over it, what it measures, and any switch that belongs to it. In a narrow column the
    /// switches go onto the next line, where the Mac shortens the words.
    static Control Titled(string title, string note, Control content, Control? trailing = null) =>
        Ui.V(6, new Flow(Ui.H(6, Ui.Text(title, 12.5, Ui.Semibold), Ui.Text(note, 11.5, color: Dighouse.Theme.Faint)).MinHeight(26), trailing) { Gap = 8 }, content);

    static Control Picture(Control? image, string caption, string missing = "None yet")
    {
        var shown = image ?? Ui.Box(Ui.Text(missing, 12, color: Dighouse.Theme.Faint, wrap: true).Centre().Middle(), Dighouse.Theme.Side, 8).Size(height: 160);
        return Ui.V(4, shown, Ui.Text(caption, 11.5, color: Dighouse.Theme.Faint, wrap: true));
    }

    static Control? Fitted(Avalonia.Media.Imaging.Bitmap? picture) =>
        picture is null ? null : new Border { CornerRadius = new CornerRadius(8), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
            Child = new Image { Source = picture, Stretch = Stretch.Uniform, MaxHeight = 240 } };

    Control Pictures(Candidate c)
    {
        var shown = CloseViews.All.FirstOrDefault(v => v.Style == Style) is { Style: not null } v ? v : CloseViews.All[0];
        var drawn = Fitted(Images.Load(AppState.ViewPath(c, Style)));
        if (drawn is null && Images.Load(c.Relief) is { } relief) drawn = Images.Around(relief, c.X, c.Y, Store.CloseSide(c), 8).Shaped(1);
        var close = Titled("Close view", $"{(int)ProjectStore.CloseMetres} m across", Picture(drawn, $"{shown.Shows}. The find is ringed."));
        var tile = Titled("Its whole tile", $"{(int)Store.TileMetres(c)} m across", Picture(Fitted(Images.Load(c.Relief)), "The square of ground the agent looked at."));
        var grid = new Grid { ColumnSpacing = 14, ClipToBounds = true };
        foreach (var most in new double[] { 250, 250, double.PositiveInfinity })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = most });
        foreach (var (part, column) in new[] { (close, 0), (tile, 1), (Slice(c), 2) })
        {
            part.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(part, column);
            grid.Children.Add(part);
        }
        return grid;
    }

    /// The slice: the ground line to point at, drawn from the find's grid of heights, or the laser points drawn
    /// straight down where check_finds cut them. West to east or north to south, on the key D.
    Control Slice(Candidate c)
    {
        var cut = File.Exists(c.Section);
        // Only a slice cut from raw points shows more than the ground line does.
        var hasPoints = cut && c.Checks.Obj("section").Bool("from_ground_model_only") != true;
        var asPoints = surface is null || (SlicePoints && hasPoints);
        var bothCut = File.Exists(c.SectionNS);
        var ns = NorthSouth && (!asPoints || bothCut);
        var switches = Ui.H(6,
            hasPoints && surface is not null ? Segmented.Make([(false, "Ground"), (true, "Points")], SlicePoints, p => { SlicePoints = p; Later(); }, compact: true)
                .Tip("The ground line to point at, or the laser points as they were measured.") : null,
            Segmented.Make([(false, "W–E"), (true, "N–S")], NorthSouth, p => { NorthSouth = p; Later(); }, compact: true)
                .Tip(asPoints && !bothCut ? "Only the west-to-east slice was cut from the points for this find" : "Which way the slice runs (D)"));
        Control content = surface is { } ground && !asPoints ? new SliceChart(ground, ns)
            : Picture(Fitted(Images.Load(ns ? c.SectionNS : c.Section)), $"Slice {(ns ? "north to south" : "west to east")}, straight down, a person 1.70 m for scale", "Not cut yet. Checking the finds cuts one.");
        return Titled("A slice through it", asPoints ? "the laser points, straight down" : "the ground line", content, switches);
    }

    // MARK: the words

    static string First(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// What marked the find, and the four numbers: its height, its size, the ground under it, and the finds near it.
    static List<string> Numbers(Candidate c)
    {
        var by = c.FlaggedBy;
        var o = new List<string> { by.StartsWith("measured") ? "Measured rise" : by.Contains("bulk") ? "Seen in the bulk look" : by.StartsWith("a person") ? "Marked by hand" : "Marked by the agent" };
        o.Add(First(Candidate.HeightWords(c.Checks)));
        if (c.Checks.Obj("shape") is { } shape && shape.At("width_ew_m") is { } ew && shape.At("width_ns_m") is { } wns) o.Add($"{ew.Shown()} × {wns.Shown()} m");
        var context = c.Checks.Obj("context");
        if (context.Num("ground_points_per_m2") is { } density) o.Add($"{Words.Number(Math.Round(density, 1))} ground points per m²");
        else if (c.Checks.Obj("section").Bool("from_ground_model_only") == true) o.Add("Ground model, no raw points");
        if (context.Int("finds_within_200m") is { } near) o.Add(near == 1 ? "1 other find within 200 m" : $"{near} other finds within 200 m");
        return o;
    }

    /// The checks on the record, sorted into reasons for an old, built feature and reasons against. Counted, never weighed.
    static (List<string> yes, List<string> no) Reasons(Candidate c)
    {
        List<string> yes = [], no = [];
        var cut = c.Checks.Obj("section");
        if (cut.Bool("in_ground") == true) yes.Add("In the ground");
        if (cut.Bool("in_ground") == false) no.Add("Not clear in the slice");
        if (c.SecondSaysBuilt == true) yes.Add("Second model: built");
        if (c.SecondSaysBuilt == false) no.Add("Second model: not built");
        if (c.Checks.Obj("modern") is { } modern)
        {
            var near = modern.Strs("near");
            if (modern.Bool("likely_modern") == true) no.Add(near.Count == 0 ? "Modern features close by" : First(Words.List(near)) + " close by");
            else yes.Add("Nothing modern mapped");
        }
        if (c.Checks.Obj("old_maps") is { } old) { if (old.Bool("explains") == true) no.Add("Old maps explain it"); else yes.Add("Not on old maps"); }
        if (c.Checks.Obj("flights").Str("answer") is { } answer)
        {
            if (answer.StartsWith("present in both")) yes.Add("In both flights");
            else if (answer.Contains("possibly modern")) no.Add("Absent in the older flight");
        }
        if (c.Likely?.Status is "natural" or "modern") no.Add($"Agent: {c.Likely.Status}");
        return (yes, no);
    }

    static Control Chip(string text) => Ui.Box(Ui.Text(text, 12, color: Dighouse.Theme.Dim), Dighouse.Theme.Ink(0.07), 12, new Thickness(10, 4, 10, 4));

    static Control ReasonRow(string title, List<string> items, string colour)
    {
        var marks = new List<Control?> { Ui.Text($"{title} {items.Count}", 12, Ui.Semibold, Dighouse.Theme.Brush(colour)).Size(width: 74) };
        marks.AddRange(items.Select(_ => (Control)new Rectangle { Width = 7, Height = 10, RadiusX = 2, RadiusY = 2, Fill = Dighouse.Theme.Brush(colour, 0.8) }));
        return Ui.H(8, VerticalAlignment.Top, Ui.H(4, marks.ToArray()).Size(width: 120).Left(),
            items.Count == 0 ? Ui.Text("none on the record", 12, color: Dighouse.Theme.Faint) : new Flow([.. items.Select(Chip)]).Fill());
    }

    /// For and against as two rows with a count each, then what was read and what is on record.
    static Control TheCase(Candidate c)
    {
        var (yes, no) = Reasons(c);
        var other = new List<string>();
        if (c.Checks.Obj("records") is { } rec)
        {
            var near = rec.Objs("near").ToList();
            var registers = rec.Objs("registers").Select(r => r.Str("register")).OfType<string>().ToList();
            other.Add(near.Count > 0 ? $"On record: {near[0].Str("name") ?? "a site"}" : registers.Count == 0 ? "Not on the open lists; records here not open" : $"Not in {registers[0]}");
        }
        int read = c.Sources.Count(s => s.Status == "read"), unread = c.Sources.Count(s => s.Status == "could_not_open");
        other.Add(c.Sources.Count == 0 ? "Nothing published read" : $"{read} read" + (unread > 0 ? $", {unread} would not open" : ""));
        return Ui.V(6, ReasonRow("For", yes, "accent"), ReasonRow("Against", no, "amber"),
            Ui.H(8, VerticalAlignment.Top, Ui.Text("Records", 12, Ui.Semibold, Dighouse.Theme.Dim).Size(width: 120), new Flow([.. other.Select(Chip)]).Fill()),
            // The note sits under the chips it is about, not at the far side of the card.
            Ui.Text("For and against are counted, not weighed: a count of reasons, not a probability.", 11.5, color: Dighouse.Theme.Faint, wrap: true).Margin(128, 0, 0, 0))   // aligns under the chips
            .Named($"{yes.Count} reasons for, {no.Count} against. A count of reasons, not a probability.");
    }

    /// "Agent: natural · Second model: built · they disagree", in words, with no tick that could read as agreement.
    static Control Verdict(Candidate c)
    {
        var agent = c.Likely?.Status;
        var agentWord = agent is null ? "no suggestion yet" : agent switch
        {
            "natural" => "natural", "modern" => "modern", "already_published" => "already published", "no_match_in_sources_read" => "worth reporting", _ => agent,
        };
        var second = c.SecondSaysBuilt;
        var secondWord = second == true ? "built" : second == false ? "not built" : c.Checks.At("second_look_tried") is not null ? "could not answer" : "not asked yet";
        (string words, Brush colour)? together = null;
        if (agent is not null && second is { } s)
            // Modern and "not built" differ, but both rule it out as something old that people built.
            together = agent == "modern" && !s ? ("both rule it out", Dighouse.Theme.Dim) : (agent != "natural") == s ? ("they agree", Dighouse.Theme.Dim) : ("they disagree", Dighouse.Theme.Amber);
        var line = Ui.Text("", 13.5, wrap: true);
        void Add(string text, Brush? colour = null, bool strong = false) => line.Inlines.Add(new Run { Text = text, Foreground = colour ?? Dighouse.Theme.Text, FontWeight = strong ? Ui.Semibold : Ui.Regular });
        Add("Agent: ", Dighouse.Theme.Faint); Add(agentWord, strong: true);
        Add("  ·  ", Dighouse.Theme.Faint); Add("Second model: ", Dighouse.Theme.Faint); Add(secondWord, strong: true);
        if (together is { } t) { Add("  ·  ", Dighouse.Theme.Faint); Add(t.words, t.colour, true); }
        if (c.FlaggedBy.StartsWith("measured")) { Add("  ·  ", Dighouse.Theme.Faint); Add("measured, not seen by a model", Dighouse.Theme.Faint); }
        return line.Named($"The agent says {agentWord}. The second model says {secondWord}." + (together is { } w ? $" {First(w.words)}." : "")
            + (c.FlaggedBy.StartsWith("measured") ? " Measured, not seen by a model." : ""));
    }

    /// For when the pictures do not settle it: put a question about this find to the agent, or get another model's
    /// opinion where there is none yet.
    Control Unsure(Candidate c)
    {
        var items = new List<Control?>
        {
            Ui.Text("Not sure what it is?", 12.5, Ui.Medium, Dighouse.Theme.Dim),
            new SecondaryButton("Ask the agent about it", "bubble.left", action: () =>
            {
                App.Reviewing = false;
                App.Draft($"What is {c.Id} most likely to be, and what evidence would settle it?", $"A question about {c.Id}");
            }).Tip($"Closes Decide and puts a question about {c.Id} in a new chat in this project. Nothing is sent until you press Enter."),
        };
        if (c.Checks.At("second_look") is null)
        {
            items.Add(new SecondaryButton(App.SecondLookBusy == c.Id ? "Asking…" : "Ask a second model", "person.2", action: () => App.SecondLook(c))
                { IsEnabled = App.SecondLookBusy is null && App.SecondOpinionModels.Count > 0 }
                .Tip("A different model looks at this find's pictures, without the agent's verdict."));
            if (App.SecondOpinionModels.Count == 0) items.Add(Ui.Text("No second model is chosen, in Settings.", 12, color: Dighouse.Theme.Amber));
        }
        if (surface is { } ground)
            items.Add(new SecondaryButton("Turn it in 3D", "rotate.3d", action: () => App.Turning = ($"{c.Id} {c.Name}", AppState.SurfacePath(c)))
                .Tip($"The ground 120 m around the find as a model you can turn, with a person 1.70 m tall for scale. {(int)ground.Width} metres across."));
        return new Flow(items.ToArray()) { Gap = 8 };
    }

    // MARK: the details

    /// A heading that folds what is under it away, as a DisclosureGroup does.
    static Control Folding(string title, bool open, Action flip, Control content) => Ui.V(4,
        new PlainButton(Ui.H(6, Glyph.Make(open ? "chevron.down" : "chevron.right", 9 * Dighouse.Theme.Scale, medium: true, Dighouse.Theme.Dim), Ui.Text(title, 12.5, color: Dighouse.Theme.Dim, wrap: true)), flip)
            .Left().Named(title),
        open ? ((Control)content).Margin(0, 4, 0, 0) : null);

    Control? Flights(Candidate c)
    {
        var usgs = Store.Terrains.Any(t => t.Dataset.StartsWith("usgs:") || t.Dataset.StartsWith("us:"));
        if (c.Checks.Obj("flights") is { } f && f.Str("answer") is { } answer)
        {
            var inside = new List<Control?>();
            if (f.Str("image") is { } image && System.IO.Path.Combine(Root(c), image) is var file && Images.Load(file) is { } picture)
                inside.Add(new FlightCompare(file, picture, f.At("years") is System.Text.Json.Nodes.JsonArray years ? [.. years.Select(y => y.Int()).OfType<int>()] : []));
            if (f.At("rise_m") is System.Text.Json.Nodes.JsonArray { Count: 2 } rise && f.Num("noise_m") is { } noise)
                inside.Add(Ui.Text($"Rises {rise[0].Shown()} m, then {rise[1].Shown()} m above the ground around it. The ground away from it differs by up to {Words.Number(noise)} m between flights, so less than that is noise. Blue where ground went, red where it came.",
                    12, color: Dighouse.Theme.Dim, wrap: true));
            return Folding("Two flights: " + answer, flightsOpen, () => { flightsOpen = !flightsOpen; Later(); }, Ui.V(6, inside.ToArray()));
        }
        if (!usgs) return null;
        return Ui.H(8, new SecondaryButton(comparing ? "Comparing flights…" : "Compare two flights", action: async () =>
        {
            comparing = true;
            Later();
            await App.CompareFlights(c);
            comparing = false;
            Later();
        }) { IsEnabled = !comparing && App.Engine.ToolsReady }.Tip("Where two dated flights cover this find: was it there in both, or did it appear or go between them? About ten seconds."),
            comparing ? new DigIndicator(12) : null).Left();
    }

    /// Old maps beside the ground (old_map_views), in the United States and France; before they are cut, a button.
    Control? OldMaps(Candidate c)
    {
        var file = OldMapsFile(c);
        if (File.Exists(file)) return Folding("Old maps beside the ground", mapsOpen, () => { mapsOpen = !mapsOpen; Later(); }, new OldMapCompare(Root(c), file));
        if (!Store.Terrains.Any(t => t.Dataset.StartsWith("us:") || t.Dataset.StartsWith("usgs:") || t.Dataset.StartsWith("fr:"))) return null;
        return Ui.H(8, new SecondaryButton(cuttingMaps ? "Cutting the old maps…" : "Old maps beside the ground", action: async () =>
        {
            cuttingMaps = true;
            Later();
            await App.OldMapViews(c);
            cuttingMaps = false;
            Later();
        }) { IsEnabled = !cuttingMaps && App.Engine.ToolsReady }
            .Tip("The oldest USGS sheets here (in France, the État-major map and the 1950s photographs), cut to the same 240 m as the ground, with a divider to slide between them."),
            cuttingMaps ? new DigIndicator(12) : null).Left();
    }

    /// One block of words on the card: whose they are and what they are, then the words.
    static Control Said(string icon, string title, string about, Control content)
    {
        var heading = Ui.Text("", 13, wrap: true);
        heading.Inlines.Add(new Run { Text = title, FontWeight = Ui.Semibold, Foreground = Dighouse.Theme.Text });
        heading.Inlines.Add(new Run { Text = "  " + about, FontSize = 12 * Dighouse.Theme.Scale, Foreground = Dighouse.Theme.Faint });
        return Ui.H(12, VerticalAlignment.Top, Glyph.Make(icon, 12.5 * Dighouse.Theme.Scale, medium: true, Dighouse.Theme.Tan).Size(width: 18).Margin(0, 2, 0, 0), Ui.V(4, heading, content).Fill()).Margin(12);
    }

    Control Details(Candidate c)
    {
        var parts = new List<Control?> { Flights(c), OldMaps(c) };
        // The words behind the verdict, each under a plain name and in view: who said it, then what they said.
        var look = c.Checks.Obj("second_look");
        var note = look.Str("note") ?? "";
        var blocks = new List<Control?>();
        if (c.Evidence.Count > 0)
            blocks.Add(Said("bubble.left", "The agent's notes", "What the agent wrote when it marked and checked this find.", Ui.Text(string.Join("\n\n", c.Evidence), 12.5, color: Dighouse.Theme.Dim, wrap: true)));
        if (note.Length > 0)
        {
            if (blocks.Count > 0) blocks.Add(Pieces.Hairline());
            blocks.Add(Said("person.2", "The second opinion", $"{look.Str("model") ?? "A second model"} saw the pictures without the agent's verdict.",
                Ui.Text(note + " " + RecordsView.SecondMeaning(look.Bool("agrees") == true), 12.5, color: Dighouse.Theme.Dim, wrap: true)));
        }
        if (c.Sources.Count > 0)
        {
            if (blocks.Count > 0) blocks.Add(Pieces.Hairline());
            var lines = c.Sources.Select(s =>
            {
                var line = Ui.Text("", 12.5, color: Dighouse.Theme.Dim, wrap: true);
                line.Inlines.Add(new Run { Text = s.Title, FontWeight = Ui.Medium, Foreground = Dighouse.Theme.Text });
                line.Inlines.Add(new Run { Text = $" · {s.StatusLabel} · {s.Finding}" });
                return (Control)line;
            }).ToArray();
            blocks.Add(Said("book.closed", "What was read", $"{c.Sources.Count} source{(c.Sources.Count == 1 ? "" : "s")} opened for this find, and what each says.", Ui.V(6, lines)));
        }
        if (blocks.Count > 0) parts.Add(Pieces.Panel(Ui.V(0, blocks.ToArray()), radius: 12).Margin(0, 4, 0, 0));
        if (c.Decisions.Count > 0) parts.Add(Ui.Text("Decided before: " + string.Join("; ", c.Decisions), 12, color: Dighouse.Theme.Faint, wrap: true));
        parts.Add(new SecondaryButton("Its whole record", action: () => { App.Reviewing = false; App.ShowRecords(c.Id); }).Left());
        return Ui.V(6, parts.ToArray());
    }
}

/// Two pictures of one square, one over the other, with a divider to slide between them: by dragging across them or
/// with the slider under them. Each picture is a part of a larger one, given as fractions of it.
public sealed class Divided : Grid
{
    readonly Border over;
    readonly Rectangle line;
    readonly double side;
    double split = 0.5;

    public Divided(Control under, Control top, double side, string label)
    {
        this.side = side;
        over = new Border { Child = top, Width = side, Height = side, HorizontalAlignment = HorizontalAlignment.Left };
        line = new Rectangle { Width = 2, Height = side, Fill = Dighouse.Theme.White(), HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false };
        var square = new Grid { Width = side, Height = side, Background = Dighouse.Theme.Side, ClipToBounds = true };
        foreach (var e in new[] { under, (Control)over, line }) square.Children.Add(e);
        square.Named(label);
        var held = false;
        square.PointerPressed += (_, e) => { held = true; e.Pointer.Capture(square); Move(e.GetCurrentPoint(square).Position.X / side); };
        square.PointerMoved += (_, e) => { if (held) Move(e.GetCurrentPoint(square).Position.X / side); };
        square.PointerReleased += (_, e) => { held = false; e.Pointer.Capture(null); };
        Children.Add(square);
        Move(0.5);
    }

    /// Where the divider stands, from 0 at the left to 1 at the right.
    public void Move(double to)
    {
        split = Math.Clamp(to, 0, 1);
        over.Clip = new RectangleGeometry { Rect = new Rect(0, 0, side * split, side) };
        line.Margin = new Thickness(side * split - 1, 0, 0, 0);
        Moved?.Invoke(split);
    }

    public event Action<double>? Moved;

    /// A slider from 0 to 1, as wide as the pictures.
    public static Slider Slider(double value, Action<double> set, string name, double width)
    {
        var slider = new Slider { Minimum = 0, Maximum = 1, SmallChange = 0.01, TickFrequency = 0.01, IsSnapToTickEnabled = true, Value = value, Width = width, HorizontalAlignment = HorizontalAlignment.Left };
        slider.ValueChanged += (_, e) => set(e.NewValue);
        return StepSlider.Themed(slider).Named(name);
    }

    /// The part of a picture between these fractions of its width and height, filling its box.
    public static Border Part(IImage picture, double x, double y, double width, double height, double side)
    {
        var brush = new ImageBrush { Source = (IImageBrushSource)picture, Stretch = Stretch.Fill };
        var move = new TransformGroup();
        move.Children.Add(new ScaleTransform { ScaleX = 1 / width, ScaleY = 1 / height });
        move.Children.Add(new TranslateTransform { X = -x / width, Y = -y / height });
        brush.RelativeTransform = move;
        return new Border { Background = brush, Width = side, Height = side };
    }

    /// A PNG's size in pixels, read from its header, so its parts can be cut before it has loaded.
    public static (int width, int height)? Pixels(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            var head = new byte[24];
            if (file.Read(head, 0, 24) < 24 || head[1] != 'P' || head[2] != 'N' || head[3] != 'G') return null;
            return ((head[16] << 24) | (head[17] << 16) | (head[18] << 8) | head[19], (head[20] << 24) | (head[21] << 16) | (head[22] << 8) | head[23]);
        }
        catch (IOException) { return null; }
    }
}

/// The two flights over a find, one over the other with a divider to slide between them, and the change map beside
/// them. compare_flights draws the three side by side in one picture (300 px each, 8 px apart); this cuts it up.
public sealed class FlightCompare : Grid
{
    public FlightCompare(string file, IImage picture, List<int> years)
    {
        const double side = 230;
        var (first, last) = (years.Count > 0 ? $"{years[0]}" : "Older", years.Count > 0 ? $"{years[^1]}" : "Newer");
        if (Divided.Pixels(file) is not var (w, h) || h <= 26 || w < 3 * (h - 26) + 16)
        {
            Children.Add(Images.Whole(picture, 230).Named("The ground in both flights, and the change between them"));
            return;
        }
        var panel = h - 26.0;
        Border Panel(int i) => Divided.Part(picture, i * (panel + 8) / w, 0, panel / w, panel / h, side);
        var divided = new Divided(Panel(1), Panel(0), side, $"The ground in {first} on the left of the line, in {last} on the right");
        var slider = Divided.Slider(0.5, divided.Move, "Divider between the two flights", side);
        Children.Add(Ui.H(12, VerticalAlignment.Top,
            Ui.V(6, divided, slider, Ui.Text($"{first} left of the line, {last} right", 12, color: Dighouse.Theme.Dim)),
            Ui.V(6, Ui.Box(Panel(2), null, 8).Named("The change between the flights"), Ui.Text("Change", 12, color: Dighouse.Theme.Dim))).Left());
    }
}

/// The bare ground with an old map laid over it, the same 240 m square of each. Drag across it, or use the slider,
/// to move the divider; the second slider fades the map so the ground shows through it; the sheet buttons choose which.
public sealed class OldMapCompare : View
{
    readonly string root, file;
    int sheet;
    double split = 0.5, strength = 1;

    public OldMapCompare(string root, string file) => (this.root, this.file) = (root, file);

    protected override Control Build()
    {
        const double side = 340;
        var json = Json.Parse(File.Exists(file) ? File.ReadAllText(file) : null);
        var maps = json.Objs("maps").Select(m => (title: m.Str("title"), image: m.Str("image"))).Where(m => m.title is not null && m.image is not null).ToList();
        if (maps.Count == 0) return Ui.Text("No old map covers this place.", 12, color: Dighouse.Theme.Faint);
        var pick = Math.Min(sheet, maps.Count - 1);
        Control Square(string? relative, double opacity = 1) =>
            relative is not null && Images.Load(System.IO.Path.Combine(root, relative)) is { } picture
                ? new Image { Source = picture, Stretch = Stretch.Fill, Width = side, Height = side, Opacity = opacity } : new Grid { Width = side, Height = side, ClipToBounds = true };
        var top = Square(maps[pick].image, strength);
        var divided = new Divided(Square(json.Str("ground")), top, side, $"{maps[pick].title} on the left, the bare ground on the right");
        divided.Move(split);
        divided.Moved += at => split = at;
        Control Row(string name, Slider slider) => Ui.H(8, Ui.Text(name, 12, color: Dighouse.Theme.Dim).Size(width: 34), slider).Left();
        var buttons = maps.Select((m, i) => (Control)new SecondaryButton(m.title!.Replace("USGS ", ""), action: () => { sheet = i; Later(); }) { Opacity = i == pick ? 1 : 0.6 }).ToArray();
        return Ui.V(8, divided.Left(),
            Row("Line", Divided.Slider(split, divided.Move, "Divider between the old map and the ground", side - 42)),
            Row("Map", Divided.Slider(strength, v => { strength = v; top.Opacity = v; }, "How strongly the old map shows over the ground", side - 42)),
            new Flow(buttons),
            Ui.Text("Old map on the left of the line, the bare ground on the right; both 240 m across, the find in the middle. Fade the map to see the ground through it.", 12, color: Dighouse.Theme.Dim, wrap: true).MaxWidth(560).Left());
    }
}
