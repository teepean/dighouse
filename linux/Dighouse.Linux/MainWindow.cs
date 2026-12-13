using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Layout;
using Dighouse.Linux.Controls;

namespace Dighouse.Linux;

/// The spike's window: the projects in Dighouse's folder, read through Dighouse.Core, and the 3D page in a web view.
public sealed class MainWindow : Window
{
    public MainWindow(ProjectStore store)
    {
        Title = "Dighouse";
        Width = 1100;
        Height = 720;
        var list = new StackPanel { Spacing = 6, Margin = new(16) };
        list.Children.Add(new TextBlock { Text = "Projects", FontSize = 18, FontWeight = Avalonia.Media.FontWeight.SemiBold });
        foreach (var p in store.Projects) list.Children.Add(new TextBlock { Text = p.Name });
        var turn = new Button { Content = "Turn it in 3D", Margin = new(0, 12, 0, 0) };
        var map = new Button { Content = "New project map" };
        list.Children.Add(turn);
        list.Children.Add(map);
        var heard = new TextBlock { Text = "", TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        list.Children.Add(heard);
        var side = new ScrollViewer { Content = list, Width = 300 };
        var body = new DockPanel();
        DockPanel.SetDock(side, Dock.Left);
        body.Children.Add(side);
        var stage = new Border();
        body.Children.Add(stage);
        Content = body;
        turn.Click += (_, _) =>
        {
            var page = new WebPage("relief3d.html");
            page.Heard += m => heard.Text = "The page said: " + m.ToJsonString();
            stage.Child = page;
            page.Send(Bump());
            page.Send(new JsonObject { ["kind"] = "draw", ["exaggerate"] = 2, ["light"] = 315 });
        };
        map.Click += (_, _) =>
        {
            var page = new WebPage("newproject.html");
            // The round trip: the page says it is ready, the app moves the map, the page says where the camera is.
            page.Heard += m =>
            {
                heard.Text = "The page said: " + m.ToJsonString();
                if (m["kind"]?.GetValue<string>() == "ready")
                    page.Send(new JsonObject { ["kind"] = "go", ["lon"] = 22.27, ["lat"] = 60.45, ["span"] = 1.0, ["now"] = true });
            };
            stage.Child = page;
        };
        // Spike only: DIGHOUSE_SPIKE=3d or =map opens that page at start, for a look without clicking.
        Opened += (_, _) =>
        {
            var spike = Environment.GetEnvironmentVariable("DIGHOUSE_SPIKE");
            var click = spike switch { "3d" => turn, "map" => map, _ => null };
            click?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        };
    }

    /// A made-up mound on a gentle slope, 120 m across: something to draw until a real find's ground is wired in.
    static JsonObject Bump()
    {
        const int n = 121;
        var z = new JsonArray();
        for (var j = 0; j < n; j++)
            for (var i = 0; i < n; i++)
            {
                double x = i - 60, y = j - 60, r = Math.Sqrt(x * x + y * y);
                z.Add(0.02 * j + (r < 12 ? 2.0 * Math.Cos(r / 12 * Math.PI / 2) : 0));
            }
        return new JsonObject
        {
            ["kind"] = "surface", ["width"] = 120, ["depth"] = 120, ["nx"] = n, ["ny"] = n,
            ["find"] = new JsonArray(60, 60), ["z"] = z, ["background"] = "#1E1E1E",
        };
    }
}
