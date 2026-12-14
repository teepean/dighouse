"""What port.py cannot know, per file: replacements applied after the translation, so that translating a Windows
screen again gives the same Linux file. Each entry is (exact text in the translated file, what it becomes). A fix
whose text is missing stops the translation, so a change on the Windows side is noticed."""

FIXES: dict[str, list[tuple[str, str]]] = {}


def fix(name: str, old: str, new: str) -> None:
    FIXES.setdefault(name, []).append((old, new))


REFIXES: dict[str, list[tuple[str, str]]] = {}


def refix(name: str, pattern: str, new: str) -> None:
    """A fix by pattern (regular expression, over lines), for a block whose exact text is long."""
    REFIXES.setdefault(name, []).append((pattern, new))


def apply(name: str, text: str) -> str:
    import re
    for old, new in FIXES.get(name, []):
        if old not in text:
            raise SystemExit(f"fixes.py: {name}: not found: {old[:80]!r}")
        text = text.replace(old, new)
    for pattern, new in REFIXES.get(name, []):
        text, count = re.subn(pattern, new, text, flags=re.S | re.M)
        if count == 0:
            raise SystemExit(f"fixes.py: {name}: pattern found nothing: {pattern[:80]!r}")
    return text


# Plan 2's screens (WelcomeView, Settings, MainView) were edited by hand after translating and are not listed here.

fix("Decide.cs", "void Keys(object sender, Input.KeyEventArgs e)", "void Keys(object? sender, KeyEventArgs e)")

fix("Tutorial.cs", "        Storyboard? breathing;", "        System.Threading.CancellationTokenSource? breathing;")
fix("Tutorial.cs", "                breathing?.Stop();\n            };", "                breathing?.Cancel();\n            };")
fix("Tutorial.cs", "            if (on == (ring.Visibility == Visibility.Visible)) return;", "            if (on == ring.IsVisible) return;")
fix("Tutorial.cs", "            Automation.AutomationProperties.SetHelpText", "            AutomationProperties.SetHelpText")
fix("Tutorial.cs", """            breathing?.Stop();
            if (!on || Motion.Reduce) return;
            var pulse = new DoubleAnimation { From = 1, To = 0.45, Duration = TimeSpan.FromSeconds(0.9), AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
            Storyboard.SetTarget(pulse, ring);
            Storyboard.SetTargetProperty(pulse, "Opacity");
            breathing = new Storyboard { Children = { pulse } };
            breathing.Begin();""", """            breathing?.Cancel();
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
            _ = pulse.RunAsync(ring, breathing.Token);""")

fix("Workspace.Map.cs", "    readonly CompositeTransform move = new();", "    readonly MatrixTransform move = new();   // Linux: scale, then move, as WinUI's CompositeTransform")
fix("Workspace.Map.cs", "        (move.ScaleX, move.ScaleY, move.TranslateX, move.TranslateY) = (zoom, zoom, origin.X + pan.X, origin.Y + pan.Y);",
    "        move.Matrix = Matrix.CreateScale(zoom, zoom) * Matrix.CreateTranslation(origin.X + pan.X, origin.Y + pan.Y);")

fix("Workspace.Sources.cs", "    WebView2? web;", "    NativeWebView? web;   // Linux: Avalonia's web view (WebKitGTK), browsing the open web as WebView2 does")
fix("Workspace.Sources.cs", """            try { text = Json.Parse(await web.ExecuteScriptAsync("document.body ? document.body.innerText : ''")).Str(); } catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException) { }""",
    """            try
            {
                // WebView2 hands back JSON; WebKitGTK may hand back the text itself.
                var said = await web.InvokeScript("document.body ? document.body.innerText : ''");
                text = said is null ? null : Json.Parse(said)?.Str() ?? said;
            }
            catch (Exception e) when (e is InvalidOperationException or System.Text.Json.JsonException) { }""")
fix("Workspace.Sources.cs", "                web = new WebView2();",
    """                if (!WebPage.WebKitPresent()) { handProblem = "Pages open here with WebKitGTK, which did not start. Open it in your browser instead."; App.BrowserUrl = null; return root; }
                web = new NativeWebView();
                web.EnvironmentRequested += (_, e) => WebPage.Offscreen(e);   // drawn under Back to the list, not over it""")
fix("Workspace.Sources.cs", "            (browser.Visibility, list.Visibility) = (Visibility.Visible, Visibility.Collapsed);", "            (browser.IsVisible, list.IsVisible) = (true, false);")
fix("Workspace.Sources.cs", "        (browser.Visibility, list.Visibility) = (Visibility.Collapsed, Visibility.Visible);", "        (browser.IsVisible, list.IsVisible) = (false, true);")

# The chat's message box: files dropped on it, the scroll to the box only while typing, files chosen.
fix("ChatView.Composer.cs", "box.BringIntoViewRequested += (_, e) =>", "box.AddHandler(RequestBringIntoViewEvent, (_, e) =>")
refix("ChatView.Composer.cs", r"(box\.AddHandler\(RequestBringIntoViewEvent, \(_, e\) => \{[^\n]*\});", r"\1);")
fix("ChatView.Composer.cs", ", AllowDrop = true,", ",")
refix("ChatView.Composer.cs", r"^        frame\.DragOver \+= \(_, e\) =>.*?^        frame\.Drop \+= async \(_, e\) =>.*?^        \};\n",
      "        Files.AcceptDrops(frame, on => frame.BorderBrush = on ? Dighouse.Theme.Accent : Dighouse.Theme.Line,\n"
      "            paths => { foreach (var path in paths) Chat.Attach(path); return Task.CompletedTask; });\n")
refix("ChatView.Composer.cs", r"^        var picker = new Windows\.Storage\.Pickers\.FileOpenPicker\(\);\n.*?PickMultipleFilesAsync\(\)\) Chat\.Attach\(file\.Path\);",
      "        foreach (var file in await Files.PickMany()) Chat.Attach(file);")

fix("ChatView.cs", """        var data = new DataPackage();
        data.SetText(text);
        Clipboard.SetContent(data);""", "        Dighouse.Clip.Copy(text);")

# The Data tab: a file of the person's own dropped or chosen, and the zip saved where they choose.
refix("DataView.cs", r"^        row\.AllowDrop = true;\n.*?^        row\.Drop \+= async \(_, e\) =>.*?^        \};\n",
      "        Files.AcceptDrops(row, on => row.BorderBrush = on ? Dighouse.Theme.Accent : Dighouse.Theme.Clear,\n"
      "            async paths => await Import(paths[0]));\n")
refix("DataView.cs", r"^        var picker = new Windows\.Storage\.Pickers\.FileOpenPicker\(\);\n.*?return \(await picker\.PickSingleFileAsync\(\)\)\?\.Path;",
      "        return await Files.PickOne(extensions);")
refix("DataView.cs", r"^        var picker = new Windows\.Storage\.Pickers\.FileSavePicker \{ SuggestedFileName = (.*?) \};\n.*?if \(await picker\.PickSaveFileAsync\(\) is not \{ \} file\) return;",
      r'        if (await Files.SaveAs(\1, "Zip", ".zip") is not { } file) return;')
fix("DataView.cs", "await App.ExportProject(project, file.Path)", "await App.ExportProject(project, file)")
refix("DataView.cs", r"Dispatcher\.UIThread\.Post\(Microsoft\.UI\.Dispatching\.DispatcherQueuePriority\.Low, \(\) =>(.*?)^        \}\);",
      r"Dispatcher.UIThread.Post(() =>\1        }, DispatcherPriority.Background);")

# Decide: the keys reach it from anywhere in the window, on their way in; its card's own Key method hides the enum.
# Decide takes the window's keys while it is in the window, and lets them go from that same window when it leaves:
# by the time Avalonia's Unloaded comes, the control no longer knows its window.
fix("Decide.cs", "        Loaded += (_, _) => { if (XamlRoot?.Content is Control root) root.Preview(Keys); };",
    """        TopLevel? keysFrom = null;
        AttachedToVisualTree += (_, _) =>
        {
            keysFrom = TopLevel.GetTopLevel(this);
            keysFrom?.AddHandler(KeyDownEvent, Keys, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        };
        DetachedFromVisualTree += (_, _) => { keysFrom?.RemoveHandler(KeyDownEvent, Keys); keysFrom = null; };""")
fix("Decide.cs", "        Unloaded += (_, _) => { if (XamlRoot?.Content is Control root) root.PreviewKeyDown -= Keys; };\n", "")
fix("Decide.cs", "void Keys(object? sender, KeyEventArgs e)\n    {", "void Keys(object? sender, KeyEventArgs e)\n    {\n        if (VisualRoot is null) return;   // closed: the keys are the window's")
fix("Decide.Card.cs", "(int)Key.D1", "(int)Avalonia.Input.Key.D1")
fix("Decide.Card.cs", "if (key == Key.D)", "if (key == Avalonia.Input.Key.D)")

fix("ToolboxView.cs", "        if (picture is Avalonia.Media.Imaging.Bitmap bitmap) bitmap.DecodePixelWidth = (int)(104 * Dighouse.Theme.Scale);\n", "")

# The locator map: Avalonia's Grid has no corner or border of its own.
refix("Where.cs", r"^        CornerRadius = new CornerRadius\(9\);\n        BorderBrush = Dighouse\.Theme\.Line;\n        BorderThickness = new Thickness\(1\);\n",
      "        ClipToBounds = true;   // Linux: a Grid has no rounded border of its own\n")

# The workspace map: the wheel's own event, and the large slice in a window of its own (Avalonia has no ContentDialog).
fix("Workspace.Map.cs", "void Wheel(object sender, PointerEventArgs e)", "void Wheel(object? sender, PointerWheelEventArgs e)")
fix("Workspace.Map.cs", "var delta = (e.Delta.Y * 120);", "var delta = (e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X) * 120;")
refix("Workspace.Map.cs", r"^        var dialog = new ContentDialog\n        \{\n            Title = \"Slice\", Content = (.*?),\n.*?^        await dialog\.ShowAsync\(\);",
      r"""        var dialog = new Window
        {
            Title = "Slice", Content = new Border { Padding = new Thickness(20), Child = \1 },
            SizeToContent = SizeToContent.WidthAndHeight, Background = Dighouse.Theme.Bg, WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        await dialog.ShowDialog(Dighouse.App.Window);""")
fix("DataView.cs", "        if (File.Exists(file.Path)) Dighouse.App.RevealFile(file.Path);", "        if (File.Exists(file)) Dighouse.App.RevealFile(file);")


# New project map, Linux only: the Finnish laser files on this computer (Views/NewProjectView.Finland.cs, kept by hand).
fix("NewProjectView.Map.cs", "    sealed class AreaMap : View", "    sealed partial class AreaMap : View")
fix("NewProjectView.Map.cs", """            web.Heard += message => Dispatcher.UIThread.Post(() => Heard(message));
""", """            web.Heard += message => Dispatcher.UIThread.Post(() => Heard(message));
            AttachedToVisualTree += (_, _) => { FinnishLidarSettings.Changed += FinnishChanged; _ = LoadFinnish(); };
            DetachedFromVisualTree += (_, _) => FinnishLidarSettings.Changed -= FinnishChanged;
""")
fix("NewProjectView.Map.cs", """                    else Go(world: true, now: true);
""", """                    else Go(world: true, now: true);
                    _ = LoadFinnish();
""")
fix("NewProjectView.Map.cs", """                case "survey" when""", """                case "sheet" when At(m) is { } at:
                    shown = new Picked("A laser file on this computer", [FinnishLidar.Describe(m)], at.lat, at.lon);
                    Later();
                    break;
                case "survey" when""")
fix("NewProjectView.Map.cs", """                ["area"] = owner.Numbers is { } n ? Numbers(n) : null,
""", """                ["area"] = owner.Numbers is { } n ? Numbers(n) : null,
                ["finnish"] = FinnishLidar.Layer(finnish, finnishOn),
""")
fix("NewProjectView.Map.cs", """            corner.Add(Ui.Box(Ui.V(6, counting.ToArray()), Dighouse.Theme.Black(0.7), 10, new Thickness(10)).Left());""",
    """            corner.Add(FinnishPanel());
            corner.Add(Ui.Box(Ui.V(6, counting.ToArray()), Dighouse.Theme.Black(0.7), 10, new Thickness(10)).Left());""")
