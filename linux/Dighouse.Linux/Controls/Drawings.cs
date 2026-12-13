using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Avalonia.Threading;

namespace Dighouse;

/// A drawing that moves: it is drawn again about thirty times a second while it is on screen, and holds still when
/// the desktop is set to show no animations. Linux: a dispatcher timer drives it.
public abstract class Moving : Canvas
{
    readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1.0 / 30) };
    double last = -1;

    /// The app's Theme, not Avalonia's style theme of this control (see ThemeNames).
    protected static new ThemeNames Theme => default;

    protected Moving()
    {
        timer.Tick += (_, _) => Tick();
        AttachedToVisualTree += (_, _) => { timer.Start(); Frame(clock.Elapsed.TotalSeconds); };
        DetachedFromVisualTree += (_, _) => timer.Stop();
    }

    /// Whether the drawing should be moving now.
    protected virtual bool Runs => !Motion.Reduce;

    void Tick()
    {
        var now = clock.Elapsed.TotalSeconds;
        if (!Runs && last >= 0) return;
        last = now;
        Frame(now);
    }

    /// Draw one frame, for a time in seconds.
    protected abstract void Frame(double now);

    protected static Ellipse Dot() => new();

    protected static void Place(Ellipse dot, double x, double y, double side, IBrush fill, double opacity)
    {
        dot.Width = dot.Height = side;
        dot.Fill = fill;
        dot.Opacity = opacity;
        SetLeft(dot, x);
        SetTop(dot, y);
    }
}

/// The sign that the agent is at work: a trowel scraping along the ground and throwing up grains of soil.
/// It takes the place of the system spinner everywhere. With animations off it holds still.
public sealed class DigIndicator : Moving
{
    const double Period = 1.5;
    readonly Ellipse[] grains = new Ellipse[6], greens = new Ellipse[6];
    readonly Polygon blade = new() { Fill = Dighouse.Theme.Tan };
    readonly Line tang = new() { Stroke = Dighouse.Theme.Tan, StrokeLineCap = PenLineCap.Round };
    readonly Line handle = new() { Stroke = Dighouse.Theme.Brush("text", 0.85), StrokeLineCap = PenLineCap.Round };

    /// size is its height in points. It is a little under twice as wide.
    public DigIndicator(double size = 16)
    {
        Width = size * 1.8;
        Height = size;
        for (var i = 0; i < 6; i++)
        {
            Children.Add(grains[i] = Dot());
            Children.Add(greens[i] = Dot());
        }
        Children.Add(blade);
        Children.Add(tang);
        Children.Add(handle);
        AutomationProperties.SetName(this, "Working");
    }

    /// One frame. The trowel crosses in the first three quarters of the phase, then lifts away and comes back to the start.
    protected override void Frame(double now)
    {
        var still = Motion.Reduce;
        var phase = still ? 0.36 : now % Period / Period;
        double w = Width, h = Height;
        double ground = h * 0.9, grain = h * 0.075;
        static double Ease(double t) => t * t * (3 - 2 * t);
        const double crossing = 0.76;
        var across = Ease(Math.Min(phase / crossing, 1));
        double from = w * 0.06, to = w * 0.66;
        var tip = new Point(from + (to - from) * across, ground - grain * 1.6);
        // Six grains of soil lie on the ground. Each hops as the blade passes over it, turning green at the top of its hop.
        for (var i = 0; i < 6; i++)
        {
            var x = w * 0.1 + w * 0.8 * i / 5;
            // When the tip reaches this grain, as a share of the crossing.
            var reach = Math.Clamp((x - from) / (to - from), 0, 1);
            var since = still ? -1 : (phase - reach * crossing * 0.92) / 0.3;
            double y = ground - grain, lift = 0;
            if (since > 0 && since < 1 && x <= to + w * 0.08)
            {
                lift = Math.Sin(Math.PI * since);
                y -= lift * h * (0.42 + 0.14 * (i * 7 % 3));
            }
            Place(grains[i], x - grain, y - grain, grain * 2, Theme.Tan, 0.55 + 0.45 * lift);
            Place(greens[i], x - grain, y - grain, grain * 2, Theme.Green, lift > 0.05 ? lift : 0);
        }
        // The trowel fades out at the end of its crossing and back in at the start.
        var alpha = still || phase < crossing ? 1 : phase < crossing + 0.12 ? 1 - (phase - crossing) / 0.12 : (phase - crossing - 0.12) / 0.12;
        var at = phase < crossing + 0.12 || still ? tip : new Point(from, tip.Y);
        // Along the blade, up and to the right; and across it.
        Point Along(double a, double b = 0) => new(at.X + (0.80 * a + 0.60 * b) * h, at.Y + (-0.60 * a + 0.80 * b) * h);
        blade.Points = [at, Along(0.44, -0.14), Along(0.44, 0.14)];
        (tang.StartPoint, tang.EndPoint, tang.StrokeThickness) = (Along(0.42), Along(0.56, -0.07), Math.Max(1, h * 0.07));
        (handle.StartPoint, handle.EndPoint, handle.StrokeThickness) = (Along(0.60, -0.07), Along(0.90, -0.07), h * 0.15);
        blade.Opacity = tang.Opacity = handle.Opacity = Math.Clamp(alpha, 0, 1);
    }
}

/// The Dighouse mark, as in the app icon: a line of ground with a mound in it, and the canopy above.
/// A pass of light sweeps across it, the way a lidar flight passes over the ground: slowly while the app is idle,
/// quickly and brightly while the agent works, and once more when the pointer moves over it.
public sealed class MoundMark : Moving
{
    const int N = 15;
    public bool Working, Lively;
    bool hover;
    readonly Ellipse[] ground = new Ellipse[N];
    readonly Ellipse?[,] canopy = new Ellipse?[N, 3];

    public MoundMark(double width, double height, bool working = false, bool lively = false)
    {
        (Width, Height, Working, Lively) = (width, height, working, lively);
        for (var i = 0; i < N; i++)
        {
            Children.Add(ground[i] = Dot());
            for (var row = 1; row <= 2; row++)
            {
                if ((i + row) % 2 == 0 && i > 0 && i < N - 1) Children.Add(canopy[i, row] = Dot());
            }
        }
        PointerEntered += (_, _) => hover = true;
        PointerExited += (_, _) => hover = false;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
    }

    protected override bool Runs => (Lively || Working || hover) && !Motion.Reduce;

    /// sweep runs from 0 to 1 across the mark; below 0 the mark is still.
    protected override void Frame(double now)
    {
        var period = Working ? 1.2 : hover ? 1.5 : 2.6;
        var sweep = Runs ? now % period / period : -1;
        var strength = Working || hover ? 1 : 0.9;
        var dot = Width / N * 0.62;
        static double Lift(double t) => Math.Exp(-Math.Pow((t - 0.5) / 0.17, 2));
        for (var i = 0; i < N; i++)
        {
            var t = (double)i / (N - 1);
            // How close the pass is to this column: 1 under it, falling to 0 a few columns away.
            var near = sweep < 0 ? 0 : strength * Math.Max(0, 1 - Math.Abs(t - (sweep * 1.4 - 0.2)) / 0.18);
            var x = t * (Width - dot);
            var level = Height - dot - Lift(t) * Height * 0.34;
            var grow = dot * (1 + 0.5 * near);
            Place(ground[i], x - (grow - dot) / 2, level - (grow - dot) / 2, grow, Theme.Tan, 0.7 + 0.3 * near);
            // The canopy follows the ground, in two staggered rows. Under the pass it fades, as if seen through.
            for (var row = 1; row <= 2; row++)
            {
                if (canopy[i, row] is not { } leaf) continue;
                var y = level - row * Height * 0.27;
                Place(leaf, x, y, dot, Theme.Green, y >= 0 ? 1 - 0.8 * near : 0);
            }
        }
    }
}
