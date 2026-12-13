using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;

namespace Dighouse;

/// The app: Fluent's look for now, then the main window over the projects in Dighouse's folder.
public sealed class App : Application
{
    /// The main window, once there is one.
    public static Avalonia.Controls.Window? Window { get; private set; }

    /// Open a web page in the person's own browser.
    public static void OpenPage(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("xdg-open", [url]) { UseShellExecute = false })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { }
    }

    /// Where a crash is noted (crash.log in Dighouse's own folder), as on Windows.
    public static void Crashed(Exception? e)
    {
        try { File.AppendAllText(Path.Combine(Paths.Support, "crash.log"), $"{DateTime.Now:O} {e}\n"); } catch (IOException) { }
    }

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        // Menus and popovers draw their own surface (Menus.Popover): the presenter around them is plain.
        Styles.Add(new Avalonia.Styling.Style(x => Avalonia.Styling.Selectors.Class(Avalonia.Styling.Selectors.OfType(x, typeof(Avalonia.Controls.FlyoutPresenter)), "dighouse"))
        {
            Setters =
            {
                new Avalonia.Styling.Setter(Avalonia.Controls.Primitives.TemplatedControl.BackgroundProperty, Avalonia.Media.Brushes.Transparent),
                new Avalonia.Styling.Setter(Avalonia.Controls.Primitives.TemplatedControl.BorderThicknessProperty, new Avalonia.Thickness(0)),
                new Avalonia.Styling.Setter(Avalonia.Controls.Primitives.TemplatedControl.PaddingProperty, new Avalonia.Thickness(0)),
                new Avalonia.Styling.Setter(Avalonia.Layout.Layoutable.MinWidthProperty, 0.0),
                new Avalonia.Styling.Setter(Avalonia.Layout.Layoutable.MaxWidthProperty, 760.0),
            },
        });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = Window = new MainWindow(new ProjectStore());
        base.OnFrameworkInitializationCompleted();
    }
}
