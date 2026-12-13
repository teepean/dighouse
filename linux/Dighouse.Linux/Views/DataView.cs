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
using System.Globalization;
using System.Text.Json.Nodes;

namespace Dighouse;

/// What the project holds, how to get more, the person's own files, and everything to take away, in one place.
public sealed class DataView : View
{
    static AppState App => Dighouse.App.State;
    static ProjectStore Store => App.Store;
    string? busy, message;
    static DataView? shown;
    static string? exportProjectPath;

    public DataView()
    {
        Loaded += (_, _) => { shown = this; OpenPendingExport(); };
        Unloaded += (_, _) => { if (shown == this) shown = null; };
    }

    /// Ctrl+Shift+E: the project's export, run here on Data, which says how it went. Data may not be on screen yet.
    public static void Export()
    {
        if (Store.Current is not { } project) return;
        exportProjectPath = project.Path;
        App.ShowData();
        shown?.OpenPendingExport();
    }

    void OpenPendingExport()
    {
        if (exportProjectPath is null) return;
        // Let navigation and layout finish before the modal picker takes focus from the Data tab.
        Dispatcher.UIThread.Post(() =>
        {
            if (!IsLoaded || shown != this || exportProjectPath is null) return;
            var path = exportProjectPath;
            exportProjectPath = null;
            if (App.Tab == WorkTab.Data && Store.Current?.Path == path) _ = ExportProject();
        }, DispatcherPriority.Background);
    }

    protected override Control Build()
    {
        Watch(Store, nameof(ProjectStore.Terrains), nameof(ProjectStore.Tiles), nameof(ProjectStore.Points), nameof(ProjectStore.Candidates), nameof(ProjectStore.Current));
        var parts = new List<Control?>();
        // In the order a search uses them: the ground it has, more of it, then what comes out at the end.
        if (Store.Terrains.Count == 0)
        {
            parts.Add(Section("The ground", Summary, Pieces.EmptyLine("dig.mound", Store.ScreenedBefore is not null
                ? "The ground stayed on the computer this project came from. Get it again, or add a file of your own below, only if you want to look at it yourself."
                : "None yet. Get the ground, or add a file of your own below.")));
        }
        else
        {
            var natural = StringComparer.Create(CultureInfo.CurrentCulture, CompareOptions.NumericOrdering | CompareOptions.IgnoreCase);
            parts.Add(Section("The ground", Summary, Rows(Store.Terrains.OrderBy(t => t.Area ?? t.Id, natural).Select(TerrainRow).ToArray())));
        }

        parts.Add(Section("Your points", PointsSummary, Rows(Row("Add your points",
            "A CSV of samples, cores or GPS readings, with columns name, lat and lon, and elevation_m and note if you have them. They show on the map and on slices, and replace any added before.",
            "Choose a CSV…", "points", keeps: true, action: () => _ = ChoosePoints()))));

        var more = new List<Control>();
        if (Store.Terrains.Count == 0)
        {
            more.Add(Row("Get the ground", "Fetches the open lidar for this project's area and takes the trees away.", "Get it", action: () => App.RunWorkflow("terrain")));
        }
        else
        {
            more.Add(Row("Fill the gaps", "Fetches ground for any part of the area that has none yet, from the same survey where it can.", "Fetch", action: () => App.Ask(
                "Find open lidar for any part of this project's area that has no ground yet, fetch it with the same survey where possible, and cut it into tiles. If the whole area is covered, say so.")));
            more.Add(Row("Widen the area", "Adds the ground around what was already searched.", "Widen", action: () => App.Ask(ToolGuide.Widen, "Widen the search")));
            more.Add(Row("Use another survey", "Lists every open survey over this area, and asks which to fetch. Nothing is fetched yet.", "List them", action: () => App.Ask(
                "List every open lidar survey that covers this project's area with find_data: for each, who flew it, when, and how dense it is likely to be. Mark the one already fetched. Then ask me which to fetch; do not fetch anything yet.")));
        }
        more.Add(OwnFile());
        parts.Add(Section("Get more ground", "Each of these asks the agent, in a chat in this project.", Rows(more.ToArray())));

        var report = ToolGuide.Workflows.FirstOrDefault(w => w.Id == "report");
        var ready = report is not null && App.State(report).ready;
        parts.Add(Section("Report what you decided", ready ? "Drafts only. You read each one and send it yourself." : "These open once you have decided a find is worth reporting, in Decide.", Rows(
            Row("A report for the heritage authority", "A draft from the finds you decided are worth reporting.", "Draft a report", "report", disabled: !ready, action: () => App.RunWorkflow("report")),
            // Where the official record is closed, the person asks the office that keeps it whether a find is known.
            Row("A question for the records office", "Where the official site record is not open: a short letter asking whether your strongest finds are already recorded.",
                "Draft the letter", "records", keeps: true, disabled: !ready, action: () => App.RunWorkflow("records")))));

        parts.Add(Section("Take it elsewhere", "", Rows(
            Row("The finds, for mapping software", "A GeoJSON file for QGIS, ArcGIS or Google Earth.", "Export finds", "finds", keeps: true, action: () => _ = ExportFinds()),
            Row("The ground and your points, for mapping software", "Each area's heights as a GeoTIFF, saying what they are measured from, and your points as GeoJSON.",
                "Export ground", "ground", keeps: true, action: () => _ = ExportGround()),
            Row("The project, to share", "A zip of the records, notes, sources and reports, without the downloaded data.", "Export project…", "zip", keeps: false, action: () => _ = ExportProject()))));

        if (message is not null)
        {
            var said = Ui.Text(message, 12.5, color: Dighouse.Theme.Dim, wrap: true);
            said = Ui.Selectable(said);
            parts.Add(Ui.Box(said, Dighouse.Theme.Ink(0.05), 10, new Thickness(12)));
        }
        return Ui.Scroll(Ui.V(24, parts.ToArray()).Margin(24).MaxWidth(720));
    }

    // MARK: pieces

    /// The whole of the ground in a few words: how many areas, how much of it, how many tiles.
    static string Summary => Store.Terrains.Count == 0 ? ""
        : $"{Store.Terrains.Count} area{(Store.Terrains.Count == 1 ? "" : "s")} · {Store.Terrains.Sum(t => t.AreaKm2):F1} sq km · {Store.Tiles.Count} tiles";

    static string PointsSummary => Store.Points.Count == 0 ? ""
        : $"{Store.Points.Count} point{(Store.Points.Count == 1 ? "" : "s")} · {Store.Points.Count(p => p.Tile is not null)} on the ground";

    static Control Section(string title, string about, Control content) =>
        Ui.V(10, Ui.H(10, Ui.Text(title, 15, Ui.Semibold), about.Length > 0 ? Ui.Text(about, 12.5, color: Dighouse.Theme.Faint, wrap: true).Fill() : null), content);

    static Control Rows(params Control[] rows)
    {
        var all = new List<Control?>();
        foreach (var row in rows)
        {
            if (all.Count > 0) all.Add(Pieces.Hairline());
            all.Add(row);
        }
        return Pieces.Panel(Ui.V(0, all.ToArray()), radius: 12);
    }

    /// One thing to do, on one line: what it is, what it does, whether its file holds locations, and its button.
    Control Row(string title, string text, string button, string id = "", bool? keeps = null, bool disabled = false, Action? action = null)
    {
        Control? holds = keeps is { } k
            ? Ui.H(6, Glyph.Make(k ? "lock.fill" : "checkmark.shield", 11.5 * Dighouse.Theme.Scale, color: k ? Dighouse.Theme.Tan : Dighouse.Theme.Green),
                Ui.Text(k ? "Holds locations, so it is saved under private/ and stays on this computer" : "Holds no locations", 11.5, Ui.Medium, k ? Dighouse.Theme.Tan : Dighouse.Theme.Green, wrap: true).Fill())
            : null;
        var words = Ui.V(4, Ui.Text(title, 13.5, Ui.Medium, wrap: true), Ui.Text(text, 12.5, color: Dighouse.Theme.Dim, wrap: true), holds).Fill();
        // The words wrap, so the button always sits at the right, on every row alike.
        return Ui.H(12, words, id.Length > 0 && busy == id ? new DigIndicator() : null,
            new SecondaryButton(button, action: action) { IsEnabled = !disabled && busy is null }).Margin(14, 10);
    }

    /// A ground model or a point cloud of the person's own, dropped on the row or chosen.
    Control OwnFile()
    {
        var words = Ui.V(4, Ui.Text(busy == "import" ? "Reading the file…" : "Add a file of your own", 13.5, Ui.Medium, wrap: true),
            Ui.Text("Drop a ground model (GeoTIFF) or a point cloud (LAS or LAZ) here. It needs a coordinate system in metres, such as UTM. The file stays where it is.", 12.5, color: Dighouse.Theme.Dim, wrap: true)).Fill();
        var row = Ui.Box(Ui.H(12, words, new SecondaryButton("Choose a file…", action: () => _ = Choose()) { IsEnabled = busy is null }), Dighouse.Theme.Clear, 10, new Thickness(14, 10, 14, 10), Dighouse.Theme.Clear);
        Files.AcceptDrops(row, on => row.BorderBrush = on ? Dighouse.Theme.Accent : Dighouse.Theme.Clear,
            async paths => await Import(paths[0]));
        return row;
    }

    static Control TerrainRow(Terrain t)
    {
        var tiles = Store.Tiles.Count(tile => tile.Terrain == t.Id);
        var facts = new List<string> { $"{t.AreaKm2:F2} sq km", $"{Words.Number(t.Res)} m cells" };
        if (t.GroundPerM2 > 0) facts.Add($"{t.GroundPerM2:F1} ground returns per sq m");
        if (t.IsOwn) facts.Add("your own file"); else if (t.Collected.Length > 0) facts.Add($"flown {t.Collected}");
        facts.Add(tiles == 0 ? "not cut into tiles" : $"{tiles} tiles");
        facts.Add(Size(t));
        // The area's name first, as the map's area menu calls it, so several downloads of one survey read apart.
        var name = Ui.Text("", 13.5, Ui.Medium, wrap: true);
        if (t.Area is { Length: > 0 } area)
        {
            name.Inlines.Add(new Run { Text = area });
            name.Inlines.Add(new Run { Text = "  " + t.Name, Foreground = Dighouse.Theme.Dim, FontWeight = Ui.Regular });
        }
        else name.Text = t.Name;
        var words = Ui.V(4, name, Ui.Text(string.Join(" · ", facts), 12.5, color: Dighouse.Theme.Dim, wrap: true), t.Source.Length > 0 ? Ui.Text(t.Source, 12, color: Dighouse.Theme.Faint) : null).Fill();
        var icon = Glyph.Make(t.IsOwn ? "doc" : t.Points is null ? "square.stack.3d.up" : "circle.grid.3x3", 14 * Dighouse.Theme.Scale, color: Dighouse.Theme.Tan).Size(width: 20).Top().Margin(0, 2, 0, 0);
        var cut = tiles == 0 ? new SecondaryButton("Cut into tiles", action: () => App.Ask(
            $"Cut {t.Id} into tiles with make_tiles, then tell me how many tiles there are and how many have too little ground data to read.")).Top() : null;
        return Ui.H(12, VerticalAlignment.Top, icon, words, cut).Margin(14, 10);
    }

    /// Disk space the terrain's files take in the project.
    static string Size(Terrain t)
    {
        if (Store.Current?.Path is not { } root) return "";
        long bytes = 0;
        foreach (var file in new[] { t.File, t.Points ?? "" }.Where(f => f.Length > 0))
        {
            try { bytes += new FileInfo(System.IO.Path.Combine(root, file)).Length; } catch (IOException) { }
        }
        string[] units = ["bytes", "KB", "MB", "GB", "TB"];
        double size = bytes;
        var unit = 0;
        while (size >= 1000 && unit < units.Length - 1) { size /= 1000; unit++; }
        return (unit == 0 ? $"{bytes} bytes" : size >= 100 ? $"{size:F0} {units[unit]}" : $"{size:F1} {units[unit]}") + " on disk";
    }

    // MARK: actions

    static async Task<string?> Pick(params string[] extensions)
    {
        return await Files.PickOne(extensions);
    }

    void Say(string? id, string? words)
    {
        (busy, message) = (id, words ?? message);
        Later();
    }

    /// A ground model (GeoTIFF) or a point cloud (LAS or LAZ).
    async Task Choose()
    {
        if (await Pick(".tif", ".tiff", ".las", ".laz") is { } path) await Import(path);
    }

    async Task Import(string path)
    {
        if (Store.Current?.Path is not { } root) return;
        var name = System.IO.Path.GetFileName(path);
        message = null;
        Say("import", null);
        try
        {
            var id = Json.ParseObject(await App.Engine.CallTool("import_terrain", new JsonObject { ["project"] = root, ["file"] = path })).Str("terrain") ?? "";
            Store.ReloadIfChanged();
            Say(null, $"Added {name} as {id}. The agent is cutting it into tiles.");
            App.Ask($"I added my own file {name} as {id}. Cut it into tiles with make_tiles, then tell me how many tiles there are and how many have too little ground data to read.");
        }
        catch (EngineError error) { Say(null, $"Could not add {name}: {error.Message}"); }
    }

    /// A CSV with columns name, lat and lon, and elevation_m and note if you have them.
    async Task ChoosePoints()
    {
        if (await Pick(".csv") is not { } path) return;
        await AddPoints(path);
    }

    public async Task AddPoints(string path)
    {
        if (Store.Current?.Path is not { } root) return;
        message = null;
        Say("points", null);
        try
        {
            var info = Json.ParseObject(await App.Engine.CallTool("add_points", new JsonObject { ["project"] = root, ["file"] = path }));
            var said = $"Added {info.Int("points") ?? 0} points from {System.IO.Path.GetFileName(path)}, {info.Int("on_the_ground") ?? 0} of them on this project's ground. They stay on this computer.";
            if (info.Strs("off_the_ground") is { Count: > 0 } off) said += $" Off the ground: {string.Join(", ", off)}.";
            if (info.Strs("skipped") is { Count: > 0 } skipped) said += $" Skipped {string.Join("; ", skipped)}.";
            Store.ReloadIfChanged();
            Say(null, said);
        }
        catch (EngineError error) { Say(null, $"Could not add the points: {error.Message}"); }
    }

    async Task ExportFinds()
    {
        if (Store.Current?.Path is not { } root) return;
        Say("finds", null);
        try
        {
            var info = Json.ParseObject(await App.Engine.CallTool("export_finds", new JsonObject { ["project"] = root }));
            var file = info.Str("file") ?? "";
            Say(null, $"Saved {info.Int("candidates") ?? 0} finds to {file}. It holds their locations, so keep it on this computer.");
            if (file.Length > 0) Dighouse.App.RevealFile(file);
        }
        catch (EngineError error) { Say(null, $"Could not export the finds: {error.Message}"); }
    }

    async Task ExportGround()
    {
        if (Store.Current?.Path is not { } root) return;
        Say("ground", null);
        try
        {
            var files = Json.ParseObject(await App.Engine.CallTool("export_ground", new JsonObject { ["project"] = root })).Strs("files");
            Say(null, $"Saved {files.Count} file{(files.Count == 1 ? "" : "s")} to private/exports. They hold locations, so keep them on this computer.");
            if (files.Count > 0) Dighouse.App.RevealFile(files[0]);
        }
        catch (EngineError error) { Say(null, $"Could not export the ground: {error.Message}"); }
    }

    /// A zip to hand to someone else, saved where the person chooses.
    async Task ExportProject()
    {
        if (Store.Current is not { } project) return;
        if (await Files.SaveAs(System.IO.Path.GetFileName(project.Path.TrimEnd('/', '\\')), "Zip", ".zip") is not { } file) return;
        Say("zip", null);
        var said = await App.ExportProject(project, file);
        Say(null, said);
        if (File.Exists(file)) Dighouse.App.RevealFile(file);
    }
}
