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

/// The list of known sites for a blind test, one press each.
public sealed class TestPicker : View
{
    static AppState App => Dighouse.App.State;
    Dictionary<string, string> scores = [];
    bool read;

    sealed class SiteCard : Pressable
    {
        public SiteCard(Control content, Action action)
        {
            Content = content;
            CornerRadius = new CornerRadius(12);
            BorderThickness = new Thickness(1);
            HorizontalContentAlignment = HorizontalAlignment.Stretch;
            VerticalContentAlignment = VerticalAlignment.Stretch;
            On(action);
        }

        protected override void Show()
        {
            Background = Dighouse.Theme.Ink(Hovering ? 0.06 : 0.035);
            BorderBrush = Hovering ? Dighouse.Theme.Brush("tan", 0.45) : Dighouse.Theme.Line;
        }
    }

    protected override Control Build()
    {
        if (!read)
        {
            read = true;
            scores = TestSites.LastScores(App.Store.Projects.Select(p => p.Path));
        }
        var bounds = (Dighouse.App.Window?.Bounds ?? new Rect(0, 0, 1380, 880));
        var groups = new List<Control?>();
        foreach (var (underwater, title) in new[] { (false, "On land"), (true, "Under water") })
        {
            groups.Add(Ui.Text(title, 12.5, Ui.Semibold, Dighouse.Theme.Dim));
            groups.Add(new CardGrid(TestSites.All.Where(s => s.Underwater == underwater).Select(s => (Control)Card(s)).ToArray()) { Least = 330, Gap = 10 }.Margin(0, 0, 0, 6));
        }
        var list = Ui.Scroll(Ui.V(10, groups.ToArray()));
        list.MaxHeight = Math.Max(320, bounds.Height - 260);
        return Ui.V(14, Ui.H(8, Glyph.Make("dig.grid", 16 * Dighouse.Theme.Scale, color: Dighouse.Theme.Tan), Ui.Text("Test it on a known site", 17, Ui.Semibold), Ui.Spacer(),
                new SecondaryButton("Cancel", action: () => App.TestPicking = false)),
            Ui.Text("The agent is not told which site it is. It looks at the ground, marks what it finds, then is scored against what is published. A test takes about five minutes.", 13, color: Dighouse.Theme.Dim, wrap: true),
            list).Margin(24).Size(width: Math.Min(860, Math.Max(520, bounds.Width - 40)));
    }

    Control Card(TestSites.Site site)
    {
        Control picture = StartPictures.Of(site.Image) is { } source ? Images.Filling(source) : new Border { Background = Dighouse.Theme.Ink(0.04) };
        (picture.Width, picture.MinHeight) = (112, 96);
        var words = Ui.V(2, Ui.H(6, Ui.Text(site.Title, 13.5, Ui.Semibold, lines: 1), Ui.Text(site.Place, 11.5, color: Dighouse.Theme.Faint, lines: 1)).Left(), Ui.Text(site.About, 12, color: Dighouse.Theme.Dim, lines: 2),
            site.Tests.Length > 0 ? Ui.Text("Tests: " + site.Tests, 11.5, Ui.Medium, Dighouse.Theme.Tan, lines: 1).Margin(0, 2, 0, 0) : null,
            scores.GetValueOrDefault(site.Id) is { } score ? Ui.Text(score, 11.5, color: Dighouse.Theme.Faint) : null).Margin(10).Fill();
        var card = new SiteCard(new Border { CornerRadius = new CornerRadius(11), Child = Ui.H(0, VerticalAlignment.Stretch, picture, words) }, () => App.StartTest(site));
        return card.Tip($"Start a blind test on {site.Title}").Named(site.Title);
    }
}

/// What a blind test scored: found, missed and extra, a map with both, and a close look at each miss and extra.
public static class Scorecard
{
    static AppState App => Dighouse.App.State;

    static Control Tally(string number, string label, Brush colour) =>
        Ui.Box(Ui.V(1, Ui.Text(number, 22, Ui.Semibold, colour), Ui.Text(label, 11.5, color: Dighouse.Theme.Dim)), Dighouse.Theme.Ink(0.04), 10, new Thickness(12, 8, 12, 8));

    static Control Legend(bool filled, Brush colour, string label) =>
        Ui.H(4, new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(4.5), Background = filled ? colour : Dighouse.Theme.Clear, BorderBrush = colour, BorderThickness = new Thickness(1.5) },
            Ui.Text(label, 11.5, color: Dighouse.Theme.Dim));

    static Control Section(string root, string title, IEnumerable<(string id, string words)> rows, System.Text.Json.Nodes.JsonObject? close)
    {
        var cards = rows.Select(row =>
        {
            var picture = close.Str(row.id) is { } path && Images.Load(System.IO.Path.Combine(root, path.Replace('/', System.IO.Path.DirectorySeparatorChar))) is { } image ? Images.Filling(image, 8).Shaped(1) : null;
            return (Control)Ui.V(4, picture, Ui.Text(row.id, 12, Ui.Medium), Ui.Text(row.words, 11.5, color: Dighouse.Theme.Dim, lines: 3));
        }).ToArray();
        return Ui.V(8, Ui.Text(title, 13.5, Ui.Semibold), new CardGrid(cards) { Least = 150, Gap = 10 });
    }

    public static Control? Make(string root)
    {
        System.Text.Json.Nodes.JsonObject? s;
        try { s = Json.ParseObject(File.ReadAllText(System.IO.Path.Combine(root, "private", "state", "score.json"))); } catch (IOException) { return null; }
        if (s is null) return null;
        var key = s.Obj("key");
        var (found, known) = (s.Int("found") ?? 0, s.Int("known") ?? 0);
        var missed = s.Objs("missed").ToList();
        var extra = s.Strs("extra");
        var names = s.Obj("finds");
        var pictures = s.Obj("pictures");
        var close = pictures.Obj("close");
        var tallies = new List<Control?>
        {
            Tally($"{found} of {known}", "found", Dighouse.Theme.Green), Tally($"{missed.Count}", "missed", missed.Count == 0 ? Dighouse.Theme.Faint : Dighouse.Theme.Amber), Tally($"{extra.Count}", "not in the key", Dighouse.Theme.Tan),
        };
        if (s.Num("area_km2") is > 0 and var area) tallies.Add(Tally($"{(s.Int("finds_to_review") ?? names?.Count ?? 0) / area:F0}", "to look over per sq km", Dighouse.Theme.Dim));
        tallies.Add(Ui.Spacer());
        if (s.Int("minutes") is { } minutes) tallies.Add(Ui.Text($"{minutes} min · {s.Str("model") ?? ""}", 12, color: Dighouse.Theme.Faint));
        var parts = new List<Control?>
        {
            Ui.H(10, Ui.Text($"It was {key.Str("name") ?? "a known site"}", 18, Ui.Semibold), Ui.Text(key.Str("place") ?? "", 13, color: Dighouse.Theme.Faint)).Left(),
            Ui.H(12, tallies.ToArray()),
        };
        if (s.Obj("with_rises") is { } with && with.Int("found") is { } withFound && with.Int("rises") is { } rises && withFound > found)
            parts.Add(Ui.Text($"With the {rises} measured rises the tools list for you to look over, {withFound} of {known} are in front of you.", 12.5, color: Dighouse.Theme.Dim, wrap: true));
        if (pictures.Str("map") is { } map && Images.Load(System.IO.Path.Combine(root, map.Replace('/', System.IO.Path.DirectorySeparatorChar))) is { } picture)
        {
            parts.Add(Ui.V(6, Images.Whole(picture, 520, 10), Ui.H(14, Legend(false, Dighouse.Theme.Tan, "published, found"), Legend(false, Dighouse.Theme.Amber, "published, missed"), Legend(true, Dighouse.Theme.Green, "the agent's finds")).Left()));
        }
        if (missed.Count > 0)
        {
            parts.Add(Section(root, "Missed", missed.Select(m => (m.Str("feature") ?? "",
                $"{m.Str("what") ?? ""}, {m.Str("source") ?? ""}." + (m.Str("stage") is { } stage ? $" Lost: {stage}." : "") + (m.Num("relief_m") is { } relief ? $" About {relief:F1} m of relief." : ""))), close));
        }
        if (extra.Count > 0) parts.Add(Section(root, "Not in the key", extra.Select(id => (id, names.Str(id) ?? "")), close));
        parts.Add(Ui.Text((s.Str("note") ?? "") + " The key: " + (key.Str("published") ?? ""), 12, color: Dighouse.Theme.Faint, wrap: true));
        parts.Add(Ui.H(10, TestSites.All.FirstOrDefault(site => site.Id == key.Str("id")) is { } again
                ? new SecondaryButton("Run it again", "arrow.clockwise", action: () => { App.ReportShown = null; App.StartTest(again); }) : null,
            new SecondaryButton("Try a new area", "mappin.and.ellipse", action: () => { App.ReportShown = null; App.StartProject(); })).Left());
        return Ui.V(14, parts.ToArray());
    }
}
