namespace Dighouse.Tests;

/// Linux: the programs Dighouse starts are found as Linux names them, never as Windows .exe files.
public class LinuxPathsTests
{
    [Fact]
    public void GitIsFoundOnTheLinuxPath()
    {
        if (OperatingSystem.IsWindows() || Shell.OnPath("git") is null) return;
        Assert.EndsWith("/git", AppState.Git);
    }

    [Fact]
    public async Task ClaudeCodeIsFoundInLocalBin()
    {
        if (OperatingSystem.IsWindows()) return;
        using var home = new Home();
        var file = home.File(Path.Combine(".local", "bin", "claude"), "#!/bin/sh\necho '2.1.0 (Claude Code)'\n");
        File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        home.Set("DIGHOUSE_CLAUDE", null);
        home.Set("DIGHOUSE_ENGINE", "stand-in");
        home.Set("PATH", Path.Combine(home.Folder, "empty"));
        var setup = new Setup();
        await setup.Detect();
        Assert.Equal(file, setup.Claude);
        Assert.Equal("2.1.0 (Claude Code)", setup.ClaudeVersion);
    }
}
