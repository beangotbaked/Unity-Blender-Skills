#!/bin/bash
set -e

echo "================================"
echo "Claude Video Reference Installer"
echo "================================"
echo ""

INSTALL_GLOBAL=false
INSTALL_LOCAL=false

if [ $# -eq 0 ]; then
    echo "Choose installation scope:"
    echo "  1) Global (~/.claude/skills/video-ref)"
    echo "  2) Local project (.claude/skills/video-ref)"
    read -p "Select [1-2]: " choice
    case $choice in
        1) INSTALL_GLOBAL=true ;;
        2) INSTALL_LOCAL=true ;;
        *) echo "Invalid choice"; exit 1 ;;
    esac
elif [ "$1" == "--global" ]; then
    INSTALL_GLOBAL=true
elif [ "$1" == "--local" ]; then
    INSTALL_LOCAL=true
else
    echo "Usage: $0 [--global|--local]"
    exit 1
fi

echo ""
echo "Checking system dependencies..."
echo ""

# Check ffmpeg
if command -v ffmpeg &> /dev/null; then
    echo "✓ ffmpeg is installed"
else
    echo "✗ ffmpeg not found. Install with:"
    if [[ "$OSTYPE" == "linux-gnu"* ]]; then
        echo "  Ubuntu/Debian: sudo apt-get install ffmpeg"
        echo "  Arch: sudo pacman -S ffmpeg"
        echo "  Fedora: sudo dnf install ffmpeg"
    elif [[ "$OSTYPE" == "darwin"* ]]; then
        echo "  macOS: brew install ffmpeg"
    fi
    echo ""
fi

# Check tesseract
if command -v tesseract &> /dev/null; then
    echo "✓ tesseract is installed"
else
    echo "✗ tesseract not found. Install with:"
    if [[ "$OSTYPE" == "linux-gnu"* ]]; then
        echo "  Ubuntu/Debian: sudo apt-get install tesseract-ocr"
        echo "  Arch: sudo pacman -S tesseract"
        echo "  Fedora: sudo dnf install tesseract"
    elif [[ "$OSTYPE" == "darwin"* ]]; then
        echo "  macOS: brew install tesseract"
    fi
    echo ""
fi

# Check Python 3
if command -v python3 &> /dev/null; then
    PY_VERSION=$(python3 --version | awk '{print $2}')
    echo "✓ Python 3 is installed ($PY_VERSION)"
else
    echo "✗ Python 3 not found. Install from https://www.python.org/"
    exit 1
fi

echo ""
echo "Installing Python dependencies..."
python3 -m pip install -q yt-dlp pytesseract pillow 2>&1 | grep -v "already satisfied" || true
echo "✓ Python packages installed (yt-dlp, pytesseract, pillow)"

echo ""
echo "Installing skill files..."

SCRIPT_DIR="$( cd "$( dirname "${BASH_SOURCE[0]}" )" && pwd )"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"

if [ "$INSTALL_GLOBAL" = true ]; then
    TARGET_DIR="$HOME/.claude/skills/video-ref"
elif [ "$INSTALL_LOCAL" = true ]; then
    TARGET_DIR="$REPO_ROOT/.claude/skills/video-ref"
fi

mkdir -p "$TARGET_DIR"
cp -r "$REPO_ROOT/.claude/skills/video-ref"/* "$TARGET_DIR/" 2>/dev/null || true
cp "$REPO_ROOT/scripts/extract_video_ref.py" "$TARGET_DIR/" 2>/dev/null || true

echo "✓ Installed to $TARGET_DIR"

echo ""
echo "Verifying installation..."
python3 "$REPO_ROOT/scripts/extract_video_ref.py" --check-deps
echo ""
echo "================================"
echo "✓ Installation complete!"
echo "================================"
echo ""
echo "Usage:"
echo "  /video-ref https://www.youtube.com/watch?v=..."
echo "  /video-ref ./local-video.mp4"
echo ""
