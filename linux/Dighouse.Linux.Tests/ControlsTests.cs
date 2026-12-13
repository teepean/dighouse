using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;

namespace Dighouse.Linux.Tests;

public class ControlsTests
{
    static void Press(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [AvaloniaFact]
    public void APrimaryButtonRunsItsAction()
    {
        var ran = false;
        var button = new PrimaryButton("Go", action: () => ran = true);
        new Window { Content = button }.Show();
        Press(button);
        Assert.True(ran);
        Assert.Equal("Go", AutomationProperties.GetName(button));
    }

    [AvaloniaFact]
    public void SegmentedPicksAndReports()
    {
        var picked = 0;
        var box = Segmented.Make([(1, "One"), (2, "Two"), (3, "Three")], 1, v => picked = v);
        new Window { Content = box }.Show();
        var faces = box.GetLogicalDescendants().OfType<Button>().ToList();
        Assert.Equal(3, faces.Count);
        Assert.Equal("chosen", AutomationProperties.GetItemStatus(faces[0]));
        Press(faces[1]);
        Assert.Equal(2, picked);
    }

    [AvaloniaFact]
    public void AMenuEntryClosesAndActs()
    {
        var (closed, acted) = (false, false);
        var panel = Menus.Panel([MenuEntry.Header("Do"), new MenuEntry("Rename", "pencil", () => acted = true), MenuEntry.Divider], 240, () => closed = true);
        new Window { Content = panel }.Show();
        Press(panel.GetLogicalDescendants().OfType<RowButton>().Single());
        Assert.True(closed && acted);
    }

    [AvaloniaFact]
    public void UsageDialShowsWhatIsLeft()
    {
        var dial = UsageDial.Make(30);
        new Window { Content = dial }.Show();
        var arcs = dial.GetLogicalDescendants().OfType<Arc>().ToList();
        Assert.Equal(360, arcs[0].SweepAngle);            // the empty ring
        Assert.Equal(108, arcs[1].SweepAngle, 6);         // 30 % of it, filled
    }

    [Fact]
    public void SplitHandleClampsToLeastAndMost()
    {
        Assert.Equal(200, SplitHandle.Clamp(300, -500, 200, 600));
        Assert.Equal(600, SplitHandle.Clamp(300, 500, 200, 600));
        Assert.Equal(350, SplitHandle.Clamp(300, 50, 200, 600));
        Assert.Equal(200, SplitHandle.Clamp(300, 50, 200, 100));   // a most below the least gives the least
    }

    [AvaloniaFact]
    public void TheWorkingSignDrawsAFrame()
    {
        var sign = new DigIndicator(16);
        new Window { Content = sign }.Show();
        Assert.Equal(16 * 1.8, sign.Width, 6);
        Assert.Equal(3, sign.Children.OfType<Polygon>().Single().Points.Count);
    }

    [AvaloniaFact]
    public void EveryButtonShowsKeyboardFocus()
    {
        // Windows sets UseSystemFocusVisuals; here the focus ring is drawn by the button's own adorner.
        Assert.NotNull(new PrimaryButton("Go").FocusAdorner);
        Assert.NotNull(new IconButton("gear", "Settings").FocusAdorner);
    }
}
