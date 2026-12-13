using Avalonia;

namespace Dighouse.Linux;

/// Where the app starts.
public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        PrepareEnvironment();
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// Before anything starts. WebKitGTK's GPU-buffer renderer draws nothing on some drivers (an NVIDIA card here: "Failed
    /// to create GBM buffer"), so it is off unless the person has set it themselves.
    public static void PrepareEnvironment()
    {
        // WebKit is native code and reads the process's own environment, which .NET's SetEnvironmentVariable leaves as it
        // was on Linux: so libc's setenv, which keeps a value the person set (overwrite 0).
        setenv("WEBKIT_DISABLE_DMABUF_RENDERER", "1", 0);
        if (Environment.GetEnvironmentVariable("WEBKIT_DISABLE_DMABUF_RENDERER") is null)
            Environment.SetEnvironmentVariable("WEBKIT_DISABLE_DMABUF_RENDERER", "1");
    }

    [System.Runtime.InteropServices.DllImport("libc", CharSet = System.Runtime.InteropServices.CharSet.Ansi)]
    static extern int setenv(string name, string value, int overwrite);

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
