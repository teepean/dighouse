using Avalonia.Controls;

namespace Dighouse;

/// A screen the Windows app has that is not on Linux yet: it says so, and names the Windows file it will be ported from.
public sealed class Placeholder(string screen, string? twin = null) : View
{
    protected override Control Build() =>
        Ui.V(10, Avalonia.Layout.HorizontalAlignment.Center,
            Pieces.EmptyDrawing("dig.layers"),
            Ui.Text($"{screen} is not on Linux yet.", 15, Ui.Semibold),
            twin is null ? null : Ui.Text($"It comes from windows/Dighouse.App/Views/{twin}.", 12.5, color: Theme.Dim)).Middle().Margin(40);
}
