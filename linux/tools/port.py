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
    (r"\bIsTextSelectionEnabled = true,?", ""),
    (r",\s*(Horizontal|Vertical)ScrollMode = ScrollMode\.\w+", ""),   # WinUI only: Avalonia scrolls by the bar setting
    (r"(Horizontal|Vertical)ScrollMode = ScrollMode\.\w+,\s*", ""),
]

# Words a person reads: Linux is neither a PC nor PowerShell.
WORDS = [
    (r"\b(this|your|the|a) PC\b", r"\1 computer"),
    (r"In PowerShell, type", "In a terminal, type"),
    (r"\bPowerShell\b", "a terminal"),
    (r"File Explorer", "the file manager"),
    (r"the Recycle Bin", "the Trash"),
]


def port(text: str) -> str:
    lines = text.split("\n")
    body = [l for l in lines if not re.match(r"using (Microsoft\.|Windows\.)", l)]
    out = "\n".join(body)
    first = out.find("namespace ")
    out = USINGS + out[:first].lstrip("\n") + out[first:] if first >= 0 else USINGS + out
    for pattern, repl in RULES:
        out = re.sub(pattern, repl, out)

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
    with open(dst, "w", encoding="utf-8") as f:
        f.write(port(text))
