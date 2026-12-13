using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;

namespace Dighouse.Linux.Tests;

public class SpikeTests
{
    /// A copy of the project both apps' tests share (tests/fixtures/shared/project), in an empty home.
    static string SharedProject(string home)
    {
        var from = Path.Combine(Repo.Root, "tests", "fixtures", "shared", "project");
        var to = Path.Combine(home, "Dighouse", "shared");
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        return to;
    }

    [AvaloniaFact]
    public void MainWindowListsTheProjectsInTheHome()
    {
        using var home = new TestHome();
        var store = new ProjectStore(watch: false);
        store.Register(SharedProject(home.Folder));
        var window = new MainWindow(store);
        window.Show();
        var names = window.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Shared fixture", names);
    }

    [AvaloniaFact]
    public void AMissingWebKitIsSaidNotCrashedOn()
    {
        using var home = new TestHome();
        var before = Controls.WebPage.WebKitPresent;
        Controls.WebPage.WebKitPresent = () => false;   // as on a system without libwebkit2gtk-4.1
        try
        {
            var page = new Controls.WebPage("relief3d.html");
            new Window { Content = page }.Show();
            Assert.Equal("The map and 3D views need WebKitGTK, which did not start.", page.Problem);
        }
        finally { Controls.WebPage.WebKitPresent = before; }
    }

    [AvaloniaFact]
    public void AWebViewThatCannotStartSaysSo()
    {
        using var home = new TestHome();
        home.Set("DIGHOUSE_NO_WEBVIEW", "1");
        var page = new Controls.WebPage("relief3d.html");
        var window = new Window { Content = page };
        window.Show();
        Assert.Equal("The map and 3D views need WebKitGTK, which did not start.", page.Problem);
        Assert.Contains(page.Problem, page.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text));
    }
}

public class StartTests
{
    [Fact]
    public void WebKitsGpuBufferRendererIsOffUnlessThePersonSaysOtherwise()
    {
        using var home = new TestHome();
        home.Set("WEBKIT_DISABLE_DMABUF_RENDERER", null);
        unsetenv("WEBKIT_DISABLE_DMABUF_RENDERER");
        Program.PrepareEnvironment();
        // WebKit is native code: it reads the process's own environment, which .NET's copy does not change.
        Assert.Equal("1", System.Runtime.InteropServices.Marshal.PtrToStringUTF8(getenv("WEBKIT_DISABLE_DMABUF_RENDERER")));
        setenv("WEBKIT_DISABLE_DMABUF_RENDERER", "0", 1);
        home.Set("WEBKIT_DISABLE_DMABUF_RENDERER", "0");
        Program.PrepareEnvironment();
        Assert.Equal("0", System.Runtime.InteropServices.Marshal.PtrToStringUTF8(getenv("WEBKIT_DISABLE_DMABUF_RENDERER")));
        unsetenv("WEBKIT_DISABLE_DMABUF_RENDERER");
    }

    [System.Runtime.InteropServices.DllImport("libc")] static extern IntPtr getenv(string name);
    [System.Runtime.InteropServices.DllImport("libc")] static extern int setenv(string name, string value, int overwrite);
    [System.Runtime.InteropServices.DllImport("libc")] static extern int unsetenv(string name);
}
