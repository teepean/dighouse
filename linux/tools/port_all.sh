#!/bin/sh
# Translate plan 3's screens again, from the Windows files, with port.py and fixes.py.
set -e
here="$(cd "$(dirname "$0")" && pwd)"
win="$here/../../windows/Dighouse.App/Views"
lin="$here/../Dighouse.Linux/Views"
for f in ChatView ChatView.Composer CommandPalette DataView Decide Decide.Card FindChat HomeView NewProjectView NewProjectView.Map \
         ProjectOverview Relief3D BlindTest ToolboxAct ToolboxView ToolboxView.Coverage Tutorial Where Workspace Workspace.Map \
         Workspace.Records Workspace.Sources; do
  python3 "$here/port.py" "$win/$f.cs" "$lin/$f.cs"
done
