using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Threading;

namespace Dighouse;

/// Linux only, kept by hand: the Finnish laser files on this computer, drawn on the New project map. The person's own
/// 5 p files are green, the open 0.5 p sheets already downloaded blue, the green above the blue.
public static class FinnishLidar
{
    public const string Green = "#34c759", Blue = "#3d8bfd";

    /// Whether the engine's list has any file at all: without one, the map shows neither the layer nor its switch.
    public static bool Any(JsonObject? reply) =>
        reply is not null && ((reply["five"] as JsonArray)?.Count ?? 0) + ((reply["half"] as JsonArray)?.Count ?? 0) > 0;

    /// What the page draws, or nothing when the switch is off.
    public static JsonObject? Layer(JsonObject? reply, bool shown)
    {
        if (!shown || reply is null) return null;
        static JsonArray Files(JsonObject reply, string which) => [.. (reply[which] as JsonArray ?? []).OfType<JsonObject>().Select(f => (JsonNode)new JsonObject
        {
            ["ring"] = f["ring"]?.DeepClone(), ["sheet"] = f.Str("sheet"), ["density"] = f.Str("kind"),
            ["ppm"] = f.Num("points_per_m2"), ["year"] = f.Int("year"), ["file"] = f.Str("file"),
        })];
        return new JsonObject { ["five"] = Files(reply, "five"), ["half"] = Files(reply, "half"), ["green"] = Green, ["blue"] = Blue };
    }

    /// The line under the map for a file the person clicked: its sheet, density, year and file name.
    public static string Describe(JsonObject m)
    {
        var parts = new List<string> { m.Str("sheet") ?? "A laser file" };
        parts.Add(m.Str("density") == "5p" ? (m.Num("ppm") is { } p && p > 0 ? "5 p/m²" : "5 p") : "0.5 p/m², downloaded");
        if (m.Int("year") is { } y && y > 0) parts.Add(y.ToString());
        if (m.Str("file") is { Length: > 0 } file) parts.Add(System.IO.Path.GetFileName(file));
        return string.Join(" · ", parts);
    }

    /// Run once something is ready: at once if it is, else the first time it says so, and then stop listening.
    public static void WhenReady(System.ComponentModel.INotifyPropertyChanged source, string property, Func<bool> ready, Action run)
    {
        if (ready()) { run(); return; }
        System.ComponentModel.PropertyChangedEventHandler? heard = null;
        heard = (_, e) =>
        {
            if (e.PropertyName != property || !ready()) return;
            source.PropertyChanged -= heard;
            run();
        };
        source.PropertyChanged += heard;
    }

    /// Ask the engine for the files on this computer; null when the tools are not ready or the call fails.
    public static async Task<JsonObject?> Load()
    {
        if (!App.State.Engine.ToolsReady) return null;
        try { return Json.ParseObject(await App.State.Engine.CallTool("finnish_local_laser", [])); }
        catch (EngineError) { return null; }
    }
}

public sealed partial class NewProjectView
{
    sealed partial class AreaMap
    {
        JsonObject? finnish;
        bool finnishOn = true;

        bool finnishWaiting;

        /// Ask for the files; when the engine's tools are not ready yet (just after the app starts), ask once they are.
        async Task LoadFinnish()
        {
            var engine = Dighouse.App.State.Engine;
            if (!engine.ToolsReady)
            {
                if (finnishWaiting) return;
                finnishWaiting = true;
                FinnishLidar.WhenReady(engine, nameof(Engine.ToolsReady), () => engine.ToolsReady,
                    () => { finnishWaiting = false; Dispatcher.UIThread.Post(() => _ = LoadFinnish()); });
                return;
            }
            finnish = await FinnishLidar.Load();
            Later();
        }

        void FinnishChanged() => Dispatcher.UIThread.Post(() => _ = LoadFinnish());

        /// The legend and switch for the Finnish files, beside the others in the map's corner; nothing without files.
        Control? FinnishPanel()
        {
            if (!FinnishLidar.Any(finnish)) return null;
            static Control Key(string colour, string words) =>
                Ui.H(8, new Rectangle { Width = 10, Height = 8, Fill = Dighouse.Theme.Brush(colour) }, Ui.Text(words, 11.5, color: Dighouse.Theme.White(0.9)));
            var lines = new List<Control?>
            {
                new PlainButton(Ui.H(8, Switch(finnishOn), Ui.Text("Your Finnish lidar", 12, Ui.Medium, Dighouse.Theme.White())), () => { finnishOn = !finnishOn; Later(); })
                    .Tip("The laser files on this computer: your own 5 p files, and the open 0.5 p sheets already downloaded. Click one to see which it is.")
                    .Named(finnishOn ? "Your Finnish lidar, on" : "Your Finnish lidar").Left(),
            };
            if (finnishOn)
            {
                lines.Add(Key(FinnishLidar.Green, "5 p, your own files"));
                lines.Add(Key(FinnishLidar.Blue, "0.5 p, downloaded"));
            }
            return Ui.Box(Ui.V(6, lines.ToArray()), Dighouse.Theme.Black(0.7), 10, new Avalonia.Thickness(10)).Left();
        }
    }
}
