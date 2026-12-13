namespace Dighouse.Tests;

public class BasicsTests
{
    /// A release holds a file for each system. The PC is offered its installer, and a release without one offers none.
    [Fact]
    public void ANewReleaseOffersThePCItsOwnInstaller()
    {
        var assets = System.Text.Json.Nodes.JsonNode.Parse("""
            [{"name": "Dighouse-0.3.0.dmg", "browser_download_url": "https://example.org/Dighouse-0.3.0.dmg"},
             {"name": "DighouseApp-0.3.0-full.nupkg", "browser_download_url": "https://example.org/DighouseApp-0.3.0-full.nupkg"},
             {"name": "DighouseApp-win-Setup.exe", "browser_download_url": "https://example.org/DighouseApp-win-Setup.exe"},
             {"name": "DighouseApp-linux-x64.AppImage", "browser_download_url": "https://example.org/DighouseApp-linux-x64.AppImage"}]
            """) as System.Text.Json.Nodes.JsonArray;
        // Each system is offered its own file: the installer on Windows, the AppImage on Linux.
        Assert.Equal(OperatingSystem.IsWindows() ? "https://example.org/DighouseApp-win-Setup.exe" : "https://example.org/DighouseApp-linux-x64.AppImage",
                     Updates.SetupFile(assets));
        Assert.Null(Updates.SetupFile(new System.Text.Json.Nodes.JsonArray(assets![0]!.DeepClone())));
        Assert.Null(Updates.SetupFile(null));
    }

    [Fact]
    public void AKeyIsKeptInItsFileAndTakenOutWhenEmptied()
    {
        using var home = new Home();
        Keys.Write("openalex", "  abc123  ");
        Keys.Write("dataforsyningen", "token");
        Assert.Equal("abc123", Keys.Read("openalex"));
        Keys.Write("openalex", "");
        Assert.Equal("", Keys.Read("openalex"));
        Assert.Equal("token", Keys.Read("dataforsyningen"));
        Assert.DoesNotContain("openalex", File.ReadAllText(Keys.File));
    }

    [Fact]
    public void SpaceUsedCountsAFileHeldTwiceOnceAndFreesOnlyPointsNoProjectHolds()
    {
        using var home = new Home();
        var cache = Path.Combine(home.Folder, "cache");
        home.Set("DIGHOUSE_CACHE", cache);
        var held = home.File(@"cache\points\held.npz", new string('x', 1000));
        var loose = home.File(@"cache\points\loose.npz", new string('y', 500));
        home.File(@"cache\files\survey.laz", new string('z', 300));
        var project = Path.Combine(home.Folder, "project");
        Directory.CreateDirectory(Path.Combine(project, "data"));
        var linked = Path.Combine(project, "data", "points.npz");
        // A project's points are a second link to the cache's copy. Where the drive has no links (D: on Chris's PC),
        // the file is copied and the test says less.
        var links = OperatingSystem.IsWindows() ? CreateHardLink(linked, held, IntPtr.Zero) : link(held, linked) == 0;
        if (!links) File.Copy(held, linked);
        var use = DiskUse.Measure([project]);
        Assert.Equal(1000, use.Projects);
        Assert.Equal(300, use.Kept["files"]);
        if (links)
        {
            Assert.Equal(500, use.Loose);
            Assert.Equal([loose], use.LooseFiles);
            Assert.Equal(500, DiskUse.Free(use.LooseFiles.Append(held)));
            Assert.True(File.Exists(held));
        }
        Assert.False(File.Exists(loose) && links);
        Assert.Equal(300, DiskUse.Clear("files"));
        Assert.Equal(0, DiskUse.Clear("points"));
        Assert.True(Directory.Exists(Path.Combine(cache, "files")));
    }

    [Fact]
    public void SizesReadAsThePersonExpects()
    {
        Assert.Equal("Zero KB", DiskUse.Words(0));
        Assert.Equal("1.5 MB", DiskUse.Words(1_500_000).Replace(',', '.'));
        Assert.Equal("12 GB", DiskUse.Words(12_000_000_000));
    }

    [Fact]
    public void AProblemReportIsANewIssueWithTheDetailsAndNoPlace()
    {
        var link = ProblemReport.Link(["Dighouse 0.2.1 for Windows", ProblemReport.SystemLine(new Version(10, 0, 26200, 0)), "Stopped at 12.34567, -45.67891"]);
        Assert.StartsWith("https://github.com/chrissotraidis/dighouse/issues/new?title=&body=", link);
        var body = Uri.UnescapeDataString(link[(link.IndexOf("body=") + 5)..]);
        Assert.Contains("Dighouse 0.2.1 for Windows", body);
        Assert.Contains("Windows 10.0 (build 26200)", body);
        Assert.Contains("Stopped at [removed], [removed]", body);
        Assert.DoesNotContain("12.34567", body);
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern bool CreateHardLink(string link, string existing, IntPtr security);

    [System.Runtime.InteropServices.DllImport("libc", SetLastError = true)]
    static extern int link(string existing, string link);
}
