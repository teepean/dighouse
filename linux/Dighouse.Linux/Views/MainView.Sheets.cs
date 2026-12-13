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
using Avalonia.VisualTree;
namespace Dighouse;

/// What opens over the window: Ctrl+K, Find a chat, and what a way to start will do. A click beside it, or Escape, closes it.
public sealed class SheetLayer : View
{
    static AppState App => Dighouse.App.State;
    /// Decide is kept while it is open, so Turn it in 3D can open over it and Decide is where it was when that closes.
    Control? decide;   // Linux: Decide is a placeholder until it is ported (plan 3)
    (string title, string path)? turned;
    Control? relief;

    protected override Control Build()
    {
        Watch(App, nameof(AppState.Jumping), nameof(AppState.FindingChat), nameof(AppState.Previewing), nameof(AppState.TestPicking), nameof(AppState.Reviewing), nameof(AppState.ReportShown),
            nameof(AppState.Turning));
        Watch(App, "rename", () =>
        {
            if (App.RenameRequest is not { } thread) return;
            App.RenameRequest = null;
            _ = Sidebar.Rename(this, thread);
        }, nameof(AppState.RenameRequest));
        Control? sheet = null;
        Action close = () => { };
        var high = false;
        if (App.Jumping) (sheet, close, high) = (new Placeholder("Jump to", "CommandPalette.cs"), () => App.Jumping = false, true);
        else if (App.FindingChat) (sheet, close) = (new Placeholder("Find a chat", "FindChat.cs"), () => App.FindingChat = false);
        else if (App.Previewing is { } flow) (sheet, close) = (new StartSheet(flow), () => App.Previewing = null);
        else if (App.Reviewing)
        {
            decide ??= new Placeholder("Decide", "Decide.cs");
            if (decide.Parent is Border before) before.Child = null;
            (sheet, close) = (decide, () => App.Reviewing = false);
        }
        else if (App.ReportShown is { } report) (sheet, close) = (new Placeholder("The search report", "Decide.cs"), () => App.ReportShown = null);
        else if (App.TestPicking) (sheet, close) = (new Placeholder("Test it blind", "BlindTest.cs"), () => App.TestPicking = false);
        if (!App.Reviewing) decide = null;
        if (App.Turning != turned) { turned = App.Turning; relief = turned is var (title, path) ? new Placeholder($"Turn it in 3D: {title}", "Relief3D.cs") : null; }
        if (sheet is null && relief is null) return new Border();
        var layers = new List<Control?>();
        if (sheet is not null) layers.AddRange(Card(sheet, close, high));
        // Turn it in 3D opens over whatever is open, and Escape or a click beside it closes only it.
        if (relief is not null)
        {
            if (relief.Parent is Border was) was.Child = null;
            layers.AddRange(Card(relief, () => App.Turning = null, false));
        }
        return Ui.Z(layers.ToArray());
    }

    /// Sheets open below the window's top strip, where the window's own buttons are drawn and a drag moves the window.
    public const double BelowTop = 48;

    static Control[] Card(Control sheet, Action close, bool high)
    {
        var veil = new Border { Background = Theme.Black(0.35) };
        veil.Tapped += (_, _) => close();
        var card = new Border
        {
            Child = sheet, Background = Theme.Bg, CornerRadius = new CornerRadius(14), BorderBrush = Theme.Line, BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = high ? VerticalAlignment.Top : VerticalAlignment.Center, Margin = new Thickness(0, BelowTop, 0, 0),
        };
        card.KeyDown += (_, e) => { if (e.Key == Key.Escape) { close(); e.Handled = true; } };
        // Escape reaches the card only from inside it: when the sheet puts the keyboard nowhere in it, the card takes it.
        card.Focusable = true;
        card.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (TopLevel.GetTopLevel(card)?.FocusManager?.GetFocusedElement() is not Visual focused || !card.IsVisualAncestorOf(focused)) card.Focus();
        });
        return [veil, card];
    }
}

/// What a way to start will do, before it starts: what the agent reads, what you get, and Start. Find something asks
/// how long; Size up a place asks which place, so the agent does not spend a turn asking.
public sealed class StartSheet(ToolGuide.Workflow flow) : View
{
    static AppState App => Dighouse.App.State;
    int minutes = 60;
    string place = "";

    /// Under half an hour a session ends before its first sweep is looked at.
    static readonly int[] Lengths = [30, 60, 120, 240, 300, 480];

    /// What happens, a line each: who does it and what.
    (string who, string does)[] Steps => flow.Id switch
    {
        "timed-research" =>
        [
            ("The agent", "picks a region with open lidar and little on record."),
            ("The agent", "searches it area by area and checks every find, until the time is up."),
            ("A second model", "gives its opinion on the finds a person will see."),
            ("You", "decide what each find is. Nothing is called new."),
        ],
        "research" =>
        [
            ("The agent", "reads the open archives and the catalog of surveys."),
            ("The agent", "proposes three searches, each with the closest published study."),
            ("You", "pick one. No project is made before that."),
        ],
        "surveys" =>
        [
            ("The agent", "reads the catalog of lidar surveys that archaeologists flew and shared."),
            ("You", "get a list: where each survey is, whether it needs an account, and what a search there could add."),
        ],
        "place" =>
        [
            ("You", "name a place."),
            ("The agent", "says which open lidar covers it and which sites are already recorded there. No project is made."),
        ],
        _ => flow.Steps.Select(s => (s.Who, s.Does)).ToArray(),
    };

    bool AsksPlace => flow.Id == "place";
    string Named => place.Trim();

    void Start()
    {
        if (flow.Id == "timed-research") { App.StartTimedResearch(minutes); return; }
        if (AsksPlace && Named.Length < 3) return;
        App.Previewing = null;
        if (AsksPlace) App.AskGeneral($"Which open lidar covers {Named}, and which sites are already recorded there?");
        else App.Run(flow);
    }

    protected override Control Build()
    {
        Watch(App, nameof(AppState.SpendCap), nameof(AppState.ModelID), nameof(AppState.ModelReady));
        var parts = new List<Control?>
        {
            Ui.H(12, Pieces.IconTile(flow.Icon, 36, StartChoices.Tints.GetValueOrDefault(flow.Id) ?? "tan"), Ui.Text(flow.Title, 19, Ui.Semibold)),
        };
        if (flow.Id == "timed-research" && !App.TimedResearchAllowed)
        {
            parts.Add(Ui.H(10, Glyph.Make("shield.lefthalf.filled", 16, color: Theme.Amber), Ui.Text("Unattended multi-hour searches need an OpenAI API key so they do not put a consumer ChatGPT plan at risk. Use Pick a place or a chat while you watch, or switch to an API key in Settings.", 14, color: Theme.Dim, wrap: true).Fill()));
            parts.Add(Ui.H(8, new SecondaryButton("Cancel", action: () => App.Previewing = null),
                new PrimaryButton("Open Settings", action: () => { App.Previewing = null; App.SettingsSection = SettingsSection.Account; App.Show(Route.Settings); }).Tip("Switch to an OpenAI API key in Settings to run unattended sessions.")));
            return Ui.V(16, parts.ToArray()).Margin(24).Size(width: 520);
        }
        var steps = Steps.Select((step, index) =>
        {
            var number = Ui.Box(Ui.Text($"{index + 1}", 11.5, Ui.Bold, Theme.Tan).Centre().Middle(), Theme.Brush("tan", 0.14), 10).Size(20, 20).Top();
            var words = Ui.Text("", 13.5, color: Theme.Dim, wrap: true);
            words.Inlines.Add(new Run { Text = step.who, FontWeight = Ui.Semibold, Foreground = Theme.Text });
            words.Inlines.Add(new Run { Text = " " + step.does });
            return (Control)Ui.H(10, VerticalAlignment.Top, number, words.Fill());
        }).ToArray();
        parts.Add(Ui.V(8, steps));
        var start = new PrimaryButton("Start", action: Start) { IsEnabled = !AsksPlace || Named.Length >= 3 };
        var hint = Ui.Text(flow.Id == "timed-research" ? "Starts at once in a project of its own. Stop it at any time."
            : AsksPlace && Named.Length < 3 ? "Type a place, and Start lights up." : "Starts a chat, and the agent begins at once. Stop it at any time.", 12.5, color: Theme.Faint, wrap: true);
        if (flow.Id == "timed-research")
        {
            var lengths = Segmented.Make(Lengths.Select(n => (n, n < 60 ? $"{n} min" : n == 60 ? "1 hour" : $"{n / 60} hours")), minutes, picked => { minutes = picked; Later(); }, compact: true);
            parts.Add(Ui.V(8, Ui.Text("How long", 13, Ui.Semibold), lengths.Named("How long")));
            parts.Add(AccountSettings.SpendLimit());
        }
        if (AsksPlace)
        {
            var field = Pieces.Field("A place, such as Newark Earthworks, Ohio");
            field.Text = place;
            field.TextChanged += (_, _) =>
            {
                place = field.Text;
                start.IsEnabled = Named.Length >= 3;
                hint.Text = Named.Length < 3 ? "Type a place, and Start lights up." : "Starts a chat, and the agent begins at once. Stop it at any time.";
            };
            field.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Start(); e.Handled = true; } };
            field.Loaded += (_, _) => field.Focus();
            parts.Add(field);
        }
        parts.Add(Pieces.Hairline());
        parts.Add(Ui.H(10, hint.Fill(), new SecondaryButton("Cancel", action: () => App.Previewing = null), start));
        return Ui.V(16, parts.ToArray()).Margin(24).Size(width: 520);
    }
}
