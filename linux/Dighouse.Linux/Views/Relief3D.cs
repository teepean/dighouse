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
using System.Text.Json.Nodes;

namespace Dighouse;

/// A find's ground in 3D: the 120 m square find_views saves as a grid of heights, lit from one side, with a person
/// 1.70 m tall standing at the find for scale. Drag to turn it, scroll to come closer. Drawn by three.js in WebView2
/// (Web/relief3d.js), where the Mac uses SceneKit.
public sealed class Relief3D : View
{
    static AppState App => Dighouse.App.State;
    readonly string title;
    readonly Surface? surface;
    readonly WebPage web = new("relief3d.html");
    readonly Grid frame = new() { Height = 440, ClipToBounds = true };
    /// Laid out once, so the 3D view is made once; the switch and the words under it change in place.
    Control? root;
    readonly Border controls = new(), legend = new();
    Slider? slider;
    double exaggerate = 2, light = 315;
    bool sent;

    public Relief3D(string title, string path)
    {
        this.title = title;
        surface = Surface.Load(path);
        frame.Children.Add(web);
    }

    void Send()
    {
        if (surface is not { } s) return;
        if (!sent)
        {
            sent = true;
            var c = Dighouse.Theme.Named("bg");
            web.Send(new JsonObject
            {
                ["kind"] = "surface", ["width"] = s.Width, ["depth"] = s.Depth, ["nx"] = s.Nx, ["ny"] = s.Ny,
                ["find"] = new JsonArray(s.FindX, s.FindY), ["z"] = new JsonArray([.. s.Z.Select(z => (JsonNode)z)]), ["background"] = $"#{c.R:X2}{c.G:X2}{c.B:X2}",
            });
        }
        web.Send(new JsonObject { ["kind"] = "draw", ["exaggerate"] = exaggerate, ["light"] = light });
    }

    static Control Legend(string icon, string text) => Ui.H(8, VerticalAlignment.Top, Glyph.Make(icon, 11 * Dighouse.Theme.Scale, color: Dighouse.Theme.Tan).Size(width: 18).Margin(0, 2, 0, 0),
        Ui.Text(text, 12.5, color: Dighouse.Theme.Dim, wrap: true).Fill());

    protected override Control Build()
    {
        if (root is not null) { Refresh(); return root; }
        var head = Ui.H(12, VerticalAlignment.Top,
            Ui.V(4, Ui.Text(title, 16, Ui.Semibold, wrap: true),
                Ui.Text("The bare ground around the find, as a model you can turn: the trees are gone and the heights are real. The find is at the white post.", 12.5, color: Dighouse.Theme.Dim, wrap: true)).Fill(),
            new SecondaryButton("Close", action: () => App.Turning = null).Named("Close the 3D view").Tip("Escape"));
        if (surface is not { } s)
            return Ui.V(10, head, Ui.Text("The 3D ground is drawn with the close views. Open the find again in a moment.", 12.5, color: Dighouse.Theme.Faint).Centre().Middle().MinHeight(200))
                .Margin(20).Size(width: 760);
        Send();
        slider = StepSlider.Themed(new Slider { Minimum = 0, Maximum = 359, SmallChange = 15, TickFrequency = 15, IsSnapToTickEnabled = true, Value = light, Width = 180 });
        slider.ValueChanged += (_, e) => { light = e.NewValue; Send(); };
        slider.Named("The direction the light comes from");
        // The 3D view is added last though it sits second: Windows' screen reader stops at a web view and reads none of
        // what follows it, so the switch and the words under it come before it in the order it reads.
        var stack = new Grid { RowSpacing = 10, ClipToBounds = true };
        foreach (var (part, row) in new (Control, int)[] { (head, 0), (controls, 2), (legend, 3), (frame, 1) })
        {
            stack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(part, row);
            stack.Children.Add(part);
        }
        root = stack.Margin(20).Size(width: 760);
        Refresh();
        return root;
    }

    void Refresh()
    {
        if (surface is not { } s || slider is null) return;
        var top = Math.Max(1, (int)Math.Ceiling(s.Z.Max()));
        frame.Named($"The ground around the find in 3D, {(int)s.Width} m across, height ×{(int)exaggerate}");
        if (slider.Parent is Panel holder) holder.Children.Remove(slider);
        controls.Child = Ui.H(14, Segmented.Make([(1.0, "×1"), (2.0, "×2"), (4.0, "×4")], exaggerate, e => { exaggerate = e; Send(); Refresh(); }).Named("Height"),
            Ui.Text("Light from", 12.5, color: Dighouse.Theme.Dim), slider).Left();
        legend.Child = Ui.V(4,
            Legend("arrow.left.and.right", $"{(int)s.Width} m from side to side."),
            Legend("figure.stand", "The white post is a person 1.70 m tall, standing at the find."),
            Legend("ruler", $"The ruler at the near corner rises {top} m, from the lowest ground to the highest, marked every {(top > 12 ? 5 : 1)} m."),
            Legend("hand.draw", $"Drag to turn it and scroll to come closer. Heights are drawn ×{(int)exaggerate}, so a low rise shows."));
    }
}
