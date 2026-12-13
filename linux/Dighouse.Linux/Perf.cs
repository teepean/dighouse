using System.Globalization;

namespace Dighouse;

/// Measuring how quickly the app answers (Perf.swift on the Mac, Perf.cs on Windows). Off unless Settings has "measure".
/// Everything goes to perf.log in Dighouse's own folder. The Windows app's stall watcher comes with the main window.
public static class Perf
{
    public static bool On => Settings.Shared.Bool("measure");
    static string File => Path.Combine(Paths.Support, "perf.log");
    /// What the app is doing, named in the stall lines.
    public static volatile string Label = "idle";
    static readonly object writing = new();

    public static void Log(string line)
    {
        if (!On) return;
        lock (writing)
            try { System.IO.File.AppendAllText(File, $"{DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)} {line}\n"); }
            catch (IOException) { }
    }
}
