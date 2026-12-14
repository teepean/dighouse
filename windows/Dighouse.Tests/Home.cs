using System.Runtime.CompilerServices;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Dighouse.Tests;

/// An empty home folder for one test: Dighouse's own folder, the projects folder and ~/.codex all sit inside it, and
/// the settings start empty. The real ones are never touched.
public sealed class Home : IDisposable
{
    public string Folder { get; } = Directory.CreateTempSubdirectory("dighouse-test-").FullName;
    readonly Dictionary<string, string?> before = [];

    public Home(params string[] arguments)
    {
        Set("DIGHOUSE_HOME", Folder);
        foreach (var cloud in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" }) Set(cloud, null);
        Settings.Shared = new Settings(Path.Combine(Paths.Support, "settings.json"), arguments);
    }

    public void Set(string name, string? value)
    {
        before.TryAdd(name, Environment.GetEnvironmentVariable(name));
        Environment.SetEnvironmentVariable(name, value);
    }

    public string File(string relative, string text)
    {
        // Tests name files the Windows way; on Linux a backslash would be part of the name.
        var path = Path.Combine(Folder, relative.Replace('\\', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, text);
        return path;
    }

    public void Dispose()
    {
        foreach (var (name, value) in before) Environment.SetEnvironmentVariable(name, value);
        // Left for the system to clear: a test's folder is never deleted by hand.
    }
}

/// Where things are in this checkout.
public static class Repo
{
    public static string Root { get; } = Find();

    static string Find([CallerFilePath] string here = "")
    {
        var dir = Path.GetDirectoryName(here)!;
        while (!System.IO.File.Exists(Path.Combine(dir, "pyproject.toml"))) dir = Path.GetDirectoryName(dir) ?? throw new DirectoryNotFoundException("the repository");
        return dir;
    }

    /// A file both apps' tests read (tests/fixtures/shared).
    public static string Shared(params string[] parts) => Path.Combine([Root, "tests", "fixtures", "shared", .. parts]);

    /// The Python the tools were prepared with (uv sync), else whichever is on the PATH.
    public static string Python => Shell.Existing([Environment.GetEnvironmentVariable("DIGHOUSE_TEST_PYTHON"),
        Path.Combine(Root, ".venv", "Scripts", "python.exe"), Path.Combine(Root, ".venv", "bin", "python")]) ?? Shell.OnPath("python") ?? Shell.OnPath("python3") ?? "python";

    /// The tool server of this checkout, as uv sync leaves it.
    public static string Tools => Shell.Existing([Path.Combine(Root, ".venv", "Scripts", "dighouse-tools.exe"), Path.Combine(Root, ".venv", "bin", "dighouse-tools")])
        ?? throw new FileNotFoundException("The tool server is not prepared. Run: uv sync");

    /// The stand-in engine, as a command (scripts/fake_engine.py).
    public static string StandIn => $"\"{Python}\" \"{Path.Combine(Root, "scripts", "fake_engine.py")}\"";
}
