"""Translate a Windows screen file (WinUI 3, built in C#) into its Linux twin (Avalonia), for the regular differences.

    python3 linux/tools/port.py windows/Dighouse.App/Views/WelcomeView.cs linux/Dighouse.Linux/Views/WelcomeView.cs

What it changes: the using lines, UIElement/FrameworkElement -> Control, Visibility -> IsVisible, key names, the
app icon's address, Enter as a button's hot key, PasswordBox -> TextBox with a password character, and the words a
person reads that name Windows ("this PC", "PowerShell"). What it cannot know (dialogs, pickers, the clipboard,
context menus, drag regions) is left for a person to port by hand: the compiler names each place.
"""

import re
import sys

USINGS = """using Avalonia;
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
"""

RULES = [
    (r"\bTextBox (\w+) = new\(\);", r'TextBox \1 = new() { Text = "" };'),   # Avalonia starts Text at null, WinUI at ""
    (r"\"Cascadia Mono, Consolas\"", "\"Cascadia Mono, DejaVu Sans Mono, monospace\""),   # Linux has neither
    (r"Microsoft\.UI\.Xaml\.Media\.Imaging\.BitmapImage\(new Uri\(\"ms-appx:///Assets/AppIcon\.png\"\)\)",
     'Avalonia.Media.Imaging.Bitmap(Avalonia.Platform.AssetLoader.Open(new Uri("avares://Dighouse/Assets/AppIcon.png")))'),
    (r"(\w+)\.KeyboardAccelerators\.Add\(new Microsoft\.UI\.Xaml\.Input\.KeyboardAccelerator \{ Key = Windows\.System\.VirtualKey\.Enter \}\);",
     r"\1.HotKey = new KeyGesture(Key.Enter);"),
    (r"\bnew PasswordBox\b", "new TextBox"),
    (r"([{,]\s*)Password = ", r"\1PasswordChar = '•', Text = "),   # in an object initialiser
    (r"(\w+)\.Password = ", r"\1.Text = "),                        # an assignment
    (r"\.PasswordChanged\b", ".TextChanged"),
    (r"(\w+)\.Password\b", r'(\1.Text ?? "")'),
    (r"Microsoft\.UI\.Xaml\.Automation\.Peers\.AccessibilityView", "AccessibilityView"),
    (r"\bImaging\.BitmapImage\b", "Avalonia.Media.Imaging.Bitmap"),
    (r"\bBitmapImage\b", "Avalonia.Media.Imaging.Bitmap"),
    (r"\bImageSource = ", "Source = "),          # ImageBrush's and Image's property
    (r"\bImageSource\b", "IImage"),
    (r"Windows\.Foundation\.(Point|Size|Rect)\b", r"\1"),
    (r"Windows\.System\.VirtualKey\b", "Key"),
    (r"\bVirtualKey\b(?!\.)", "Key"),
    (r"Microsoft\.UI\.Xaml\.Controls\.Primitives\.", ""),
    (r"Microsoft\.UI\.Xaml\.Controls\.", ""),
    (r"Microsoft\.UI\.Xaml\.Media\.", ""),
    (r"Microsoft\.UI\.Xaml\.", ""),
    (r"\b(Shapes|Documents)\.(?=[A-Z])", ""),
    (r"Windows\.System\.VirtualKey\.", "Key."),
    (r"\bVirtualKey\.", "Key."),
    (r"\bKeyRoutedEventArgs\b", "KeyEventArgs"),
    (r"\bPointerRoutedEventArgs\b", "PointerEventArgs"),
    (r"\bRecordsView\.ShortReason\(", "AppState.ShortReason("),
    (r"\bUIElement\b", "Control"),
    (r"\bFrameworkElement\b", "Control"),
    (r"\bFontWeights\.", "FontWeight."),
    (r"\bMicrosoft\.UI\.Colors\.", "Colors."),
    (r"ToolTipService\.SetToolTip\(", "ToolTip.SetTip("),
    (r"\.Visibility = (.+?) \? Visibility\.Visible : Visibility\.Collapsed;", r".IsVisible = \1;"),
    (r"\.Visibility = Visibility\.Collapsed", ".IsVisible = false"),
    (r"\.Visibility = Visibility\.Visible", ".IsVisible = true"),
    (r"\bVisibility = Visibility\.Collapsed", "IsVisible = false"),
    (r"\bVisibility = Visibility\.Visible", "IsVisible = true"),
    (r"\.ActualWidth\b", ".Bounds.Width"),
    (r"\.ActualHeight\b", ".Bounds.Height"),
    (r"\bActualWidth\b", "Bounds.Width"),
    (r"\bActualHeight\b", "Bounds.Height"),
    (r"DispatcherQueue\.TryEnqueue\(", "Dispatcher.UIThread.Post("),
    # Avalonia.Controls.Shapes has a Path too: the file system's is named in full.
    (r"(?<![\w.])Path\.(?=[A-Z])", "System.IO.Path."),
    (r"\bFlyoutPlacementMode\.", "PlacementMode."),
    (r"\.Focus\(FocusState\.\w+\)", ".Focus()"),
    (r"\.ScrollableHeight\b", ".ScrollBarMaximum.Y"),
    (r"\.ScrollableWidth\b", ".ScrollBarMaximum.X"),
    (r"\.VerticalOffset\b", ".Offset.Y"),
    (r"\.HorizontalOffset\b", ".Offset.X"),
    (r"(\w+)\.StartBringIntoView\([^;]*\);", r"\1.BringIntoView();"),
    (r"\s*IsThumbToolTipEnabled = \w+,", ""),
    (r"\bStepFrequency = ([^,}]+)", r"SmallChange = \1, TickFrequency = \1, IsSnapToTickEnabled = true"),   # steps it snaps to
    (r"\.Visibility = (.+?) \? Visibility\.Collapsed : Visibility\.Visible;", r".IsVisible = !(\1);"),
    (r"Canvas\.SetZIndex\((\w+), (-?\w+)\)", r"\1.ZIndex = \2"),
    (r"\bnew PointCollection\b", "new List<Point>"),
    (r"\bPointCollection\b", "List<Point>"),
    (r"X1 = ([^,{}]+?), Y1 = ([^,{}]+?), X2 = ([^,{}]+?), Y2 = ([^,{}]+?)(?=[,}])", r"StartPoint = new Point(\1, \2), EndPoint = new Point(\3, \4)"),
    (r"StrokeStartLineCap = (PenLineCap\.\w+), StrokeEndLineCap = PenLineCap\.\w+", r"StrokeLineCap = \1"),
    (r"(\w+) = CapturePointer\((\w+)\.Pointer\);", r"\2.Pointer.Capture(this); \1 = true;"),
    (r"(?<![\w.])CapturePointer\((\w+)\.Pointer\);", r"\1.Pointer.Capture(this);"),
    (r"(?<![\w.])ReleasePointerCapture\((\w+)\.Pointer\);", r"\1.Pointer.Capture(null);"),
    (r"Microsoft\.UI\.Input\.InputKeyboardSource\.GetKeyStateForCurrentThread\(Key\.(\w+)\)\.HasFlag\(Windows\.UI\.Core\.CoreVirtualKeyStates\.Down\)",
     r"e.KeyModifiers.HasFlag(KeyModifiers.\1)"),   # the key state, from the key event itself
    (r"([\w\]\[.]+)\.StartBringIntoView\(new BringIntoViewOptions[^)]*\}\)", r"\1.BringIntoView()"),
    (r"(\w+)\.ChangeView\(null, ([^,]+), null(?:, \w+)?\);", r"\1.Offset = new Vector(\1.Offset.X, \2);"),
    (r"(?<![\w.])((?:Dighouse\.)?App)\.Window\.Bounds\b", r"(\1.Window?.Bounds ?? new Rect(0, 0, 1380, 880))"),   # no window yet: the first size
    (r"\bProtectedCursor = ", "Cursor = "),
    (r"InputSystemCursor\.Create\(InputSystemCursorShape\.(\w+)\)", r"new Cursor(StandardCursorType.\1)"),
    (r"(\w+)\.PreviewKeyDown \+= (\w+);", r"\1.Preview(\2);"),
    (r"(\w+)\.PreviewKeyDown \+= (\(_, e\) => \{[^\n]*\});", r"\1.Preview(\2);"),
    (r"\bKey\.NumberPad(\d)\b", r"Key.NumPad\1"),
    (r"\bKey\.Number(\d)\b", r"Key.D\1"),            # Avalonia names the digit keys D0 to D9
    (r"new MenuFlyoutItem \{ Text = ", "new MenuItem { Header = "),
    (r"\bMenuFlyoutItem\b", "MenuItem"),
    (r"Windows\.UI\.Text\.FontStyle\.", "FontStyle."),
    (r"(\w+)\.CharacterSpacing = (\d+);", r"\1.LetterSpacing = \2 / 1000.0 * \1.FontSize;"),
    (r",\s*IsThumbToolTipEnabled = \w+", ""),
    (r",\s*RequestedTheme = ElementTheme\.\w+", ""),
    (r"RequestedTheme = ElementTheme\.\w+,\s*", ""),
    (r"(\w+)\.Properties\.MouseWheelDelta\b", "(e.Delta.Y * 120)"),
    (r"(\w+)\.Properties\.IsHorizontalMouseWheel\b", "(e.Delta.Y == 0 && e.Delta.X != 0)"),
    (r"(\w+)\.CapturePointer\((\w+)\.Pointer\);", r"\2.Pointer.Capture(\1);"),
    (r"\(\(Control\)sender\)\.ReleasePointerCapture\((\w+)\.Pointer\);", r"\1.Pointer.Capture(null);"),
    (r"(\w+)\.ReleasePointerCapture\((\w+)\.Pointer\);", r"\2.Pointer.Capture(null);"),
    (r"\((\w+)\.X1, \1\.Y1, \1\.X2, \1\.Y2\) = \(([^,]+), ([^,]+), ([^,]+), ([^)]+)\);", r"(\1.StartPoint, \1.EndPoint) = (new Point(\2, \3), new Point(\4, \5));"),
    (r"new LinearGradientBrush \{ StartPoint = new Point\(([^)]*)\), EndPoint = new Point\(([^)]*)\)",
     r"new LinearGradientBrush { StartPoint = new RelativePoint(\1, RelativeUnit.Relative), EndPoint = new RelativePoint(\2, RelativeUnit.Relative)"),
    (r"new ImageBrush \{ Source = (?!\()", "new ImageBrush { Source = (IImageBrushSource)"),
    # WinUI scales and turns about a control's top left, Avalonia about its centre unless told.
    (r"(\w+)\.RenderTransform = ([^;]+);", r"\1.RenderTransform = \2; \1.RenderTransformOrigin = RelativePoint.TopLeft;"),
    (r"(?<![\w.])RenderTransform = (new \w+ \{[^{}]*\})", r"RenderTransform = \1, RenderTransformOrigin = RelativePoint.TopLeft"),
    (r"(?<![\w.])RenderTransform = ([^,;{}]+?)(?=\s*[,}])", r"RenderTransform = \1, RenderTransformOrigin = RelativePoint.TopLeft"),
    # Inside an Avalonia control "Theme" is its style theme: the app's is named in full.
    (r"(?<![\w.])Theme\.(?=[A-Z])", "Dighouse.Theme."),
    (r"(\w+)\.IsTextSelectionEnabled = true;", r"\1 = Ui.Selectable(\1);"),   # a selectable copy, same look
    (r"\bIsTextSelectionEnabled = true,?", ""),
    (r",\s*(Horizontal|Vertical)ScrollMode = ScrollMode\.\w+", ""),   # WinUI only: Avalonia scrolls by the bar setting
    (r"(Horizontal|Vertical)ScrollMode = ScrollMode\.\w+,\s*", ""),
]

# Words a person reads: Linux is neither a PC nor PowerShell.
WORDS = [
    (r"\b(this|your|the|a|the other) PC\b", r"\1 computer"),
    (r"\bGit for Windows\b", "Git"),
    (r"In PowerShell, type", "In a terminal, type"),
    (r"\bPowerShell\b", "a terminal"),
    (r"File Explorer", "the file manager"),
    (r"the Recycle Bin", "the Trash"),
]


def grids(text: str) -> str:
    """Avalonia's Grid has no corner radius or border: a grid made with them keeps its other settings, and is clipped to
    its bounds instead of rounded."""
    def one(m: re.Match) -> str:
        inner = re.sub(r"\s*CornerRadius = new CornerRadius\([^)]*\),?", "", m.group(1))
        inner = re.sub(r"\s*BorderBrush = [^,}]+,?", "", inner)
        inner = re.sub(r"\s*BorderThickness = new Thickness\([^)]*\),?", "", inner)
        inner = inner.strip().rstrip(",").strip()
        return "new Grid { " + (inner + ", " if inner else "") + "ClipToBounds = true }"
    text = re.sub(r"new Grid(?:\(\))? \{([^{}]*)\}", one, text)
    return re.sub(r"(Grid \w+ = )new\(\) \{([^{}]*)\}", lambda m: m.group(1) + one(re.match(r"(.*)", m.group(2), re.S)).replace("new Grid {", "new() {", 1), text)


def preview_blocks(text: str) -> str:
    """WinUI's PreviewKeyDown with a lambda over several lines becomes Ui.Preview(...)."""
    return re.sub(r"(?ms)^(\s*)(\w+)\.PreviewKeyDown \+= (\(_, e\) =>)\s*\n\1\{(.*?)\n\1\};",
                  r"\1\2.Preview(\3\n\1{\4\n\1});", text)


def port(text: str) -> str:
    lines = text.split("\n")
    body = [l for l in lines if not re.match(r"using (Microsoft\.|Windows\.)", l)]
    out = "\n".join(body)
    first = out.find("namespace ")
    out = USINGS + out[:first].lstrip("\n") + out[first:] if first >= 0 else USINGS + out
    out = preview_blocks(out)
    for pattern, repl in RULES:
        out = re.sub(pattern, repl, out)
    out = grids(out)
    out = re.sub(r"(\w+)\.Visibility(?= = )", r"\1.IsVisible", out)

    def words(m: re.Match) -> str:
        s = m.group(0)
        for pattern, repl in WORDS:
            s = re.sub(pattern, repl, s)
        return s
    # Only inside string literals: identifiers keep their names.
    out = re.sub(r'\$?"(?:[^"\\\n]|\\.)*"', words, out)
    return out


if __name__ == "__main__":
    src, dst = sys.argv[1], sys.argv[2]
    with open(src, encoding="utf-8") as f:
        text = f.read()
    text = port(text)
    # Then what a person ported by hand, kept in fixes.py so translating again gives the same file.
    sys.path.insert(0, __import__("os").path.dirname(__file__))
    from fixes import apply
    text = apply(__import__("os").path.basename(dst), text)
    with open(dst, "w", encoding="utf-8") as f:
        f.write(text)
