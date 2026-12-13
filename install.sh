#!/usr/bin/env bash
# Blender/Unity Skills installer.
#   ./install.sh /path/to/project    -> <project>/.claude/
#   ./install.sh --global            -> ~/.claude/
#   add --yes to skip the CLAUDE.md import prompt (answers yes)
set -euo pipefail

SRC="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DEST=""
YES=0
for arg in "$@"; do
  case "$arg" in
    --global) DEST="$HOME" ;;
    --yes|-y) YES=1 ;;
    -h|--help) sed -n '2,5p' "$0"; exit 0 ;;
    *) DEST="$arg" ;;
  esac
done
if [[ -z "$DEST" ]]; then
  echo "Usage: $0 <project-dir> | --global [--yes]" >&2
  exit 1
fi
DEST="$(cd "$DEST" && pwd)"
CLAUDE_DIR="$DEST/.claude"
BUNDLE="$CLAUDE_DIR/blender-unity-skills"

mkdir -p "$CLAUDE_DIR/commands" "$BUNDLE"
cp "$SRC"/.claude/commands/*.md "$CLAUDE_DIR/commands/"
rm -rf "$BUNDLE/scripts" "$BUNDLE/unity"
cp -R "$SRC/scripts" "$SRC/unity" "$BUNDLE/"
cp "$SRC/CLAUDE.md" "$BUNDLE/CLAUDE.md"
find "$BUNDLE" -name "__pycache__" -type d -prune -exec rm -rf {} +

echo "✅ Installed $(ls "$SRC"/.claude/commands/*.md | wc -l | tr -d ' ') commands → $CLAUDE_DIR/commands"
echo "✅ Scripts + Unity bridge + rules → $BUNDLE"

# Optional: import the shared rules from the project's (or global) CLAUDE.md
if [[ "$DEST" == "$HOME" ]]; then TARGET_MD="$CLAUDE_DIR/CLAUDE.md"; IMPORT="@~/.claude/blender-unity-skills/CLAUDE.md"
else TARGET_MD="$DEST/CLAUDE.md"; IMPORT="@.claude/blender-unity-skills/CLAUDE.md"; fi
if [[ -f "$TARGET_MD" ]] && grep -qF "$IMPORT" "$TARGET_MD"; then
  echo "ℹ️  $TARGET_MD already imports the rules"
else
  ans="n"
  if [[ $YES -eq 1 ]]; then ans="y"
  elif [[ -t 0 ]]; then read -r -p "Add '$IMPORT' to $TARGET_MD so the rules always load? [y/N] " ans; fi
  if [[ "$ans" =~ ^[Yy] ]]; then
    printf '\n# Blender/Unity Skills rules\n%s\n' "$IMPORT" >> "$TARGET_MD"
    echo "✅ Added import to $TARGET_MD"
  else
    echo "ℹ️  Skipped. Each command restates the key rules, so this is optional."
  fi
fi
echo "Next: connect Blender MCP and/or Unity MCP (see README), then try /unity-scene-auditor or /blender-to-unity-qc."
