using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;

namespace Dighouse.Linux;

/// The app: Fluent's look for now, then the main window over the projects in Dighouse's folder.
public sealed class App : Application
{
    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow(new ProjectStore());
        base.OnFrameworkInitializationCompleted();
    }
}
