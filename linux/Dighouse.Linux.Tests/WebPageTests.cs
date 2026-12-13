using System.Net;

namespace Dighouse.Linux.Tests;

/// The fixes from plan 1's review: only its own page loads, messages keep their order, credit links open in the
/// browser, and a page server that stops is started again.
public class WebPageTests
{
    const string Root = "http://127.0.0.1:4100/abc/";

    [Fact]
    public void OnlyItsOwnPageLoads()
    {
        Assert.True(WebPage.Allowed(Root, "relief3d.html", new Uri(Root + "relief3d.html")));
        Assert.True(WebPage.Allowed(Root, "relief3d.html", new Uri(Root + "relief3d.html?x=1#top")));
        Assert.False(WebPage.Allowed(Root, "relief3d.html", new Uri(Root + "newproject.html")));     // another of its own pages
        Assert.False(WebPage.Allowed(Root, "relief3d.html", new Uri("http://127.0.0.1:4100/ABC/relief3d.html")));   // ordinal
        Assert.False(WebPage.Allowed(Root, "relief3d.html", new Uri("https://example.org/relief3d.html")));
    }

    [Fact]
    public void CreditLinksAreTheMapsOwn()
    {
        Assert.True(WebPage.Credit("https://www.openstreetmap.org/copyright"));
        Assert.True(WebPage.Credit("https://openfreemap.org/"));
        Assert.False(WebPage.Credit("http://www.openstreetmap.org/copyright"));   // https only
        Assert.False(WebPage.Credit("https://evil.example/openstreetmap.org"));
        Assert.False(WebPage.Credit("file:///etc/passwd"));
    }

    [Fact]
    public async Task MessagesKeepTheirOrderAcrossLoading()
    {
        var delivered = new List<string>();
        Outbox? box = null;
        box = new Outbox(async json =>
        {
            delivered.Add(json);
            if (json == "1") box!.Send("3");   // sent while the queue is being delivered
            await Task.Yield();
        });
        box.Send("1");
        box.Send("2");
        Assert.Empty(delivered);              // nothing before the page has loaded
        await box.Opened();
        box.Send("4");
        await box.Idle();
        Assert.Equal(["1", "2", "3", "4"], delivered);
    }

    [Fact]
    public async Task APageServerThatStopsIsStartedAgain()
    {
        using var web = new HttpClient();
        var first = LocalPages.Start();
        var page = await web.GetAsync(first + "relief3d.html");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("window.chrome.webview", await page.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await web.GetAsync(first + "../Themes/Theme.xaml")).StatusCode);
        LocalPages.Stop();
        var second = LocalPages.Start();
        Assert.Equal(HttpStatusCode.OK, (await web.GetAsync(second + "relief3d.html")).StatusCode);
    }
}
