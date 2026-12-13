using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace Dighouse;

/// One notification when work a person waits for is done, and only when Dighouse is not in front. The app puts the
/// system's own way in here; without one (in tests), nothing is said.
public static class Notify
{
    public static Action<string, string> Say = (_, _) => { };
}

/// Whether a newer release is out, asked of GitHub at most once a day. Nothing is downloaded.
public sealed partial class Updates : Observable
{
    public static readonly Updates Shared = new();
    public const string Repository = "chrissotraidis/dighouse";
    /// The installer's name on a release: Velopack names it after the pack's id (windows/scripts/package.ps1). On Linux,
    /// the AppImage.
    public static string SetupName => OperatingSystem.IsWindows() ? "DighouseApp-win-Setup.exe" : "DighouseApp-linux-x64.AppImage";
    (string version, string page, string? file)? newer;

    /// The newer version, its release page, and the file for this system on it, when there is one.
    public (string version, string page, string? file)? Newer { get => newer; private set => Set(ref newer, value); }

    /// This copy's version, set by the app at launch.
    public static string Current = "0";
    public static bool On => Settings.Shared.Bool("checkUpdates", true);

    /// "v0.3.0" or "0.3" as numbers, so 0.10 comes after 0.9.
    public static int[] Numbers(string version) =>
        version.Trim().TrimStart('v', 'V').Split('.').Select(p => int.TryParse(new string(p.TakeWhile(char.IsAsciiDigit).ToArray()), out var n) ? n : 0).ToArray();

    public static bool IsNewer(string latest, string current)
    {
        var (a, b) = (Numbers(latest), Numbers(current));
        for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            var (x, y) = (i < a.Length ? a[i] : 0, i < b.Length ? b[i] : 0);
            if (x != y) return x > y;
        }
        return false;
    }

    /// Of a release's files, the one for this system: the installer on Windows, the AppImage on Linux. A release without
    /// one offers its page alone.
    public static string? SetupFile(JsonArray? assets)
    {
        var ending = OperatingSystem.IsWindows() ? "-win-Setup.exe" : "-linux-x64.AppImage";
        return assets?.OfType<JsonObject>().FirstOrDefault(a => a.Str("name") is { } name && name.EndsWith(ending, StringComparison.OrdinalIgnoreCase))?.Str("browser_download_url");
    }

    static readonly HttpClient web = new() { Timeout = TimeSpan.FromSeconds(10), DefaultRequestHeaders = { { "User-Agent", "Dighouse" }, { "Accept", "application/vnd.github+json" } } };

    bool downloading;
    public bool Downloading { get => downloading; private set => Set(ref downloading, value); }
    public string? DownloadFolder { get; private set; }

    static async Task<HttpResponseMessage> Asset(HttpClient client, Uri uri)
    {
        for (int redirects = 0; redirects <= 5; redirects++)
        {
            if (uri.Scheme != "https" || uri.Port != 443 || uri.UserInfo.Length != 0 ||
                uri.Host is not ("github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
                throw new EngineError("Update download redirected outside GitHub and was refused.");
            var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } next)
            { response.Dispose(); uri = new Uri(uri, next); continue; }
            if (response.IsSuccessStatusCode) return response;
            response.Dispose();
            throw new EngineError("GitHub did not hand out the update file.");
        }
        throw new EngineError("Too many update redirects.");
    }

    // Verify the Windows installer against the manifest published with both platform builds.
    // Windows presents its normal publisher confirmation when the person opens Setup.exe.
    public async Task Download(HttpMessageHandler? transport = null)
    {
        if (Downloading || Newer is not { file: not null } release) return;
        var tag = release.version;
        if (!Regex.IsMatch(tag, @"^v?[0-9]+(?:\.[0-9]+){1,3}$")) return;
        var root = new Uri($"https://github.com/{Repository}/releases/download/{tag}/");
        if (release.file != new Uri(root, SetupName).AbsoluteUri) { CheckedNote = "GitHub did not hand out the update file."; return; }
        Downloading = true;
        DownloadFolder = null;
        var folder = Path.Combine(Paths.Support, "Updates", tag);
        var temp = Path.Combine(folder, Guid.NewGuid() + ".download");
        try
        {
            Directory.CreateDirectory(folder);
            using var client = transport is null ? new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) : new HttpClient(transport, false);
            CheckedNote = $"Downloading Dighouse {tag.TrimStart('v')}…";
            using var sums = await Asset(client, new Uri(root, "SHA256SUMS"));
            var manifest = await sums.Content.ReadAsStringAsync();
            var expected = Regex.Match(manifest, @"(?m)^([0-9A-Fa-f]{64}) [ *]" + Regex.Escape(SetupName) + @"\r?$");
            if (!expected.Success) throw new EngineError("The release did not include the Windows installer checksum.");
            using var asset = await Asset(client, new Uri(root, SetupName));
            await using (var file = File.Create(temp))
            {
                await asset.Content.CopyToAsync(file);
                file.Position = 0;
                CheckedNote = "Verifying checksum…";
                var digest = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(file));
                if (!digest.Equals(expected.Groups[1].Value, StringComparison.OrdinalIgnoreCase))
                    throw new EngineError("Update failed checksum verification and was discarded.");
            }
            File.Move(temp, Path.Combine(folder, SetupName), true);
            DownloadFolder = folder;
            CheckedNote = "Verified. Open the download folder and run the Windows installer.";
        }
        catch (Exception e) when (e is EngineError or IOException or HttpRequestException or TaskCanceledException or UnauthorizedAccessException)
        { CheckedNote = e.Message; }
        finally
        {
            Downloading = false;
            try { File.Delete(temp); } catch (IOException) { }
        }
    }

    string? checkedNote;
    public string? CheckedNote { get => checkedNote; private set => Set(ref checkedNote, value); }
    public async Task Check(bool force = false)
    {
        var settings = Settings.Shared;
        // -fakeLatest 9.9.9 shows the line without a release, for checking it.
        if (settings.String("fakeLatest") is { Length: > 0 } fake)
        {
            Newer = IsNewer(fake, Current) ? ("v" + fake.TrimStart('v', 'V'), $"https://github.com/{Repository}/releases", $"https://github.com/{Repository}/releases/download/v{fake.TrimStart('v', 'V')}/{SetupName}") : null;
            if (force) CheckedNote = Newer is null ? $"You have the latest version ({Current})." : $"Dighouse {fake} is out.";
            return;
        }
        if (force) CheckedNote = "Checking…";
        if (!force && !On) { Newer = null; return; }
        // A kept answer for a day: one request a day, from one address, is all GitHub sees.
        if (!force && settings.String("latestVersion") is { Length: > 0 } kept && settings.String("latestPage") is { Length: > 0 } keptPage
            && DateTimeOffset.UtcNow.ToUnixTimeSeconds() - (settings.Number("latestChecked") ?? 0) < 86_400)
        {
            Newer = IsNewer(kept, Current) ? (kept, keptPage, settings.String("latestFile") is { Length: > 0 } keptFile ? keptFile : null) : null;
            return;
        }
        // Offline, private or with no release yet: nothing is shown and nothing is kept, so it asks again next launch.
        try
        {
            var info = Json.Parse(await web.GetStringAsync($"https://api.github.com/repos/{Repository}/releases/latest"));
            if (info.Str("tag_name") is not { } tag || info.Str("html_url") is not { } page) throw new HttpRequestException();
            var file = SetupFile(info?["assets"] as JsonArray);
            settings.Set("latestVersion", tag);
            settings.Set("latestPage", page);
            settings.Set("latestFile", file ?? "");
            settings.Set("latestChecked", (double)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            Newer = IsNewer(tag, Current) ? (tag, page, file) : null;
            if (force) CheckedNote = Newer is null ? $"You have the latest version ({Current})." : $"Dighouse {tag} is out.";
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { if (force) CheckedNote = "Could not check GitHub right now."; }
    }
}

/// What Dighouse keeps on disk: the projects' folders, and the cache of downloads. A file linked from both (a project's
/// points are a link to the cache's copy) counts once, in the project.
public sealed class DiskUse
{
    public long Projects, Cache;
    /// Downloaded points in the cache that no project holds: fetched again if a search needs them.
    public long Loose;
    public List<string> LooseFiles = [];
    /// Each project's folder and what it takes, largest first.
    public List<(string path, long bytes)> ByProject = [];
    /// What the cache's folders take, by name: files, national, quicklook, points, and "other" for its catalogs.
    public Dictionary<string, long> Kept = [];

    public static string CacheFolder => Environment.GetEnvironmentVariable("DIGHOUSE_CACHE") is { Length: > 0 } cache ? cache : Paths.Cache;

    /// Windows packs this record by fours: the times are pairs of 32-bit halves, so no padding goes after Attributes.
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct FileInfo { public uint Attributes; public long Created, Accessed, Written; public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow; }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInfo info);

    /// A file's identity and its count of links, so a file held twice counts once. Null where the system will not say.
    static (string id, uint links)? Identity(string path)
    {
        if (!OperatingSystem.IsWindows()) return UnixIdentity(path);
        try
        {
            using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (!GetFileInformationByHandle(handle, out var info)) return null;
            return ($"{info.Volume}:{info.IndexHigh}:{info.IndexLow}", info.Links);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// Linux: the device and inode, and the count of links, from libc's stat. The record's layout is the kernel's for each
    /// processor: on x64 the link count is 64 bits after the inode, on ARM64 32 bits after the mode.
    static (string id, uint links)? UnixIdentity(string path)
    {
        var record = new byte[256];
        try { if (Native.Stat(path, record) != 0) return null; }
        catch (Exception e) when (Native.Missing(e)) { return null; }
        var device = BitConverter.ToUInt64(record, 0);
        var inode = BitConverter.ToUInt64(record, 8);
        var links = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? BitConverter.ToUInt32(record, 20) : (uint)BitConverter.ToUInt64(record, 16);
        return ($"{device}:{inode}", links);
    }

    static IEnumerable<string> Files(string root)
    {
        try { return Directory.EnumerateFiles(root, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    public static DiskUse Measure(IEnumerable<string> projects)
    {
        var out_ = new DiskUse();
        var seen = new HashSet<string>();
        long Walk(string root)
        {
            long size = 0;
            foreach (var file in Files(root))
            {
                var id = Identity(file)?.id ?? file;
                if (!seen.Add(id)) continue;
                try { size += new System.IO.FileInfo(file).Length; } catch (IOException) { }
            }
            return size;
        }
        foreach (var root in projects)
        {
            var size = Walk(root);
            out_.Projects += size;
            out_.ByProject.Add((root, size));
        }
        out_.ByProject.Sort((a, b) => b.bytes.CompareTo(a.bytes));
        var cache = CacheFolder;
        if (Directory.Exists(cache))
        {
            foreach (var folder in Directory.EnumerateDirectories(cache))
            {
                var size = Walk(folder);
                var name = Path.GetFileName(folder);
                out_.Kept[name] = out_.Kept.GetValueOrDefault(name) + size;
                out_.Cache += size;
            }
            foreach (var file in Directory.EnumerateFiles(cache))
            {
                var size = new System.IO.FileInfo(file).Length;
                out_.Kept["other"] = out_.Kept.GetValueOrDefault("other") + size;
                out_.Cache += size;
            }
        }
        // Small folders of lists count with the catalogs.
        foreach (var name in out_.Kept.Keys.Where(k => k is not ("files" or "national" or "quicklook" or "points" or "other")).ToList())
        {
            out_.Kept["other"] = out_.Kept.GetValueOrDefault("other") + out_.Kept[name];
            out_.Kept.Remove(name);
        }
        var points = Path.Combine(cache, "points");
        if (Directory.Exists(points))
        {
            foreach (var file in Directory.EnumerateFiles(points, "*.npz"))
            {
                if (Identity(file) is not { links: 1 }) continue;
                out_.Loose += new System.IO.FileInfo(file).Length;
                out_.LooseFiles.Add(file);
            }
        }
        return out_;
    }

    /// Remove the cache's points no project holds, with the note each has beside it. Nothing a project holds is touched:
    /// a project's points are a second link to the same file, so their count of links is above one.
    public static long Free(IEnumerable<string> files)
    {
        long freed = 0;
        var points = Path.Combine(CacheFolder, "points") + Path.DirectorySeparatorChar;
        foreach (var file in files)
        {
            if (!file.StartsWith(points, StringComparison.OrdinalIgnoreCase) || Identity(file) is not { links: 1 }) continue;
            try
            {
                var size = new System.IO.FileInfo(file).Length;
                File.Delete(file);
                freed += size;
                var note = Path.ChangeExtension(file, ".json");
                if (File.Exists(note)) File.Delete(note);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return freed;
    }

    /// Empty one of the cache's folders of downloads: files, national or quicklook. Each is fetched again when needed.
    /// What is in it is removed file by file, and the folders left empty after them; the folder itself stays.
    public static long Clear(string folder)
    {
        if (folder is not ("files" or "national" or "quicklook")) return 0;
        var root = Path.Combine(CacheFolder, folder);
        if (!Directory.Exists(root)) return 0;
        long freed = 0;
        foreach (var file in Files(root))
        {
            try { var size = new System.IO.FileInfo(file).Length; File.Delete(file); freed += size; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        foreach (var dir in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
        {
            try { if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return freed;
    }

    /// "1.2 GB", as the Mac's file sizes read: decimal units.
    public static string Words(long bytes)
    {
        string[] units = ["bytes", "KB", "MB", "GB", "TB"];
        double size = bytes;
        var unit = 0;
        while (size >= 1000 && unit < units.Length - 1) { size /= 1000; unit++; }
        if (unit == 0) return bytes == 0 ? "Zero KB" : $"{bytes} bytes";
        return (size < 10 ? size.ToString("0.#", System.Globalization.CultureInfo.CurrentCulture) : size.ToString("0", System.Globalization.CultureInfo.CurrentCulture)) + " " + units[unit];
    }
}

/// A new GitHub issue, filled in with what helps and nothing private. The person reads it and sends it.
public static partial class ProblemReport
{
    [GeneratedRegex(@"-?\d{1,3}\.\d{4,}")]
    private static partial Regex Coordinate();

    /// The system's line in a report, written as the Mac writes "macOS 15.1.0". Windows' own "10.0.26200" reads as a
    /// coordinate, and Clean would take the build out.
    public static string SystemLine(Version version) => $"Windows {version.Major}.{version.Minor} (build {version.Build})";

    /// Coordinates and the home folder are taken out of anything put in a report.
    public static string Clean(string text)
    {
        var cleaned = Coordinate().Replace(text, "[removed]");
        var home = Paths.Home;
        return home.Length > 0 ? cleaned.Replace(home, "~", StringComparison.OrdinalIgnoreCase) : cleaned;
    }

    /// The address of a new issue with these details in it, cleaned.
    public static string Link(IEnumerable<string> details)
    {
        var body = "**What happened**\n\nSay what you did, what you expected, and what you saw.\n\n**Details** (written by Dighouse, with locations taken out)\n\n"
            + "~~~\n" + Clean(string.Join("\n", details)) + "\n~~~\n";
        return $"https://github.com/{Updates.Repository}/issues/new?title=&body={Uri.EscapeDataString(body)}";
    }
}

/// Linux's own C library, for what .NET does not say there: a file's inode and link count (stat) and when it came to be
/// (statx). An older C library may not have them (stat from glibc 2.33, statx from 2.28): callers fall back. Tests stand
/// in for them.
public static class Native
{
    public static Func<string, byte[], int> Stat = stat;
    public static Func<int, string, int, uint, byte[], int> Statx = statx;

    [DllImport("libc", SetLastError = true)]
    static extern int stat(string path, byte[] record);

    [DllImport("libc", SetLastError = true)]
    static extern int statx(int folder, string path, int flags, uint mask, byte[] record);

    /// Whether a native call failed only because this system's C library lacks it.
    public static bool Missing(Exception e) => e is EntryPointNotFoundException or DllNotFoundException;
}
