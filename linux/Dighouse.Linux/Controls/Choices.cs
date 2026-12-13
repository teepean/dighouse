using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace Dighouse;

/// A switch between a few choices: the chosen one is raised, the others are plain words that brighten under the pointer.
/// Every page uses this one, so a choice of this kind looks the same everywhere.
public static class Segmented
{
    sealed class Face : Pressable
    {
        readonly bool chosen;
        readonly TextBlock words;

        public Face(string title, string? icon, bool chosen, bool compact, Action action)
        {
            this.chosen = chosen;
            words = Ui.Text(title, compact ? 12.5 : 13, chosen ? Ui.Semibold : Ui.Medium);
            Content = icon is null ? words : Ui.H(6, Glyph.Make(icon, 12 * Theme.Scale, medium: true, chosen ? Theme.Text : Theme.Dim), words);
            Padding = new Thickness(compact ? 10 : 14, 0, compact ? 10 : 14, 0);
            Height = compact ? 26 : 28;
            CornerRadius = new CornerRadius(7);
            VerticalContentAlignment = VerticalAlignment.Center;
            this.Named(title);
            AutomationProperties.SetItemStatus(this, chosen ? "chosen" : "");
            On(action);
        }

        protected override void Show()
        {
            Background = chosen ? Theme.Raised : Theme.Clear;
            words.Foreground = chosen || Hovering ? Theme.Text : Theme.Dim;
        }
    }

    /// compact: a little shorter, for a switch that sits inside a row of settings.
    public static Control Make<T>(IEnumerable<(T value, string title, string? icon)> choices, T pick, Action<T> set, bool compact = false)
    {
        var faces = choices.Select(c => (Control)new Face(c.title, c.icon, EqualityComparer<T>.Default.Equals(c.value, pick), compact, () => set(c.value))).ToArray();
        var box = Ui.Box(Ui.H(2, faces), Theme.Ink(0.06), compact ? 9 : 10, new Thickness(compact ? 2 : 4), Theme.Ink(0.1));
        box.HorizontalAlignment = HorizontalAlignment.Left;
        return box;
    }

    public static Control Make<T>(IEnumerable<(T value, string title)> choices, T pick, Action<T> set, bool compact = false) =>
        Make(choices.Select(c => (c.value, c.title, (string?)null)), pick, set, compact);
}

/// A slider that snaps to named steps, for how hard a model thinks.
public static class StepSlider
{
    public static Control Make(IReadOnlyList<string> steps, string value, Action<string> set)
    {
        var slider = new Slider
        {
            Minimum = 0, Maximum = Math.Max(steps.Count - 1, 1), SmallChange = 1, LargeChange = 1, IsSnapToTickEnabled = true,
            TickFrequency = 1, TickPlacement = TickPlacement.Outside, Value = Math.Max(0, steps.ToList().IndexOf(value)),
        };
        Themed(slider);
        slider.Named("Thinking effort");
        slider.ValueChanged += (_, e) =>
        {
            var at = (int)Math.Round(e.NewValue);
            if (at >= 0 && at < steps.Count && steps[at] != value) { value = steps[at]; set(value); }
        };
        return slider;
    }

    /// A slider in the look's colours, where the system would draw its own accent colour (Fluent's resource keys).
    public static Slider Themed(Slider slider)
    {
        foreach (var state in new[] { "", "PointerOver", "Pressed" })
        {
            slider.Resources["SliderTrackValueFill" + state] = Theme.AccentDeep;
            slider.Resources["SliderThumbBackground" + state] = Theme.Primary;
        }
        return slider;
    }
}

/// How much of the account's usage is left, as a small dial that empties: green, then amber when little is left.
/// Linux: two arcs, since Avalonia has no progress ring.
public static class UsageDial
{
    /// number: the number in the middle, for the larger dial in Settings; the small one carries the trowel.
    public static Control Make(int left, double size = 22, bool number = false)
    {
        var color = left < AppState.OpinionFloor ? Theme.Amber : Theme.Green;
        var thickness = Math.Max(2, size * 0.11);
        var ring = new Arc { StartAngle = -90, SweepAngle = 360, Stroke = Theme.Ink(0.14), StrokeThickness = thickness, Width = size, Height = size };
        var filled = new Arc
        {
            StartAngle = -90, SweepAngle = 360 * Math.Clamp(left, 4, 100) / 100.0, Stroke = color, StrokeThickness = thickness,
            StrokeLineCap = PenLineCap.Round, Width = size, Height = size,
        };
        Control middle = number ? Ui.Text($"{left}%", size * 0.27 / Theme.Scale, Ui.Semibold) : Glyph.Make("dig.trowel", size * 0.4, medium: true, color);
        middle.HorizontalAlignment = HorizontalAlignment.Center;
        middle.VerticalAlignment = VerticalAlignment.Center;
        var dial = Ui.Z(ring, filled, middle).Size(size, size);
        return dial.Named($"{left} percent of your plan's usage is left");
    }
}
