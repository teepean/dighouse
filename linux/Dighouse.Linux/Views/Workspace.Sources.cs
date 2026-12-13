using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
namespace Dighouse;

/// What was read for the project, and a web page inside the app that a person can open and hand to the agent.
public sealed class SourcesView : View
{
    static AppState App => Dighouse.App.State;
    bool handing, showUnrelated;
    string? handProblem;
    /// The page is laid out once and the web view made once: a redraw changes what is around it, and a new address
    /// is a new page in the same view. Making a web view again while a page was loading closed the app (Log, W5b).
    readonly Grid root = new();
    readonly Border bar = new(), list = new(), back = new();
    readonly Grid browser = new();
    NativeWebView? web;   // Linux: Avalonia's web view (WebKitGTK), browsing the open web as WebView2 does
    string? shown;

    public SourcesView()
    {
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var line = Pieces.Hairline();
        Grid.SetRow(line, 1);
        Grid.SetRow(list, 2);
        Grid.SetRow(browser, 2);
        root.Children.Add(bar);
        root.Children.Add(line);
        root.Children.Add(list);
        root.Children.Add(browser);
    }

    /// Save what the person can see, then ask the agent to read it and log it.
    async Task HandOver(string url)
    {
        if (App.Store.Current?.Path is not { } root || web is null) return;
        (handing, handProblem) = (true, null);
        Later();
        try
        {
            string? text = null;
            try
            {
                // WebView2 hands back JSON; WebKitGTK may hand back the text itself.
                var said = await web.InvokeScript("document.body ? document.body.innerText : ''");
                text = said is null ? null : Json.Parse(said)?.Str() ?? said;
            }
            catch (Exception e) when (e is InvalidOperationException or System.Text.Json.JsonException) { }
            if (text is null || text.Trim().Length <= 200)
            {
                handProblem = "This page shows almost no text yet. If it is asking you to sign in or prove you are human, do that first.";
                return;
            }
            var folder = System.IO.Path.Combine(root, "sources", "pages");
            var host = Uri.TryCreate(url, UriKind.Absolute, out var parsed) ? parsed.Host : "page";
            var name = $"page-{host.Replace('.', '-')}-{DateTimeOffset.Now.ToUnixTimeSeconds()}.txt";
            try
            {
                Directory.CreateDirectory(folder);
                await File.WriteAllTextAsync(System.IO.Path.Combine(folder, name), $"Address: {url}\n" + text.Replace("\r\n", "\n"));
            }
            catch (IOException e)
            {
                handProblem = e.Message;
                return;
            }
            App.Ask($"I opened {url} myself and saved the text I could see. Read it with read_source using the name {name}, "
                + "say what it shows about this project's finds, and log it with log_source on the records it bears on, "
                + "with its real title and status read. If it was logged before as could not open, logging it again under the same title replaces that entry.");
        }
        finally
        {
            handing = false;
            Later();
        }
    }

    static void Go(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0) return;
        App.BrowserUrl = trimmed.Contains("://") ? trimmed : trimmed.Contains('.') && !trimmed.Contains(' ') ? "https://" + trimmed : "https://duckduckgo.com/?q=" + Uri.EscapeDataString(trimmed);
    }

    protected override Control Build()
    {
        Watch(App, nameof(AppState.BrowserUrl));
        Watch(App.Store, nameof(ProjectStore.Candidates), nameof(ProjectStore.ProjectSources), nameof(ProjectStore.Current));
        var all = App.Store.AllSources;
        var url = App.BrowserUrl;
        var address = Pieces.Field("Open a web address, or search", 13);
        address.Text = url ?? "";
        address.BorderThickness = new Thickness(0);
        address.Background = Dighouse.Theme.Clear;
        address.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Go(address.Text); e.Handled = true; } };
        bar.Child = Ui.H(8, Glyph.Make("globe", 12 * Dighouse.Theme.Scale, color: Dighouse.Theme.Faint), address.Fill(),
            url is null ? null : new IconButton("arrow.up.forward.square", "Open in your browser", 26, action: () => Dighouse.App.OpenPage(url)),
            url is not null && handing ? new DigIndicator() : null,
            url is null ? null : new SecondaryButton("Give this page to the agent", action: () => _ = HandOver(url)) { IsEnabled = !handing }
                .Tip("Saves the text you can see into the project, so the agent can read a page that refused it, and log it on the records.")).Margin(12, 0).Size(height: 42);
        if (url is not null)
        {
            if (web is null)
            {
                if (!WebPage.WebKitPresent()) { handProblem = "Pages open here with WebKitGTK, which did not start. Open it in your browser instead."; App.BrowserUrl = null; return root; }
                web = new NativeWebView();
                web.EnvironmentRequested += (_, e) => WebPage.Offscreen(e);   // drawn under Back to the list, not over it
                // Back to the list comes before the page in the order Narrator reads, which stops at a web view.
                browser.Children.Add(back);
                browser.Children.Add(web);
                back.ZIndex = 1;
            }
            if (url != shown && Uri.TryCreate(url, UriKind.Absolute, out var page)) { shown = url; web.Source = page; }
            back.Child = Ui.H(10, new SecondaryButton("Back to the list", action: () => App.BrowserUrl = null),
                handProblem is null ? null : Ui.Box(Ui.Text(handProblem, 12, color: Dighouse.Theme.Amber, wrap: true), Dighouse.Theme.Bg, 8, new Thickness(10, 6, 10, 6))).Left().Bottom().Margin(12);
            (browser.IsVisible, list.IsVisible) = (true, false);
            return root;
        }
        (browser.IsVisible, list.IsVisible) = (false, true);
        Control body;
        if (all.Count == 0)
        {
            var flow = ToolGuide.Workflows.FirstOrDefault(w => w.Id == "prior");
            body = new EmptyPane("dig.sieve", "No sources yet",
                "Each source the agent logs appears here as read, could not open, or not relevant. You can also open a web address above and give the page to the agent.",
                flow is not null && App.State(flow).ready ? new PrimaryButton(flow.Title, action: () => App.Run(flow)) : null);
        }
        else
        {
            // What was read first, then what a person may open themselves; the off-topic ones fold away.
            var useful = all.Where(s => s.Status != "not_relevant").OrderBy(s => s.Status == "read" ? 0 : s.Status == "could_not_open" ? 1 : 2).ToList();
            var unrelated = all.Where(s => s.Status == "not_relevant").ToList();
            var parts = new List<Control?>
            {
                Ui.Text($"{all.Count} source{(all.Count == 1 ? "" : "s")} for this project", 18, Ui.Semibold),
                Ui.Text("Each source the agent logs appears here as read, could not open, or not relevant. Click one to open it. Publishers often refuse a program and let a person in, so the ones marked could not open are worth opening yourself.",
                        13, color: Dighouse.Theme.Dim, wrap: true),
                useful.Count > 0 ? List(useful) : null,
            };
            if (unrelated.Count > 0)
            {
                var words = Ui.Text($"{unrelated.Count} not relevant: about another place or topic", 12.5, color: Dighouse.Theme.Dim);
                parts.Add(new PlainButton(Ui.H(6, Glyph.Make(showUnrelated ? "chevron.down" : "chevron.right", 9 * Dighouse.Theme.Scale, medium: true, Dighouse.Theme.Dim), words),
                    () => { showUnrelated = !showUnrelated; Later(); }).Left().Named(words.Text));
                if (showUnrelated) parts.Add(List(unrelated));
            }
            body = Ui.Scroll(Ui.V(14, parts.ToArray()).Margin(24).MaxWidth(720));
        }
        list.Child = body;
        return root;
    }

    static Control List(List<Source> sources)
    {
        var rows = new List<Control?>();
        foreach (var (source, index) in sources.Select((s, i) => (s, i)))
        {
            if (index > 0) rows.Add(Pieces.Hairline());
            var color = source.Status == "read" ? Dighouse.Theme.Green : source.Status == "could_not_open" ? Dighouse.Theme.Amber : Dighouse.Theme.Faint;
            var dot = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5), Background = color, Margin = new Thickness(0, 6, 0, 0), VerticalAlignment = VerticalAlignment.Top };
            var words = Ui.V(2, Ui.Text(source.Title, 13, Ui.Medium, wrap: true), Ui.Text($"{source.StatusLabel} · {source.Finding}", 12, color: Dighouse.Theme.Dim, lines: 3)).Fill();
            var row = new RowButton(Ui.H(10, VerticalAlignment.Top, dot, words, source.Link.Length > 0 ? Glyph.Make("chevron.right", 10 * Dighouse.Theme.Scale, medium: true, Dighouse.Theme.Faint).Middle() : null),
                action: () => { if (source.Link.Length > 0) Go(source.Link); }) { Padding = new Thickness(10, 4, 10, 4), IsEnabled = source.Link.Length > 0 };
            rows.Add(row.Named(source.Title));
        }
        return Pieces.Panel(Ui.V(0, rows.ToArray()), 4, 12);
    }
}
