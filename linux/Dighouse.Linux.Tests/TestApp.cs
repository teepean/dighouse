global using Xunit;
using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(Dighouse.Linux.Tests.TestApp))]
// The tests change process-wide state (DIGHOUSE_HOME, Settings.Shared, the environment), as the Windows tests do.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Dighouse.Linux.Tests;

/// The app, drawn without a screen, for tests.
public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
}
