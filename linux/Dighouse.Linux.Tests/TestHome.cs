using System.Runtime.CompilerServices;

namespace Dighouse.Linux.Tests;

/// An empty home for one test, as the Windows tests' Home: Dighouse's folders and settings sit inside it.
public sealed class TestHome : IDisposable
{
    public string Folder { get; } = Directory.CreateTempSubdirectory("dighouse-linux-test-").FullName;
    readonly Dictionary<string, string?> before = [];

    public TestHome()
    {
        Set("DIGHOUSE_HOME", Folder);
        Settings.Shared = new Settings(Path.Combine(Paths.Support, "settings.json"), []);
    }

    public void Set(string name, string? value)
    {
        before.TryAdd(name, Environment.GetEnvironmentVariable(name));
        Environment.SetEnvironmentVariable(name, value);
    }

    public void Dispose()
    {
        foreach (var (name, value) in before) Environment.SetEnvironmentVariable(name, value);
    }
}

public static class Repo
{
    public static string Root { get; } = Find();

    static string Find([CallerFilePath] string here = "")
    {
        var dir = Path.GetDirectoryName(here)!;
        while (!File.Exists(Path.Combine(dir, "pyproject.toml"))) dir = Path.GetDirectoryName(dir) ?? throw new DirectoryNotFoundException("the repository");
        return dir;
    }
}
