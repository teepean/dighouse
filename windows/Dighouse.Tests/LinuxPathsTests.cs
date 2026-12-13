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

    [Fact]
    public void TheCacheIsTheToolsCacheOnLinux()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var home = new Home();
        home.Set("XDG_CACHE_HOME", null);
        Assert.Equal(Path.Combine(home.Folder, ".cache", "dighouse"), Paths.Cache);   // the tools' system.cache_dir()
        home.Set("DIGHOUSE_HOME", null);
        home.Set("XDG_CACHE_HOME", "/x/c");
        Assert.Equal("/x/c/dighouse", Paths.Cache);
    }

    [Fact]
    public async Task InstallingTheEngineOnLinuxSaysItCannotYet()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var home = new Home();
        var setup = new Setup();
        await setup.InstallEngine();
        Assert.Equal("Dighouse cannot install Codex on Linux yet. Install it yourself (npm i -g @openai/codex), then check again.", setup.EngineProblem);
        await setup.InstallUv();
        Assert.Equal("Dighouse cannot install uv on Linux yet. Install it with your package manager or from https://docs.astral.sh/uv/, then check again.", setup.UvProblem);
        Assert.False(Directory.Exists(Path.Combine(Paths.Support, "bin.new")));
        Assert.False(setup.EngineBusy || setup.UvBusy);
    }

    [Fact]
    public void AnOlderCLibraryWithoutStatFallsBack()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var home = new Home();
        var file = home.File("a.txt", "x");
        var (stat, statx) = (Native.Stat, Native.Statx);
        Native.Stat = (_, _) => throw new EntryPointNotFoundException("stat");     // glibc before 2.33
        Native.Statx = (_, _, _, _, _) => throw new EntryPointNotFoundException("statx");   // glibc before 2.28
        try
        {
            Assert.Equal(1, DiskUse.Measure([home.Folder]).Projects);
            var store = new ProjectStore(watch: false);
            store.AdoptNew();   // reads birth times: falls back to .NET's, does not throw
        }
        finally { (Native.Stat, Native.Statx) = (stat, statx); }
    }

    [Fact]
    public void TheArmCheckIsWindowsOnly()
    {
        // Asked when the tools are prepared: on Linux it is not a question for Windows (kernel32), and must not throw.
        if (!OperatingSystem.IsLinux()) return;
        Assert.False(Setup.OnArm);
    }
}
