using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Dighouse.Linux.Controls;

/// A page of the app's own, drawn by WebKitGTK through Avalonia's web view: a map or a 3D view, from the files in Web/
/// beside the app, as the Windows app draws them with WebView2. The pages are the Windows app's, unchanged: they speak
/// to `window.chrome.webview`, which a small script put in front of each page provides here. The page never goes to
/// another page, and what it tells the app is read as data and nothing more.
public sealed class WebPage : Panel
{
    readonly NativeWebView? web;
    readonly List<string> waiting = [];
    bool ready;

    /// What the page said, as a JSON object. Anything else it sends is dropped.
    public event Action<JsonObject>? Heard;

    /// Why the page cannot be shown, or null when the web view started.
    public string? Problem { get; }

    /// Whether WebKitGTK can be loaded at all. Tests stand in a missing one.
    public static Func<bool> WebKitPresent = () =>
        System.Runtime.InteropServices.NativeLibrary.TryLoad("libwebkit2gtk-4.1.so.0", out _);

    public WebPage(string page)
    {
        string root;
        try
        {
            if (Environment.GetEnvironmentVariable("DIGHOUSE_NO_WEBVIEW") == "1" || !WebKitPresent()) throw new InvalidOperationException("no WebKitGTK");
            root = LocalPages.Start();
            web = new NativeWebView();
        }
        catch (Exception e) when (e is InvalidOperationException or DllNotFoundException or EntryPointNotFoundException
                                  or System.Net.HttpListenerException or System.Net.Sockets.SocketException)
        {
            // The rest of the app goes on without the page, and says why.
            web = null;
            Problem = "The map and 3D views need WebKitGTK, which did not start.";
            Children.Add(new TextBlock { Text = Problem, Margin = new(16), TextWrapping = Avalonia.Media.TextWrapping.Wrap });
            return;
        }
        web.NavigationStarted += (_, e) => { if (e.Request is { } uri && !uri.ToString().StartsWith(root)) e.Cancel = true; };
        web.WebMessageReceived += (_, e) => { if (Json.ParseObject(e.Body) is { } message) Heard?.Invoke(message); };
        web.NavigationCompleted += async (_, _) =>
        {
            ready = true;
            foreach (var json in waiting) await Deliver(json);
            waiting.Clear();
        };
        Children.Add(web);
        web.Source = new Uri(root + page);
    }

    /// Tell the page something, as JSON. Before the page has loaded, it waits.
    public void Send(JsonNode data)
    {
        var json = data.ToJsonString();
        if (ready) _ = Deliver(json); else waiting.Add(json);
    }

    Task Deliver(string json) => Dispatcher.UIThread.InvokeAsync(async () =>
    {
        if (web is not null) await web.InvokeScript($"window.__dighouseHear({json})");
    });
}

/// The app's own pages, served to its web view only: from 127.0.0.1, on a port the system picks, under a path no other
/// program can guess. Each HTML page gets the script that gives it `window.chrome.webview`, as WebView2 does.
static class LocalPages
{
    static string? root;
    static readonly object gate = new();

    const string Bridge = """
        <script>
        (() => {
          const heard = [];
          window.chrome = window.chrome || {};
          window.chrome.webview = {
            postMessage: m => window.invokeCSharpAction(typeof m === "string" ? m : JSON.stringify(m)),
            addEventListener: (kind, f) => { if (kind === "message") heard.push(f); },
          };
          window.__dighouseHear = data => heard.forEach(f => f({ data }));
        })();
        </script>
        """;

    public static string Start()
    {
        lock (gate)
        {
            if (root is not null) return root;
            var folder = Path.Combine(AppContext.BaseDirectory, "Web");
            var secret = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            var listener = new HttpListener();
            var prefix = $"http://127.0.0.1:{port}/{secret}/";
            listener.Prefixes.Add(prefix);
            listener.Start();
            _ = Task.Run(async () =>
            {
                while (listener.IsListening)
                {
                    var context = await listener.GetContextAsync();
                    _ = Task.Run(() => Answer(context, folder, secret));
                }
            });
            return root = prefix;
        }
    }

    static void Answer(HttpListenerContext context, string folder, string secret)
    {
        using var response = context.Response;
        var relative = Uri.UnescapeDataString(context.Request.Url!.AbsolutePath).TrimStart('/');
        relative = relative.StartsWith(secret + "/") ? relative[(secret.Length + 1)..] : "";
        var full = Path.GetFullPath(Path.Combine(folder, relative));
        if (relative.Length == 0 || !full.StartsWith(folder + Path.DirectorySeparatorChar) || !File.Exists(full))
        {
            response.StatusCode = 404;
            return;
        }
        var bytes = File.ReadAllBytes(full);
        if (full.EndsWith(".html"))
        {
            var html = Encoding.UTF8.GetString(bytes);
            var at = html.IndexOf("<head>", StringComparison.OrdinalIgnoreCase);
            html = at >= 0 ? html.Insert(at + 6, Bridge) : Bridge + html;
            bytes = Encoding.UTF8.GetBytes(html);
        }
        response.ContentType = Path.GetExtension(full) switch
        {
            ".html" => "text/html; charset=utf-8", ".js" or ".mjs" => "text/javascript", ".css" => "text/css",
            ".json" => "application/json", ".png" => "image/png", ".svg" => "image/svg+xml", _ => "application/octet-stream",
        };
        response.OutputStream.Write(bytes);
    }
}
