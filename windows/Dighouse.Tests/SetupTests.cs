namespace Dighouse.Tests;

public class SetupTests
{
    [Fact]
    public async Task AClaudeOnlySetupIsRestored()
    {
        using var home = new Home();
        home.Set("DIGHOUSE_OWN_ENGINE", "1");
        home.Set("DIGHOUSE_ENGINE", "");
        home.Set("DIGHOUSE_CLAUDE", Repo.Python);
        home.Set("DIGHOUSE_TOOLS", Repo.Tools);
        await new Setup().Detect();
        var restored = new Setup();
        Assert.True(restored.Restore());
        Assert.Null(restored.Codex);
        Assert.Equal(Repo.Python, restored.Claude);
        Assert.True(restored.ToolsReady);
    }

    [Theory]
    [InlineData("codex-cli 0.172.0", "codex-cli 0.171.0-alpha.13.2", true)]
    [InlineData("codex-cli 0.167.0", "codex-cli 0.167.0-alpha.4", true)]    // a finished release is later than its alpha
    [InlineData("codex-cli 0.167.0-alpha.4", "codex-cli 0.167.0", false)]
    [InlineData("codex-cli 0.146.0", "codex-cli 0.167.0", false)]
    [InlineData("codex-cli 0.167.0", "codex-cli 0.167.0", false)]
    [InlineData("codex-cli 1.0", "", true)]
    public void TheNewerEngineWins(string a, string b, bool newer) => Assert.Equal(newer, Setup.Newer(a, b));

    [Fact]
    public async Task TheStandInEngineAndThisCheckoutsToolsAreFound()
    {
        using var home = new Home();
        home.Set("DIGHOUSE_ENGINE", Repo.StandIn);
        home.Set("DIGHOUSE_TOOLS_DIR", Repo.Root);
        var setup = new Setup();
        await setup.Detect();
        Assert.Equal(Repo.StandIn, setup.Codex);
        Assert.Equal(Repo.Root, setup.ToolsSource);
        Assert.Contains("lidar", setup.Skill);
        Assert.False(setup.ToolsReady);   // nothing is prepared in an empty home
        Assert.True(setup.Checked);
        // The next launch starts from what this one found.
        var next = new Setup();
        Assert.False(next.Restore());
        Assert.Equal(Repo.StandIn, next.Codex);
        Assert.EndsWith(OperatingSystem.IsWindows() ? @"tools-env\Scripts\dighouse-tools.exe" : "tools-env/bin/dighouse-tools", next.ToolsBinary);
    }

    [Fact]
    public async Task UvAndCodexInLocalBinAreFoundOnLinux()
    {
        if (OperatingSystem.IsWindows()) return;
        using var home = new Home();
        // Where installers put them, off the PATH the app was started with (a desktop launch has a short PATH).
        var bin = Path.Combine(home.Folder, ".local", "bin");
        Directory.CreateDirectory(bin);
        foreach (var (name, says) in new[] { ("uv", "uv 0.9.0"), ("codex", "codex-cli 0.99.0") })
        {
            var file = home.File(Path.Combine(".local", "bin", name), $"#!/bin/sh\necho '{says}'\n");
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        home.Set("DIGHOUSE_ENGINE", null);
        home.Set("PATH", Path.Combine(home.Folder, "empty"));
        var setup = new Setup();
        await setup.Detect();
        Assert.Equal(Path.Combine(bin, "uv"), setup.Uv);
        Assert.Equal(Path.Combine(bin, "codex"), setup.Codex);
        Assert.Equal("codex-cli 0.99.0", setup.CodexVersion);
    }
}
