using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Dighouse;

/// A button that draws itself: it knows when the pointer is over it and when it is pressed, and each kind of button
/// says how it looks in each state. It is still a Button, so the keyboard, screen readers and tests press it as they
/// press any other. Linux: the Windows app's Buttons.cs on Avalonia; the template is made in code.
public abstract class Pressable : Button
{
    static readonly FuncControlTemplate<Button> Plain = new((button, _) => new Border
    {
        [!Border.BackgroundProperty] = button[!TemplatedControl.BackgroundProperty],
        [!Border.BorderBrushProperty] = button[!TemplatedControl.BorderBrushProperty],
        [!Border.BorderThicknessProperty] = button[!TemplatedControl.BorderThicknessProperty],
        [!Border.CornerRadiusProperty] = button[!TemplatedControl.CornerRadiusProperty],
        [!Border.PaddingProperty] = button[!TemplatedControl.PaddingProperty],
        Child = new ContentPresenter
        {
            Name = "PART_ContentPresenter",
            [!ContentPresenter.ContentProperty] = button[!ContentControl.ContentProperty],
            [!ContentPresenter.HorizontalContentAlignmentProperty] = button[!ContentControl.HorizontalContentAlignmentProperty],
            [!ContentPresenter.VerticalContentAlignmentProperty] = button[!ContentControl.VerticalContentAlignmentProperty],
        },
    });

    /// The app's Theme, not Avalonia's style theme of this control (see ThemeNames).
    protected static new ThemeNames Theme => default;

    protected bool Hovering, Down;

    protected Pressable()
    {
        Template = Plain;
        Background = Theme.Clear;   // a button draws only what its own kind says
        Padding = new Thickness(0);
        BorderThickness = new Thickness(0);
        MinWidth = 0;
        MinHeight = 0;
        // Windows draws the system's focus ring (UseSystemFocusVisuals); the plain template has none, so the button
        // draws its own for keyboard focus: the accent colour, just outside its edge.
        FocusAdorner = new FuncTemplate<Control>(() => new Border
        {
            BorderBrush = Dighouse.Theme.Accent, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(9), Margin = new Thickness(-2),
            IsHitTestVisible = false,
        });
        PropertyChanged += (_, e) => { if (e.Property == IsEffectivelyEnabledProperty) Show(); };
        Loaded += (_, _) => Show();
    }

    /// Set the colours for the state the button is in now.
    protected abstract void Show();

    protected override void OnPointerEntered(PointerEventArgs e) { base.OnPointerEntered(e); Hovering = true; Show(); }
    protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); Hovering = false; Down = false; Show(); }
    protected override void OnPointerPressed(PointerPressedEventArgs e) { base.OnPointerPressed(e); Down = true; Show(); }
    protected override void OnPointerReleased(PointerReleasedEventArgs e) { base.OnPointerReleased(e); Down = false; Show(); }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { base.OnPointerCaptureLost(e); Down = false; Show(); }

    /// Run this when the button is pressed, by pointer or by key.
    public Pressable On(Action action)
    {
        Click += (_, _) => action();
        return this;
    }

    /// An icon and a word in a button: the icon a little smaller and quieter than the word.
    protected static Control Label(string title, string? icon, double size, FontWeight weight, IBrush color)
    {
        var words = Ui.Text(title, size, weight, color);
        if (icon is null) return words;
        var mark = Glyph.Make(icon, 11.5 * Theme.Scale, medium: true, color);
        mark.Opacity = 0.85;
        return Ui.H(6, mark, words);
    }
}

/// The one main action on a screen: light, like the send button. Large is for the one main action of a page, such as
/// Find something on Home: taller, with larger words.
public sealed class PrimaryButton : Pressable
{
    public PrimaryButton(string title, string? icon = null, bool large = false, Action? action = null)
    {
        Content = Label(title, icon, large ? 15 : 13, large ? Ui.Semibold : Ui.Medium, Theme.Black());
        Padding = new Thickness(large ? 20 : 12, 0, large ? 20 : 12, 0);
        Height = large ? 42 : 30;
        CornerRadius = new CornerRadius(large ? 11 : 8);
        VerticalContentAlignment = VerticalAlignment.Center;
        this.Named(title);
        if (action is not null) On(action);
    }

    protected override void Show()
    {
        Background = Theme.Brush("primary", Down ? 0.72 : Hovering && IsEffectivelyEnabled ? 0.86 : 1);
        Opacity = IsEffectivelyEnabled ? 1 : 0.4;
    }
}

/// A quiet filled button for everything else.
public sealed class SecondaryButton : Pressable
{
    public SecondaryButton(string title, string? icon = null, bool large = false, Action? action = null)
    {
        Content = Label(title, icon, large ? 15 : 13, large ? Ui.Semibold : Ui.Medium, Theme.Text);
        Padding = new Thickness(large ? 20 : 12, 0, large ? 20 : 12, 0);
        Height = large ? 42 : 30;
        CornerRadius = new CornerRadius(large ? 11 : 8);
        VerticalContentAlignment = VerticalAlignment.Center;
        BorderThickness = new Thickness(1);
        BorderBrush = Theme.Ink(0.12);
        this.Named(title);
        if (action is not null) On(action);
    }

    protected override void Show()
    {
        Background = Theme.Ink(Down ? 0.16 : Hovering && IsEffectivelyEnabled ? 0.12 : 0.07);
        Opacity = IsEffectivelyEnabled ? 1 : 0.4;
    }
}

/// Words that are a button, with no box around them: a link in a sentence, or Stop beside a line of status.
public sealed class PlainButton : Pressable
{
    public PlainButton(Control content, Action? action = null)
    {
        Content = content;
        if (action is not null) On(action);
    }

    public PlainButton(string title, double size = 12.5, IBrush? color = null, Action? action = null)
        : this(Ui.Text(title, size, Ui.Medium, color ?? Dighouse.Theme.Accent), action) => this.Named(title);

    protected override void Show() => Opacity = !IsEffectivelyEnabled ? 0.4 : Down ? 0.7 : 1;
}

/// A card that is a button: it brightens under the pointer and dips when pressed.
public sealed class CardButton : Pressable
{
    readonly Border veil = new() { IsHitTestVisible = false };

    public CardButton(Control content, double radius = 14, Action? action = null)
    {
        veil.CornerRadius = new CornerRadius(radius);
        Content = Ui.Z(content, veil);
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        CornerRadius = new CornerRadius(radius);
        if (action is not null) On(action);
    }

    protected override void Show() => veil.Background = Hovering ? Theme.White(Down ? 0.02 : 0.035) : Theme.Clear;
}

/// A card that is a button, on the shared surface: it lifts under the pointer and dips a little when pressed.
public sealed class SurfaceButton : Pressable
{
    readonly TranslateTransform lift = new();

    public SurfaceButton(Control content, double radius = 14, Action? action = null)
    {
        Content = content;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        CornerRadius = new CornerRadius(radius);
        BorderThickness = new Thickness(1);
        RenderTransform = lift;
        if (action is not null) On(action);
    }

    /// Outlined in the accent colour: the one of several cards that is chosen.
    public bool Chosen;

    protected override void Show()
    {
        Background = Theme.Surface(Hovering);
        if (Chosen) { BorderBrush = Theme.Accent; return; }
        BorderBrush = Hovering ? Theme.Brush("tan", 0.45) : Theme.Line;
        lift.Y = Hovering && !Down ? -1 : 0;
    }
}

/// A square icon button that lights up on hover.
public sealed class IconButton : Pressable
{
    readonly bool active;
    readonly string icon;
    readonly double size;
    double drawnAt;

    public IconButton(string icon, string help, double size = 30, bool active = false, Action? action = null)
    {
        (this.icon, this.size, this.active) = (icon, size, active);
        Width = Height = size;
        CornerRadius = new CornerRadius(8);
        HorizontalContentAlignment = HorizontalAlignment.Center;
        VerticalContentAlignment = VerticalAlignment.Center;
        this.Tip(help).Named(help);
        if (action is not null) On(action);
    }

    protected override void Show()
    {
        // The icon is drawn once, and again for a new text size. Drawing it again on every press took the icon from under
        // the pointer, and a click with a mouse was lost.
        if (Content is null || drawnAt != Theme.Scale)
        {
            drawnAt = Theme.Scale;
            Content = Glyph.Make(icon, 14 * Theme.Scale * (size < 28 ? 0.9 : 1), medium: true, active ? Theme.Text : Theme.Dim);
        }
        Background = Down ? Theme.Ink(0.14) : Hovering || active ? Theme.Hover : Theme.Clear;
        Opacity = IsEffectivelyEnabled ? 1 : 0.35;
    }
}

/// A full-width row in a list or sidebar.
public sealed class RowButton : Pressable
{
    public bool Selected;

    public RowButton(Control content, bool selected = false, Action? action = null)
    {
        Content = content;
        Selected = selected;
        Padding = new Thickness(10, 0, 10, 0);
        MinHeight = 32;
        CornerRadius = new CornerRadius(8);
        HorizontalAlignment = HorizontalAlignment.Stretch;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Center;
        if (action is not null) On(action);
    }

    protected override void Show() => Background = Selected ? Theme.Ink(0.1) : Hovering || Down ? Theme.Hover : Theme.Clear;
}
