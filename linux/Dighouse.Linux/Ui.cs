using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Dighouse;

/// Small helpers for building a screen in code, so a view here reads like its SwiftUI twin: stacks, spacers, text at
/// the theme's size, padding. The Mac's views are SwiftUI code, and these keep the two side by side line for line.
/// Linux: the Windows app's Ui.cs on Avalonia, with the same names, so each screen file reads like its Windows twin.
public static class Ui
{
    static readonly ConditionalWeakTable<Control, object> fills = [];

    /// Empty space that takes whatever is left in a stack.
    public sealed class Space : Control
    {
        public double Least;
    }

    public static Space Spacer(double least = 0) => new() { Least = least };

    /// Let this take the space that is left in its stack, as .frame(maxWidth: .infinity) does.
    public static T Fill<T>(this T e) where T : Control
    {
        fills.AddOrUpdate(e, true);
        return e;
    }

    static bool Fills(Control e) => e is Space || fills.TryGetValue(e, out _);

    /// Children left to right, a fixed gap apart, centred on one line unless they say otherwise.
    /// A control taken out of the layout it was last placed in, so it can be placed in a new one. Screens keep some
    /// controls between redraws (the command palette's list, Find a chat's spinner) and place them again in each new
    /// layout; Avalonia refuses a control that still has a parent, in a panel at once and in a scroll area only when it
    /// is next laid out. The helpers below free what they are given, so a kept control may be placed through them.
    public static T Free<T>(T control) where T : Control?
    {
        switch (control?.Parent)
        {
            case Panel panel: panel.Children.Remove(control); break;
            case Decorator box when box.Child == control: box.Child = null; break;
            case ContentControl holder when holder.Content == control: holder.Content = null; break;
        }
        return control;
    }

    public static Grid H(double spacing, params Control?[] children) => H(spacing, VerticalAlignment.Center, children);

    public static Grid H(double spacing, VerticalAlignment align, params Control?[] children)
    {
        var grid = new Grid { ColumnSpacing = spacing };
        foreach (var child in children)
        {
            if (child is null) continue;
            var fill = Fills(child);
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = fill ? new GridLength(1, GridUnitType.Star) : GridLength.Auto, MinWidth = child is Space s ? s.Least : 0 });
            if (!child.IsSet(Layoutable.VerticalAlignmentProperty)) child.VerticalAlignment = align;
            Grid.SetColumn(child, grid.ColumnDefinitions.Count - 1);
            grid.Children.Add(Free(child));
        }
        return grid;
    }

    /// Children top to bottom, a fixed gap apart, each as wide as the stack unless it says otherwise.
    public static Grid V(double spacing, params Control?[] children) => V(spacing, HorizontalAlignment.Stretch, children);

    public static Grid V(double spacing, HorizontalAlignment align, params Control?[] children)
    {
        var grid = new Grid { RowSpacing = spacing };
        foreach (var child in children)
        {
            if (child is null) continue;
            var fill = Fills(child);
            grid.RowDefinitions.Add(new RowDefinition { Height = fill ? new GridLength(1, GridUnitType.Star) : GridLength.Auto, MinHeight = child is Space s ? s.Least : 0 });
            if (!child.IsSet(Layoutable.HorizontalAlignmentProperty)) child.HorizontalAlignment = align;
            Grid.SetRow(child, grid.RowDefinitions.Count - 1);
            grid.Children.Add(Free(child));
        }
        return grid;
    }

    /// Children drawn over one another, as a ZStack.
    public static Grid Z(params Control?[] children)
    {
        var grid = new Grid();
        foreach (var child in children) if (child is not null) grid.Children.Add(child);
        return grid;
    }

    public static readonly FontWeight Regular = FontWeight.Normal, Medium = FontWeight.Medium, Semibold = FontWeight.SemiBold, Bold = FontWeight.Bold;

    /// Words at a size in points, multiplied by the text size the person chose. They wrap when the room runs out, as the
    /// Mac's Text does, rather than being cut off; lines: 1 keeps them to one line, ending in an ellipsis.
    public static TextBlock Text(string text, double size = 13, FontWeight? weight = null, IBrush? color = null, bool wrap = false, int lines = 0)
    {
        var block = new TextBlock
        {
            Text = text, FontSize = size * Theme.Scale, FontWeight = weight ?? Regular, Foreground = color ?? Theme.Text,
            TextWrapping = lines == 1 ? TextWrapping.NoWrap : TextWrapping.Wrap,
        };
        if (lines > 0) { block.MaxLines = lines; block.TextTrimming = TextTrimming.CharacterEllipsis; }
        return block;
    }

    public static T Margin<T>(this T e, double left, double top, double right, double bottom) where T : Control
    {
        e.Margin = new Thickness(left, top, right, bottom);
        return e;
    }

    public static T Margin<T>(this T e, double horizontal, double vertical) where T : Control => e.Margin(horizontal, vertical, horizontal, vertical);
    public static T Margin<T>(this T e, double all) where T : Control => e.Margin(all, all, all, all);

    public static T Size<T>(this T e, double? width = null, double? height = null) where T : Control
    {
        if (width is { } w) e.Width = w;
        if (height is { } h) e.Height = h;
        return e;
    }

    public static T MaxWidth<T>(this T e, double width) where T : Control { e.MaxWidth = width; return e; }
    public static T MinHeight<T>(this T e, double height) where T : Control { e.MinHeight = height; return e; }

    public static T Left<T>(this T e) where T : Control { e.HorizontalAlignment = HorizontalAlignment.Left; return e; }
    public static T Right<T>(this T e) where T : Control { e.HorizontalAlignment = HorizontalAlignment.Right; return e; }
    public static T Centre<T>(this T e) where T : Control { e.HorizontalAlignment = HorizontalAlignment.Center; return e; }
    public static T Top<T>(this T e) where T : Control { e.VerticalAlignment = VerticalAlignment.Top; return e; }
    public static T Bottom<T>(this T e) where T : Control { e.VerticalAlignment = VerticalAlignment.Bottom; return e; }
    public static T Middle<T>(this T e) where T : Control { e.VerticalAlignment = VerticalAlignment.Center; return e; }

    /// What a pointer held over this shows, which is also what Narrator reads as its help.
    public static T Tip<T>(this T e, string help) where T : Control
    {
        ToolTip.SetTip(e, help);
        AutomationProperties.SetHelpText(e, help);
        return e;
    }

    /// The name Narrator reads and the interface tests look for.
    public static T Named<T>(this T e, string name) where T : Control
    {
        AutomationProperties.SetName(e, name);
        return e;
    }

    /// An id for the interface tests, where a name alone would not single it out.
    public static T Id<T>(this T e, string id) where T : Control
    {
        AutomationProperties.SetAutomationId(e, id);
        return e;
    }

    /// A rounded box around something: a fill, an outline, padding inside.
    public static Border Box(Control? child, IBrush? fill = null, double radius = 0, Thickness? padding = null, IBrush? stroke = null)
    {
        return new Border
        {
            Child = Free(child), Background = fill, CornerRadius = new CornerRadius(radius), Padding = padding ?? new Thickness(0),
            BorderBrush = stroke, BorderThickness = new Thickness(stroke is null ? 0 : 1),
        };
    }

    /// Keep a height that is this share of the width, whatever the width turns out to be: a picture's frame.
    public static T Shaped<T>(this T e, double heightOverWidth) where T : Control
    {
        e.SizeChanged += (_, size) =>
        {
            var height = size.NewSize.Width * heightOverWidth;
            if (double.IsNaN(e.Height) || Math.Abs(e.Height - height) > 1) e.Height = height;
        };
        return e;
    }

    /// The same words, made selectable, as WinUI's IsTextSelectionEnabled: a copy with the same look. Avalonia's text
    /// is selectable only as its own kind of TextBlock, which is still a TextBlock.
    public static SelectableTextBlock Selectable(TextBlock plain) => new()
    {
        Text = plain.Text, FontSize = plain.FontSize, FontWeight = plain.FontWeight, FontStyle = plain.FontStyle, FontFamily = plain.FontFamily,
        Foreground = plain.Foreground, TextWrapping = plain.TextWrapping, TextTrimming = plain.TextTrimming, MaxLines = plain.MaxLines,
        LineHeight = plain.LineHeight, TextAlignment = plain.TextAlignment, Margin = plain.Margin,
        HorizontalAlignment = plain.HorizontalAlignment, VerticalAlignment = plain.VerticalAlignment,
    };

    /// Keys before the control itself sees them, as WinUI's PreviewKeyDown: Avalonia's key event, on its way in.
    public static void Preview(this Avalonia.Input.InputElement e, EventHandler<Avalonia.Input.KeyEventArgs> handler) =>
        e.AddHandler(Avalonia.Input.InputElement.KeyDownEvent, handler, Avalonia.Interactivity.RoutingStrategies.Tunnel);

    public static Thickness Pad(double horizontal, double vertical) => new(horizontal, vertical, horizontal, vertical);

    /// A page that scrolls up and down.
    public static ScrollViewer Scroll(Control content) => new()
    {
        Content = Free(content), HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
    };
}

/// Cards side by side in columns of one width, wrapping onto new rows; the cards of a row are one height. With a
/// count, there are always that many columns; without, as many as fit at the least width.
public sealed class CardGrid : Panel
{
    public double Least = 200, Gap = 12;
    public int? Count;
    int columns = 1;
    readonly List<double> heights = [];

    public CardGrid(params Control?[] cards)
    {
        foreach (var card in cards)
        {
            if (card is null) continue;
            // Every card fills its place, so the cards of a row are one height.
            (card.HorizontalAlignment, card.VerticalAlignment) = (HorizontalAlignment.Stretch, VerticalAlignment.Stretch);
            Children.Add(card);
        }
    }

    protected override Size MeasureOverride(Size available)
    {
        var width = double.IsInfinity(available.Width) ? 800 : available.Width;
        columns = Math.Max(1, Count ?? (int)((width + Gap) / (Least + Gap)));
        var each = Math.Max(0, (width - Gap * (columns - 1)) / columns);
        heights.Clear();
        for (var i = 0; i < Children.Count; i++)
        {
            Children[i].Measure(new Size(each, double.PositiveInfinity));
            if (i % columns == 0) heights.Add(0);
            heights[^1] = Math.Max(heights[^1], Children[i].DesiredSize.Height);
        }
        return new Size(width, heights.Sum() + Gap * Math.Max(0, heights.Count - 1));
    }

    protected override Size ArrangeOverride(Size final)
    {
        var each = Math.Max(0, (final.Width - Gap * (columns - 1)) / columns);
        double y = 0;
        for (var i = 0; i < Children.Count; i++)
        {
            var (row, column) = (i / columns, i % columns);
            if (column == 0 && row > 0) y += heights[row - 1] + Gap;
            Children[i].Arrange(new Rect(column * (each + Gap), y, each, heights[row]));
        }
        return final;
    }
}

/// Children left to right, a gap apart, carried onto a new line when the row is full, as the Mac's Flow does.
public sealed class Flow : Panel
{
    public double Gap = 6;

    public Flow(params Control?[] children)
    {
        foreach (var child in children) if (child is not null) Children.Add(child);
    }

    IEnumerable<(Control child, Rect place)> Lay(double width)
    {
        double x = 0, y = 0, line = 0;
        foreach (var child in Children)
        {
            var size = child.DesiredSize;
            // Half a point of give: the width it is placed in is the one measured, rounded, and must not wrap again.
            if (x > 0 && x + size.Width > width + 0.5) { x = 0; y += line + Gap; line = 0; }
            yield return (child, new Rect(x, y, size.Width, size.Height));
            x += size.Width + Gap;
            line = Math.Max(line, size.Height);
        }
    }

    protected override Size MeasureOverride(Size available)
    {
        foreach (var child in Children) child.Measure(new Size(available.Width, double.PositiveInfinity));
        var width = double.IsInfinity(available.Width) ? Children.Sum(c => c.DesiredSize.Width + Gap) : available.Width;
        var places = Lay(width).Select(p => p.place).ToList();
        return new Size(places.Count == 0 ? 0 : Math.Min(width, places.Max(p => p.Right)), places.Count == 0 ? 0 : places.Max(p => p.Bottom));
    }

    protected override Size ArrangeOverride(Size final)
    {
        foreach (var (child, place) in Lay(final.Width)) child.Arrange(place);
        return final;
    }
}

/// One line that gives way when the window narrows, as a SwiftUI row with one line of text does: the first child is
/// shortened with an ellipsis, a later one that does not fit whole is left out, and what follows a Spacer sits at the
/// right end and is kept. Nothing is drawn past the row's edge.
public sealed class FitRow : Panel
{
    public double Gap = 8;
    readonly List<Control> left = [], right = [];
    readonly HashSet<Control> shown = [];
    double firstWidth;

    public FitRow(double gap, params Control?[] children)
    {
        Gap = gap;
        var after = false;
        foreach (var child in children)
        {
            if (child is null) continue;
            if (child is Ui.Space) { after = true; continue; }
            (after ? right : left).Add(child);
            child.VerticalAlignment = VerticalAlignment.Center;
            Children.Add(child);
        }
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> optional = [];

    /// A piece left out first when the row is short of room, before anything is taken from its end.
    public static T Optional<T>(T e) where T : Control
    {
        optional.AddOrUpdate(e, true);
        return e;
    }

    protected override Size MeasureOverride(Size available)
    {
        var infinite = new Size(double.PositiveInfinity, available.Height);
        foreach (var child in Children) child.Measure(infinite);
        var width = double.IsInfinity(available.Width) ? Children.Sum(c => c.DesiredSize.Width + Gap) : available.Width;
        var room = width - right.Sum(c => c.DesiredSize.Width + Gap);
        double Need(List<Control> pieces) => pieces.Sum(c => c.DesiredSize.Width) + Gap * Math.Max(0, pieces.Count - 1);
        // The optional pieces go first, then pieces from the end; the first piece stays, shortened if it must be.
        var keep = left.ToList();
        while (keep.Count > 1 && Need(keep) > room && keep.Skip(1).LastOrDefault(c => optional.TryGetValue(c, out _)) is { } spare) keep.Remove(spare);
        while (keep.Count > 1 && Need(keep) > room) keep.RemoveAt(keep.Count - 1);
        shown.Clear();
        foreach (var child in right) shown.Add(child);
        foreach (var child in keep) shown.Add(child);
        if (keep.Count > 0)
        {
            var need = keep[0].DesiredSize.Width;
            // Measured again only when it has to be shortened: words given exactly their own width can wrap.
            firstWidth = Math.Max(0, Math.Min(Math.Ceiling(need), room - (Need(keep) - need)));
            if (firstWidth < need) keep[0].Measure(new Size(firstWidth, available.Height));
        }
        var used = Math.Min(room, Need(keep)) + (width - room);
        var height = Children.Where(shown.Contains).Select(c => c.DesiredSize.Height).DefaultIfEmpty(0).Max();
        return new Size(Math.Min(width, used), height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double x = 0;
        for (var i = 0; i < left.Count; i++)
        {
            // Left out: placed far beyond the row, where it is neither drawn nor clicked.
            if (!shown.Contains(left[i])) { left[i].Arrange(new Rect(-100000, 0, left[i].DesiredSize.Width, left[i].DesiredSize.Height)); continue; }
            var w = i == 0 ? firstWidth : left[i].DesiredSize.Width;
            left[i].Arrange(new Rect(x, (final.Height - left[i].DesiredSize.Height) / 2, w, left[i].DesiredSize.Height));
            x += w + Gap;
        }
        var end = final.Width;
        for (var i = right.Count - 1; i >= 0; i--)
        {
            var w = right[i].DesiredSize.Width;
            end -= w;
            right[i].Arrange(new Rect(end, (final.Height - right[i].DesiredSize.Height) / 2, w, right[i].DesiredSize.Height));
            end -= Gap;
        }
        return final;
    }
}

/// A part of the window that draws itself from the app's state and draws itself again when that state changes, as a
/// SwiftUI view does. Build makes the whole part; Watch names what it depends on. Several changes at once make one redraw.
public abstract class View : UserControl
{
    readonly List<(System.ComponentModel.INotifyPropertyChanged source, System.ComponentModel.PropertyChangedEventHandler handler, string key)> watched = [];
    bool pending, attached;

    /// The app's Theme, not Avalonia's style theme of this control (see ThemeNames).
    protected static new ThemeNames Theme => default;

    protected View()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        IsTabStop = false;
        // Avalonia's Loaded and Unloaded are its visual-tree attach and detach.
        AttachedToVisualTree += (_, _) => { attached = true; Dighouse.Theme.ScaleChanged += Redraw; Redraw(); };
        DetachedFromVisualTree += (_, _) =>
        {
            attached = false;
            Dighouse.Theme.ScaleChanged -= Redraw;
            foreach (var (source, handler, _) in watched) source.PropertyChanged -= handler;
            watched.Clear();
            if (onWindow is not null && App.Window is { } w) { w.Resized -= onWindow; onWindow = null; }
        };
    }

    protected abstract Control Build();

    /// The rule for a screen: a control kept between redraws is placed through the Ui helpers (H, V, Box, Scroll), which
    /// take it out of its old place, and is filled in Build, not only once when it is made, since this fallback empties
    /// the old layout down to its last control.
    /// Build again and show it. A part may keep a control and place it again in its new layout (Find a chat keeps its
    /// list), which Avalonia, as WinUI, refuses while the control is still in the old layout, when it is built or when
    /// it is shown: then the old layout lets go of its children and the part is built once more. A part that returns
    /// the same root it kept (the 3D view) is left whole.
    void Show()
    {
        var old = Content as Control;
        try { Content = Build(); }
        catch (InvalidOperationException e) when (old is not null && (e.Message.Contains("already has a visual parent") || e.Message.Contains("already has a parent")))
        {
            Content = null;
            Release(old);
            Content = Build();
        }
    }

    /// Take every child out of a layout that is no longer shown, down to the parts that draw themselves (other Views,
    /// which let go of theirs when they redraw), so anything kept from it can be placed again.
    static void Release(Control part)
    {
        switch (part)
        {
            case View: return;
            case Panel panel:
                var children = panel.Children.ToList();
                panel.Children.Clear();
                foreach (var child in children) Release(child);
                break;
            case Decorator decorator when decorator.Child is { } child:
                decorator.Child = null;
                Release(child);
                break;
            case ContentControl holder when holder.Content is Control inner:
                holder.Content = null;
                Release(inner);
                break;
        }
    }

    EventHandler<WindowResizedEventArgs>? onWindow;

    /// Draw again when the window changes size: for a sheet whose size is worked out from the window's.
    protected void FollowWindow()
    {
        if (onWindow is not null || App.Window is not { } w) return;
        onWindow = (_, _) => Later();
        w.Resized += onWindow;
    }

    /// Draw again when this changes: any of its properties, or only the ones named.
    protected void Watch(System.ComponentModel.INotifyPropertyChanged source, params string[] names)
    {
        if (watched.Any(w => ReferenceEquals(w.source, source) && w.key == "")) return;
        System.ComponentModel.PropertyChangedEventHandler handler = (_, e) => { if (names.Length == 0 || names.Contains(e.PropertyName)) Later(); };
        source.PropertyChanged += handler;
        watched.Add((source, handler, ""));
    }

    /// Do this when something changes, in place of drawing the whole part again: a part with a text box, or a long
    /// list, changes only what has to. The key names the job, so building again replaces it.
    protected void Watch(System.ComponentModel.INotifyPropertyChanged source, string key, Action changed, params string[] names)
    {
        foreach (var old in watched.Where(w => ReferenceEquals(w.source, source) && w.key == key).ToList())
        {
            old.source.PropertyChanged -= old.handler;
            watched.Remove(old);
        }
        System.ComponentModel.PropertyChangedEventHandler handler = (_, e) => { if (names.Length == 0 || names.Contains(e.PropertyName)) changed(); };
        source.PropertyChanged += handler;
        watched.Add((source, handler, key));
    }

    /// Draw again soon, once, however many times this is asked before then.
    public void Later()
    {
        if (pending) return;
        pending = true;
        Dispatcher.UIThread.Post(() => { pending = false; try { if (attached) Redraw(); } catch (Exception e) { App.Crashed(e); throw; } });
    }

    public void Redraw()
    {
        if (!Perf.On) { Show(); return; }
        // Measured: a screen that takes long to build is named in perf.log, so a stall can be traced to it.
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Show();
        if (clock.ElapsedMilliseconds >= 60) Perf.Log($"built {GetType().Name} in {clock.ElapsedMilliseconds} ms");
    }
}
