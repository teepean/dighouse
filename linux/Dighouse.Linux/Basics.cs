using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Dighouse;

/// What a downloaded app needs on its first day, in the window: staying awake while it works, saying when work is done,
/// the line that says a newer version is out, and a way to report a problem (Basics.swift on the Mac, Basics.cs on Windows).
public static class Basics
{
    /// A new GitHub issue in the person's browser, filled in with what helps and nothing private. They read it and send it.
    public static void ReportProblem(AppState app)
    {
        var details = new List<string>
        {
            $"Dighouse {Updates.Current} for Linux",
            ProblemReport.SystemLine(Environment.OSVersion.Version),
            $"Engine: Codex {(app.Setup.CodexVersion.Length == 0 ? "not found" : app.Setup.CodexVersion)}",
            $"Search model: {app.ModelName}",
            $"Second opinions: {app.SecondOpinionModels.FirstOrDefault() ?? "none"}",
        };
        if (app.Engine.Problem is { } problem) details.Add($"The engine says: {problem}");
        App.OpenPage(ProblemReport.Link(details));
    }
}

/// Keeps the computer from sleeping while a search, a timed session or second opinions run, as Windows does. Linux:
/// systemd-inhibit holds an "idle and sleep" lock for as long as its program runs; the screen may still sleep.
public static class Awake
{
    /// Starts a hold and returns how to let it go. Tests stand in for it.
    public static Func<string[], Action?> Hold = args =>
    {
        try
        {
            // The held program reads a pipe from the app: when the app ends, however it ends, the pipe closes, the
            // program ends, and the hold goes with it.
            var held = Process.Start(new ProcessStartInfo("systemd-inhibit", args) { UseShellExecute = false, RedirectStandardInput = true });
            return held is null ? null : () =>
            {
                try { held.StandardInput.Close(); if (!held.WaitForExit(2000)) held.Kill(); } catch (InvalidOperationException) { }
                held.Dispose();
            };
        }
        catch (System.ComponentModel.Win32Exception) { return null; }   // no systemd: nothing is held
    };

    static Action? release;
    public static bool Holding { get; private set; }

    public static void Set(bool working)
    {
        if (working == Holding) return;
        if (working)
        {
            release = Hold(["--what=idle:sleep", "--who=Dighouse", "--why=A search or second opinions are running", "cat"]);
            Holding = release is not null;
        }
        else
        {
            release?.Invoke();
            (release, Holding) = (null, false);
        }
        Perf.Log($"awake {(Holding ? "held" : "let go")}");
    }
}

/// The desktop's own notifications, for Notify.Say in the core: one when work a person waits for is done, and only when
/// Dighouse is not in front. Linux: notify-send, which every desktop's notification service answers.
public static class Notifications
{
    /// Runs notify-send. Tests stand in for it.
    public static Action<string[]> Run = args =>
    {
        try { Process.Start(new ProcessStartInfo("notify-send", args) { UseShellExecute = false })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { }
    };

    public static void Start() => Notify.Say = (title, body) => Dispatcher.UIThread.Post(() => Show(title, body, App.InFront));

    public static void Show(string title, string body, bool inFront)
    {
        Perf.Log($"notice: {title}{(inFront ? " (not shown: Dighouse is in front)" : "")}");
        if (inFront) return;
        Run(["--app-name=Dighouse", title, body]);
    }
}

/// The quiet line that says a newer version is out, on Home and in Settings.
public static class UpdateLine
{
    public static Control? Make()
    {
        if (Updates.Shared.Newer is not { } newer) return null;
        return Ui.H(8, Glyph.Make("arrow.down.circle", 12.5 * Theme.Scale, color: Theme.Tan),
            Ui.Text($"Dighouse {newer.version.TrimStart('v', 'V')} is out. You have {Updates.Current}.", 12.5, color: Theme.Dim),
            new PlainButton("What is new", 12.5, Theme.Tan, () => App.OpenPage(newer.page)).Named("What is new"),
            Updates.Shared.DownloadFolder is { } folder ? new PlainButton("Open download folder", 12.5, Theme.Tan, () => App.Reveal(folder)) :
            newer.file is not null ? new PlainButton("Update now", 12.5, Theme.Tan, () => _ = Updates.Shared.Download()) { IsEnabled = !Updates.Shared.Downloading }.Named("Update now") : null);
    }
}

/// The desktop's Trash, where a removed project goes (the Recycle Bin on Windows, the Trash on the Mac). Linux:
/// "gio trash", which follows the freedesktop trash rules every file manager reads.
public static class Trash
{
    /// Runs gio with these arguments and gives its exit code. Tests stand in for it.
    public static Func<string[], int> Run = args =>
    {
        try
        {
            using var gio = Process.Start(new ProcessStartInfo("gio", args) { UseShellExecute = false, RedirectStandardError = true });
            if (gio is null) return -1;
            gio.WaitForExit();
            return gio.ExitCode;
        }
        catch (System.ComponentModel.Win32Exception) { return -1; }
    };

    /// Move a file or folder to the Trash. False when it could not be moved.
    public static bool Move(string path) => Run(["trash", path]) == 0;
}
