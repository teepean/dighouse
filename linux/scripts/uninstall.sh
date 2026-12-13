#!/bin/sh
# Remove Dighouse for Linux, as install.sh put it. Your projects (~/Dighouse), settings and downloads stay.
set -eu
prefix="${PREFIX:-$HOME/.local}"
rm -rf "$prefix/share/dighouse-app"
rm -f "$prefix/bin/dighouse" "$prefix/share/applications/dighouse.desktop" "$prefix/share/icons/hicolor/256x256/apps/dighouse.png"
echo "Dighouse is removed. Your projects in ~/Dighouse, and Dighouse's settings in ~/.local/share/dighouse, stay."
