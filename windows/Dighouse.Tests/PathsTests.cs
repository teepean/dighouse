namespace Dighouse.Tests;

public class PathsTests
{
    const string Config = """
        model = "anthropic/claude-opus"
        model_reasoning_effort = "high"
        notify = [ "C:\\Program Files\\x.exe", "turn-ended" ]
        model_catalog_json = "opencodex-catalog.json"
        openai_base_url = "http://127.0.0.1:10100/v1"

        [model_providers.router]
        base_url = "http://127.0.0.1:10100/v1"

        [mcp_servers.other]
        command = "other.exe"

        [plugins."documents@openai"]
        enabled = true

        [windows]
        sandbox = "elevated"

        [projects.'c:\users\a person\work']
        trust_level = "trusted"
        """;

    [Fact]
    public void OnlySafePluginSettingsReachTheIsolatedEngine()
    {
        var written = Paths.EngineConfig(Config);
        Assert.Contains("[plugins.\"documents@openai\"]", written);
        Assert.Contains("model_reasoning_effort", written);
        foreach (var gone in new[] { "model_provider", "model_catalog", "10100", "base_url", "notify", "mcp_servers", "[windows]", "[projects" })
            Assert.DoesNotContain(gone, written);
    }

    [Fact]
    public void LegacyCopiedSignInIsRemovedAndNeitherAccountOverwritesTheOther()
    {
        using var home = new Home();
        var theirs = home.File(@".codex\auth.json", "desktop");
        var ours = Path.Combine(Paths.CodexHome, "auth.json");
        File.WriteAllText(ours, "legacy");
        Paths.PrepareCodexHome();
        Assert.False(File.Exists(ours));
        File.WriteAllText(ours, "independent");
        Paths.PrepareCodexHome();
        Assert.Equal("desktop", File.ReadAllText(theirs));
        Assert.Equal("independent", File.ReadAllText(ours));
    }

    [Fact]
    public void NothingIsMadeWhereThePersonHasNotSignedIn()
    {
        using var home = new Home();
        Paths.PrepareCodexHome();
        Assert.False(File.Exists(Path.Combine(Paths.CodexHome, "auth.json")));
        Assert.False(Directory.Exists(Path.Combine(home.Folder, ".codex")));
    }

    [Fact]
    public void DighousesFoldersAreInsideTheHomeItIsGiven()
    {
        using var home = new Home();
        Assert.Equal(Path.Combine(home.Folder, "Dighouse"), Paths.ProjectsHome);
        Assert.Equal(Path.Combine(home.Folder, "GitHub"), Paths.GithubHome);
        Assert.Equal("There is no GitHub folder in your home folder.", Paths.GithubProblem);
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(Path.Combine(home.Folder, "AppData", "Local", "Dighouse"), Paths.Support);
            Assert.Equal(@"~\Dighouse\hill", Paths.Short(Path.Combine(home.Folder, "Dighouse", "hill")));
            Assert.Equal(@"D:\elsewhere", Paths.Short(@"D:\elsewhere"));
        }
        else
        {
            // Linux: the XDG data folder, as the tools use (system.support_dir), inside the home it is given.
            Assert.Equal(Path.Combine(home.Folder, ".local", "share", "dighouse"), Paths.Support);
            Assert.Equal("~/Dighouse/hill", Paths.Short(Path.Combine(home.Folder, "Dighouse", "hill")));
            Assert.Equal("/elsewhere", Paths.Short("/elsewhere"));
        }
    }

    [Fact]
    public void ProjectsStayOutOfOneDrive()
    {
        using var home = new Home();
        var cloud = Path.Combine(home.Folder, "OneDrive");
        home.Set("OneDrive", cloud);
        Assert.True(Paths.InCloud(Path.Combine(cloud, "Documents", "Dighouse")));
        Assert.True(Paths.InCloud(cloud));
        Assert.False(Paths.InCloud(cloud + "-not"));
        Assert.False(Paths.InCloud(Path.Combine(home.Folder, "Dighouse")));
        // A projects folder chosen inside OneDrive is not used.
        Settings.Shared.Set("projectsHome", Path.Combine(cloud, "Documents", "Dighouse"));
        Assert.Equal(Path.Combine(home.Folder, "Dighouse"), Paths.ProjectsHome);
        Settings.Shared.Set("projectsHome", @"D:\Digs");
        Assert.Equal(@"D:\Digs", Paths.ProjectsHome);
        Settings.Shared.Set("githubHome", Path.Combine(cloud, "GitHub"));
        Assert.Equal("Your GitHub folder is kept in OneDrive, where files go offline, so projects can't go there.", Paths.GithubProblem);
    }
}
