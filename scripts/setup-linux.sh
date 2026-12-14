#!/usr/bin/env bash
# Set up Dighouse's archaeology tools on Linux, for Claude Code. Safe to run again.
#
#   ./scripts/setup-linux.sh
#
# It installs the tools' Python packages with uv, registers the tool server with Claude Code for your user, and links
# the Dighouse skill into ~/.claude/skills so Claude Code knows how to run a search. Nothing else on the computer changes.
set -euo pipefail

REPO="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

if ! command -v uv >/dev/null 2>&1; then
  echo "uv is needed to install the tools. Install it with your package manager (for example: sudo pacman -S uv," >&2
  echo "or: curl -LsSf https://astral.sh/uv/install.sh | sh), then run this again." >&2
  exit 1
fi

echo "Installing the tools' packages..."
uv sync --project "$REPO" --quiet

if command -v claude >/dev/null 2>&1; then
  if claude mcp get dighouse >/dev/null 2>&1; then
    echo "Claude Code already has the dighouse tools."
  else
    claude mcp add --scope user dighouse -- uv run --directory "$REPO" dighouse-tools
    echo "Registered the dighouse tools with Claude Code."
  fi
  mkdir -p "$HOME/.claude/skills"
  ln -sfn "$REPO/skills/dighouse" "$HOME/.claude/skills/dighouse"
  echo "Linked the Dighouse skill into ~/.claude/skills."
else
  echo "Claude Code was not found. Install it (https://docs.claude.com/en/docs/claude-code/setup), then run this again."
  echo "Any other harness that speaks MCP can start the tools with: uv run --directory \"$REPO\" dighouse-tools"
fi

cat <<EOF

Done. To start a search:
  mkdir -p ~/Dighouse && cd ~/Dighouse && claude
and ask, for example: "Use the dighouse skill. Make a project for <a place> and look at the ground there."
Projects go in ~/Dighouse; downloads are cached in \${XDG_CACHE_HOME:-~/.cache}/dighouse. See docs/LINUX.md.
EOF
