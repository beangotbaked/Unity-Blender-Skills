# claude-video-ref

![Claude](https://img.shields.io/badge/Claude-Code_Skill-blue)
![License](https://img.shields.io/badge/license-MIT-green)
![Python](https://img.shields.io/badge/python-3.7%2B-blue)

A Claude Code skill that extracts actionable references from video links: URLs, workflows, code, UI patterns, and visual guidance.

**Use it to**: Make videos development resources. Extract every link mentioned, summarize technical workflows from visual content, and generate project-specific reference guides.

## Features

- 🎯 **URL Extraction**: Find every URL in video descriptions, transcripts, and on-screen text (via OCR)
- 📝 **Transcript Generation**: Auto-fetch English subtitles and clean them into readable text
- 🎬 **Keyframe Extraction**: Scene-detect ~15 representative frames from video content
- 📖 **OCR Analysis**: Read on-screen code, UI text, GitHub repos, and links from keyframes
- 🔗 **GitHub Path Detection**: Automatically identify repo references in video content
- 📊 **Structured Output**: JSON summary with all extracted data, organized by source

## Prerequisites

### System Dependencies

**Linux (Ubuntu/Debian, Arch, Fedora)**:
```bash
# Ubuntu/Debian
sudo apt-get install ffmpeg tesseract-ocr

# Arch
sudo pacman -S ffmpeg tesseract

# Fedora
sudo dnf install ffmpeg tesseract
```

**macOS** (via Homebrew):
```bash
brew install ffmpeg tesseract
```

**Windows** (via Chocolatey or manual install):
```powershell
choco install ffmpeg tesseract

# Or download:
# - ffmpeg: https://ffmpeg.org/download.html
# - tesseract: https://github.com/UB-Mannheim/tesseract/wiki
```

### Python Requirements

- Python 3.7+
- `yt-dlp` - YouTube/TikTok/Vimeo video downloader
- `pytesseract` - Python OCR interface
- `pillow` - Image processing

## Installation

### Quick Start (One-liner)

**Linux/macOS**:
```bash
bash scripts/install.sh
```

**Windows**:
```powershell
powershell -ExecutionPolicy Bypass -File scripts/install.ps1
```

### Manual Installation

1. **Clone or download** this repository
2. **Run the installer**:
   - Choose global install (`~/.claude/skills/video-ref`) or local (`./.claude/skills/video-ref`)
   - Installer verifies Python dependencies and system tools
3. **Verify**:
   ```bash
   python3 scripts/extract_video_ref.py --check-deps
   ```

All dependencies should show ✓.

## Usage

### As a Claude Code Skill

Invoke the skill in Claude Code when you want to extract video content:

```
/video-ref https://www.youtube.com/watch?v=...
```

Supported URLs:
- YouTube: `https://www.youtube.com/watch?v=...`
- TikTok: `https://www.tiktok.com/@.../video/...`
- Vimeo: `https://vimeo.com/...`
- Local files: `./path/to/video.mp4` or `.mkv`

### Direct Python Script

```bash
python3 scripts/extract_video_ref.py "https://www.youtube.com/watch?v=..." --output .video-ref-cache/

# Check dependencies
python3 scripts/extract_video_ref.py --check-deps
```

### Output

After running, the skill generates:

```
.video-ref-cache/
├── summary.json           # Main output: metadata, URLs, transcript, keyframes
├── frames/
│   ├── frame_0001.png     # Extracted keyframes
│   ├── frame_0002.png
│   └── ...
└── transcript.txt         # Cleaned subtitle text (if available)
```

**summary.json structure**:
```json
{
  "title": "Video Title",
  "url": "https://...",
  "duration_seconds": 1234,
  "transcript": "Cleaned transcript text...",
  "urls_discovered": {
    "total": 5,
    "from_description": ["https://..."],
    "from_transcript": ["https://..."],
    "from_ocr": ["https://... (found on screen)"]
  },
  "keyframes": {
    "total": 12,
    "paths": ["frame_0001.png", ...],
    "ocr_analysis": {
      "frame_0001.png": {
        "urls": ["https://..."],
        "github": ["github.com/owner/repo"],
        "text_sample": "Sample OCR text from frame...",
        "has_code": true
      }
    }
  }
}
```

## Examples

### YouTube Tutorial

```
/video-ref https://www.youtube.com/watch?v=jNQXAC9IVRw

# Claude extracts:
# - Video title and description
# - All linked URLs (from description + transcript)
# - Keyframes with technical diagrams
# - Code snippets visible on screen
# - Generates a reference guide for your project
```

### Local Video File

```
/video-ref ./my-workflow-demo.mp4

# Claude analyzes your local recording:
# - Extracts workflow steps from keyframes
# - Reads any on-screen notes or code
# - Identifies GitHub repos mentioned
# - Creates a reusable reference
```

## Troubleshooting

### "yt-dlp not found"
```bash
pip install yt-dlp
```

### "ffmpeg not found"
Follow the system-specific instructions above, or:
- Ubuntu: `sudo apt-get install ffmpeg`
- macOS: `brew install ffmpeg`
- Windows: `choco install ffmpeg` or download from ffmpeg.org

### "tesseract not found"
OCR will be skipped, but the skill still works. Install tesseract:
- Ubuntu: `sudo apt-get install tesseract-ocr`
- macOS: `brew install tesseract`
- Windows: `choco install tesseract` or download from GitHub

## License

MIT © 2026 Zane Kuchar
