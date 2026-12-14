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

/// Settings: its parts down the left, and one part at a time beside them.
public sealed class SettingsPage : View
{
    static AppState App => Dighouse.App.State;
    bool wide = true;

    public SettingsPage()
    {
        SizeChanged += (_, e) =>
        {
            var now = e.NewSize.Width >= 720;
            if (now != wide) { wide = now; Later(); }
        };
    }

    static string Icon(SettingsSection section) => section switch
    {
        SettingsSection.Account => "person.crop.circle", SettingsSection.Data => "lock", SettingsSection.Look => "paintpalette",
        SettingsSection.Tools => "wrench.and.screwdriver", SettingsSection.Runs => "arrow.triangle.2.circlepath", _ => "info.circle",
    };

    /// One sentence under the title, saying what the part is for.
    static string About(SettingsSection section) => section switch
    {
        SettingsSection.Account => "Your ChatGPT and Claude accounts, and the models that search and check.",
        SettingsSection.Data => "Where your work is kept, the space it takes, what leaves this computer, and free keys.",
        SettingsSection.Look => "Colours, text size, and how a project opens.",
        SettingsSection.Tools => "What the agent can do by itself, and the other apps it can reach.",
        SettingsSection.Runs => "What happens when you ask for something, and the models you can use.",
        _ => "The version, new versions, and help.",
    };

    protected override Control Build()
    {
        Watch(App, nameof(AppState.SettingsSection));
        var section = App.SettingsSection;
        var parts = new List<Control?>();
        if (!wide)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            foreach (var s in SettingsSections.All) row.Children.Add(new SecondaryButton(s.Title(), action: () => App.SettingsSection = s) { Opacity = s == section ? 1 : 0.7 });
            parts.Add(new ScrollViewer { Content = row, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled });
        }
        parts.Add(Ui.H(14, Pieces.IconTile(Icon(section), 42), Ui.V(2, Ui.Text(section.Title(), 22, Ui.Bold), Ui.Text(About(section), 13.5, color: Theme.Dim, wrap: true)).Fill()).Margin(0, 0, 0, 4));
        parts.Add(section switch
        {
            SettingsSection.Account => new AccountSettings(),
            SettingsSection.Look => new LookSettings(),
            SettingsSection.Data => new DataSettings(),
            SettingsSection.Tools => new ToolsSettings(),
            SettingsSection.Runs => new RunSettings(),
            SettingsSection.About => new AboutSettings(),
            _ => new AboutSettings(),
        });
        // One column in the middle of the page, as on Home and in the Toolbox.
        var page = Ui.Scroll(Ui.V(20, parts.ToArray()).Margin(32, 24, 32, 48).MaxWidth(760));
        if (!wide) return new Border { Background = Theme.Bg, Child = page };
        var list = Ui.V(2, SettingsSections.All.Select(s => (Control)new RowButton(Ui.H(10, Glyph.Make(Icon(s), 13.5 * Theme.Scale).Size(width: 20), Ui.Text(s.Title(), 13.5)), s == section,
            () => App.SettingsSection = s).Named(s.Title())).ToArray()).Top().Margin(12).Size(width: 210);
        return new Border { Background = Theme.Bg, Child = Ui.H(0, VerticalAlignment.Stretch, list, Pieces.Hairline(vertical: true), page.Fill()) };
    }

    /// A heading over a group of settings, with how the group stands at its right.
    public static Control GroupTitle(string text, Control? trailing = null) => Ui.H(10, Ui.Text(text, 15, Ui.Semibold), Ui.Spacer(8), trailing).Margin(0, 6, 0, 0);

    /// How a part stands, as a dot and a few words: green for ready, amber for a problem, grey while waiting.
    public static Control StatusWord(bool? ok, string text) =>
        Ui.H(6, new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5), Background = ok == true ? Theme.Green : ok == false ? Theme.Amber : Theme.Faint },
            Ui.Text(text, 12.5, color: ok == false ? Theme.Amber : Theme.Dim, lines: 1));

    public static Control Row(string title, string note, Control? content) =>
        Ui.H(16, Ui.V(4, Ui.Text(title, 13.5, Ui.Medium), note.Length > 0 ? Ui.Text(note, 12.5, color: Theme.Dim, wrap: true) : null).Fill(), content).Margin(14, 10);
}

/// Colours, text size, and how a project opens.
public sealed class LookSettings : View
{
    static AppState App => Dighouse.App.State;

    protected override Control Build()
    {
        Watch(App, nameof(AppState.Look), nameof(AppState.TextSize), nameof(AppState.Layout));
        var looks = Looks.All.Select(look =>
        {
            var chosen = App.Look == look.Name();
            var swatch = Ui.H(4, Dot(look, "bg"), Dot(look, "tan"), Dot(look, "accent"));
            var card = new SurfaceButton(Ui.V(8, swatch.Left(), Ui.V(2, Ui.Text(look.Name(), 14, Ui.Semibold), Ui.Text(look.Note(), 12.5, color: Theme.Dim))).Margin(14),
                                         action: () => App.Look = look.Name()) { Chosen = chosen };
            return (Control)card.Named(look.Name() + (chosen ? ", chosen" : "")).Fill();
        }).ToArray();
        var sizes = TextSize.All.Select(size => (Control)(App.TextSize == size.id
            ? new PrimaryButton(size.name, action: () => { })
            : new SecondaryButton(size.name, action: () => App.TextSize = size.id))).ToArray();
        var layouts = Segmented.Make(PaneLayouts.All.Select(layout => (layout, layout.Name(), (string?)layout.Icon())), App.Layout, layout => App.Layout = layout, compact: true);
        return Ui.V(24,
            Pieces.PageSection("Look", "Three looks. Earth is the app icon's own colours.", Ui.H(10, VerticalAlignment.Stretch, looks)),
            Ui.V(10, SettingsPage.GroupTitle("Text and layout"), Pieces.Panel(Ui.V(0,
                SettingsPage.Row("Text size", "Ctrl and + or − change it too.", Ui.H(8, sizes)),
                Pieces.Hairline(),
                SettingsPage.Row("A project opens as", "The chat, the map and work, or both side by side.", layouts)))));
    }

    static Control Dot(Look look, string colour)
    {
        var found = Theme.ColourIn(look, colour);
        return new Ellipse { Width = 18, Height = 18, Fill = new SolidColorBrush(found), Stroke = Theme.Line, StrokeThickness = 1 };
    }
}

/// Who is signed in, the name that signs decisions, the model that searches, and the model that gives second opinions.
public sealed class AccountSettings : View
{
    static AppState App => Dighouse.App.State;
    bool signingIn;
    string? signInProblem;

    static bool WithKey => App.Engine.Account == "an OpenAI API key";

    /// Plain warnings about the two choices, or none when they are sound.
    static List<string> Warnings()
    {
        var warnings = new List<string>();
        if (App.ModelNotice is { } notice) warnings.Add(notice);
        if (App.Model is { ReadsImages: false } m) warnings.Add($"{m.Name} cannot read images, so it cannot look at tiles. Choose a model that reads images.");
        if (App.SecondModelID is null) warnings.Add("No second opinion model is chosen, so finds cannot get an independent second opinion.");
        if (App.RefusedSecondModel is { } refusal && App.SecondOpinionModels.Count == 0) warnings.Add($"{App.SecondModelName} refused the last second opinion: {AppState.ShortReason(refusal)} Choose another model.");
        if (App.SecondModelID is not null && App.SecondModelID == App.Model?.Id) warnings.Add("The second opinion uses the same model as the agent. A different model gives a truly independent opinion.");
        return warnings;
    }

    /// Whose account a second opinion runs on, as one sentence.
    static string OpinionCost()
    {
        if (App.SecondModelID is not { } id) return "";
        if (id.StartsWith("anthropic/")) return "Billed to your Anthropic API key, over Anthropic's official API.";
        if (id.StartsWith("openai/")) return "Billed to your OpenAI API key, over OpenAI's official API.";
        if (id.StartsWith("local/")) return "Runs on your local vision server ($0 API cost).";
        return WithKey ? "Billed to your OpenAI API key." : $"Runs interactively on your ChatGPT plan, and waits while under {AppState.OpinionFloor}% is left.";
    }

    /// "codex-cli 0.171.0-alpha.2" as "0.171.0".
    public static string Version(string text) => text.Split(' ').LastOrDefault()?.Split('-').FirstOrDefault() ?? text;

    protected override Control Build()
    {
        var (engine, setup, chat) = (App.Engine, App.Setup, App.Chat);
        Watch(App, nameof(AppState.Models), nameof(AppState.SpendCap), nameof(AppState.ModelID), nameof(AppState.SecondModelID), nameof(AppState.Effort), nameof(AppState.ModelNotice), nameof(AppState.Starting), nameof(AppState.OpinionsWaiting),
              nameof(AppState.SecondModelRefusal));
        Watch(engine, nameof(Engine.Ready), nameof(Engine.Account), nameof(Engine.Models), nameof(Engine.Problem), nameof(Engine.Plan));
        Watch(chat, nameof(ChatModel.UsageLeft));
        var parts = new List<Control?>();
        if (Warnings() is { Count: > 0 } warnings)
        {
            parts.Add(Ui.Box(Ui.V(6, warnings.Select(w => (Control)Ui.H(6, VerticalAlignment.Top, Glyph.Make("exclamationmark.triangle", 12.5 * Theme.Scale, color: Theme.Amber),
                Ui.Text(w, 12.5, color: Theme.Amber, wrap: true).Fill())).ToArray()), Theme.Brush("amber", 0.08), 10, new Thickness(12)));
        }
        parts.Add(SettingsPage.GroupTitle("Your accounts", Ui.Text("Use either, or both", 12.5, color: Theme.Faint)));
        parts.Add(Account());
        parts.Add(new ClaudeAccount());
        parts.Add(new LocalVision());
        parts.Add(Ui.Text("Sign in to ChatGPT (Codex), Claude (Claude Code), or both. Each runs strictly on its own official harness — never proxied across providers.",
                          12.5, color: Theme.Faint, wrap: true));
        var name = Pieces.Field("Name", 13);
        name.Text = App.UserName;
        name.Width = 220;
        name.LostFocus += (_, _) => App.UserName = name.Text.Trim();
        parts.Add(Pieces.Panel(SettingsPage.Row("Your name", "Signs your decisions.", name)));

        parts.Add(SettingsPage.GroupTitle("The search", Ui.H(10,
            SettingsPage.StatusWord(App.ModelReady ? true : App.Starting ? null : false, App.Claude.Ready
                ? engine.Account is not null ? "Codex & Claude Code ready" : "Claude Code ready"
                : App.ModelReady ? $"Codex {Version(setup.CodexVersion)} is running" : App.Starting ? "Starting" : "Sign in to ChatGPT or Claude above"),
            !engine.Ready && !App.Starting && setup.Codex is not null ? new SecondaryButton("Restart", action: () => _ = App.Boot()) : null)));
        parts.Add(Pieces.Panel(Ui.V(0,
            SettingsPage.Row("Model", $"Runs on {App.ActiveHarnessName}. Must read images to look at tiles.",
                ModelPicker.Pill(App.ModelName, App.Models, App.Model?.Id, m => { App.PickModel(m); App.ModelNotice = null; })),
            Pieces.Hairline(), EffortRow())));

        parts.Add(SettingsPage.GroupTitle("Second opinions", SettingsPage.StatusWord(App.SecondModelID is null ? false : App.OpinionsWaiting is null ? true : null,
            App.SecondModelID is null ? "No model chosen" : App.OpinionsWaiting is null ? "Asked about finds a person will see" : "Waiting until usage resets")));
        parts.Add(Pieces.Panel(Ui.V(0, SettingsPage.Row("Model", string.Join(" ", new[] { "Sees each find on its own, without the agent's verdict.", OpinionCost() }.Where(s => s.Length > 0)),
            ModelPicker.Pill(App.SecondModelName, App.OpinionChoices, App.SecondModelID, m => { App.SecondModelID = m.Id; App.ModelNotice = null; })), Pieces.Hairline(), new SecondOrder())));

        parts.Add(Ui.Text($"{App.Models.Count} official search models across {Harnesses}. No third-party proxies.", 12.5, color: Theme.Faint, wrap: true));
        parts.Add(SpendLimit());
        return Ui.V(14, parts.ToArray());
    }

    /// Who is signed in, said plainly, with the plan and how much of it is left as a dial.
    static string Harnesses => App.Claude.Ready ? App.Engine.Account is null ? "Claude Code" : "Codex and Claude Code" : "Codex";
    public static Control SpendLimit() => Pieces.Panel(Ui.V(6,
        Ui.Text("API spend limit", 14, Ui.Semibold), Ui.Text(App.SpendCap == 0 ? "No cap" : $"Stops at ${App.SpendCap} per project", 12.5, color: Theme.Faint),
        Ui.Text("Stops bulk tile screening and direct second opinions before spending past this limit.", 12.5, color: Theme.Dim, wrap: true),
        Segmented.Make(new[] { 1, 2, 5, 10, 25, 0 }.Select(n => (n, n == 0 ? "No cap" : "$" + n)), App.SpendCap, App.SetSpendCap, compact: true).Named("Per-project cap")).Margin(14));

    Control Account()
    {
        var (engine, setup, chat) = (App.Engine, App.Setup, App.Chat);
        var mark = Ui.Box(Glyph.Make(WithKey ? "key" : "bubble.left.and.text.bubble.right", 16 * Theme.Scale, medium: true, Theme.Tan).Centre().Middle(), Theme.Brush("tan", 0.13), 21).Size(42, 42);
        Control who = engine.Account is { } account
            ? Ui.H(6, Glyph.Make("checkmark.seal.fill", 12.5 * Theme.Scale, color: Theme.Green), Ui.Text(WithKey ? "Signed in with a key" : $"Signed in as {account}", 12.5, Ui.Medium, Theme.Green).Fill())
            : Ui.Text("Not signed in", 12.5, Ui.Medium, Theme.Faint);
        var about = signInProblem ?? (engine.Account is not null
            ? WithKey ? "Runs interactive and unattended searches, bulk tile screening and second opinions. Billed to your key."
                      : "Runs interactive searches in Codex. Unattended multi-hour sessions and bulk screening need an API key to protect your ChatGPT plan."
            : setup.Codex is null ? "The search runs on Codex, OpenAI's free engine. The welcome guide installs it."
            : "Sign in with ChatGPT for interactive searches, or use an OpenAI API key for unattended searches and bulk screening.");
        var words = Ui.V(2, Ui.Text(WithKey ? "OpenAI API key" : "ChatGPT", 15, Ui.Semibold), who, Ui.Text(about, 12.5, color: signInProblem is null ? Theme.Dim : Theme.Amber, wrap: true)).Fill();
        var right = new List<Control?>();
        if (engine.Account is not null)
        {
            right.Add(new SecondaryButton("Sign out", action: async () => {
                try { await engine.SignOut(); chat.UsageLeft = null; App.ReconcileModels(); }
                catch (EngineError error) { signInProblem = error.Message; }
                Later();
            }).Tip("Signs out of Dighouse only, without touching your Codex CLI sign-in."));
            right.Add(Pieces.Badge(WithKey ? "Pay as you go" : engine.Plan is { Length: > 0 } plan ? $"ChatGPT {char.ToUpper(plan[0]) + plan[1..]}" : "ChatGPT", "tan"));
            if (!WithKey && chat.UsageLeft is { } left)
            {
                right.Add(Ui.V(2, HorizontalAlignment.Center, UsageDial.Make(left, 46, number: true), Ui.Text("left", 11, color: Theme.Faint))
                    .Tip($"{left}% of your plan's usage is left. Interactive searches on this account draw on it, and second opinions wait while under {AppState.OpinionFloor}% is left."));
            }
        }
        else if (setup.Codex is null) right.Add(new SecondaryButton("Welcome guide", action: () => App.ShowWelcome = true));
        else if (signingIn) right.Add(new DigIndicator());
        else
        {
            right.Add(new PrimaryButton("Sign in with ChatGPT", action: async () =>
            {
                (signingIn, signInProblem) = (true, null);
                Later();
                try { await engine.SignIn(); await App.Boot(); } catch (EngineError error) { signInProblem = error.Message; }
                signingIn = false;
                Later();
            }) { IsEnabled = engine.Running });
        }
        var row = Ui.H(14, [mark, words, .. right]).Margin(14);
        var key = engine.Account is null && setup.Codex is not null && engine.Running && !signingIn ? new APIKeySignIn().Margin(70, 0, 14, 12) : null;   // aligns under the name
        return Pieces.Panel(Ui.V(0, row, key, Pieces.Hairline(),
            new KeyRow("openai_api_key", "OpenAI", "OpenAI API key (optional)", "key", "Get a key",
                "Adds fast bulk tile screening and direct OpenAI second opinions while keeping ChatGPT for interactive chats.", "https://platform.openai.com/api-keys")));
    }

    /// How long the model thinks. The steps, what each is for and the default all come from the model list.
    static Control EffortRow()
    {
        if (App.Model is not { } model || App.ActiveEffort is not { } effort)
            return SettingsPage.Row("Thinking effort", $"{App.ModelName} has no effort steps in the model list.", null);
        var steps = Segmented.Make(model.Efforts.Select(e => (e, EffortWords.Label(e))), effort, chosen => App.Effort = chosen, compact: true).Named("Thinking effort");
        return Ui.V(6, Ui.H(16, Ui.Text("Thinking effort", 13.5, Ui.Medium), Ui.Spacer(8), steps), Ui.Text(EffortWords.Note(effort, model), 12.5, color: Theme.Dim, wrap: true)).Margin(14);
    }
}

/// Where the work is kept on this PC, the space it takes, what leaves it, and the free keys.
public sealed class DataSettings : View
{
    protected override Control Build()
    {
        Watch(App.State.Store, nameof(ProjectStore.Projects));
        static Control Show(string folder) => new SecondaryButton("Show", action: () => { Directory.CreateDirectory(folder); App.Reveal(folder); });
        var choose = new SecondaryButton("Choose…", action: async () =>
        {
            // Linux: the desktop's own folder picker, through Avalonia.
            var chosen = await App.Window.StorageProvider.OpenFolderPickerAsync(new Avalonia.Platform.Storage.FolderPickerOpenOptions { Title = "Choose the projects folder" });
            if (chosen.FirstOrDefault()?.TryGetLocalPath() is not { } folder) return;
            Settings.Shared.Set("projectsHome", folder);
            Later();
        });
        var folders = Pieces.Panel(Ui.V(0,
            SettingsPage.Row("Projects folder", Paths.Short(Paths.ProjectsHome), Ui.H(8, Show(Paths.ProjectsHome), choose)), Pieces.Hairline(),
            SettingsPage.Row("Chats, catalogs and the tools", Paths.Short(Paths.Support), Show(Paths.Support)), Pieces.Hairline(),
            SettingsPage.Row("Downloads kept for later", Paths.Short(Paths.Cache), Show(Paths.Cache))));
        // One line each: what it is and what happens to it, then where it goes. Nothing after the words means it stays here.
        static Control Line(string icon, string what, string detail, string? to = null, Control? trailing = null)
        {
            var colour = to is null ? Theme.Green : Theme.Tan;
            var words = Ui.Text("", 12.5, color: Theme.Dim, wrap: true);
            words.Inlines.Add(new Run { Text = what, FontWeight = Ui.Medium, Foreground = Theme.Text, FontSize = 13 * Theme.Scale });
            words.Inlines.Add(new Run { Text = "  " + detail });
            var where = Ui.Box(Ui.H(4, Glyph.Make(to is null ? "lock.fill" : "arrow.up.right", 11 * Theme.Scale, color: colour), Ui.Text(to ?? "Stays here", 11.5, Ui.Medium, colour)).Middle(),
                               Theme.Brush(to is null ? "green" : "tan", 0.13), 11, new Thickness(8, 0, 8, 0)).Size(height: 22);
            return Ui.H(12, Glyph.Make(icon, 12.5 * Theme.Scale, medium: true, colour).Size(width: 18), words.Fill(), trailing, where).Margin(14, 8);
        }
        var updates = new Switch(Updates.On, on => { Settings.Shared.Set("checkUpdates", on); _ = Updates.Shared.Check(); Later(); }, "Check for a new version once a day");
        var privacy = Pieces.Panel(Ui.V(0,
            Line("mappin.and.ellipse", "Locations", "in each project's private folder"), Pieces.Hairline(),
            Line("doc.text", "Records, notes and reports", "carry no location; a report is a draft only you send"), Pieces.Hairline(),
            Line("key", "Keys", "in a file only you can read"), Pieces.Hairline(),
            Line("bubble.left", "Messages and pictures", "to the model you chose, through the engine", "Model provider"), Pieces.Hairline(),
            Line("magnifyingglass", "An area or search words", "to the open data service asked, and nothing else", "Open data"), Pieces.Hairline(),
            // The Mac's map, Open in Maps and Name the nearest town are Apple's; here they are OpenStreetMap's.
            Line("map", "Where you look in New project", "its map tiles come from OpenFreeMap; Open in Maps and Name the nearest town ask OpenStreetMap", "OpenStreetMap"), Pieces.Hairline(),
            Line("arrow.down.circle", "A version check, once a day", "asks for the latest version number", "GitHub", updates)));
        return Ui.V(14, SettingsPage.GroupTitle("On this computer"), folders,
            new StorageSettings(),
            SettingsPage.GroupTitle("Privacy", SettingsPage.StatusWord(true, "Locations never leave this computer")), privacy,
            SettingsPage.GroupTitle("Free keys", Ui.Text("Two open data services ask for one", 12.5, color: Theme.Faint)), OpenDataKeys.Make(),
            // Linux: Finland's open lidar is read (from the Kapsi mirror, no account), and its 5 p files from a folder.
            Ui.Text("Each key is checked with its own service when you save it, and sent nowhere else. Sweden also gives its lidar to a free account. Dighouse does not read it yet.",
                12.5, color: Theme.Faint, wrap: true),
            new FinnishLidarSettings());
    }
}

/// The version, new versions, and where to get help.
public sealed class AboutSettings : View
{
    protected override Control Build()
    {
        Watch(Updates.Shared, nameof(Updates.Newer), nameof(Updates.CheckedNote), nameof(Updates.Downloading));
        var (app, setup) = (App.State, App.State.Setup);
        var version = Engine.Version;
        var versions = $"Dighouse {version}, engine {(setup.CodexVersion.Length == 0 ? "not found" : setup.CodexVersion)}";
        // Linux: the icon is one of the app's own resources.
        Control mark = new Image { Source = new Avalonia.Media.Imaging.Bitmap(Avalonia.Platform.AssetLoader.Open(new Uri("avares://Dighouse/Assets/AppIcon.png"))), Width = 56, Height = 56 };
        var top = Ui.H(14, mark, Ui.V(4, Ui.Text($"Dighouse {version}", 17, Ui.Semibold), Ui.Text("A free, open tool for searching public lidar for places people built.", 12.5, color: Theme.Dim, wrap: true)).Fill(),
            new SecondaryButton("GitHub", "arrow.up.right", action: () => App.OpenPage("https://github.com/chrissotraidis/dighouse"))).Margin(14);
        var copy = new SecondaryButton("Copy", action: () =>
        {
            _ = App.Window.Clipboard?.SetTextAsync(versions);
        }).Tip("Copy these to include when you report a problem.");
        var updates = new Switch(Updates.On, on => { Settings.Shared.Set("checkUpdates", on); _ = Updates.Shared.Check(); Later(); }, "Check for a new version once a day");
        var newer = SettingsPage.Row("New versions", Updates.Shared.CheckedNote ?? "Asks GitHub once a day whether a newer version is out. Updates download only when you press Update now.",
            Ui.H(10, UpdateLine.Make(), new SecondaryButton("Check now", action: () => _ = Updates.Shared.Check(true)), updates));
        return Ui.V(14, Pieces.Panel(Ui.V(0, top, Pieces.Hairline(), SettingsPage.Row("Versions", versions, copy), Pieces.Hairline(), newer)),
            SettingsPage.GroupTitle("Help"),
            Pieces.Panel(Ui.V(0,
                SettingsPage.Row("Welcome guide", "What Dighouse does, and what it needs on this computer.", new SecondaryButton("Open", action: () => app.ShowWelcome = true).Named("Open the welcome guide")),
                Pieces.Hairline(),
                SettingsPage.Row("Report a problem", "Opens a new issue on GitHub with the versions filled in and locations taken out. You read it and send it.",
                    new SecondaryButton("Report…", action: () => Basics.ReportProblem(app))))),
            Ui.Text("Open source, under the Apache 2.0 licence. The word lidar is written in lowercase here, as the US Geological Survey writes it.", 12.5, color: Theme.Faint, wrap: true));
    }
}
