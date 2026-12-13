#!/bin/sh
# Install Dighouse for Linux for you alone: the app, the archaeology tools beside it (as the Windows installer and the
# Mac bundle carry them), a command and an entry in the application menu. Nothing outside PREFIX changes.
#
#   linux/scripts/install.sh            # into ~/.local
#   PREFIX=/opt/dighouse linux/scripts/install.sh
#
# Needs the .NET 10 SDK to build; the installed app carries its own runtime. The tools are prepared with uv on the
# first launch, as on Windows.
set -eu
repo="$(cd "$(dirname "$0")/../.." && pwd)"
prefix="${PREFIX:-$HOME/.local}"
app="$prefix/share/dighouse-app"

echo "Building Dighouse for Linux…"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
dotnet publish "$repo/linux/Dighouse.Linux" -c Release -r linux-x64 --self-contained -o "$tmp/publish" -v q -nologo >/dev/null

# The tools beside the app: the app finds them at tools/ (Setup.ToolsSource) and prepares them on its first launch.
mkdir -p "$tmp/publish/tools"
cp -r "$repo/src" "$tmp/publish/tools/src"
find "$tmp/publish/tools/src" -name __pycache__ -type d -prune -exec rm -rf {} +
cp "$repo/pyproject.toml" "$repo/uv.lock" "$repo/README.md" "$repo/skills/dighouse/SKILL.md" "$tmp/publish/tools/"

# Put the new copy in place in one step: an old copy is moved aside first and removed once the new one is there.
mkdir -p "$prefix/share" "$prefix/bin" "$prefix/share/applications" "$prefix/share/icons/hicolor/256x256/apps"
[ -d "$app" ] && mv "$app" "$app.old"
mv "$tmp/publish" "$app"
rm -rf "$app.old"

cat > "$prefix/bin/dighouse" <<LAUNCH
#!/bin/sh
exec "$app/Dighouse" "\$@"
LAUNCH
chmod +x "$prefix/bin/dighouse"

cp "$repo/app/Resources/AppIcon-1024.png" "$prefix/share/icons/hicolor/256x256/apps/dighouse.png"
cat > "$prefix/share/applications/dighouse.desktop" <<DESKTOP
[Desktop Entry]
Type=Application
Name=Dighouse
Comment=Search open lidar for places people built
Exec=$app/Dighouse
Icon=dighouse
Categories=Science;Education;Geography;
Terminal=false
StartupWMClass=Dighouse
DESKTOP
command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database "$prefix/share/applications" >/dev/null 2>&1 || true

echo "Installed in $app."
echo "Start it from the application menu, or with: $prefix/bin/dighouse"
echo "To remove it: linux/scripts/uninstall.sh (your projects in ~/Dighouse stay)."
