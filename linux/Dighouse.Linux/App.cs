using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;

namespace Dighouse;

/// The app: Fluent's look for now, then the main window over the projects in Dighouse's folder.
public sealed class App : Application
{
    /// The main window, once there is one.
    public static Avalonia.Controls.Window? Window { get; private set; }

    /// Where a crash is noted (crash.log in Dighouse's own folder), as on Windows.
    public static void Crashed(Exception? e)
    {
        try { File.AppendAllText(Path.Combine(Paths.Support, "crash.log"), $"{DateTime.Now:O} {e}\n"); } catch (IOException) { }
    }

    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = Window = new MainWindow(new ProjectStore());
        base.OnFrameworkInitializationCompleted();
    }
}
