using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Dighouse;

/// The projects this app knows about, and everything on disk for the one that is open.
public sealed class ProjectStore : Observable
{
    List<ProjectRef> projects = [];
    HashSet<string> blindTests = [];
    ProjectRef? current;
    List<Terrain> terrains = [];
    List<Tile> tiles = [];
    List<Candidate> candidates = [];
    List<OwnPoint> points = [];
    List<Source> projectSources = [];
    RunStatus status = new();
    string? selectedTile, selectedCandidate, moveProblem;
    bool watching;
    HashSet<string> fresh = [];
    Download? download;
    int? screenedBefore;
    (int done, int of, string name)? moving;

    public List<ProjectRef> Projects
    {
        get => projects;
        set
        {
            projects = value;
            blindTests = value.Select(p => p.Path).Where(p => File.Exists(State(p, "test"))).ToHashSet();
            Changed();
            Changed(nameof(BlindTests));
        }
    }
    /// The projects that are blind tests, so the sidebar can keep them in a group of their own.
    public IReadOnlySet<string> BlindTests => blindTests;
    public ProjectRef? Current { get => current; set => Set(ref current, value); }
    public List<Terrain> Terrains { get => terrains; private set { terrains = value; Changed(); } }
    public List<Tile> Tiles { get => tiles; private set { tiles = value; Changed(); } }
    public List<Candidate> Candidates { get => candidates; private set { candidates = value; Changed(); } }
    /// The person's own points from a CSV (add_points): samples, cores or GPS readings, kept in private/.
    public List<OwnPoint> Points { get => points; private set { points = value; Changed(); } }
    /// Sources logged for the project as a whole, such as a survey's metadata or a search that found nothing of use.
    public List<Source> ProjectSources { get => projectSources; private set { projectSources = value; Changed(); } }

    /// Counts the pages ask for on every redraw, made once whenever the finds are read: counting 8,065 finds five
    /// times a redraw, each reading its checks, took a good part of a second.
    public sealed class Tallies
    {
        public int Open, ToCheck, ToAsk, ToSearch, Unprepared, ReportReady;
        public int Checked, Seconded, Sourced;
    }
    public Tallies Tally { get; private set; } = new();

    /// The finds sorted for Decide, worked out with the reading: the overview, the header and the map ask for them on
    /// every redraw, and filtering 8,065 finds each time made opening Ctrl+K over a sweep take half a second.
    public sealed class Grouped
    {
        public List<Candidate> NeedsYou = [], ToAgree = [];
        public int OnMap;
    }
    public Grouped Groups { get; private set; } = new();

    /// Where each find is in candidates, by its id: Decide looks up hundreds of finds on every redraw, and searching
    /// 8,065 for each took millions of comparisons.
    Dictionary<string, int> place = [];
    public Candidate? Candidate(string? id) =>
        id is not null && place.TryGetValue(id, out var i) && i < candidates.Count && candidates[i].Id == id ? candidates[i] : null;

    /// Every source the project logged, each title once: those on its records first, then those for the whole project.
    public List<Source> AllSources { get; private set; } = [];

    /// The counts and the sources, worked out with the reading (in the background for a large project).
    public static (Tallies, List<Source>, Grouped) Count(IReadOnlyList<Candidate> candidates, IReadOnlyList<Source> projectSources)
    {
        var (t, g) = (new Tallies(), new Grouped());
        foreach (var c in candidates)
        {
            switch (c.Group)
            {
                case Group.Closer or Group.LookAgain or Group.Open: g.NeedsYou.Add(c); break;
                case Group.Layer: g.OnMap++; break;
                case var group when group.Confirmable(): g.ToAgree.Add(c); break;
            }
            bool section = c.Checks.ContainsKey("section"), modern = c.Checks.ContainsKey("modern"), second = c.Checks.ContainsKey("second_look");
            if (section && modern) t.Checked++;
            if (second) t.Seconded++;
            if (c.Sources.Count > 0) t.Sourced++;
            if (c.Status == "no_match_in_sources_read") t.ReportReady++;
            if (!c.Waiting) continue;
            t.Open++;
            if (!section || !modern) t.ToCheck++;
            if (!second) t.ToAsk++;
            if (c.Sources.Count == 0) t.ToSearch++;
            if (c.Suggestion is null && !c.InLayer) t.Unprepared++;
        }
        var seen = new HashSet<string>();
        return (t, candidates.SelectMany(c => c.Sources).Concat(projectSources).Where(s => seen.Add(s.Title)).ToList(), g);
    }

    public RunStatus Status { get => status; set { status = value; Changed(); } }
    public string? SelectedTile { get => selectedTile; set => Set(ref selectedTile, value); }
    public string? SelectedCandidate { get => selectedCandidate; set => Set(ref selectedCandidate, value); }
    /// True while an agent works in this project, so the map shows the search as it goes (EASE_LOOP E8).
    public bool Watching { get => watching; set => Set(ref watching, value); }
    /// Finds that appeared since the project was opened, for a few seconds, so the map can show them arriving.
    public IReadOnlySet<string> Fresh => fresh;
    string knownRoot = "";
    HashSet<string> known = [];
    /// A download in progress, from the file the tools write while they fetch terrain.
    public Download? Downloading { get => download; private set => Set(ref download, value); }
    /// How many tiles were screened before this project was handed over, when it arrived without its downloads.
    /// Null for a project that has its own data, or none yet.
    public int? ScreenedBefore { get => screenedBefore; set => Set(ref screenedBefore, value); }

    /// A blind test (or a calibration) is scored against a published key, before and after scoring, so its finds wait
    /// for no decision.
    /// Read with the project rather than asked of the disk: the overview and the header ask many times a redraw.
    public bool IsBlindTest { get; private set; }

    public sealed record Download(string Dataset, int Done, int Total, DateTimeOffset Started)
    {
        /// "about 3 minutes left", once a few parts have come in to judge by.
        public string? Left
        {
            get
            {
                if (Done < 2 || Total <= Done) return null;
                var each = (DateTimeOffset.Now - Started).TotalSeconds / Done;
                var seconds = each * (Total - Done);
                if (seconds < 60) return "under a minute left";
                var minutes = (int)Math.Round(seconds / 60, MidpointRounding.AwayFromZero);
                return $"about {minutes} minute{(minutes == 1 ? "" : "s")} left";
            }
        }
    }

    public Func<string, Task<RunStatus?>>? FetchStatus;
    string signature = "";
    readonly Timer? timer;
    int ticks;

    /// A file of a project's private state.
    static string State(string root, string name) => Path.Combine(root, "private", "state", name + ".json");

    static JsonNode? ReadJson(string path)
    {
        try { return File.Exists(path) ? Json.Parse(File.ReadAllText(path, Encoding.UTF8)) : null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    static string? ReadText(string path)
    {
        try { return File.ReadAllText(path, Encoding.UTF8); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// When a file was last changed, in seconds, or null when it is not there.
    public static double? Modified(string path)
    {
        try { return File.Exists(path) ? new DateTimeOffset(File.GetLastWriteTimeUtc(path)).ToUnixTimeMilliseconds() / 1000.0 : null; }
        catch (IOException) { return null; }
    }

    void SaveProjects() => Settings.Shared.Encode("projects", projects);

    /// watch: look at the open project every two seconds, as the app does. Tests read when they choose to.
    public ProjectStore(bool watch = true)
    {
        if (Settings.Shared.Decode<List<ProjectRef>>("projects") is { } saved)
        {
            // A project can be renamed while the app is closed (name_project), so names are read again at launch.
            var listedSoFar = new List<ProjectRef>();
            foreach (var p in saved.Where(p => File.Exists(Path.Combine(p.Path, "PROJECT.md"))))
                listedSoFar.Add(p with { Name = Listed(SavedName(p.Path) ?? p.Name, p.Path, listedSoFar) });
            Projects = listedSoFar;
        }
        if (Settings.Shared.String("currentProject") is { } last) current = projects.FirstOrDefault(p => p.Path == last);
        ReloadIfChanged();
        AdoptNew();
        if (!watch) return;
        timer = new Timer(_ => OnHome(() =>
        {
            ticks++;
            ReloadIfChanged();
            // Every ten seconds, any project another harness has made since.
            if (ticks % 5 == 0) AdoptNew();
        }), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
    }

    /// List the projects in the projects folder that the list does not have yet: those made outside the app, by Claude
    /// Code or the tools in another harness. A project the person removed from the list stays off it.
    /// The app also calls this when it comes forward.
    public void AdoptNew()
    {
        var home = Paths.ProjectsHome;
        var removed = Settings.Shared.Strings("removedProjects").ToHashSet();
        // Only folders made since this was added: before, a project taken off the list was not remembered, and it
        // should not come back.
        if (!DateTimeOffset.TryParse(Settings.Shared.String("adoptSince"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var since))
        {
            since = DateTimeOffset.Now;
            Settings.Shared.Set("adoptSince", since.ToString("o", CultureInfo.InvariantCulture));
        }
        string[] names;
        try { names = Directory.Exists(home) ? Directory.GetDirectories(home).Select(d => Path.GetFileName(d)!).Order(StringComparer.Ordinal).ToArray() : []; }
        catch (IOException) { return; }
        catch (UnauthorizedAccessException) { return; }
        foreach (var name in names.Where(n => !n.StartsWith('.')))
        {
            var path = Path.Combine(home, name);
            var record = Path.Combine(path, "PROJECT.md");
            if (removed.Contains(path) || projects.Any(p => p.Path == path) || !File.Exists(record) || !File.Exists(State(path, "project"))
                || Created(record) <= since.UtcDateTime) continue;
            Register(path);
        }
    }

    /// When a file came to be on this disk. On Linux .NET's creation time is the file's last change, which a copy keeps from
    /// its source (an unzipped project someone shared), so there the kernel's own birth time is asked for (statx).
    static DateTime Created(string path)
    {
        if (OperatingSystem.IsLinux())
        {
            // struct statx is the same on every processor: the mask at 0, the birth time's seconds at 80, nanoseconds at 88.
            var record = new byte[256];
            const int AtCurrentFolder = -100, BirthTime = 0x800;
            if (statx(AtCurrentFolder, path, 0, BirthTime, record) == 0 && (BitConverter.ToUInt32(record, 0) & BirthTime) != 0)
                return DateTime.UnixEpoch.AddSeconds(BitConverter.ToInt64(record, 80)).AddTicks(BitConverter.ToUInt32(record, 88) / 100);
        }
        return File.GetCreationTimeUtc(path);
    }

    [System.Runtime.InteropServices.DllImport("libc", SetLastError = true)]
    static extern int statx(int folder, string path, int flags, uint mask, byte[] record);

    /// Add a project folder to the list without opening it.
    public void Register(string path)
    {
        if (!File.Exists(Path.Combine(path, "PROJECT.md")) || projects.Any(p => p.Path == path)) return;
        // Opened on purpose, so it is no longer one the person removed.
        Settings.Shared.Encode("removedProjects", Settings.Shared.Strings("removedProjects").Where(p => p != path).ToList());
        var state = ReadJson(State(path, "project"));
        // A project someone shared has no private state, so its name comes from the heading of PROJECT.md.
        var first = ReadText(Path.Combine(path, "PROJECT.md"))?.Split('\n').FirstOrDefault(l => l.Length > 0)?.TrimEnd('\r');
        var heading = first is not null && first.StartsWith("# ") ? first[2..].Trim(' ') : null;
        var name = state.Str("name") ?? heading ?? Path.GetFileName(path.TrimEnd('/', '\\'));
        Projects = [.. projects, new ProjectRef(path, Listed(name, path, projects))];
        SaveProjects();
    }

    /// The name a project is listed under: its own, or numbered like a chat when another project in the list
    /// already has it (Find something can search the same region twice). Only the list changes; the project's files keep their name.
    static string Listed(string name, string path, IEnumerable<ProjectRef> others)
    {
        var taken = others.Where(p => p.Path != path).Select(p => p.Name).ToHashSet();
        if (!taken.Contains(name)) return name;
        var n = 2;
        while (taken.Contains($"{name} {n}")) n++;
        return $"{name} {n}";
    }

    /// Projects kept in a OneDrive folder, whose files can go offline.
    public List<ProjectRef> CloudProjects => projects.Where(p => Paths.InCloud(p.Path)).ToList();
    /// While projects move out of OneDrive: which one, of how many. Null when nothing is moving.
    public (int done, int of, string name)? Moving { get => moving; private set => Set(ref moving, value); }
    public string? MoveProblem { get => moveProblem; private set => Set(ref moveProblem, value); }

    /// Copy each project kept in OneDrive to this PC, check the copy, then put the original in the Recycle Bin.
    /// Reading a file that is only online makes OneDrive download it; that can take minutes.
    public async Task MoveOutOfCloud()
    {
        var todo = CloudProjects;
        if (Moving is not null || todo.Count == 0) return;
        var home = Paths.LocalProjectsHome;
        try { Directory.CreateDirectory(home); } catch (IOException) { }
        MoveProblem = null;
        for (var i = 0; i < todo.Count; i++)
        {
            var project = todo[i];
            Moving = (i, todo.Count, project.Name);
            var name = Path.GetFileName(project.Path.TrimEnd('/', '\\'));
            var target = Path.Combine(home, name);
            for (var n = 2; Directory.Exists(target) || File.Exists(target); n++) target = Path.Combine(home, $"{name}-{n}");
            string? failure = null;
            var same = await Task.Run(() =>
            {
                try { CopyFolder(project.Path, target); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failure = e.Message; return false; }
                return SameFiles(project.Path, target);
            });
            if (!same)
            {
                MoveProblem = $"{project.Name} could not be copied, so it was left where it is. " + (failure is { Length: > 200 } ? failure[..200] : failure ?? "");
                continue;
            }
            Recycle(project.Path);
            Projects = projects.Select(p => p == project ? p with { Path = target } : p).ToList();
            if (Current == project) { Current = new ProjectRef(target, project.Name); Settings.Shared.Set("currentProject", target); }
            SaveProjects();
        }
        if (!Paths.InCloud(home)) Settings.Shared.Set("projectsHome", home);
        Moving = null;
        signature = "";
        ReloadIfChanged();
    }

    static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var dir in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories)) File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)), overwrite: false);
    }

    /// Put a folder in the Recycle Bin, where the person can get it back. Nothing is deleted outright.
    static void Recycle(string folder)
    {
        try
        {
            if (OperatingSystem.IsWindows())
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(folder, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            else
                Setup.MoveAside(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException) { }
    }

    /// Whether two folders hold the same files at the same sizes.
    public static bool SameFiles(string a, string b)
    {
        static Dictionary<string, long> List(string root)
        {
            try { return Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).ToDictionary(f => Path.GetRelativePath(root, f), f => new FileInfo(f).Length); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
        }
        var (x, y) = (List(a), List(b));
        return x.Count > 0 && x.Count == y.Count && x.All(f => y.TryGetValue(f.Key, out var size) && size == f.Value);
    }

    void Unselect()
    {
        ScreenedBefore = null;
        SelectedTile = null;
        SelectedCandidate = null;
    }

    /// Leave the open project, back to the general chat.
    public void Close()
    {
        Current = null;
        Unselect();
        Settings.Shared.Remove("currentProject");
        signature = "";
        ReloadIfChanged();
    }

    public void Remove(ProjectRef project)
    {
        Projects = projects.Where(p => p != project).ToList();
        Settings.Shared.Encode("removedProjects", Settings.Shared.Strings("removedProjects").Append(project.Path).ToList());
        SaveProjects();
        if (Current == project) Close();
    }

    public void Open(ProjectRef project)
    {
        Current = project;
        Unselect();
        Status = new RunStatus();   // the last project's counts must not show beside this one's ground
        Settings.Shared.Set("currentProject", project.Path);
        signature = "";
        ReloadIfChanged();
    }

    /// The project that was open last, for Home to offer again. Opening a project brings its research record
    /// up to date, so the newest record marks it.
    public ProjectRef? Recent
    {
        get
        {
            static double Written(ProjectRef p) => new[] { "RESEARCH.md", "PROJECT.md" }.Select(f => Modified(Path.Combine(p.Path, f))).FirstOrDefault(m => m is not null) ?? double.MinValue;
            return projects.Count == 0 ? null : projects.MaxBy(Written);
        }
    }

    public sealed record Glance(int Tiles, int Unscreened, int Finds, int Undecided, int NeedsYou, int ToAgree, List<Lead> Leads);

    /// One of a project's strongest finds that wait for a person, for Home's short list. X and Y are where the find sits on
    /// its tile's picture, as fractions from the top left, so Home can show the ground around it.
    public sealed record Lead(
        [property: JsonPropertyName("id")] string Id, [property: JsonPropertyName("name")] string Name, [property: JsonPropertyName("agreement")] int Agreement,
        [property: JsonPropertyName("x")] double? X = null, [property: JsonPropertyName("y")] double? Y = null)
    {
        [JsonIgnore] public string Rank => Agreement >= 3 ? "A" : Agreement == 2 ? "B" : "C";
    }

    /// What glance found for a project, kept with a mark of its files' last changes.
    sealed record Kept([property: JsonPropertyName("mark")] string Mark, [property: JsonPropertyName("counts")] List<int> Counts, [property: JsonPropertyName("leads")] List<Lead>? Leads);

    /// Where the glances are kept between launches.
    public static string GlanceFile => Path.Combine(Paths.Support, "glances.json");

    /// glance for many projects. A project whose files have not changed since the last time is not read again (Home
    /// read all 27,000 finds of 104 projects after every launch: 5.5 s), and those that have are read side by side.
    public static List<Glance> Glances(IReadOnlyList<string> roots, string keptIn)
    {
        // The version is in the key, so a new build that counts differently reads everything again.
        Dictionary<string, Kept> kept;
        try { kept = JsonSerializer.Deserialize<Dictionary<string, Kept>>(File.ReadAllText(keptIn, Encoding.UTF8), Json.Plain) ?? []; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { kept = []; }
        var found = new Glance[roots.Count];
        var changed = false;
        var gate = new object();
        Parallel.For(0, roots.Count, i =>
        {
            var root = roots[i];
            var mark = Engine.Version + "|2|" + GlanceMark(root);   // 2: leads keep their place on the tile
            Kept? hit;
            lock (gate) hit = kept.GetValueOrDefault(root);
            if (hit is { Counts.Count: 6, Leads: not null } && hit.Mark == mark)
            {
                var c = hit.Counts;
                found[i] = new Glance(c[0], c[1], c[2], c[3], c[4], c[5], hit.Leads);
                return;
            }
            var g = GlanceAt(root);
            lock (gate)
            {
                found[i] = g;
                kept[root] = new Kept(mark, [g.Tiles, g.Unscreened, g.Finds, g.Undecided, g.NeedsYou, g.ToAgree], g.Leads);
                changed = true;
            }
        });
        if (changed)
        {
            try
            {
                var tmp = keptIn + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(kept, Json.Plain), new UTF8Encoding(false));
                File.Move(tmp, keptIn, overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return found.ToList();
    }

    /// The boxes of ground the person's projects searched, as west, south, east, north, read from each project's private
    /// state. Blind tests are left out: they are known sites. Shown only on this PC's maps.
    public static List<List<double>> SearchedBoxes(IEnumerable<string> roots)
    {
        // A box never set (all zero, or 0°, 0° in the sea off Africa) is no search, and is left off the map.
        static bool Real(List<double> b) => b.Count == 4 && b[2] > b[0] && b[3] > b[1] && (Math.Abs(b[0] + b[2]) > 0.02 || Math.Abs(b[1] + b[3]) > 0.02);
        static List<double>? Box(JsonNode? node) => node is JsonArray a && a.All(v => v.Num() is not null) ? a.Select(v => v.Num()!.Value).ToList() : null;
        var all = new List<List<double>>();
        foreach (var root in roots)
        {
            if (File.Exists(State(root, "test"))) continue;
            // Each area's own box where the project kept it: a region project's box is far bigger than what was searched.
            if (ReadJson(State(root, "terrains")) is JsonObject terrains)
            {
                var boxes = terrains.Select(t => Box(t.Value.At("lonlat"))).OfType<List<double>>().Where(Real).ToList();
                if (boxes.Count > 0) { all.AddRange(boxes); continue; }
            }
            if (Box(ReadJson(State(root, "project")).At("bbox")) is { } box && Real(box)) all.Add(box);
        }
        return all;
    }

    static List<string> Records(string root)
    {
        try { return Directory.EnumerateFiles(Path.Combine(root, "candidates"), "*.md").Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal).ToList(); }
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }

    static string Seconds(double? value) => (value ?? 0).ToString("R", CultureInfo.InvariantCulture);

    /// Changes whenever a file glance reads changes: how many find records there are, the newest of them, the tiles,
    /// and whether the project is a blind test.
    public static string GlanceMark(string root)
    {
        var dir = Path.Combine(root, "candidates");
        var records = Records(root);
        var newest = records.Select(r => Modified(Path.Combine(dir, r))).OfType<double>().DefaultIfEmpty(0).Max();
        return $"{records.Count}|{Seconds(newest)}|{Seconds(Modified(State(root, "tiles")))}|{(File.Exists(State(root, "test")) ? "true" : "false")}";
    }

    /// What a project holds, read from its folder without opening it.
    public static Glance GlanceAt(string root)
    {
        var tiles = (ReadJson(State(root, "tiles")) as JsonObject)?.Select(t => t.Value).ToList() ?? [];
        var finds = ReadCandidates(root, Records(root));
        var test = File.Exists(State(root, "test"));
        var waiting = test ? [] : finds.Where(f => f.Group is Group.Closer or Group.LookAgain or Group.Open).ToList();
        var agree = test ? 0 : finds.Count(f => f.Group.Confirmable());
        // The three most checks agree on, the lowest number first among equals.
        var leads = waiting.OrderByDescending(f => f.Agreement).ThenBy(f => f.Id, StringComparer.Ordinal).Take(3)
            .Select(f => new Lead(f.Id, f.Name, f.Agreement, f.X, f.Y)).ToList();
        return new Glance(tiles.Count, tiles.Count(t => t.Str("status") == "unscreened"), finds.Count, finds.Count(f => f.Waiting), waiting.Count, agree, leads);
    }

    /// The finds a person decides one at a time: leads, disagreements, and finds with no suggestion. The one count
    /// the header, the overview and Decide all show.
    public List<Candidate> NeedsYou => IsBlindTest ? [] : Groups.NeedsYou;
    /// The routine finds a person can agree with together, from their pictures.
    public List<Candidate> ToAgree => IsBlindTest ? [] : Groups.ToAgree;
    /// Measured rises kept on the map rather than put to a person.
    public int OnMap => IsBlindTest ? 0 : Groups.OnMap;

    /// "6 need you · 70 to agree", or whichever part there is.
    public string DecideWords
    {
        get
        {
            var (n, m) = (NeedsYou.Count, ToAgree.Count);
            return string.Join(" · ", new[] { n > 0 ? $"{n} need{(n == 1 ? "s" : "")} you" : null, m > 0 ? $"{m} to agree with" : null }.OfType<string>());
        }
    }

    /// About how long deciding takes: some 20 seconds a find looked at alone, a few seconds each in the grid.
    public int DecideMinutes => Math.Max(1, (int)((NeedsYou.Count * 20.0 + ToAgree.Count * 3.0) / 60 + 0.5));

    /// How many named areas the project's ground is in (unnamed ground counts as one).
    public int AreaCount => terrains.Select(t => t.Area ?? "").Distinct().Count();

    /// How wide the close view of a find is, the same for every find so sizes can be compared by eye.
    public const double CloseMetres = 60.0;

    /// How wide a find's tile is on the ground, from its window and its ground model's resolution.
    public double TileMetres(Candidate c)
    {
        if (tiles.FirstOrDefault(t => t.Id == c.Tile) is not { } tile) return 250;
        var res = terrains.FirstOrDefault(t => t.Id == tile.Terrain)?.Res ?? 0.5;
        return tile.Cols * res;
    }

    /// The close view's side as a fraction of the tile picture.
    public double CloseSide(Candidate c) => CloseMetres / Math.Max(TileMetres(c), 1);

    /// Read the open project again even if nothing changed (for measuring).
    public void ReloadNow() { signature = ""; ReloadIfChanged(); }

    bool looking;

    public DateTime SpendStamp { get; private set; }
    public void ReloadIfChanged()
    {
        if (Current?.Path is not { } root)
        {
            if (terrains.Count + tiles.Count + candidates.Count + points.Count + projectSources.Count > 0 || Downloading is not null || IsBlindTest)
            {
                Terrains = []; Tiles = []; Candidates = []; Points = []; ProjectSources = []; Status = new RunStatus(); Downloading = null;
                Tally = new Tallies(); AllSources = []; Groups = new Grouped(); IsBlindTest = false; place = [];
            }
            return;
        }
        var spend = Path.Combine(root, "private", "state", "spend.json");
        var stamp = File.GetLastWriteTimeUtc(spend);
        if (SpendStamp != stamp) { SpendStamp = stamp; Changed(nameof(SpendStamp)); }
        ReadDownload(root);
        // Polling a large open project looks at every find's file, 8,065 of them in a sweep: 29 ms each time, every
        // 2 seconds of a run, so that look is taken in the background. Opening a project still looks at once.
        if (knownRoot == root && candidates.Count > 400)
        {
            if (looking) return;
            looking = true;
            _ = Task.Run(() =>
            {
                var (now, records) = Look(root);
                OnHome(() =>
                {
                    looking = false;
                    if (Current?.Path == root) Changed(root, now, records);
                });
            });
            return;
        }
        var seen = Look(root);
        Changed(root, seen.signature, seen.records);
    }

    /// The project's find records and a line that changes whenever any file the window shows changes.
    public static (string signature, List<string> records) Look(string root)
    {
        var records = Records(root);
        var watched = new[] { "terrains", "tiles", "locations", "controls", "project", "test", "points" }.Select(n => State(root, n))
            .Concat(records.Select(r => Path.Combine(root, "candidates", r))).Append(Path.Combine(root, "sources", "read-log.md"));
        return (string.Join("|", watched.Select(p => $"{p}@{Seconds(Modified(p))}")), records);
    }

    void Changed(string root, string now, List<string> records)
    {
        if (now == signature) return;
        signature = now;
        Load(root, records);
        _ = RefreshStatus(root);
    }

    async Task RefreshStatus(string root)
    {
        if (FetchStatus is null) return;
        try
        {
            if (await FetchStatus(root) is { } fetched && Current?.Path == root) Status = fetched;
        }
        catch (EngineError) { }
    }

    /// The name in a project's own state, which name_project changes.
    public static string? SavedName(string path) => ReadJson(State(path, "project")).Str("name") is { Length: > 0 } name ? name : null;

    /// Show a project under its new name everywhere, as soon as the agent renames it.
    void FollowName(string root)
    {
        if (SavedName(root) is not { } saved || projects.FindIndex(p => p.Path == root) is var i && i < 0) return;
        var was = projects[i].Name;
        var name = was == saved || (was.StartsWith(saved + " ") && int.TryParse(was[(saved.Length + 1)..], out _)) ? was : Listed(saved, root, projects);
        if (was == name) return;
        var renamed = projects[i] with { Name = name };
        Projects = projects.Select((p, at) => at == i ? renamed : p).ToList();
        if (Current?.Path == root) Current = renamed;
        SaveProjects();
    }

    /// The strongest finds, the ones that wait for a person first, then by how many checks say built, then the oldest:
    /// picked in one pass over light keys, since sorting thousands of whole finds on every redraw took over a second.
    public List<Candidate> Strongest(int n, IReadOnlyList<Candidate>? among = null, IReadOnlySet<string>? first = null)
    {
        var pool = among ?? candidates;
        return pool.Select((c, i) => (first: first?.Contains(c.Id) == true ? 0 : 1, strength: -c.Agreement, id: c.Id, i))
            .OrderBy(k => k.first).ThenBy(k => k.strength).ThenBy(k => k.id, StringComparer.Ordinal).Take(n).Select(k => pool[k.i]).ToList();
    }

    /// What a project's folder holds, read without touching the window, so a large project can be read in the background.
    public sealed class Snapshot
    {
        public List<Terrain> Terrains = [];
        public List<Tile> Tiles = [];
        public List<Candidate> Candidates = [];
        public List<Source> Sources = [];
        public List<OwnPoint> Points = [];
        public Tallies Tally = new();
        public List<Source> AllSources = [];
        public Grouped Groups = new();
        public bool BlindTest;
        public Dictionary<string, int> Place = [];
    }
    CancellationTokenSource? reading;

    static List<double> Numbers(JsonNode? node) => node is JsonArray a ? a.Select(v => v.Num()).OfType<double>().ToList() : [];

    public static Snapshot Read(string root, List<string> records)
    {
        var snapshot = new Snapshot();
        if (ReadJson(State(root, "terrains")) is JsonObject terrainState)
        {
            snapshot.Terrains = terrainState.Select(p =>
            {
                var t = p.Value;
                return new Terrain(p.Key, t.Str("dataset") ?? "", t.Num("area_km2") ?? 0, t.Num("ground_points_per_m2") ?? 0)
                {
                    Res = t.Num("res") ?? 0.5, Box = Numbers(t.At("box")), Epsg = t.Int("epsg") ?? 0, Source = t.Str("source") ?? "",
                    Collected = t.Str("collected") ?? "", File = t.Str("file") ?? "", Points = t.Str("points"), Area = t.Str("area"), LonLat = Numbers(t.At("lonlat")),
                };
            }).OrderBy(t => t.Id, StringComparer.Ordinal).ToList();
        }
        if (ReadJson(State(root, "tiles")) is JsonObject tileState)
        {
            snapshot.Tiles = tileState.Select(p =>
            {
                var t = p.Value;
                var w = t.At("window") is JsonArray a ? a.Select(v => v.Int()).ToList() : [];
                if (w.Count != 4 || w.Any(v => v is null)) return null;
                return new Tile(p.Key, t.Str("terrain") ?? "", w[0]!.Value, w[1]!.Value, w[2]!.Value, w[3]!.Value, t.Str("status") ?? "", t.Str("verdict"), t.Str("note"), t.Str("model"));
            }).OfType<Tile>().OrderBy(t => t.Id, StringComparer.Ordinal).ToList();
        }
        snapshot.Candidates = ReadCandidates(root, records);
        snapshot.Points = ReadJson(State(root, "points")).Objs().Select((p, i) => new OwnPoint(i, p.Str("name") ?? "", p.Str("tile"), p.Num("x") ?? 0.5, p.Num("y") ?? 0.5)).ToList();
        snapshot.Sources = ReadProjectSources(root);
        (snapshot.Tally, snapshot.AllSources, snapshot.Groups) = Count(snapshot.Candidates, snapshot.Sources);
        snapshot.BlindTest = File.Exists(State(root, "test"));
        for (var i = 0; i < snapshot.Candidates.Count; i++) snapshot.Place.TryAdd(snapshot.Candidates[i].Id, i);
        return snapshot;
    }

    /// Read the open project. A small one is read at once; a large one (a sweep leaves thousands of finds, and reading
    /// 8,065 took 1.4 s) is read in the background while the window keeps answering, and shown when it is ready.
    void Load(string root, List<string> records)
    {
        FollowName(root);
        reading?.Cancel();
        if (records.Count <= 400) { Apply(root, Read(root, records)); return; }
        if (knownRoot != root)
        {
            Terrains = []; Tiles = []; Candidates = []; Points = []; ProjectSources = []; Tally = new Tallies(); AllSources = []; Groups = new Grouped();
        }
        var mine = reading = new CancellationTokenSource();
        _ = Task.Run(() =>
        {
            var snapshot = Read(root, records);
            if (mine.IsCancellationRequested) return;
            OnHome(() => { if (!mine.IsCancellationRequested && Current?.Path == root) Apply(root, snapshot); });
        });
    }

    void Apply(string root, Snapshot snapshot)
    {
        Tally = snapshot.Tally;
        AllSources = snapshot.AllSources;
        Groups = snapshot.Groups;
        IsBlindTest = snapshot.BlindTest;
        place = snapshot.Place;
        Terrains = snapshot.Terrains;
        Tiles = snapshot.Tiles;
        Candidates = snapshot.Candidates;
        Points = snapshot.Points;
        // Finds that were not there at the last reading of the same project arrive on the map with a pulse.
        var ids = candidates.Select(c => c.Id).ToHashSet();
        if (knownRoot == root)
        {
            var added = ids.Except(known).ToList();
            if (added.Count > 0)
            {
                fresh.UnionWith(added);
                Changed(nameof(Fresh));
                _ = Task.Delay(TimeSpan.FromSeconds(8)).ContinueWith(_ => OnHome(() => { fresh.ExceptWith(added); Changed(nameof(Fresh)); }));
            }
        }
        else
        {
            fresh = [];
            Changed(nameof(Fresh));
        }
        knownRoot = root;
        known = ids;
        ProjectSources = snapshot.Sources;
        // Until the tools answer with the run status, the header counts what was just read: a large project took a few
        // seconds and showed "Ground ready, not cut into tiles · 1 find" meanwhile.
        if (status.Tiles == 0 && status.Candidates == 0)
        {
            status.Tiles = tiles.Count;
            status.Unreadable = tiles.Count(t => t.Status == "unreadable");
            status.Unscreened = tiles.Count(t => t.Status == "unscreened");
            status.Screened = status.Tiles - status.Unreadable - status.Unscreened;
            status.Candidates = candidates.Count;
            Changed(nameof(Status));
        }
    }

    /// The read log's lines for the project as a whole: "- date · project · status · title · link · what it says".
    public static List<Source> ReadProjectSources(string root)
    {
        var log = ReadText(Path.Combine(root, "sources", "read-log.md")) ?? "";
        var seen = new HashSet<string>();
        var found = new List<Source>();
        foreach (var raw in log.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (!line.StartsWith("- ")) continue;
            var parts = line[2..].Split(" · ");
            if (parts.Length < 5 || parts[1] != "project" || !seen.Add(parts[3])) continue;
            found.Add(new Source(parts[3], parts[2], string.Join(" · ", parts.Skip(5)), parts[4]));
        }
        return found;
    }

    static double Rank(Candidate c) => c.Checks.Obj("shape").Num("rank") ?? 0;

    static double Cut(IEnumerable<Candidate> all)
    {
        var ranks = all.Where(c => c.FlaggedBy.StartsWith("measured")).Select(Rank).Order().ToList();
        return ranks.Count == 0 ? 0 : ranks[Math.Min((int)(ranks.Count * 0.5), ranks.Count - 1)];
    }

    /// The open finds worth a second opinion, best first. A measured rise reaches a person only when the second model
    /// calls it built and its shape ranks in the top half of the project's rises (see layer), so a rise below that cut is
    /// never asked: the same finds reach a person, for some 40% fewer opinions (EASE_LOOP E1, run 18: 4,777 of 8,065).
    /// Finds the agent marked come first, then the rest by how well their shape ranks.
    public static List<string> WorthAsking(IReadOnlyList<Candidate> all)
    {
        var cut = Cut(all);
        static bool ByAgent(Candidate c) => !c.FlaggedBy.StartsWith("measured") && !c.FlaggedBy.StartsWith("seen in bulk");
        return all.Where(c => c.Waiting && !c.Checks.ContainsKey("second_look") && (c.Raised || !c.FlaggedBy.StartsWith("measured") || Rank(c) >= cut))
            .OrderBy(c => ByAgent(c) ? 0 : 1).ThenByDescending(Rank).Select(c => c.Id).ToList();
    }

    /// The measured rises kept on the map rather than put to a person. The same rule as ledger.layer in the tools:
    /// a rise goes to a person when the second model calls it built and its shape ranks in the top half of this
    /// project's measured rises, or when a person raises it.
    public static HashSet<string> Layer(IReadOnlyList<Candidate> all)
    {
        var cut = Cut(all);
        var keptRises = all.Where(c => c.FlaggedBy.StartsWith("measured") && c.Waiting && !c.Raised && !(c.SecondSaysBuilt == true && Rank(c) >= cut));
        // Shapes the bulk look pointed at that the agent did not mark wait on the map unless the second model calls them built.
        var keptBulk = all.Where(c => c.FlaggedBy.StartsWith("seen in bulk") && c.Waiting && !c.Raised && c.SecondSaysBuilt != true);
        return keptRises.Concat(keptBulk).Select(c => c.Id).ToHashSet();
    }

    /// One find, from its record: the lines between the two "---" are "key: value", each value written as JSON.
    static Candidate? ParseRecord(string root, string file, JsonObject places)
    {
        if (ReadText(Path.Combine(root, "candidates", file)) is not { } text) return null;
        var parts = text.Replace("\r\n", "\n").Split("---\n");
        if (parts.Length < 3) return null;
        var meta = new JsonObject();
        foreach (var line in parts[1].Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var split = line.IndexOf(": ", StringComparison.Ordinal);
            if (split < 0) continue;
            if (Json.Parse(line[(split + 2)..]) is { } value) meta[line[..split]] = value; else meta.Remove(line[..split]);
        }
        if (meta.Str("id") is not { } id) return null;
        var decisions = meta.Objs("decisions").Select(d =>
            $"{d.Str("date") ?? ""} · {d.Str("by") ?? ""} · {Dighouse.Candidate.Labels.GetValueOrDefault(d.Str("status") ?? "", "")}: {d.Str("reason") ?? ""}").ToList();
        var c = new Candidate
        {
            Id = id, Name = meta.Str("name") ?? "", Status = meta.Str("status") ?? "", Flagged = meta.Str("flagged") ?? "", FlaggedBy = meta.Str("flagged_by") ?? "",
            Tile = meta.Str("tile") ?? "", Evidence = meta.Strs("evidence"), Checks = (meta.Obj("checks")?.DeepClone() as JsonObject) ?? [],
            Sources = meta.Objs("sources").Select(s => new Source(s.Str("title") ?? "", s.Str("status") ?? "", s.Str("finding") ?? "", s.Str("link") ?? "")).ToList(),
            Decisions = decisions, Folder = root + "/candidates",
        };
        if (meta.Obj("suggestion") is { } suggested && suggested.Str("status") is { } st && suggested.Str("reason") is { } why)
            c.Suggestion = new Likely(st, why, suggested.Str("by") ?? "the agent");
        c.Raised = meta.ContainsKey("raised");
        c.Progress = meta.Objs("progress").Select(p => new Progress(p.Str("date") ?? "", p.Str("step") ?? "", p.Str("by") ?? "", p.Str("note") ?? "")).ToList();
        if (places.Obj(id) is { } at)
        {
            c.X = at.Num("x") ?? 0.5;
            c.Y = at.Num("y") ?? 0.5;
        }
        return c;
    }

    /// Every find of a project, read from its candidates/ folder, with the measured rises kept on the map marked.
    public static List<Candidate> ReadCandidates(string root, List<string> records)
    {
        var places = ReadJson(State(root, "locations")) as JsonObject ?? [];
        // Read side by side, each record into its own slot so the order stays: one after another, a sweep's 8,065
        // records took 1.4 s.
        var slots = new Candidate?[records.Count];
        Parallel.For(0, records.Count, i => slots[i] = ParseRecord(root, records[i], places));
        var found = slots.OfType<Candidate>().ToList();
        var kept = Layer(found);
        Parallel.ForEach(found, c =>
        {
            if (kept.Contains(c.Id)) c.InLayer = true;
            c.Settle();
        });
        return found;
    }

    /// The tools write private/state/progress.json while a fetch runs and remove it when it ends.
    /// A file not touched for ten minutes is left over from a fetch that was cut off, so it is ignored.
    void ReadDownload(string root)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
        if (ReadJson(State(root, "progress")) is not JsonObject p || p.Num("updated") is not { } updated || now - updated >= 600)
        {
            Downloading = null;
            return;
        }
        Downloading = new Download(p.Str("dataset") ?? "lidar", p.Int("done") ?? 0, p.Int("total") ?? 0,
                                   DateTimeOffset.FromUnixTimeMilliseconds((long)((p.Num("started") ?? updated) * 1000)));
    }

    public static RunStatus? StatusFrom(string text)
    {
        if (Json.ParseObject(text) is not { } root) return null;
        JsonNode? coverage = root.Obj("coverage"), controls = root.Obj("controls");
        return new RunStatus
        {
            Tiles = coverage.Int("tiles") ?? 0,
            Unscreened = coverage.Int("unscreened") ?? 0,
            Screened = coverage.Int("screened") ?? 0,
            Unreadable = coverage.Int("unreadable") ?? 0,
            Candidates = root.Obj("candidates")?.Sum(c => c.Value.Int() ?? 0) ?? 0,
            Controls = controls.Int("registered") ?? 0,
            ControlsFound = controls.Int("found_again") ?? 0,
            NeedsPerson = root.Strs("needs_a_person"),
        };
    }
}

public static partial class Mentions
{
    /// Everything the open project offers, and the other projects.
    public static List<Mention> Pool(ProjectStore store)
    {
        var found = new List<Mention>();
        if (store.Current?.Path is { } root)
        {
            foreach (var c in store.Candidates)
                found.Add(new Mention(Mention.Kinds.Candidate, c.Id, c.Name, $"the find {c.Id} ({c.Name}); its record is candidates/{c.Id}.md in this project"));
            var shorts = store.Tiles.GroupBy(t => t.Short).ToDictionary(g => g.Key, g => g.Count());
            foreach (var t in store.Tiles)
            {
                var label = shorts[t.Short] > 1 ? t.Id : t.Short;
                found.Add(new Mention(Mention.Kinds.Tile, label, t.Verdict is { } v ? $"Verdict: {v}" : "Not looked at yet", $"tile {t.Id} of terrain {t.Terrain}"));
            }
            var seen = new HashSet<string>();
            foreach (var s in store.Candidates.SelectMany(c => c.Sources).Where(s => seen.Add(s.Title)))
            {
                var label = (s.Title.Length > 48 ? s.Title[..48] : s.Title).Trim(' ');
                var detail = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(s.Status.Replace("_", " "));
                found.Add(new Mention(Mention.Kinds.Source, label, detail, $"the source \"{s.Title}\" (logged as {s.Status})" + (s.Link.Length == 0 ? "" : $", {s.Link}")));
            }
            foreach (var path in Files(root))
                found.Add(new Mention(Mention.Kinds.File, path, "In this project", $"the file {root}/{path}"));
        }
        foreach (var p in store.Projects.Where(p => p != store.Current))
            found.Add(new Mention(Mention.Kinds.Project, p.Name.Replace(" ", "-"), "Project", $"the Dighouse project \"{p.Name}\", a folder at {p.Path}"));
        return found;
    }
}
