---
name: video-ref
trigger: "When the user shares a video URL (YouTube, TikTok, Vimeo) or a local video file (.mp4, .mkv) as a development reference, inspect it to extract every URL mentioned, summarize visual/technical workflows, and generate an actionable reference guide."
allowed-tools: ["Bash(python3 *)", "Read", "Glob"]
---

# Video Reference Extractor

Extract actionable references from video links: URLs, workflows, code, and UI patterns.

## How it works

When invoked with a video URL or local file path:

1. **Run extraction**: Execute `python3 scripts/extract_video_ref.py "<URL>" --output .video-ref-cache/`
   - Fetches video metadata, description, chapters, and English subtitles
   - Extracts all URLs from description and transcript
   - Downloads and scene-detects keyframes (capped at ~15 frames)
   - Runs OCR on frames to find on-screen URLs, repo paths, code, and UI text
   - Outputs `summary.json` with all discovered references

2. **Inspect results**: Use the `Read` tool to load `.video-ref-cache/summary.json` and examine extracted frames in `.video-ref-cache/frames/` (focus on frames flagged with URLs or code)

3. **Synthesize reference**: Summarize the transcript, all discovered URLs (grouped by description, transcript, OCR), visual workflows, and any code or UI patterns visible on screen. Tailor the guide to the current project context.

## Setup

Before first use, install dependencies:
- **Linux/macOS**: `bash scripts/install.sh`
- **Windows**: `powershell -ExecutionPolicy Bypass -File scripts/install.ps1`

Requires: `yt-dlp`, `ffmpeg`, `tesseract`, Python 3.7+, and pip packages: `yt-dlp`, `pytesseract`, `pillow`.

## Example invocation

```
/video-ref https://www.youtube.com/watch?v=...
```

The skill will extract the video, build a cache, and return a comprehensive reference guide with all discovered URLs, transcripts, workflows, and visual patterns.
