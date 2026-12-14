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

/// The first-run guide, in three steps: what Dighouse is, setting it up with a model, and a first search.
public sealed class WelcomeView : View
{
    static AppState App => Dighouse.App.State;
    int page;
    bool asked;

    static readonly string[] Titles = ["Welcome", "Set up", "First search"];
    /// How wide the guide's one column is.
    const double Column = 720;

    /// A model in Dighouse, or Claude Code holding Dighouse's tools: either is enough to go on.
    static bool CanContinue => App.ModelReady || App.SearchesFromClaude;

    /// Earlier steps are always open. Someone who has been through the guide can jump ahead, but not past setup until the engine runs.
    bool Reachable(int i) => i < page || (App.Onboarded && (i < 2 || CanContinue));

    protected override Control Build()
    {
        Watch(App, nameof(AppState.Onboarded), nameof(AppState.ModelReady), nameof(AppState.SearchesFromClaude), nameof(AppState.Starting));
        Watch(App.Setup, nameof(Setup.EngineBusy), nameof(Setup.ToolsBusy));
        Watch(App.Engine, nameof(Engine.Ready), nameof(Engine.Account), nameof(Engine.Models));
        // On a first run the engine and the tools are fetched while the person reads the first page.
        if (!asked && !App.Onboarded) { asked = true; _ = App.GetReady(); }

        Control body = page switch
        {
            0 => Intro(),
            1 => SetupPage(),
            _ => App.ModelReady || !App.SearchesFromClaude ? First() : FirstFromClaude(),
        };
        // Each page sits in the middle of the window, and scrolls only when the window is shorter than the page.
        // As wide as the column, or as the window allows on a narrow one.
        var scroll = Ui.Scroll(new Border { Child = body, MaxWidth = Column, Margin = new Thickness(24, 0, 24, 0), Padding = new Thickness(0, 24, 0, 24), VerticalAlignment = VerticalAlignment.Center });

        var foot = new List<Control?>();
        if (page > 0) foot.Add(new SecondaryButton("Back", action: () => Go(page - 1)));
        // The fetching starts on the first page, so the first page says what is being fetched, and from where.
        if (page == 0 && (App.Setup.EngineBusy || App.Setup.ToolsBusy))
        {
            foot.Add(new DigIndicator(13));
            foot.Add(Ui.Text(App.Setup.EngineBusy ? "Getting ready: downloading the Codex engine from OpenAI's releases on GitHub."
                                                  : "Getting ready: preparing the archaeology tools, a few minutes.", 12.5, color: Theme.Dim, wrap: true).Fill());
        }
        else foot.Add(Ui.Spacer());
        if (page == 1 && !CanContinue) foot.Add(Ui.Text("Continue lights up when a model is ready.", 13, color: Theme.Faint));
        if (App.Onboarded) foot.Add(new SecondaryButton("Close guide", action: () => App.ShowWelcome = false));
        else if (page == 2 && (App.ModelReady || !App.SearchesFromClaude))
            foot.Add(new SecondaryButton("Skip for now", action: App.FinishOnboarding).Tip("Go to Home. The guided search stays there."));
        if (page == 2 && !App.ModelReady && App.SearchesFromClaude) foot.Add(Main(new PrimaryButton("Go to Home", action: App.FinishOnboarding)));
        else if (page == 2) foot.Add(Main(new PrimaryButton("Start the guided search", action: Guided) { IsEnabled = App.ModelReady }));
        else foot.Add(Main(new PrimaryButton(page == 0 ? "Get started" : "Continue", action: () => Go(page + 1)) { IsEnabled = !(page == 1 && !CanContinue) }));

        return new Border
        {
            Background = Theme.Bg,
            Child = Ui.V(0, Steps().Centre().Margin(0, 48, 0, 0), scroll.Fill(), Pieces.Hairline(),
                            Ui.H(10, foot.ToArray()).MaxWidth(Column).Margin(24, 16)),
        };
    }

    /// The page's main button is the one Enter presses.
    static PrimaryButton Main(PrimaryButton button)
    {
        button.HotKey = new KeyGesture(Key.Enter);
        return button;
    }

    void Go(int to)
    {
        page = Math.Clamp(to, 0, 2);
        Redraw();
    }

    Grid Steps()
    {
        var parts = new List<Control?>();
        for (var i = 0; i < Titles.Length; i++)
        {
            var at = i;
            var mark = i < page ? Glyph.Make("checkmark", 9, medium: true, Theme.Black())
                                : (Control)Ui.Text($"{i + 1}", 11, Ui.Semibold, i == page ? Theme.Black() : Theme.Dim);
            mark.HorizontalAlignment = HorizontalAlignment.Center;
            mark.VerticalAlignment = VerticalAlignment.Center;
            var circle = new Border
            {
                Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Child = mark,
                Background = i == page ? Theme.Primary : i < page ? Theme.Brush("green", 0.9) : Theme.Raised,
            };
            var step = new PlainButton(Ui.H(8, circle, Ui.Text(Titles[i], 13.5, i == page ? Ui.Semibold : Ui.Regular, i == page ? Theme.Text : Theme.Dim)),
                                       () => { if (Reachable(at)) Go(at); })
            { IsEnabled = Reachable(i) || i == page };
            parts.Add(step.Named($"Step {i + 1}, {Titles[i]}"));
            if (i < Titles.Length - 1) parts.Add(new Border { Width = 28, Height = 1, Background = Theme.Line });
        }
        return Ui.H(10, parts.ToArray());
    }

    Control Intro()
    {
        var icon = new Image { Source = new Avalonia.Media.Imaging.Bitmap(Avalonia.Platform.AssetLoader.Open(new Uri("avares://Dighouse/Assets/AppIcon.png"))), Width = 64, Height = 64 };
        return Ui.V(20,
            Ui.H(16, icon, Ui.Text("Dighouse", 40, Ui.Bold)).Left(),
            Ui.Text("Open archaeology on your computer. An AI agent searches public lidar for places people built, and checks each find. You decide what it is.", 18, color: Theme.Dim, wrap: true),
            Ui.V(8, RevealSlider.Forest(300),
                    Ui.Text("Lidar is a laser scan from an aircraft that sees the ground through the trees. Drag the handle, at Serpent Mound in Ohio.", 13, color: Theme.Faint, wrap: true)),
            Ui.H(10, VerticalAlignment.Stretch,
                 Point("dig.grid", "The agent searches", "It fetches open lidar, takes the trees away, and looks at every tile.").Fill(),
                 Point("dig.layers", "Every find is checked", "A slice, a second model's opinion, open maps, and what is published.").Fill(),
                 Point("person", "You decide", "Nothing is called new. Locations stay on this computer.").Fill()));
    }

    static Control SetupPage() => Ui.V(16,
        Ui.Text("Set up", 32, Ui.Bold),
        Ui.Text("Dighouse fetches what it runs on. Then you give it a model to think with: the ChatGPT or Claude account you already have.", 16, color: Theme.Dim, wrap: true),
        new SetupChecklist());

    /// The last page for a person with Claude alone: the first search is asked for in Claude Code, and shows up here.
    static Control FirstFromClaude() => Ui.V(16,
        Ui.Text("Your first search, from Claude Code", 32, Ui.Bold),
        Ui.Text("Claude Code has Dighouse's tools and its search guide. Ask it for a search, and the project appears here for you to decide.", 16, color: Theme.Dim, wrap: true),
        Pieces.Panel(Ui.V(12,
            ClaudeStep(1, "Open Claude Code", "In a terminal, type claude."),
            ClaudeStep(2, "Ask for a search", "For a first one: “Use Dighouse to search Serpent Mound in Ohio and report back.”"),
            ClaudeStep(3, "Decide here", "The project shows in Dighouse's sidebar with its finds, each waiting for your decision.")), 16),
        Ui.Text("The chat inside Dighouse stays off until you add ChatGPT or an OpenAI key, in Settings.", 13.5, color: Theme.Faint, wrap: true));

    static Control ClaudeStep(int number, string title, string text)
    {
        var mark = new Border
        {
            Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = Theme.Brush("tan", 0.14),
            Child = Ui.Text($"{number}", 12, Ui.Bold, Theme.Tan).Centre().Middle(),
        };
        return Ui.H(12, VerticalAlignment.Top, mark, Ui.V(2, Ui.Text(title, 15, Ui.Semibold), Ui.Text(text, 14, color: Theme.Dim, wrap: true)).Fill());
    }

    Control First()
    {
        var guided = new StartTile("dig.trowel", "The guided first search",
            "Ten minutes at Serpent Mound in Ohio, a step at a time: get the ground, look at it, open a find, read the record and decide.",
            Guided, strong: true, grow: 1.12) { IsEnabled = App.ModelReady };
        var find = new StartTile("sparkle.magnifyingglass", "Find something",
            "The agent picks a region with open lidar and little on record, and searches it for as long as you choose.",
            () => { App.FinishOnboarding(); App.RunWorkflow("timed-research"); }, tint: "clay", grow: 1.12) { IsEnabled = App.ModelReady };
        var pick = new StartTile("map", "Pick a place", "Click anywhere on the map with open lidar and start a search there.",
            () => { App.FinishOnboarding(); App.Route = Route.NewProject; }, tint: "sky", grow: 1.12) { IsEnabled = App.ModelReady };
        return Ui.V(16,
            Ui.Text("Your first search", 32, Ui.Bold),
            Ui.Text("Start with a guided search of a place everyone knows. It shows every step, and ends with your own decision.", 16, color: Theme.Dim, wrap: true),
            guided,
            Ui.Text("Or go straight to your own", 15, Ui.Semibold).Margin(0, 8, 0, 0),
            Ui.H(10, VerticalAlignment.Stretch, find.Fill(), pick.Fill()),
            Ui.Text("Home has more: known sites to learn on, open surveys, and a test that scores the agent on a famous site.", 13.5, color: Theme.Faint, wrap: true));
    }

    /// Leave the guide for the first-project tutorial: one real search, a step at a time.
    static void Guided()
    {
        App.FinishOnboarding();
        App.StartTutorial();
    }

    static Control Point(string icon, string title, string text) =>
        Pieces.Panel(Ui.V(8, Pieces.IconTile(icon, 30).Left(), Ui.V(4, Ui.Text(title, 15, Ui.Semibold), Ui.Text(text, 13.5, color: Theme.Dim, wrap: true))).Top(), 14);
}

/// What Dighouse needs, in the order it needs it: the engine, the tools, then a model. Each step says where it stands,
/// and the first one still to do offers the one thing to press.
public sealed class SetupChecklist : View
{
    static AppState App => Dighouse.App.State;
    bool signingIn;
    string? signInProblem;

    /// A model in Dighouse, or Claude Code holding Dighouse's tools.
    static bool Thinks => App.ModelReady || App.SearchesFromClaude;

    /// The first step still to do: 0 the engine, 1 the tools, 2 the model, 3 nothing.
    static int Current => App.Setup.Codex is null && App.Setup.Claude is null ? 0 : !App.Setup.ToolsReady ? 1 : !Thinks ? 2 : 3;

    protected override Control Build()
    {
        var (setup, engine) = (App.Setup, App.Engine);
        Watch(App, nameof(AppState.Starting), nameof(AppState.ModelReady), nameof(AppState.SearchesFromClaude), nameof(AppState.ModelName));
        Watch(setup);
        Watch(engine, nameof(Engine.Ready), nameof(Engine.Account), nameof(Engine.Models), nameof(Engine.Problem));

        var version = setup.CodexVersion.Split(' ').LastOrDefault() ?? setup.CodexVersion;
        Control? engineAction = setup.Codex is null && setup.Claude is null && !setup.EngineBusy
            ? new PrimaryButton(setup.EngineProblem is null ? "Install Codex" : "Try again", action: () => _ = Then(setup.InstallEngine())) : null;
        var engineStep = Step(0, setup.Codex is not null || setup.Claude is not null, setup.EngineBusy, "The agent harness",
            setup.Codex is not null ? (setup.Claude is null ? $"Codex, {version}" : $"Codex {version} and Claude Code") : setup.Claude is not null ? "Claude Code is ready on this computer."
            : setup.EngineBusy ? $"Downloading Codex from OpenAI's releases on GitHub. {(int)(setup.EngineProgress * 100)}% of about 220 MB."
            : setup.EngineProblem ?? "Codex (OpenAI) or Claude Code (Anthropic) lets a model use Dighouse's tools.", null, engineAction);

        var count = ToolGuide.ToolCount;
        Control? toolsAction = null;
        if (!setup.ToolsReady && !setup.ToolsBusy && setup.Uv is not null && setup.ToolsSource is not null)
        {
            var title = setup.ToolsProblem is null ? "Prepare them" : "Try again";
            Action prepare = () => _ = Then(setup.PrepareTools());
            toolsAction = Current == 1 ? new PrimaryButton(title, action: prepare) : new SecondaryButton(title, action: prepare);
        }
        else if (!setup.ToolsReady && setup.Uv is null && !setup.UvBusy && setup.ToolsSource is not null)
        {
            toolsAction = new SecondaryButton(setup.UvProblem is null ? "Get uv" : "Try again", action: () => _ = Then(setup.InstallUv()));
        }
        var toolsStep = Step(1, setup.ToolsReady, setup.ToolsBusy || setup.UvBusy, "The archaeology tools",
            setup.ToolsReady ? $"{count} tools that fetch lidar, check finds and keep records."
            : setup.ToolsSource is null ? "The tools are missing from this copy of Dighouse."
            : setup.UvBusy ? "Downloading uv, a small program that runs the tools, from its releases on GitHub."
            : setup.Uv is null ? setup.UvProblem ?? "Needs uv, a small program that runs the tools. Dighouse can fetch it from its releases on GitHub."
            : setup.ToolsBusy ? $"Preparing {count} tools. This takes a few minutes the first time."
            : setup.ToolsProblem ?? $"{count} tools that fetch lidar, check finds and keep records. Preparing them takes a few minutes the first time.", null, toolsAction);

        Control? modelAction = App.ModelReady ? ModelPicker.Pill(App.ModelName, App.Models, App.Model?.Id, m => App.PickModel(m)) : null;
        var modelStep = Step(2, Thinks, signingIn || (Current == 2 && App.Starting), "A model to think with",
            !App.ModelReady && App.SearchesFromClaude ? "Claude, through Claude Code. It runs the search with Dighouse's tools, and you decide the finds here."
            : App.ModelReady ? $"{(App.Claude.Ready ? "Signed in to Claude Code. " : $"Signed in as {engine.Account}. ")}{App.Models.Count} official models ready."
            : signingIn ? "Finish signing in in your browser. This page moves on by itself."
            : signInProblem ?? (engine.Account is not null ? engine.Problem ?? "Signed in. Reading the models."
                : Current < 2 ? "ChatGPT (Codex), Claude (Claude Code), or an OpenAI API key, once the first two are ready."
                : "Dighouse runs each provider on its own official harness, and your work goes only to that provider. Choose one."), null, modelAction);

        var steps = new List<Control?> { engineStep, Pieces.Hairline(), toolsStep, Pieces.Hairline(), modelStep };
        if (Current == 2 && !signingIn)
        {
            if (engine.Running) steps.Add(Accounts());
            steps.Add(new ClaudeLogin(welcome: true));
        }

        var below = new List<Control?> { new SecondaryButton("Check again", action: () => _ = App.Boot()) { IsEnabled = !App.Starting } };
        if (App.Starting) below.Add(new DigIndicator());
        if (App.ModelReady)
            below.Add(Ui.Text("Looking at tiles needs a model that reads images. You can change the model at any time from the chat.", 12.5, color: Theme.Faint, wrap: true).Fill());
        return Ui.V(14, Pieces.Panel(Ui.V(0, steps.ToArray())), Ui.H(12, below.ToArray()));
    }

    static async Task Then(Task first)
    {
        await first;
        await App.Boot();
    }

    /// The two accounts the search can run on, side by side.
    Control Accounts()
    {
        var engine = App.Engine;
        var signIn = new PrimaryButton("Sign in with ChatGPT", action: async () =>
        {
            signingIn = true;
            signInProblem = null;
            Redraw();
            try { await engine.SignIn(); await App.Boot(); } catch (EngineError error) { signInProblem = error.Message; }
            signingIn = false;
            Redraw();
        });
        var chatgpt = Ui.Box(Ui.V(8, Ui.Text("A ChatGPT account", 14.5, Ui.Semibold),
            Ui.Text("Runs interactive searches on your ChatGPT plan in Codex. Dighouse never sees your password.", 14, color: Theme.Dim, wrap: true).Fill(),
            signIn.Left()), Theme.Ink(0.04), 10, new Thickness(14));
        var key = Ui.Box(Ui.V(8, Ui.Text("An OpenAI API key", 14.5, Ui.Semibold), new APIKeySignIn(alwaysOpen: true)), Theme.Ink(0.04), 10, new Thickness(14));
        // The left margin lines it up under the step's name.
        return Ui.H(10, VerticalAlignment.Stretch, chatgpt.Fill(), key.Fill()).Margin(50, 0, 16, 10);
    }

    static Control Step(int index, bool done, bool busy, string title, string detail, (string title, string url)? link, Control? action)
    {
        Control mark;
        if (done) mark = Glyph.Make("checkmark.circle.fill", 15, color: Theme.Green);
        else if (busy) mark = new DigIndicator(13);
        else
        {
            mark = new Border
            {
                Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = Current == index ? Theme.Primary : Theme.Ink(0.1),
                Child = Ui.Text($"{index + 1}", 11.5, Ui.Bold, Current == index ? Theme.Black() : Theme.Dim).Centre().Middle(),
            };
        }
        var words = Ui.V(4, Ui.Text(title, 15, Ui.Semibold, done || Current == index ? Theme.Text : Theme.Dim), Ui.Text(detail, 14, color: Theme.Dim, wrap: true),
                            link is { } l ? new PlainButton(l.title, 14, action: () => Dighouse.App.OpenPage(l.url)).Left() : null).Fill();
        var row = Ui.H(12, VerticalAlignment.Top, new Border { Width = 28, Height = 22, Child = mark }, words, action);
        row.Margin = new Thickness(16);
        return row.Named($"Step {index + 1}, {title}: {(done ? "done" : busy ? "working" : "to do")}");
    }
}

/// Sign the engine in with an OpenAI API key instead of a ChatGPT account. Offered only while nothing is signed in, so it
/// never replaces a person's Codex sign-in. alwaysOpen shows it without the line that unfolds it, where the key is one
/// of two choices side by side.
public sealed class APIKeySignIn(bool alwaysOpen = false) : View
{
    static AppState App => Dighouse.App.State;
    bool open, busy;
    string? problem;
    string key = "";

    protected override Control Build()
    {
        var parts = new List<Control?>();
        if (!alwaysOpen)
        {
            parts.Add(new PlainButton(Ui.H(4, Glyph.Make(open ? "chevron.down" : "chevron.right", 9, medium: true, Theme.Dim), Ui.Text("Use an OpenAI API key instead", 12.5, color: Theme.Dim)),
                                      () => { open = !open; Redraw(); }).Left().Named("Use an OpenAI API key instead"));
        }
        if (open || alwaysOpen)
        {
            parts.Add(Ui.Text(problem ?? (alwaysOpen ? "Pay as you go, for interactive searches, unattended runs and fast bulk tile screening."
                : "Each request is billed to the key, unlocking unattended runs and bulk screening. Kept in a file only you can read."),
                alwaysOpen ? 13 : 12, color: problem is not null ? Theme.Amber : alwaysOpen ? Theme.Dim : Theme.Faint, wrap: true));
            var box = new TextBox
            {
                PlaceholderText = "sk-…", PasswordChar = '•', Text = key, FontSize = 13 * Theme.Scale, Height = 30, MaxWidth = 260, CornerRadius = new CornerRadius(8),
                Background = Theme.Ink(0.06), BorderBrush = Theme.Line, Foreground = Theme.Text,
            }.Named("OpenAI API key");
            var signIn = new SecondaryButton("Sign in", action: async () =>
            {
                busy = true;
                problem = null;
                Redraw();
                try { await App.Engine.SignIn(key); key = ""; await App.Boot(); } catch (EngineError error) { problem = error.Message; }
                busy = false;
                Redraw();
            }) { IsEnabled = key.Trim().Length >= 20 };
            box.TextChanged += (_, _) => { key = (box.Text ?? ""); signIn.IsEnabled = key.Trim().Length >= 20; };
            parts.Add(Ui.H(8, box.Fill(), busy ? new DigIndicator() : signIn));
        }
        return Ui.V(8, parts.ToArray());
    }
}

/// A card that starts something: an icon, a title, and one or two lines on what happens. tint is the card's own colour:
/// its icon, a faint wash, and its edge under the pointer. grow makes the words larger, for the welcome guide.
public sealed class StartTile : Pressable
{
    readonly string tint;
    readonly bool strong;
    readonly Control arrow;

    public StartTile(string icon, string title, string text, Action action, bool strong = false, string tint = "tan", double grow = 1)
    {
        (this.tint, this.strong) = (tint, strong);
        var words = Ui.V(4, Ui.Text(title, (strong ? 16 : 14.5) * grow, Ui.Semibold), Ui.Text(text, 13 * grow, color: Theme.Dim, wrap: true));
        arrow = Glyph.Make("arrow.right", strong ? 13 : 11, medium: true, Theme.Brush(tint));
        Content = strong
            ? Ui.H(14, Pieces.IconTile(icon, 42, tint), words.Fill(), arrow)
            : Ui.V(10, Ui.H(0, Pieces.IconTile(icon, 30, tint), Ui.Spacer(), arrow), words);
        Padding = new Thickness(strong ? 18 : 14);
        MinHeight = strong ? 0 : 118;
        CornerRadius = new CornerRadius(14);
        BorderThickness = new Thickness(1);
        HorizontalAlignment = HorizontalAlignment.Stretch;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Top;
        this.Named(title);
        On(action);
    }

    // The main card carries a warm wash and its edge. The others keep the page's own surface, with their colour in the
    // icon and, under the pointer, in a faint wash and the edge: four full washes side by side clashed.
    protected override void Show()
    {
        var lit = Hovering && IsEnabled;
        Background = Theme.Brush(tint, strong ? 0.1 : lit ? 0.08 : 0.03);
        BorderBrush = strong ? Theme.Brush(tint, lit ? 0.85 : 0.45) : lit ? Theme.Brush(tint, 0.6) : Theme.Line;
        if (!strong) arrow.Opacity = lit ? 1 : 0;
        Opacity = IsEnabled ? 1 : 0.5;
    }
}
