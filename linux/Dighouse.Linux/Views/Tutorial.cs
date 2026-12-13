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

/// The tutorial's bar under the top bar: which step this is, one sentence, and a way out.
public sealed class CoachBar : View
{
    static AppState App => Dighouse.App.State;

    protected override Control Build()
    {
        // The step depends on the run and on the project's files, so the bar follows those too. The tutorial moves on
        // when the project or the page changes in the way its step asked for.
        void Moved() { App.AdvanceTutorial(); Later(); }
        Watch(App, "tutorial", Moved, nameof(AppState.TutorialOn), nameof(AppState.TutorialProject), nameof(AppState.TutorialReached), nameof(AppState.Route), nameof(AppState.Tab),
              nameof(AppState.Reviewing), nameof(AppState.DraftProject));
        Watch(App.Store, "tutorial", Moved, nameof(ProjectStore.Current), nameof(ProjectStore.Tiles), nameof(ProjectStore.Candidates));
        Watch(App.Chat, "tutorial", Moved, nameof(ChatModel.Running));
        if (App.TutorialStep is not { } step) return new Border();
        Control mark = step.Working ? new DigIndicator(16) : Glyph.Make("dig.trowel", 16 * Dighouse.Theme.Scale, color: Dighouse.Theme.Tan);
        var words = Ui.V(2, Ui.Text(step.Done ? "First project: done" : $"First project · Step {step.Number} of {Tutorial.Count} · {step.Title}", 12, Ui.Semibold, Dighouse.Theme.Tan),
            Ui.Text(step.Words, 13.5, wrap: true)).Fill();
        Pressable button = step.Done
            ? new PrimaryButton("Finish", action: () => { App.TutorialOn = false; App.GoHome(); })
            : new SecondaryButton("Leave", action: () => App.TutorialOn = false).Tip("Leave the tutorial. Home brings it back at this step.");
        var bar = Ui.H(12, Ui.Z(mark).Size(width: 30), words, button).Margin(16, 10);
        return Ui.Z(new Border { Background = Dighouse.Theme.Brush("tan", 0.1), Child = bar }, Pieces.Hairline().Bottom()).Named("First project tutorial");
    }
}

/// The ring around the control the tutorial is pointing at. It breathes, unless Windows is set to show no animations.
public static class Coach
{
    sealed class Ringed : Grid
    {
        readonly Tutorial.Target target;
        readonly Border ring;
        System.Threading.CancellationTokenSource? breathing;

        public Ringed(Control content, Tutorial.Target target, double radius)
        {
            this.target = target;
            ring = new Border
            {
                BorderBrush = Dighouse.Theme.Accent, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(radius + 4), Margin = new Thickness(-4), IsHitTestVisible = false,
                IsVisible = false,
            };
            Children.Add(content);
            Children.Add(ring);
            Loaded += (_, _) =>
            {
                App.State.PropertyChanged += Changed;
                App.State.Store.PropertyChanged += Changed;
                App.State.Chat.PropertyChanged += Changed;
                Show();
            };
            Unloaded += (_, _) =>
            {
                App.State.PropertyChanged -= Changed;
                App.State.Store.PropertyChanged -= Changed;
                App.State.Chat.PropertyChanged -= Changed;
                breathing?.Cancel();
            };
        }

        void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => Show();

        void Show()
        {
            var on = App.State.TutorialTarget == target;
            if (on == ring.IsVisible) return;
            ring.IsVisible = on;
            // Narrator says so too, since it cannot see the ring.
            AutomationProperties.SetHelpText(Children[0], on ? "The tutorial's next step" : "");
            breathing?.Cancel();
            if (!on || Motion.Reduce) return;
            // Linux: an Avalonia animation, back and forth for as long as the ring shows.
            breathing = new System.Threading.CancellationTokenSource();
            var pulse = new Avalonia.Animation.Animation
            {
                Duration = TimeSpan.FromSeconds(0.9), IterationCount = Avalonia.Animation.IterationCount.Infinite,
                PlaybackDirection = Avalonia.Animation.PlaybackDirection.Alternate,
                Children =
                {
                    new Avalonia.Animation.KeyFrame { Cue = new Avalonia.Animation.Cue(0), Setters = { new Avalonia.Styling.Setter(OpacityProperty, 1.0) } },
                    new Avalonia.Animation.KeyFrame { Cue = new Avalonia.Animation.Cue(1), Setters = { new Avalonia.Styling.Setter(OpacityProperty, 0.45) } },
                },
            };
            _ = pulse.RunAsync(ring, breathing.Token);
        }
    }

    /// Marks a control the tutorial can point at.
    public static Control Ring(Control content, Tutorial.Target target, double radius = 10) => new Ringed(content, target, radius);
}
