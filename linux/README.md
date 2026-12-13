# Dighouse for Linux

The Windows app (`windows/`) on Linux: the same screens, words and keys, drawn with [Avalonia](https://avaloniaui.net)
on the Windows app's own logic (`windows/Dighouse.Core`). Projects are the same folders as on a Mac or PC.

## Install

You need the .NET 10 SDK to build it, and `uv` for the archaeology tools (as on the other systems).

~~~sh
linux/scripts/install.sh       # into ~/.local: the app, its tools, a `dighouse` command and a menu entry
linux/scripts/uninstall.sh     # removes them; your projects in ~/Dighouse stay
~~~

On its first launch the welcome guide prepares the tools with uv, as on Windows. Claude Code is found in
`~/.local/bin` or on the PATH. Dighouse does not install Codex or uv on Linux: install them yourself.

Tried on CachyOS (Arch) with KDE Plasma on Wayland (through XWayland), an NVIDIA card. It needs XWayland on a Wayland
desktop, and WebKitGTK 4.1 for the New project map, Turn it in 3D and the Sources pages.

## What differs from Windows

- The desktop draws the window's title bar; notifications go through `notify-send`; the computer is kept awake with
  `systemd-inhibit` while work runs; a removed project goes to the Trash (`gio trash`); files are shown in the file
  manager through its freedesktop service.
- The words say "computer", "terminal", "file manager" and "Trash" where Windows says PC, PowerShell, File Explorer and
  Recycle Bin.
- Web pages are drawn by WebKitGTK in its offscreen mode, so the app's controls show above them. Its GPU-buffer
  renderer is off (it drew nothing on an NVIDIA card).
- Not here yet: one-press updates (no Linux release to update from), the OneDrive notice (it has no meaning here).

## For developers

~~~sh
dotnet test linux/Dighouse.Linux.Tests                                      # the Linux app, headless
dotnet test windows/Dighouse.Tests -p:EnableWindowsTargeting=true          # the shared logic, on Linux too
DIGHOUSE_HOME=/tmp/try dotnet run --project linux/Dighouse.Linux            # a first run in an empty home
~~~

The screens of plan 3 (Home, the workspace, Decide, chat and the rest) are made from the Windows files:
`linux/tools/port_all.sh` translates them with `linux/tools/port.py` (the regular differences between WinUI and
Avalonia) and `linux/tools/fixes.py` (what a person ported by hand, failing loudly when the Windows text it fixes
changes). Change a screen there, not in the generated file. The helpers, the app, the welcome guide, the main window and
Settings (`Ui.cs`, `Theme.cs`, `Controls/`, `App.cs`, `Views/WelcomeView.cs`, `MainView*.cs`, `SettingsView*.cs`) were
ported once and are kept by hand beside their Windows twins. `linux/SPIKE.md` says how the web view was chosen;
`linux/screens/` holds screenshots.
