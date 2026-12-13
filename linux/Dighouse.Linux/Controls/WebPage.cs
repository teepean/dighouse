using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Dighouse;

/// A page of the app's own, drawn by WebKitGTK through Avalonia's web view: a map or a 3D view, from the files in Web/
/// beside the app, as the Windows app draws them with WebView2. The pages are the Windows app's, unchanged: they speak
/// to `window.chrome.webview`, which a small script put in front of each page provides here. It loads only its own page
/// (and what the page asks for, such as map tiles); it never goes to another page; a map's credit links open in the
/// person's browser; and what the page tells the app is read as data and nothing more.
public sealed class WebPage : Panel
{
    /// Credits on a map link to these, and open in the person's own browser.
    static readonly string[] Credits = ["openfreemap.org", "openstreetmap.org", "www.openstreetmap.org", "openmaptiles.org", "www.openmaptiles.org", "maplibre.org"];

    readonly NativeWebView? web;
    readonly Outbox outbox;

    /// What the page said, as a JSON object. Anything else it sends is dropped.
    public event Action<JsonObject>? Heard;

    /// Why the page cannot be shown, or null when the web view started.
    public string? Problem { get; }

    /// Whether WebKitGTK can be loaded at all. Tests stand in a missing one.
    public static Func<bool> WebKitPresent = () =>
        System.Runtime.InteropServices.NativeLibrary.TryLoad("libwebkit2gtk-4.1.so.0", out _);

    /// Whether the view may go to this address: its own page only, whatever follows the ? or #.
    public static bool Allowed(string root, string page, Uri uri) =>
        uri.GetLeftPart(UriPartial.Path).Equals(root + page, StringComparison.Ordinal);

    /// Whether a link is one of the map's credits, which open in the person's browser.
    public static bool Credit(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var link) && link.Scheme == "https" && Credits.Contains(link.Host);

    public WebPage(string page)
    {
        outbox = new Outbox(Deliver);
        string root;
        try
        {
            if (Environment.GetEnvironmentVariable("DIGHOUSE_NO_WEBVIEW") == "1" || !WebKitPresent()) throw new InvalidOperationException("no WebKitGTK");
            root = LocalPages.Start();
            web = new NativeWebView();
        }
        catch (Exception e) when (e is InvalidOperationException or DllNotFoundException or EntryPointNotFoundException
                                  or HttpListenerException or SocketException)
        {
            // The rest of the app goes on without the page, and says why.
            web = null;
            Problem = "The map and 3D views need WebKitGTK, which did not start.";
            Children.Add(new TextBlock { Text = Problem, Margin = new(16), TextWrapping = Avalonia.Media.TextWrapping.Wrap });
            return;
        }
        web.EnvironmentRequested += (_, e) => Offscreen(e);
        web.NavigationStarted += (_, e) => { if (e.Request is not { } uri || !Allowed(root, page, uri)) e.Cancel = true; };
        web.NewWindowRequested += (_, e) => e.Handled = true;   // credit links come through the bridge instead
        web.WebMessageReceived += (_, e) =>
        {
            if (Json.ParseObject(e.Body) is not { } message) return;
            // The bridge's own message: a link the person pressed. Only a map credit is opened.
            if (message.Str("kind") == "__open") { if (message.Str("url") is { } url && Credit(url)) App.OpenPage(url); return; }
            Heard?.Invoke(message);
        };
        web.NavigationCompleted += (_, _) => _ = outbox.Opened();
        Children.Add(web);
        web.Source = new Uri(root + page);
    }

    /// WebKitGTK draws its page into Avalonia's own picture instead of a window of its own over the app, so the app's
    /// controls and sheets over a page (a map's legend, Back to the list, Jump to) show above it, as over WebView2.
    public static void Offscreen(WebViewEnvironmentRequestedEventArgs e)
    {
        if (e is Avalonia.Platform.GtkWebViewEnvironmentRequestedEventArgs gtk) gtk.ExperimentalOffscreen = true;
    }

    /// Tell the page something, as JSON. Before the page has loaded, it waits, and messages arrive in the order sent.
    public void Send(JsonNode data) => outbox.Send(data.ToJsonString());

    Task Deliver(string json) => Dispatcher.UIThread.InvokeAsync(async () =>
    {
        if (web is null) return;
        try { await web.InvokeScript($"window.__dighouseHear({json})"); }
        catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException or TaskCanceledException) { App.Crashed(e); }
    });
}

/// Messages to a page, in the order they were sent. Before the page has loaded they wait; when it loads they are
/// delivered one at a time, and one sent meanwhile goes after them.
public sealed class Outbox(Func<string, Task> deliver)
{
    readonly Queue<string> waiting = [];
    bool open, sending;
    Task running = Task.CompletedTask;

    public void Send(string json)
    {
        waiting.Enqueue(json);
        if (open && !sending) running = Drain();
    }

    /// The page has loaded: deliver what waited, then whatever comes.
    public Task Opened()
    {
        open = true;
        return sending ? running : running = Drain();
    }

    /// Done when everything sent so far has been delivered.
    public Task Idle() => running;

    async Task Drain()
    {
        sending = true;
        try { while (waiting.TryDequeue(out var json)) await deliver(json); }
        finally { sending = false; }
    }
}

/// The app's own pages, served to its web view only: from 127.0.0.1, on a port the system picks, under a path no other
/// program can guess. Each HTML page gets the script that gives it `window.chrome.webview`, as WebView2 does, and
/// sends links to other sites to the app instead of following them. A server that stops is started again.
static class LocalPages
{
    static string? root;
    static HttpListener? listener;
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
          // A link to another site (a map's credits) is the app's to open, in the person's browser.
          document.addEventListener("click", e => {
            const a = e.target.closest && e.target.closest("a[href]");
            if (!a || a.href.startsWith(location.origin)) return;
            e.preventDefault();
            window.invokeCSharpAction(JSON.stringify({ kind: "__open", url: a.href }));
          }, true);
        })();
        </script>
        """;

    public static string Start()
    {
        lock (gate)
        {
            if (root is not null && listener is { IsListening: true }) return root;
            var folder = Path.Combine(AppContext.BaseDirectory, "Web");
            var secret = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
            // A port the system picks; if another program takes it before it is bound, another is picked.
            for (var attempt = 0; ; attempt++)
            {
                var probe = new TcpListener(IPAddress.Loopback, 0);
                probe.Start();
                var port = ((IPEndPoint)probe.LocalEndpoint).Port;
                probe.Stop();
                var next = new HttpListener();
                var prefix = $"http://127.0.0.1:{port}/{secret}/";
                next.Prefixes.Add(prefix);
                try { next.Start(); }
                catch (HttpListenerException) when (attempt < 4) { continue; }
                listener = next;
                root = prefix;
                break;
            }
            var serving = listener;
            _ = Task.Run(async () =>
            {
                while (serving.IsListening)
                {
                    HttpListenerContext context;
                    try { context = await serving.GetContextAsync(); }
                    catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException) { break; }
                    _ = Task.Run(() => Answer(context, folder, secret));
                }
            });
            return root;
        }
    }

    /// Stop serving (tests; and a server that failed is started again by the next Start).
    public static void Stop()
    {
        lock (gate)
        {
            try { listener?.Stop(); listener?.Close(); } catch (ObjectDisposedException) { }
            (listener, root) = (null, null);
        }
    }

    static void Answer(HttpListenerContext context, string folder, string secret)
    {
        using var response = context.Response;
        try
        {
            var relative = Uri.UnescapeDataString(context.Request.Url!.AbsolutePath).TrimStart('/');
            relative = relative.StartsWith(secret + "/") ? relative[(secret.Length + 1)..] : "";
            var full = Path.GetFullPath(Path.Combine(folder, relative));
            if (relative.Length == 0 || !full.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal) || !File.Exists(full))
            {
                response.StatusCode = 404;
                return;
            }
            var bytes = File.ReadAllBytes(full);
            if (full.EndsWith(".html", StringComparison.Ordinal))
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
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or HttpListenerException or ArgumentException)
        {
            // An answer that failed says so, rather than an empty page.
            try { response.StatusCode = 500; } catch (InvalidOperationException) { }
        }
    }
}
