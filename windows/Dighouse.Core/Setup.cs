using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Dighouse;

/// Finds what Dighouse needs on this PC: the official model harnesses and the tools' runtime.
public sealed class Setup : Observable
{
    bool isChecked, toolsReady, toolsBusy, engineBusy, uvBusy;
    string path = "", codexVersion = "", claudeVersion = "";
    string? codex, uv, claude, toolsSource, toolsProblem, engineProblem, uvProblem;
    double engineProgress;

    public bool Checked { get => isChecked; private set => Set(ref isChecked, value); }
    public string Path { get => path; private set => Set(ref path, value); }
    public string? Codex { get => codex; private set => Set(ref codex, value); }
    public string CodexVersion { get => codexVersion; private set => Set(ref codexVersion, value); }
    public string? Uv { get => uv; private set => Set(ref uv, value); }
    /// The official CLI for interactive Claude chats.
    public string? Claude { get => claude; private set => Set(ref claude, value); }
    public string ClaudeVersion { get => claudeVersion; private set => Set(ref claudeVersion, value); }
    public string? ToolsSource { get => toolsSource; private set => Set(ref toolsSource, value); }
    public bool ToolsReady { get => toolsReady; private set => Set(ref toolsReady, value); }
    public bool ToolsBusy { get => toolsBusy; private set => Set(ref toolsBusy, value); }
    public string? ToolsProblem { get => toolsProblem; private set => Set(ref toolsProblem, value); }

    static string Venv => System.IO.Path.Combine(Paths.Support, "tools-env");
    /// For tests: DIGHOUSE_TOOLS names a tool server that is already prepared, so nothing is prepared again.
    static string? Given => Environment.GetEnvironmentVariable("DIGHOUSE_TOOLS") is { Length: > 0 } given && File.Exists(given) ? given : null;
    public string ToolsBinary => Given ?? VenvProgram("dighouse-tools");
    static string Python => VenvProgram("python");
    /// A program in the tools' environment: Scripts\name.exe on Windows, bin/name elsewhere (as uv makes them).
    static string VenvProgram(string name) => OperatingSystem.IsWindows()
        ? System.IO.Path.Combine(Venv, "Scripts", name + ".exe") : System.IO.Path.Combine(Venv, "bin", name);
    static string Marker => System.IO.Path.Combine(Paths.Support, "tools-source.txt");

    /// What the prepared tools were built from: where they live and the exact list of parts they need.
    string? Stamp
    {
        get
        {
            if (ToolsSource is null) return null;
            byte[] lockFile;
            try { lockFile = File.ReadAllBytes(System.IO.Path.Combine(ToolsSource, "uv.lock")); } catch (IOException) { lockFile = []; }
            return ToolsSource + "\n" + Convert.ToHexStringLower(SHA256.HashData(lockFile));
        }
    }

    public string Skill
    {
        get
        {
            if (ToolsSource is null) return "";
            foreach (var candidate in new[] { System.IO.Path.Combine(ToolsSource, "SKILL.md"), System.IO.Path.Combine(ToolsSource, "skills", "dighouse", "SKILL.md") })
            {
                try { return File.ReadAllText(candidate, Encoding.UTF8); } catch (IOException) { }
            }
            return "";
        }
    }

    /// The folders where a person's command-line tools usually are, added to the PATH the app was started with.
    static string FullPath()
    {
        var home = Paths.Home;
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var usual = new[]
        {
            System.IO.Path.Combine(home, ".local", "bin"), System.IO.Path.Combine(roaming, "npm"),
            System.IO.Path.Combine(local, "Microsoft", "WinGet", "Links"), System.IO.Path.Combine(home, ".cargo", "bin"),
        };
        var have = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(System.IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).ToList();
        have.AddRange(usual.Where(u => !have.Contains(u, StringComparer.OrdinalIgnoreCase)));
        return string.Join(System.IO.Path.PathSeparator, have);
    }

    public async Task Detect()
    {
        var home = Paths.Home;
        var found = FullPath();
        Path = found;
        // A downloaded Dighouse carries its own uv, so nothing has to be installed first.
        Uv = Shell.Existing([System.IO.Path.Combine(AppContext.BaseDirectory, "bin", Exe("uv")), Shell.OnPath("uv", found), InstalledUv,
                             System.IO.Path.Combine(home, ".local", "bin", Exe("uv")), System.IO.Path.Combine(home, ".cargo", "bin", Exe("uv"))]);
        if (Environment.GetEnvironmentVariable("DIGHOUSE_ENGINE") is { Length: > 0 } standIn)
        {
            // A stand-in engine for tests (scripts/fake_engine.py), named as a whole command.
            Codex = standIn;
            CodexVersion = "stand-in";
        }
        else
        {
            // A PC can hold several copies of the engine: one installed for the command line, one inside the Codex app.
            // The newest wins, because providers refuse their newer models to an older engine.
            // For checks: DIGHOUSE_OWN_ENGINE=1 looks only in Dighouse's own folder, as on a PC that has no Codex.
            var own = Environment.GetEnvironmentVariable("DIGHOUSE_OWN_ENGINE") == "1";
            var copies = (own ? [InstalledEngine] : new[] { Shell.OnPath("codex", found), System.IO.Path.Combine(home, ".local", "bin", Exe("codex")), await CodexApp(), InstalledEngine })
                .Where(c => !string.IsNullOrEmpty(c) && File.Exists(c)).Select(c => c!).Distinct(StringComparer.OrdinalIgnoreCase);
            (string path, string version)? best = null;
            foreach (var copy in copies)
            {
                var version = (await Shell.Run(copy, ["--version"], Shell.CleanEnvironment())).output.Trim();
                if (best is null || Newer(version, best.Value.version)) best = (copy, version);
            }
            Codex = best?.path;
            CodexVersion = best?.version ?? "";
        }
        Claude = ConfiguredClaude ?? Shell.Existing([Shell.OnPath("claude", found),
                                 System.IO.Path.Combine(home, ".local", "bin", Exe("claude")),
                                 System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "claude.cmd")]);
        ClaudeVersion = Claude is null ? "" : (await ClaudeCode.Run(Claude, ["--version"], found)).output.Trim();
        FindTools();
        Settings.Shared.Set("setupFound", new JsonObject
        {
            ["path"] = Path, ["codex"] = Codex ?? "", ["version"] = CodexVersion, ["uv"] = Uv ?? "", ["claude"] = Claude ?? "", ["claudeVersion"] = ClaudeVersion,
        });
    }

    /// The engine inside the Codex app, when the person has it. Windows keeps store apps in a folder that cannot be
    /// listed, so the system is asked where the app is.
    static async Task<string?> CodexApp()
    {
        if (!OperatingSystem.IsWindows()) return null;
        var asked = await Shell.Run("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command", "(Get-AppxPackage OpenAI.Codex).InstallLocation"]);
        var folder = asked.output.Trim().Split('\n').LastOrDefault()?.Trim();
        return asked.code == 0 && !string.IsNullOrEmpty(folder) ? System.IO.Path.Combine(folder, "app", "resources", "codex.exe") : null;
    }

    // Like DIGHOUSE_ENGINE, the explicit CLI override may name an executable and its arguments.
    static string? ConfiguredClaude
    {
        get
        {
            var command = Environment.GetEnvironmentVariable("DIGHOUSE_CLAUDE");
            return !string.IsNullOrWhiteSpace(command) && (File.Exists(command) || File.Exists(Engine.Words(command).FirstOrDefault())) ? command : null;
        }
    }

    /// Reuse the saved setup when either of its harnesses is still installed.
    public bool Restore()
    {
        if (Settings.Shared.Json_("setupFound") is not JsonObject found || found.Str("path") is not { } saved) return false;
        var engine = found.Str("codex");
        var claude = found.Str("claude");
        Codex = !string.IsNullOrEmpty(engine) && (File.Exists(engine) || engine == Environment.GetEnvironmentVariable("DIGHOUSE_ENGINE")) ? engine : null;
        Claude = !string.IsNullOrEmpty(claude) && (File.Exists(claude) || claude == ConfiguredClaude) ? claude : null;
        if (Codex is null && Claude is null) return false;
        Path = saved;
        CodexVersion = Codex is null ? "" : found.Str("version") ?? "";
        Uv = found.Str("uv") is { Length: > 0 } u && File.Exists(u) ? u : null;
        ClaudeVersion = Claude is null ? "" : found.Str("claudeVersion") ?? "";
        FindTools();
        return ToolsReady;
    }

    void FindTools()
    {
        ToolsSource = new[] { Environment.GetEnvironmentVariable("DIGHOUSE_TOOLS_DIR"), System.IO.Path.Combine(AppContext.BaseDirectory, "tools") }
            .FirstOrDefault(d => !string.IsNullOrEmpty(d) && File.Exists(System.IO.Path.Combine(d, "pyproject.toml")));
        string? made;
        try { made = File.ReadAllText(Marker, Encoding.UTF8); } catch (IOException) { made = null; }
        ToolsReady = Given is not null || (Stamp is not null && made == Stamp && File.Exists(ToolsBinary));
        Checked = true;
    }

    /// Where Dighouse puts the Codex engine when it installs it itself. The download is a folder: the engine, and beside
    /// it the helpers that run and sandbox the model's commands.
    public static string EngineFolder => System.IO.Path.Combine(Paths.Support, "engine");
    public static string InstalledEngine => System.IO.Path.Combine(EngineFolder, $"codex-{Arch}-pc-windows-msvc.exe");
    static string Arch => System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "aarch64" : "x86_64";

    public bool EngineBusy { get => engineBusy; private set => Set(ref engineBusy, value); }
    public string? EngineProblem { get => engineProblem; private set => Set(ref engineProblem, value); }
    /// How much of the engine has come down, from 0 to 1. It is about 220 MB.
    public double EngineProgress { get => engineProgress; private set => Set(ref engineProgress, value); }

    /// Download OpenAI's Codex engine from its GitHub releases into Dighouse's own folder, for a PC that has none.
    public async Task InstallEngine()
    {
        if (!OperatingSystem.IsWindows())
        {
            // Its releases for Linux come as other archives; until Dighouse reads them, the person installs Codex.
            EngineProblem = "Dighouse cannot install Codex on Linux yet. Install it yourself (npm i -g @openai/codex), then check again.";
            return;
        }
        EngineBusy = true;
        EngineProblem = null;
        EngineProgress = 0;
        var asset = $"codex-{Arch}-pc-windows-msvc.exe.zip";
        try
        {
            var fresh = EngineFolder + ".new";
            await Unpack($"https://github.com/openai/codex/releases/latest/download/{asset}", fresh, asset, p => EngineProgress = p);
            if (!File.Exists(System.IO.Path.Combine(fresh, System.IO.Path.GetFileName(InstalledEngine)))) throw new EngineError($"{asset} did not hold the engine.");
            // The copy that was there is moved aside first, so a failed swap leaves an engine. Once the new one is in
            // place the old one goes: it is Dighouse's own download, 600 MB of it, and can be fetched again.
            var old = Directory.Exists(EngineFolder) ? MoveAside(EngineFolder) : null;
            Directory.Move(fresh, EngineFolder);
            if (old is not null) Directory.Delete(old, recursive: true);
            await Detect();
        }
        catch (Exception e) when (e is EngineError or HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or TaskCanceledException)
        {
            EngineProblem = e.Message;
        }
        EngineBusy = false;
    }

    /// Where Dighouse puts uv, which prepares the tools, when the PC has none.
    public static string InstalledUv => System.IO.Path.Combine(Paths.Support, "bin", Exe("uv"));

    /// A program's file name: with .exe on Windows, as it is elsewhere.
    static string Exe(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;
    public bool UvBusy { get => uvBusy; private set => Set(ref uvBusy, value); }
    public string? UvProblem { get => uvProblem; private set => Set(ref uvProblem, value); }

    /// Download uv from its GitHub releases into Dighouse's own folder.
    public async Task InstallUv()
    {
        if (!OperatingSystem.IsWindows())
        {
            UvProblem = "Dighouse cannot install uv on Linux yet. Install it with your package manager or from https://docs.astral.sh/uv/, then check again.";
            return;
        }
        UvBusy = true;
        UvProblem = null;
        var asset = $"uv-{Arch}-pc-windows-msvc.zip";
        try
        {
            var fresh = System.IO.Path.Combine(Paths.Support, "bin.new");
            await Unpack($"https://github.com/astral-sh/uv/releases/latest/download/{asset}", fresh, asset, _ => { });
            var bin = System.IO.Path.GetDirectoryName(InstalledUv)!;
            Directory.CreateDirectory(bin);
            foreach (var file in Directory.GetFiles(fresh, "*.exe", SearchOption.AllDirectories))
                File.Move(file, System.IO.Path.Combine(bin, System.IO.Path.GetFileName(file)), overwrite: true);
            Directory.Delete(fresh, recursive: true);   // the folder this download was unpacked into, now empty of programs
            if (!File.Exists(InstalledUv)) throw new EngineError($"{asset} did not hold uv.");
            await Detect();
        }
        catch (Exception e) when (e is EngineError or HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or TaskCanceledException)
        {
            UvProblem = e.Message;
        }
        UvBusy = false;
    }

    /// Download a zip and unpack it into an empty folder.
    static async Task Unpack(string url, string folder, string asset, Action<double> progress)
    {
        if (Directory.Exists(folder)) MoveAside(folder);
        Directory.CreateDirectory(folder);
        var zip = folder + ".zip";
        using (var client = new HttpClient { Timeout = TimeSpan.FromMinutes(30) })
        using (var reply = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
        {
            if ((int)reply.StatusCode != 200) throw new EngineError($"GitHub did not hand out {asset}.");
            var total = reply.Content.Headers.ContentLength ?? 0;
            await using var from = await reply.Content.ReadAsStreamAsync();
            await using var to = File.Create(zip);
            var buffer = new byte[1 << 16];
            long done = 0;
            int n;
            while ((n = await from.ReadAsync(buffer)) > 0)
            {
                await to.WriteAsync(buffer.AsMemory(0, n));
                done += n;
                if (total > 0) progress((double)done / total);
            }
        }
        try { await Task.Run(() => ZipFile.ExtractToDirectory(zip, folder, overwriteFiles: true)); }
        catch (InvalidDataException e) { throw new EngineError($"Could not unpack {asset}: {e.Message}"); }
        File.Delete(zip);
    }

    /// Move a folder out of the way under a dated name beside it, and say where it went. Nothing is deleted.
    public static string MoveAside(string folder)
    {
        var aside = $"{folder}.aside-{DateTime.Now:yyyyMMdd-HHmmss}";
        for (var n = 2; Directory.Exists(aside); n++) aside = $"{folder}.aside-{DateTime.Now:yyyyMMdd-HHmmss}-{n}";
        Directory.Move(folder, aside);
        return aside;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern bool IsWow64Process2(IntPtr process, out ushort processMachine, out ushort nativeMachine);

    /// Whether the PC's own processor is ARM, asked of Windows: the app is x64, and under emulation it is told it runs
    /// on x64.
    public static bool OnArm
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return false;   // a question for Windows only; on Linux the tools run natively
            try { return IsWow64Process2(System.Diagnostics.Process.GetCurrentProcess().Handle, out _, out var native) && native == 0xAA64; }
            catch (EntryPointNotFoundException) { return false; }
        }
    }

    /// Build the tools' private Python environment. Needs uv; takes a few minutes the first time.
    public async Task PrepareTools()
    {
        if (Uv is null || ToolsSource is null) return;
        ToolsBusy = true;
        ToolsProblem = null;
        var env = Shell.CleanEnvironment();
        env["PATH"] = Path;
        env["UV_PROJECT_ENVIRONMENT"] = Venv;
        env["PYTHONUTF8"] = "1";
        // On a PC with an ARM processor the tools run on an x64 Python, under Windows' emulation like the app itself:
        // lazrs, which reads LAZ points, has no ARM build. uv fetches that Python if the PC has none. The Windows ARM
        // runner checks this on every pull request.
        if (OnArm) env["UV_PYTHON"] = "cpython-3.12-windows-x86_64-none";
        // An environment left half made (the app was closed, or the PC turned off, while it was being prepared) has no
        // Python in it, and uv refuses to touch such a folder. It is Dighouse's own, so it is cleared and made again.
        try { if (Directory.Exists(Venv) && !File.Exists(Python)) Directory.Delete(Venv, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        // --project, not --directory: uv stays out of the app's folder, so an update can replace it while this runs.
        var run = await Shell.Run(Uv, ["sync", "--frozen", "--no-dev", "--project", ToolsSource], env);
        // Installed is not the same as working: load the tool server once, so a Python that can't run it shows here.
        var load = run.code == 0 ? await Shell.Run(Python, ["-c", "import dighouse.server"], env) : run;
        ToolsBusy = false;
        if (load.code == 0 && File.Exists(ToolsBinary))
        {
            try { File.WriteAllText(Marker, Stamp ?? "", new UTF8Encoding(false)); } catch (IOException) { }
            ToolsReady = true;
        }
        else
        {
            ToolsProblem = load.output.Length > 400 ? load.output[^400..] : load.output;
        }
    }

    /// Whether one "codex-cli 0.167.0-alpha.4" style version is later than another. With the same numbers, a finished
    /// release is later than its alpha.
    public static bool Newer(string a, string b)
    {
        static (List<int> numbers, bool finished) Parts(string text)
        {
            var word = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
            var core = word.Split('-', 2);
            return (core[0].Split('.', StringSplitOptions.RemoveEmptyEntries).Select(n => int.TryParse(n, out var v) ? v : 0).ToList(), core.Length == 1);
        }
        var (x, y) = (Parts(a), Parts(b));
        for (var i = 0; i < Math.Max(x.numbers.Count, y.numbers.Count); i++)
        {
            var (m, n) = (i < x.numbers.Count ? x.numbers[i] : 0, i < y.numbers.Count ? y.numbers[i] : 0);
            if (m != n) return m > n;
        }
        return x.finished && !y.finished;
    }

}
