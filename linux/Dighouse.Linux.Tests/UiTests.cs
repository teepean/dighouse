using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;

namespace Dighouse.Linux.Tests;

public class UiTests
{
    sealed class Stub : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        public void Say(string name) => PropertyChanged?.Invoke(this, new(name));
    }

    sealed class Counting(Stub source) : View
    {
        public int Builds;
        protected override Control Build()
        {
            Builds++;
            Watch(source, "X");
            return Ui.Text("built " + Builds);
        }
    }

    [AvaloniaFact]
    public void HPutsFilledChildrenInStarColumns()
    {
        var grid = Ui.H(8, Ui.Text("a"), Ui.Text("b").Fill(), Ui.Spacer(20));
        Assert.Equal(8, grid.ColumnSpacing);
        Assert.Equal(3, grid.ColumnDefinitions.Count);
        Assert.False(grid.ColumnDefinitions[0].Width.IsStar);
        Assert.True(grid.ColumnDefinitions[1].Width.IsStar);
        Assert.Equal(20, grid.ColumnDefinitions[2].MinWidth);
        Assert.Equal(Avalonia.Layout.VerticalAlignment.Center, grid.Children[0].VerticalAlignment);
    }

    [AvaloniaFact]
    public void TextScalesWithTheTextSize()
    {
        try
        {
            Theme.SetScale("largest");
            Assert.Equal(13 * 1.3, Ui.Text("x").FontSize, 6);
            Assert.Equal(Avalonia.Media.TextWrapping.NoWrap, Ui.Text("x", lines: 1).TextWrapping);
        }
        finally { Theme.SetScale("standard"); }
    }

    [AvaloniaFact]
    public void AWatchedPropertyRedrawsTheViewOnce()
    {
        var stub = new Stub();
        var view = new Counting(stub);
        new Window { Content = view }.Show();
        Dispatcher.UIThread.RunJobs();
        var first = view.Builds;
        stub.Say("X");
        stub.Say("X");
        stub.Say("Y");   // not watched
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(first + 1, view.Builds);
    }

    [AvaloniaFact]
    public void ATextSizeChangeRedrawsLoadedViews()
    {
        var view = new Counting(new Stub());
        new Window { Content = view }.Show();
        Dispatcher.UIThread.RunJobs();
        var first = view.Builds;
        try { Theme.SetScale("large"); } finally { Theme.SetScale("standard"); }
        Assert.True(view.Builds > first);
    }

    [AvaloniaFact]
    public void FitRowDropsOptionalChildrenFirst()
    {
        Control Block() => new Border { Width = 100, Height = 20 };
        var (a, b, c) = (Block(), FitRow.Optional(Block()), Block());
        var row = new FitRow(8, a, b, c);
        row.Measure(new Size(230, 40));
        row.Arrange(new Rect(0, 0, 230, 40));
        Assert.True(b.Bounds.X < -1000);   // left out: placed far beyond the row
        Assert.Equal(0, a.Bounds.X);
        Assert.Equal(108, c.Bounds.X);
    }

    [AvaloniaFact]
    public void CardGridLaysOutColumnsByLeastWidth()
    {
        var cards = Enumerable.Range(0, 5).Select(_ => (Control)new Border { Height = 50 }).ToArray();
        var grid = new CardGrid(cards) { Least = 200, Gap = 12 };
        grid.Measure(new Size(650, double.PositiveInfinity));
        grid.Arrange(new Rect(0, 0, 650, grid.DesiredSize.Height));
        Assert.Equal(0, cards[3].Bounds.X);          // three columns: the fourth card starts a row
        Assert.Equal(62, cards[3].Bounds.Y);         // 50 high, 12 apart
        Assert.True(Math.Abs((650 - 24) / 3.0 + 12 - cards[1].Bounds.X) <= 1);   // Avalonia rounds layout to whole pixels
    }

    sealed class Keeping : View
    {
        // As Find a chat and others: a control made once and placed again in each new layout.
        readonly StackPanel kept = new();
        protected override Control Build() => Ui.V(0, Ui.H(4, Ui.Text("head"), kept), Ui.Text("foot"));
    }

    [AvaloniaFact]
    public void AViewCanPlaceAKeptControlAgainOnRedraw()
    {
        var view = new Keeping();
        new Window { Content = view }.Show();
        Dispatcher.UIThread.RunJobs();
        view.Redraw();
        view.Redraw();
    }

    sealed class SameRoot : View
    {
        // As the 3D view and Sources: laid out once, the same root returned on every redraw, its children kept.
        Grid? root;
        protected override Control Build() => root ??= Ui.V(0, Ui.Text("kept"), Ui.Text("too"));
    }

    [AvaloniaFact]
    public void AViewThatKeepsItsRootKeepsItsChildren()
    {
        var view = new SameRoot();
        new Window { Content = view }.Show();
        Dispatcher.UIThread.RunJobs();
        view.Redraw();
        Assert.Equal(2, ((Grid)view.Content!).Children.Count);
    }

    sealed class KeepingScrolled : View
    {
        // As the command palette (Ctrl+K): the kept list is placed only inside a scroll area, which Avalonia refuses
        // late, in the layout pass, not while the layout is built.
        readonly StackPanel kept = new();
        protected override Control Build() => Ui.Scroll(kept);
    }

    sealed class KeepingBoxed : View
    {
        readonly StackPanel kept = new();
        protected override Control Build() => Ui.Box(kept);
    }

    [AvaloniaFact]
    public void AKeptControlCanBePlacedAgainInAScrollArea()
    {
        var view = new KeepingScrolled();
        var window = new Window { Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        view.Redraw();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    [AvaloniaFact]
    public void AKeptControlCanBePlacedAgainInABox()
    {
        var view = new KeepingBoxed();
        var window = new Window { Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        view.Redraw();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    [AvaloniaFact]
    public void AFieldStartsEmptyAsOnWindows()
    {
        // WinUI's TextBox.Text is "" until typed in; Avalonia's is null. The ported screens call Text.Trim() and the like.
        Assert.Equal("", Pieces.Field("Search", 13).Text);
    }

    [AvaloniaFact]
    public void TheModelListOpens()
    {
        // Choose another model ended the app: its search box's Text was null.
        var models = Enumerable.Range(0, 14).Select(i => new ModelInfo($"m{i}", $"Model {i}", true, false, false, [], null)).ToList();
        var list = ModelPicker.List(models, "m1", _ => { });
        new Window { Content = list }.Show();
        Dispatcher.UIThread.RunJobs();
    }
}
