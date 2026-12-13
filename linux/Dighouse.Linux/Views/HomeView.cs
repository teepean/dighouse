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

/// The pictures of the places to begin.
public static class StartPictures
{
    public static IImage? Of(string id) => Images.Load(System.IO.Path.Combine(AppContext.BaseDirectory, "starts", id + ".jpg"));
}

/// Home. A first visit shows what Dighouse is and a first search to take; after that it opens on your own work: a
/// message box, where you left off, and the finds that wait for you. Ways to start a new search follow on both.
public sealed class HomeView : View
{
    static AppState App => Dighouse.App.State;
    bool wide = true;

    public HomeView()
    {
        SizeChanged += (_, e) =>
        {
            var now = e.NewSize.Width >= 900;
            if (now != wide) { wide = now; Later(); }
        };
        Loaded += (_, _) => _ = App.LoadSurveys();
    }

    protected override Control Build()
    {
        Watch(App, nameof(AppState.TutorialProject), nameof(AppState.TutorialDone), nameof(AppState.Starting), nameof(AppState.SearchesFromClaude), nameof(AppState.ModelReady));
        Watch(App.Store, nameof(ProjectStore.Projects));
        Watch(App.Engine, "surveys", () => _ = App.LoadSurveys(), nameof(Engine.ToolsReady));
        Watch(Updates.Shared, nameof(Updates.Newer), nameof(Updates.Downloading), nameof(Updates.CheckedNote));
        var parts = new List<Control?> { new CloudNotice(), UpdateLine.Make() };
        if (!App.ModelReady && App.SearchesFromClaude && !App.Starting) parts.Add(ClaudeOnly());
        if (App.OffersTutorial)
        {
            parts.Add(Hero());
            // For a first visit, and for anyone part-way through: one real search, a step at a time.
            parts.Add(Coach.Ring(new StartTile("dig.trowel", App.TutorialProject is null ? "Start your first project" : "Continue your first project",
                "Ten minutes at Serpent Mound, a step at a time: get the ground, look at it, open a find, read the record and make a decision. You can leave and come back.",
                App.StartTutorial, strong: true), Tutorial.Target.Start, 14).Margin(0, -8, 0, 0));
            parts.Add(HowStrip());
        }
        else parts.Add(new Desk());
        parts.Add(Ways());
        parts.Add(new Starts());
        return new Border { Background = Dighouse.Theme.Bg, Child = Ui.Scroll(Ui.V(32, parts.ToArray()).Margin(32, 32, 32, 48).MaxWidth(940)) };
    }

    /// For a person with Claude alone: where the search is asked for, and what stays off here until an account is added.
    static Control ClaudeOnly()
    {
        var words = Ui.V(2, Ui.Text("You search from Claude Code", 15, Ui.Semibold),
            Ui.Text("In a terminal, run claude and ask it to use Dighouse on a place. The project appears in the sidebar, with its finds for you to decide. The chat and the searches on this page need ChatGPT or an OpenAI key.",
                    13, color: Dighouse.Theme.Dim, wrap: true)).Fill();
        return Pieces.Panel(Ui.H(14, Pieces.IconTile("asterisk", 38), words,
            new SecondaryButton("Add an account", action: () => { App.SettingsSection = SettingsSection.Account; App.Show(Route.Settings); })), 14);
    }

    Control Hero()
    {
        var mark = Ui.H(8, new MoundMark(46, 20, lively: true), Kerned("OPEN ARCHAEOLOGY"));
        var lead = Ui.Text("Dighouse searches public lidar, laser scans that see the ground through the trees, for mounds, walls and earthworks. An AI agent does the slow work and writes down every step, so you can check it.",
                           17, color: Dighouse.Theme.Brush("text", 0.78), wrap: true);
        lead.LineHeight = 17 * Dighouse.Theme.Scale * 1.4;
        var pitch = Ui.V(12, mark.Left(), Ui.Text("Help find what the forest is hiding.", 36, Ui.Bold, wrap: true), lead,
            Ui.H(10, FindSomething(), new SecondaryButton("See how it works", large: true, action: () => App.ShowHow())).Left());
        var reveal = Ui.V(6, RevealSlider.Forest(), Ui.Text("Serpent Mound, Ohio, from open USGS lidar. Drag the handle to take the trees away.", 11.5, color: Dighouse.Theme.Faint, wrap: true));
        Control top = wide ? Ui.H(24, pitch.Fill(), reveal.Size(width: 440)) : Ui.V(16, pitch, reveal);
        return Ui.V(20, top, new Composer());
    }

    static TextBlock Kerned(string text)
    {
        var block = Ui.Text(text, 12.5, Ui.Bold, Dighouse.Theme.Tan);
        block.LetterSpacing = 120 / 1000.0 * block.FontSize;
        return block;
    }

    /// The one thing Dighouse is for, one press away: the agent picks a region and searches it for as long as you choose.
    public static PrimaryButton FindSomething() =>
        new PrimaryButton("Find something", "sparkle.magnifyingglass", large: true, action: () => App.RunWorkflow("timed-research"))
            .Tip("The agent picks a region with open lidar and little on record, searches it on its own for as long as you choose, and brings back what needs your decision.");

    /// How a search goes, in three steps. Each opens the walk through a real search at that step.
    static Control HowStrip()
    {
        (string icon, string title, string text, int stage)[] steps =
        [
            ("dig.grid", "It searches", "The agent fetches open lidar, takes the trees away and looks at every tile of ground.", 2),
            ("dig.layers", "It checks", "Each find gets a slice, a second model's opinion, open maps and what is published.", 3),
            ("dig.brush", "You decide", "Every step is kept in a folder you can read. Nothing is called a site until you say so.", 5),
        ];
        var cards = steps.Select((step, index) =>
        {
            var card = Ui.V(10, Ui.H(10, Pieces.IconTile(step.icon, 34, new[] { "green", "amber", "tan" }[index % 3]), Ui.Text($"{index + 1}. {step.title}", 14.5, Ui.Semibold)),
                Ui.Text(step.text, 12.5, color: Dighouse.Theme.Dim, wrap: true)).Margin(16).Top();
            return (Control)new SurfaceButton(card, action: () => App.ShowHow(step.stage)).Named($"{index + 1}. {step.title}");
        }).ToArray();
        return Pieces.PageSection("How it works", "A small area takes 5 to 15 minutes. Press a step to see it in a real search.", new CardGrid(cards) { Count = 3 });
    }

    /// Three ways to start a search, and a project folder to open.
    Control Ways()
    {
        var choices = new CardGrid(
            new StartChoice("map", "Pick a place", "Click anywhere on the map with open lidar and start a search there.", "sky", () => App.StartProject())
                .Tip("Opens New project on a map that shades where open lidar reaches."),
            new StartChoice("sparkle.magnifyingglass", "Suggest a place", "The agent weighs open data against what is on record and proposes three searches.", "clay",
                () => { if (ToolGuide.Workflows.FirstOrDefault(w => w.Id == "research") is { } flow) App.Preview(flow); })
                .Tip("Shows what the agent will do, with Start."),
            new StartChoice("dig.grid", "Test it blind", "It searches a famous site without being told which, then gets a score.", "amber", () => App.TestPicking = true)
                .Tip("Choose a site; the agent's finds are scored against the published features."))
        { Count = wide ? 3 : 1 };
        // A project someone shared, or one from before: a folder, opened like any folder.
        var links = Ui.H(16, new PlainButton("Open a project folder…", 12.5, Dighouse.Theme.Tan, () => _ = Dighouse.App.ChooseProjectFolder())
                .Tip("A project is a folder of Markdown records, so it opens like any folder, yours or one someone shared."),
            App.OffersTutorial ? null : new PlainButton("How a search works", 12.5, Dighouse.Theme.Tan, () => App.ShowHow())).Left();
        return Pieces.PageSection(App.OffersTutorial ? "" : "Start a new search", "", choices, links);
    }
}

/// Where a search can begin: known sites to learn on, open surveys still worth searching, or anywhere on the map.
public sealed class Starts : View
{
    static AppState App => Dighouse.App.State;
    /// 0 shows the known sites, 1 the open surveys, 2 the map.
    int kind = Math.Clamp(Settings.Shared.Int("startTab"), 0, 2);
    bool allSites;

    protected override Control Build()
    {
        Watch(App, nameof(AppState.Surveys), nameof(AppState.SurveysLoading), nameof(AppState.SurveysProblem));
        var caption = kind == 0 ? "Real earthworks, a ring fort and a wreck, each with open data ready. One press sets up the project."
            : kind == 1 ? "Lidar flown for archaeology and published openly, from OpenTopography's live catalog."
            : "The shaded places have open data the tools fetch with no account. Click anywhere to start a project there.";
        var pick = Segmented.Make<int>([(0, "Known sites", null), (1, "Open surveys", null), (2, "The map", "map")], kind, chosen => { kind = chosen; Settings.Shared.Set("startTab", chosen); Later(); });
        if (kind == 1) return Pieces.PageSection("Places to start", caption, pick, Surveys());
        if (kind == 2) return Pieces.PageSection("Places to start", caption, pick, new WhereItReaches());
        // A mix first: earthworks, a ring fort in Saxony and a wreck, then the rest.
        string[] lead = ["cahokia", "newark", "lauske", "thunder-bay"];
        var ordered = StartingPoints.All.Where(p => lead.Contains(p.Id)).Concat(StartingPoints.All.Where(p => !lead.Contains(p.Id))).ToList();
        var cards = (allSites ? ordered : ordered.Take(4)).Select(point => (Control)new StartCard(point, true, () => App.StartProject(point))).ToArray();
        var more = new SecondaryButton(allSites ? "Show fewer" : $"Show all {StartingPoints.All.Length} sites", action: () => { allSites = !allSites; Later(); }).Left();
        return Pieces.PageSection("Places to start", caption, pick, new CardGrid(cards), more);
    }

    Control Surveys()
    {
        if (App.SurveysLoading) return Ui.H(8, new DigIndicator(), Ui.Text("Reading the catalog", 13, color: Dighouse.Theme.Dim)).Left();
        if (App.SurveysProblem is { } problem)
        {
            return Ui.H(10, Ui.Text($"The catalog did not answer. {problem}", 13, color: Dighouse.Theme.Amber, wrap: true).Fill(),
                new SecondaryButton("Try again", action: () => _ = App.LoadSurveys()));
        }
        var rows = new List<Control?>();
        foreach (var survey in App.Surveys)
        {
            var words = Ui.V(4, Ui.Text(survey.Title, 13.5, Ui.Medium, wrap: true),
                Ui.Text((survey.Collected.Length == 0 ? "" : $"Flown {survey.Collected} · ") + "OpenTopography", 12, color: Dighouse.Theme.Faint)).Fill();
            rows.Add(Ui.H(12, Pieces.IconTile("dig.grid", 30), words,
                new SecondaryButton("Ask about it", action: () => App.AskGeneral(
                    $"Tell me about the open lidar survey \"{survey.Title}\" ({survey.Id}): where it is, what it was flown for, what has been published from it, and what a search there could add.")),
                new SecondaryButton("Start a project", action: () => App.StartProject(survey))).Margin(12));
            rows.Add(Pieces.Hairline());
        }
        var every = new RowButton(Ui.H(0, Ui.Text("See every open survey", 13), Ui.Spacer(), Glyph.Make("arrow.right", 10 * Dighouse.Theme.Scale, medium: true, Dighouse.Theme.Faint)),
            action: () => { if (ToolGuide.Workflows.FirstOrDefault(w => w.Id == "surveys") is { } flow) App.Preview(flow); }) { Margin = new Thickness(4) };
        rows.Add(every.Tip("Starts a chat in which the agent lists every survey in the catalog.").Named("See every open survey"));
        return Pieces.Panel(Ui.V(0, rows.ToArray()));
    }
}

/// Where a search can go, on a map that starts a project wherever it is clicked.
public sealed class WhereItReaches : View
{
    static AppState App => Dighouse.App.State;
    /// Where the person's own projects have searched, so a new search can go elsewhere.
    List<List<double>> searched = [];
    int readFor = -1;

    protected override Control Build()
    {
        Watch(App, nameof(AppState.Surveys));
        Watch(App.Store, nameof(ProjectStore.Projects));
        if (readFor != App.Store.Projects.Count)
        {
            readFor = App.Store.Projects.Count;
            var roots = App.Store.Projects.Select(p => p.Path).ToList();
            _ = Task.Run(() => ProjectStore.SearchedBoxes(roots)).ContinueWith(t => Dispatcher.UIThread.Post(() => { searched = t.Result; Later(); }), TaskScheduler.Default);
        }
        var map = new CoverageMap { Surveys = App.Surveys.Select(s => s.Box).ToList(), Searched = searched };
        // What each colour is, in a row; pointing at one says more.
        var legend = new Flow(
            searched.Count == 0 ? null : Legend(Ring(), "You have searched", $"{searched.Count} area{(searched.Count == 1 ? "" : "s")} in your projects. Only this computer shows them."),
            Legend(Dot("tan"), "The United States", "Raw laser points from USGS 3DEP."),
            Legend(Dot("green"), $"{Reach.National.Length} national ground models",
                string.Join(", ", Reach.National.Select(n => n.Name.Replace(", Spain", " (Spain)"))) + ", and Denmark with a free token."),
            Legend(Dot("amber"), "Surveys for archaeology", "Flown for archaeology and published on OpenTopography."),
            Legend(Dot("water"), "Sonar, the seafloor", "NOAA's surveys of US waters and the Great Lakes, and INFOMAR's of Irish waters, for wrecks."),
            Legend(Glyph.Make("plus.circle", 10.5 * Dighouse.Theme.Scale, medium: true, Dighouse.Theme.Dim), "Your own data", "Anywhere else, give the agent your own ground model or point cloud, and it searches that."));
        var sources = new SecondaryButton("Data sources and their status", action: () => { App.ToolboxPart = ToolboxView.Data; App.Show(Route.Toolbox); }).Left();
        return Pieces.Panel(Ui.V(12, map, legend, sources), 16);
    }

    static Control Dot(string colour) => new Ellipse { Width = 9, Height = 9, Fill = Dighouse.Theme.Brush(colour) };
    static Control Ring() => new Ellipse { Width = 9, Height = 9, Stroke = Dighouse.Theme.White(0.9), StrokeThickness = 1.6 };

    /// One entry of the legend: a dot in the map's colour for a layer drawn on it, an icon for one that is not.
    static Control Legend(Control mark, string title, string text) =>
        Ui.Box(Ui.H(6, mark, Ui.Text(title, 12, Ui.Medium, Dighouse.Theme.Dim)), Dighouse.Theme.Ink(0.05), 13, new Thickness(10, 0, 10, 0)).Size(height: 26).Tip(text).Named($"{title}. {text}");
}

/// For someone coming back: a greeting, the message box, the projects they last worked in, and the finds that wait.
public sealed class Desk : View
{
    static AppState App => Dighouse.App.State;

    sealed class Reading
    {
        public string Totals = "";
        /// The projects worked in last, newest first, each with where it stands.
        public List<(ProjectRef project, string standing)> Recents = [];
        public (string text, string foot)? Session;
        /// Projects with finds that wait for a person, most first: the inbox across projects.
        public List<(ProjectRef project, int needs, int agree)> Inbox = [];
        /// The strongest finds that wait for a person, across projects: where to spend ten minutes.
        public List<(ProjectRef project, ProjectStore.Lead lead)> Leads = [];
    }

    /// The last reading, kept while the app runs: Home shows it at once when you come back to it, and the page does not
    /// jump as 80 project folders are read again.
    static Reading last = new();
    readonly DispatcherTimer again = new() { Interval = TimeSpan.FromSeconds(30) };
    bool wide = true;

    public Desk()
    {
        // Read again every half minute, so a session's progress moves while Home is showing.
        again.Tick += (_, _) => _ = Read();
        Loaded += (_, _) => { again.Start(); _ = Read(); };
        Unloaded += (_, _) => again.Stop();
        SizeChanged += (_, e) =>
        {
            var now = e.NewSize.Width >= 760;
            if (now != wide) { wide = now; Later(); }
        };
    }

    static string Greeting
    {
        get
        {
            var hour = DateTime.Now.Hour;
            var part = hour is >= 5 and < 12 ? "Good morning" : hour is >= 12 and < 18 ? "Good afternoon" : "Good evening";
            return App.FirstName.Length == 0 ? part + "." : $"{part}, {App.FirstName}.";
        }
    }

    protected override Control Build()
    {
        Watch(App.Store, "projects", () => _ = Read(), nameof(ProjectStore.Projects));
        Watch(App, nameof(AppState.UserName));
        var reading = last;
        var head = Ui.H(16, Ui.V(4, Ui.Text(Greeting, 28, Ui.Bold, wrap: true), reading.Totals.Length > 0 ? Ui.Text(reading.Totals, 13, color: Dighouse.Theme.Dim) : null).Fill(), HomeView.FindSomething());
        var session = reading.Session is { } running
            ? new PathCard("clock", "Searching on its own", running.text, running.foot, App.ShowTimedSession).Tip("Open the session's chat") : null;
        var parts = new List<Control?> { Ui.V(16, head, session, new Composer()) };
        if (reading.Recents.Count > 0)
        {
            var cards = reading.Recents.Select(row =>
            {
                var words = Ui.V(2, Ui.Text(row.project.Name, 13.5, Ui.Semibold, wrap: true), Ui.Text(row.standing, 12.5, color: Dighouse.Theme.Dim, wrap: true)).Fill();
                return (Control)new SurfaceButton(Ui.H(12, Pieces.IconTile("dig.trowel", 34), words).Margin(14), action: () => App.Open(row.project))
                    .Tip($"Open {row.project.Name}").Named(row.project.Name);
            }).ToArray();
            parts.Add(Pieces.PageSection("Where you left off", "", new CardGrid(cards) { Count = wide ? Math.Min(cards.Length, 3) : 1 }));
        }
        if (reading.Leads.Count > 0 || reading.Inbox.Count > 0) parts.Add(Waiting(reading));
        return Ui.V(24, parts.ToArray());
    }

    /// The finds that wait for a person: the strongest across every project as pictures, or the projects that hold them.
    Control Waiting(Reading reading)
    {
        // With only one of the two to show, there is nothing to switch between.
        var both = reading.Leads.Count > 0 && reading.Inbox.Count > 0;
        var kind = Settings.Shared.Int("homeWaiting");
        var byProject = reading.Leads.Count == 0 || (both && kind == 1);
        var head = Ui.H(12, Ui.V(4, Ui.Text("Waiting for you", 16, Ui.Semibold),
            Ui.Text(byProject ? "Projects with finds to decide, most first." : "The finds most checks agree on, from every project. Press one to decide it.", 13, color: Dighouse.Theme.Dim, wrap: true)).Fill(),
            both ? Segmented.Make([(0, "Strongest leads"), (1, "By project")], kind, chosen => { Settings.Shared.Set("homeWaiting", chosen); Later(); }, compact: true) : null);
        if (!byProject)
        {
            // Five across when there is room, three when the window is narrow.
            var shown = wide ? reading.Leads : reading.Leads.Take(3).ToList();
            var cards = shown.Select(row => (Control)new LeadCard(row.project, row.lead, () => App.DecideIn(row.project, row.lead.Id, AppState.ShortSession))).ToArray();
            return Ui.V(12, head, new CardGrid(cards) { Count = Math.Max(cards.Length, 1) });
        }
        var rows = new List<Control?>();
        foreach (var (row, i) in reading.Inbox.Take(5).Select((row, i) => (row, i)))
        {
            if (i > 0) rows.Add(Pieces.Hairline());
            var counts = string.Join(" · ", new[] { row.needs > 0 ? $"{row.needs} need{(row.needs == 1 ? "s" : "")} you" : null, row.agree > 0 ? $"{row.agree} to agree with" : null }.OfType<string>());
            rows.Add(Ui.H(10, Ui.Text(row.project.Name, 13, Ui.Medium, lines: 1).Fill(), Ui.Text(counts, 12.5, color: Dighouse.Theme.Dim),
                new SecondaryButton("Decide", action: () => App.DecideIn(row.project))).Margin(14, 8));
        }
        var more = reading.Inbox.Count - 5;
        return Ui.V(12, head, Pieces.Panel(Ui.V(0, rows.ToArray())),
            more > 0 ? Ui.Text($"{more} more project{(more == 1 ? "" : "s")} with finds waiting, in the sidebar.", 12, color: Dighouse.Theme.Faint) : null);
    }

    /// What a running timed session has done so far: the areas it fetched since it started, their size and finds.
    static async Task<(string text, string foot)?> ReadSession(List<ProjectRef> projects)
    {
        if (Settings.Shared.String("timedThread") is not { } thread || App.Chat.Timed.Status(thread) is not { } status) return null;
        var start = Settings.Shared.Number("timedStart") ?? 0;
        var (areas, km2, finds) = await Task.Run(() =>
        {
            var (areas, km2, finds) = (0, 0.0, 0);
            foreach (var project in projects)
            {
                var file = System.IO.Path.Combine(project.Path, "private", "state", "terrains.json");
                if ((ProjectStore.Modified(file) ?? 0) < start) continue;
                areas++;
                try { km2 += (Json.ParseObject(File.ReadAllText(file)) ?? []).Sum(t => t.Value.Num("area_km2") ?? 0); } catch (IOException) { }
                finds += ProjectStore.GlanceAt(project.Path).Finds;
            }
            return (areas, km2, finds);
        });
        var ends = status.Split(" · ").Last();
        return (areas == 0 ? "Choosing the first area." : $"{areas} area{(areas == 1 ? "" : "s")}, {km2:F1} square km, {finds} find{(finds == 1 ? "" : "s")} so far.",
                ends.EndsWith('.') ? ends : ends + ".");
    }

    /// The strongest leads across projects: most agreement first, then in the order of the projects, at most two from
    /// one project and five in all.
    public static List<(ProjectRef project, ProjectStore.Lead lead)> Strongest(IReadOnlyList<ProjectRef> projects, IReadOnlyList<ProjectStore.Glance> all, IReadOnlySet<string> blind)
    {
        var rows = new List<(ProjectRef project, ProjectStore.Lead lead, int order)>();
        for (var i = 0; i < projects.Count && i < all.Count; i++)
        {
            if (blind.Contains(projects[i].Path)) continue;
            foreach (var lead in all[i].Leads) rows.Add((projects[i], lead, rows.Count));
        }
        var perProject = new Dictionary<string, int>();
        var strongest = new List<(ProjectRef, ProjectStore.Lead)>();
        foreach (var row in rows.OrderByDescending(r => r.lead.Agreement).ThenBy(r => r.order))
        {
            if (strongest.Count >= 5) break;
            var n = perProject[row.project.Path] = perProject.GetValueOrDefault(row.project.Path) + 1;
            if (n <= 2) strongest.Add((row.project, row.lead));
        }
        return strongest;
    }

    /// Where a project stands, in a few words, from its counts and whether it is a blind test.
    public static string Standing(ProjectStore.Glance it, string root)
    {
        static string Count(int n, string word) => $"{n:N0} {word}{(n == 1 ? "" : "s")}";
        var test = File.Exists(System.IO.Path.Combine(root, "private", "state", "test.json"));
        var scored = File.Exists(System.IO.Path.Combine(root, "private", "state", "score.json"));
        return test && scored ? "Its blind test is scored"
            : it.Tiles == 0 && it.Finds == 0 ? "Its search has not started"
            : it.Unscreened > 0 ? $"{Count(it.Unscreened, "tile")} still to look at"
            : test ? "Its blind test is not scored yet"
            : it.NeedsYou > 0 ? $"{Count(it.NeedsYou, "find")} {(it.NeedsYou == 1 ? "needs" : "need")} you" + (it.ToAgree > 0 ? $", {it.ToAgree:N0} to agree with" : "")
            : it.ToAgree > 0 ? $"{Count(it.ToAgree, "find")} to agree with"
            : it.Finds == 0 ? "Every tile looked at, nothing marked"
            : "Every find is decided";
    }

    bool reading;

    /// The folders are read off the window's thread: a project kept in OneDrive can take a long time to answer.
    async Task Read()
    {
        if (reading) return;
        reading = true;
        try
        {
            var store = App.Store;
            var projects = store.Projects.ToList();
            var next = new Reading { Session = await ReadSession(projects) };
            if (projects.Count > 0)
            {
                var file = ProjectStore.GlanceFile;
                var (newest, all) = await Task.Run(() =>
                {
                    static double Written(ProjectRef p) => new[] { "RESEARCH.md", "PROJECT.md" }.Select(f => ProjectStore.Modified(System.IO.Path.Combine(p.Path, f))).FirstOrDefault(m => m is not null) ?? 0;
                    var all = ProjectStore.Glances(projects.Select(p => p.Path).ToList(), file);
                    // The three projects whose records changed last.
                    var newest = projects.Zip(all).OrderByDescending(row => Written(row.First)).Take(3).Select(row => (row.First, Standing(row.Second, row.First.Path))).ToList();
                    return (newest, all);
                });
                var blind = store.BlindTests;
                next.Inbox = projects.Zip(all).Where(row => !blind.Contains(row.First.Path) && row.Second.NeedsYou + row.Second.ToAgree > 0)
                    .Select(row => (row.First, row.Second.NeedsYou, row.Second.ToAgree)).OrderByDescending(row => row.NeedsYou * 10 + row.ToAgree).ToList();
                next.Leads = Strongest(projects, all, blind);
                next.Recents = newest;
                static string Count(int n, string word) => $"{n:N0} {word}{(n == 1 ? "" : "s")}";
                var finds = all.Sum(g => g.Finds);
                next.Totals = $"{Count(all.Count, "project")} · {Count(finds, "find")} · {finds - all.Sum(g => g.Undecided):N0} decided";
            }
            last = next;
            if (IsLoaded) Later();
        }
        finally { reading = false; }
    }
}

/// One of the strongest leads, as a picture of its ground with its rank: a press opens Decide on it.
public sealed class LeadCard : Pressable
{
    public LeadCard(ProjectRef project, ProjectStore.Lead lead, Action action)
    {
        var rank = lead.Agreement >= 3 ? "A" : lead.Agreement == 2 ? "B" : "C";
        var stem = System.IO.Path.Combine(project.Path, "candidates", "img", lead.Id + "-relief");
        var file = new[] { stem + ".jpg", stem + ".png" }.FirstOrDefault(File.Exists);
        // The find's own picture, cut to the ground around it where its place on the tile is known.
        Control picture = file is not null && Images.Load(file) is { } source
            ? lead.X is { } x && lead.Y is { } y ? Images.Around(source, x, y, 0.5) : Images.Filling(source)
            : Ui.Z(new Border { Background = Dighouse.Theme.Ink(0.04) }, Glyph.Make("dig.mound", 22 * Dighouse.Theme.Scale, color: Dighouse.Theme.Faint).Centre().Middle());
        var badge = Ui.Box(Ui.Text(rank, 11, Ui.Bold, Dighouse.Theme.Black()).Centre().Middle(), lead.Agreement >= 3 ? Dighouse.Theme.Green : Dighouse.Theme.Tan, 10).Size(20, 20).Left().Top().Margin(8);
        var top = Ui.Z(picture, badge).Shaped(3.0 / 4);
        var words = Ui.V(2, Ui.Text(lead.Name.Replace("Seen in bulk: ", ""), 13, Ui.Medium, lines: 3), Ui.Text($"{lead.Id} · {project.Name}", 12, color: Dighouse.Theme.Dim, lines: 2)).Margin(10);
        Content = new Border { CornerRadius = new CornerRadius(13), Child = Ui.V(0, top, words) };
        HorizontalAlignment = HorizontalAlignment.Stretch;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Top;
        CornerRadius = new CornerRadius(14);
        BorderThickness = new Thickness(1);
        this.Tip($"Rank {rank}: {lead.Agreement} of 3 checks say built. Opens Decide on {project.Name}'s strongest {AppState.ShortSession}.").Named($"{lead.Id} {lead.Name}");
        On(action);
    }

    protected override void Show()
    {
        Background = Dighouse.Theme.Surface(Hovering);
        BorderBrush = Hovering ? Dighouse.Theme.Brush("tan", 0.45) : Dighouse.Theme.Line;
    }
}

/// One of the ways in from Home.
public sealed class PathCard : Pressable
{
    readonly Control arrow;

    public PathCard(string icon, string title, string text, string foot, Action action)
    {
        arrow = Glyph.Make("arrow.right", 12 * Dighouse.Theme.Scale, medium: true, Dighouse.Theme.Faint);
        var words = Ui.V(4, Ui.Text(title, 15, Ui.Semibold), Ui.Text(text, 12.5, color: Dighouse.Theme.Dim, wrap: true),
            foot.Length > 0 ? Ui.Text(foot, 12, color: Dighouse.Theme.Faint).Margin(0, 2, 0, 0) : null).Fill();
        Content = Ui.H(14, VerticalAlignment.Top, Pieces.IconTile(icon, 38), words, arrow);
        Padding = new Thickness(16);
        MinHeight = 84;
        CornerRadius = new CornerRadius(14);
        BorderThickness = new Thickness(1);
        HorizontalAlignment = HorizontalAlignment.Stretch;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        this.Named(title);
        On(action);
    }

    protected override void Show()
    {
        Background = Dighouse.Theme.Surface(Hovering);
        BorderBrush = Hovering ? Dighouse.Theme.Brush("tan", 0.45) : Dighouse.Theme.Line;
        arrow.Opacity = Hovering ? 1 : 0.7;
    }
}

/// One of the ways in on Home: an icon, a short title and one line on what happens.
public sealed class StartChoice : Pressable
{
    readonly string tint;

    public StartChoice(string icon, string title, string text, string tint, Action action)
    {
        this.tint = tint;
        var words = Ui.V(4, Ui.H(6, Ui.Text(title, 14.5, Ui.Semibold), Glyph.Make("arrow.right", 11 * Dighouse.Theme.Scale, medium: true, Dighouse.Theme.Brush(tint))).Left(),
            Ui.Text(text, 12.5, color: Dighouse.Theme.Dim, wrap: true)).Fill();
        Content = Ui.H(12, VerticalAlignment.Top, Pieces.IconTile(icon, 34, tint), words);
        Padding = new Thickness(16);
        CornerRadius = new CornerRadius(14);
        BorderThickness = new Thickness(1);
        HorizontalAlignment = HorizontalAlignment.Stretch;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Top;
        this.Named(title);
        On(action);
    }

    protected override void Show()
    {
        Background = Dighouse.Theme.Brush(tint, Hovering ? 0.14 : 0.07);
        BorderBrush = Dighouse.Theme.Brush(tint, Hovering ? 0.75 : 0.24);
    }
}

/// A place to begin, with a picture of its bare ground. compact: four to a row on Home, with a shorter picture and one line.
public sealed class StartCard : Pressable
{
    public StartCard(StartingPoint point, bool compact, Action action)
    {
        var picture = StartPictures.Of(point.Id) is { } source ? Images.Filling(source) : new Border { Background = Dighouse.Theme.Ink(0.04) };
        var tag = point.Source.Length == 0 ? null
            : Ui.Box(Ui.Text(point.Source, 11, Ui.Medium, Dighouse.Theme.White()).Middle(), Dighouse.Theme.Black(0.62), 10, new Thickness(8, 0, 8, 0)).Size(height: 20).Right().Top().Margin(8);
        var top = Ui.Z(picture, tag).Shaped(compact ? 2.0 / 3 : 9.0 / 16);
        var about = compact ? StartingPoints.Teaser.GetValueOrDefault(point.Id) ?? point.About : point.About;
        var words = Ui.V(4, Ui.Text(point.Title, 14.5, Ui.Semibold, wrap: true), Ui.Text(point.Place, 12, color: Dighouse.Theme.Faint),
            Ui.Text(about, 12.5, color: Dighouse.Theme.Dim, wrap: true).Margin(0, 2, 0, 0)).Margin(compact ? 12 : 14);
        Content = new Border { CornerRadius = new CornerRadius(13), Child = Ui.V(0, top, words) };
        MinHeight = compact ? 0 : 270;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Top;
        CornerRadius = new CornerRadius(14);
        BorderThickness = new Thickness(1);
        if (compact) this.Tip(point.About);
        this.Named(point.Title);
        On(action);
    }

    protected override void Show()
    {
        Background = Dighouse.Theme.Surface(Hovering);
        BorderBrush = Hovering ? Dighouse.Theme.Brush("tan", 0.45) : Dighouse.Theme.Line;
    }
}

/// Projects kept in OneDrive make Dighouse slow: their files go offline, and every read waits for a download.
/// This offers to move them to this PC, once, and shows how far the move has got.
public sealed class CloudNotice : View
{
    protected override Control Build()
    {
        var (store, chat) = (App.State.Store, App.State.Chat);
        Watch(store, nameof(ProjectStore.Projects), nameof(ProjectStore.Moving), nameof(ProjectStore.MoveProblem));
        Watch(chat, nameof(ChatModel.Running));
        var count = store.CloudProjects.Count;
        if (count == 0 && store.Moving is null && store.MoveProblem is null) return new Border();
        var lines = new List<Control?>();
        if (store.Moving is { } moving)
        {
            lines.Add(Ui.Text($"Moving {moving.name}, {moving.done + 1} of {moving.of}", 14, Ui.Semibold));
            lines.Add(Ui.Text("OneDrive is downloading the files that were offline. This can take a few minutes for each project. You can keep using Dighouse.", 12.5, color: Dighouse.Theme.Dim, wrap: true));
            lines.Add(new ProgressBar { Value = moving.done, Maximum = Math.Max(moving.of, 1), Foreground = Dighouse.Theme.Green });
        }
        else if (count > 0)
        {
            lines.Add(Ui.Text($"{count} project{(count == 1 ? " is" : "s are")} in OneDrive", 14, Ui.Semibold));
            lines.Add(Ui.Text($"OneDrive keeps their files offline, and Dighouse freezes while it waits for them to download. Move them to {Paths.Short(Paths.LocalProjectsHome)} on this computer; the originals go to the Trash once each copy is checked.",
                              12.5, color: Dighouse.Theme.Dim, wrap: true));
        }
        if (store.MoveProblem is { } problem) lines.Add(Ui.Text(problem, 12.5, color: Dighouse.Theme.Amber, wrap: true));
        var move = store.Moving is null && count > 0
            ? new PrimaryButton("Move to this computer", action: () => _ = store.MoveOutOfCloud()) { IsEnabled = !chat.Running }
                .Tip(chat.Running ? "Wait until the agent finishes its run." : "Copy each project to this computer, check it, then put the original in the Trash.").Top()
            : null;
        return Pieces.Panel(Ui.H(14, VerticalAlignment.Top, Glyph.Make("icloud.slash", 18 * Dighouse.Theme.Scale, color: Dighouse.Theme.Amber).Margin(0, 2, 0, 0), Ui.V(6, lines.ToArray()).Fill(), move), 16);
    }
}
