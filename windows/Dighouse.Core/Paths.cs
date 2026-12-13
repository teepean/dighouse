using System.Text;

namespace Dighouse;

public static class Paths
{
    /// The home folder. DIGHOUSE_HOME points a copy of the app at another, empty home, so a first run can be tried
    /// without touching the real one.
    public static string Home => Environment.GetEnvironmentVariable("DIGHOUSE_HOME") is { Length: > 0 } other
        ? other : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    static string Made(string dir) { try { Directory.CreateDirectory(dir); } catch (IOException) { } return dir; }

    /// Dighouse's own folder: %LOCALAPPDATA%\Dighouse, where the Mac has ~/Library/Application Support/Dighouse and Linux
    /// $XDG_DATA_HOME/dighouse (~/.local/share/dighouse), the folder the tools use there too.
    public static string Support => Made(OperatingSystem.IsLinux() ? LinuxSupport : Path.Combine(
        Environment.GetEnvironmentVariable("DIGHOUSE_HOME") is { Length: > 0 }
            ? Path.Combine(Home, "AppData", "Local")
            : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Dighouse"));

    /// Linux: inside the home DIGHOUSE_HOME gives, so a first run can be tried without the real one; else XDG's data folder.
    static string LinuxSupport => Path.Combine(
        Environment.GetEnvironmentVariable("DIGHOUSE_HOME") is not { Length: > 0 }
        && Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } xdg && Path.IsPathRooted(xdg)
            ? xdg : Path.Combine(Home, ".local", "share"),
        "dighouse");

    /// Where chats that belong to no project run.
    public static string General => Made(Path.Combine(Support, "General"));

    /// Downloaded lidar, where the Mac has ~/.cache/dighouse. The tools are told of it (DIGHOUSE_CACHE).
    public static string Cache => OperatingSystem.IsLinux() ? LinuxCache : Path.Combine(Support, "cache");

    /// Linux: the tools' own cache (system.cache_dir), so a person who also runs them from Claude Code keeps one copy.
    static string LinuxCache => Path.Combine(
        Environment.GetEnvironmentVariable("DIGHOUSE_HOME") is not { Length: > 0 }
        && Environment.GetEnvironmentVariable("XDG_CACHE_HOME") is { Length: > 0 } xdg && Path.IsPathRooted(xdg)
            ? xdg : Path.Combine(Home, ".cache"),
        "dighouse");

    /// Free keys for open data services, where the tools look for them (DIGHOUSE_KEYS).
    public static string Keys => Path.Combine(Support, "keys.json");

    /// The engine's own folder. Codex saves every chat in its home folder, and the Codex app lists that folder, so with
    /// the shared ~/.codex Dighouse's chats filled the Codex sidebar. Here they stay in Dighouse.
    public static string CodexHome => Made(Path.Combine(Support, "Codex"));

    /// The person's own Codex folder.
    public static string Codex => Path.Combine(Home, ".codex");

    /// Keep Dighouse sessions and credentials separate from the desktop Codex account.
    public static void PrepareCodexHome()
    {
        var home = CodexHome;
        var auth = Path.Combine(home, "auth.json");
        var isolated = Path.Combine(home, ".isolated-auth");
        // Before 0.3 Windows copied the desktop refresh token here. Only discard our copy.
        if (new FileInfo(auth).LinkTarget is not null || (!File.Exists(isolated) && File.Exists(auth)))
            File.Delete(auth);
        if (!File.Exists(isolated)) File.WriteAllText(isolated, "");
        var plugins = Path.Combine(Codex, "plugins");
        var link = Path.Combine(home, "plugins");
        if (Directory.Exists(plugins) && !Directory.Exists(link) && !File.Exists(link)) Junction(link, plugins);

        var source = Path.Combine(Codex, "config.toml");
        var target = Path.Combine(home, "config.toml");
        var config = EngineConfig(File.Exists(source) ? File.ReadAllText(source) : "");
        if (!File.Exists(target) || File.ReadAllText(target) != config)
            File.WriteAllText(target, config, new UTF8Encoding(false));
    }

    /// Keep plugin, marketplace, feature and shell preferences from the desktop config.
    /// Copy complete single-line assignments only. Provider configuration and alternate
    /// endpoints (including values nested in a shell policy) stay outside this home.
    public static string EngineConfig(string text)
    {
        var lines = new List<string> { "# Written by Dighouse at each launch from ~/.codex/config.toml: safe settings and installed plugins only (no proxies)." };
        string? section = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('['))
            {
                var table = System.Text.RegularExpressions.Regex.Match(line,
                    """^\[(features|plugins|marketplaces|shell_environment_policy)(?:\.(?:"[\w@./-]+"|'[\w@./-]+'|[\w@-]+))*\]\s*(?:#.*)?$""");
                section = table.Success ? table.Groups[1].Value : "";
                if (table.Success) lines.Add(line);
                continue;
            }
            var eq = line.IndexOf('=');
            if (eq <= 0 || section == "") continue;
            var key = line[..eq].Trim();
            if (section is null && key is not ("model_reasoning_effort" or "model_verbosity" or "model_reasoning_summary")) continue;
            if (!System.Text.RegularExpressions.Regex.IsMatch(key, @"^[\w-]+$") ||
                line.Contains("base_url", StringComparison.OrdinalIgnoreCase) || line.Contains("10100") ||
                line.Contains("opencodex", StringComparison.OrdinalIgnoreCase) || line.Contains("model_provider", StringComparison.OrdinalIgnoreCase)) continue;
            var value = line[(eq + 1)..].Trim();
            if (System.Text.RegularExpressions.Regex.IsMatch(value,
                    """^(?:true|false|-?\d+|"(?:[^"\\]|\\.)*"|'[^']*'|\[(?:\s*"(?:[^"\\]|\\.)*"\s*,?)*\])\s*(?:#.*)?$"""))
                lines.Add(line);
        }
        return string.Join("\n", lines) + "\n";
    }

    /// Text as a TOML string. Windows paths are full of backslashes, which TOML reads as escapes unless doubled.
    public static string Toml(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    /// A folder that stands for another, which Windows lets anyone make. Elsewhere, a symbolic link.
    static void Junction(string link, string target)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                // Waited for here and now, on whichever thread asked: this runs as the engine starts, on the window's own thread.
                using var made = System.Diagnostics.Process.Start(Shell.Quiet("cmd.exe", ["/c", "mklink", "/J", link, target]));
                made?.WaitForExit(5000);
            }
            else Directory.CreateSymbolicLink(link, target);
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }

    /// Folders that Windows keeps in OneDrive. Files there go offline, and every read of one waits for a download, so
    /// Dighouse offers to move projects out of them. Documents and Desktop are inside the OneDrive folder when they sync.
    public static List<string> CloudFolders
    {
        get
        {
            var found = new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" }
                .Select(Environment.GetEnvironmentVariable).Where(v => !string.IsNullOrEmpty(v)).Select(v => v!.TrimEnd('\\', '/'))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (Settings.Shared.String("cloudFolderForTest") is { Length: > 0 } test) found.Add(test);
            return found;
        }
    }

    public static bool InCloud(string path) => CloudFolders.Any(c => Same(path, c) || Inside(path, c));

    static bool Same(string a, string b) => string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    /// Whether a path is somewhere under a folder.
    public static bool Inside(string path, string folder)
    {
        var f = folder.TrimEnd('\\', '/');
        return path.Length > f.Length + 1 && path.StartsWith(f, StringComparison.OrdinalIgnoreCase) && path[f.Length] is '\\' or '/';
    }

    /// Where projects go when they leave OneDrive: the chosen projects folder if it is on this PC, else Dighouse in the home folder.
    public static string LocalProjectsHome => ProjectsHome;

    /// Where new projects go: Dighouse in the home folder, or the folder the person chose in Settings if it is not kept
    /// in OneDrive. Projects made earlier stay where they are; Home offers to move any that sit in OneDrive.
    public static string ProjectsHome =>
        Settings.Shared.String("projectsHome") is { Length: > 0 } custom && !InCloud(custom) ? custom : Path.Combine(Home, "Dighouse");

    /// The person's GitHub folder, used for a project only when they ask to work out of it.
    public static string GithubHome => Settings.Shared.String("githubHome") is { Length: > 0 } custom ? custom : Path.Combine(Home, "GitHub");

    /// Why the GitHub folder can't hold projects, or null when it can.
    public static string? GithubProblem
    {
        get
        {
            var path = GithubHome;
            if (InCloud(path)) return "Your GitHub folder is kept in OneDrive, where files go offline, so projects can't go there.";
            if (!Directory.Exists(path)) return "There is no GitHub folder in your home folder.";
            return null;
        }
    }

    /// The person's name as Windows shows it on the sign-in screen ("Chris Sotraidis"), else their account's short name.
    public static string FullName
    {
        get
        {
            if (OperatingSystem.IsWindows())
            {
                var name = new System.Text.StringBuilder(256);
                var size = (uint)name.Capacity;
                if (GetUserNameEx(3, name, ref size) && name.Length > 0) return name.ToString();   // 3: the display name
            }
            return Environment.UserName;
        }
    }

    [System.Runtime.InteropServices.DllImport("secur32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    static extern bool GetUserNameEx(int format, System.Text.StringBuilder name, ref uint size);

    /// A path as a person reads it, with the home folder as ~.
    public static string Short(string path) => Inside(path, Home) ? "~" + path[Home.TrimEnd('\\', '/').Length..] : path;
}
