#!/usr/bin/env python3
"""
Extract video references: metadata, URLs, transcripts, keyframes, and OCR text.

Usage:
  python3 extract_video_ref.py "<URL_or_path>" --output <output_dir>
  python3 extract_video_ref.py --check-deps

Outputs:
  <output_dir>/summary.json - metadata, transcript, URLs, frame paths
  <output_dir>/frames/*.png - extracted keyframes (with OCR if available)
  <output_dir>/transcript.txt - cleaned transcript
"""

import json
import os
import re
import sys
import shutil
import subprocess
import tempfile
import logging
from pathlib import Path
from urllib.parse import urlparse
from typing import Dict, List, Any

logging.basicConfig(
    level=logging.INFO,
    format="[%(levelname)s] %(message)s"
)
logger = logging.getLogger(__name__)


def check_command_exists(cmd: str) -> bool:
    """Check if a command is available on the system."""
    return shutil.which(cmd) is not None


def check_deps() -> bool:
    """Check if all required dependencies are installed."""
    deps = {
        "yt-dlp": lambda: check_command_exists("yt-dlp"),
        "ffmpeg": lambda: check_command_exists("ffmpeg"),
        "tesseract": lambda: check_command_exists("tesseract"),
    }

    all_ok = True
    for dep, check in deps.items():
        status = "✓" if check() else "✗"
        print(f"{status} {dep}")
        if not check():
            all_ok = False

    try:
        import yt_dlp
        print("✓ yt-dlp (Python)")
    except ImportError:
        print("✗ yt-dlp (Python)")
        all_ok = False

    try:
        import pytesseract
        print("✓ pytesseract")
    except ImportError:
        print("✗ pytesseract")
        all_ok = False

    try:
        from PIL import Image
        print("✓ Pillow")
    except ImportError:
        print("✗ Pillow")
        all_ok = False

    return all_ok


def extract_urls_from_text(text: str) -> List[str]:
    """Extract and deduplicate URLs from text using regex."""
    if not text:
        return []

    url_pattern = r'https?://[^\s\])"\'<>]+'
    matches = re.findall(url_pattern, text)
    return list(dict.fromkeys(matches))


def extract_github_paths(text: str) -> List[str]:
    """Extract GitHub repo paths (owner/repo) from text."""
    if not text:
        return []

    github_pattern = r'github\.com/([a-zA-Z0-9_-]+/[a-zA-Z0-9_-]+)'
    matches = re.findall(github_pattern, text)
    return [f"github.com/{m}" for m in dict.fromkeys(matches)]


def fetch_video_metadata(url_or_path: str) -> Dict[str, Any]:
    """Fetch video metadata, description, and subtitles using yt-dlp."""
    logger.info(f"Fetching metadata from {url_or_path}...")

    if not check_command_exists("yt-dlp"):
        logger.error("yt-dlp not found. Install with: pip install yt-dlp")
        return {}

    try:
        import yt_dlp
    except ImportError:
        logger.error("yt-dlp Python module not found. Install with: pip install yt-dlp")
        return {}

    ydl_opts = {
        "quiet": False,
        "no_warnings": True,
        "skip_download": True,
        "writesubtitles": True,
        "subtitlesformat": "vtt",
        "subtitleslangs": ["en"],
        "writeinfojson": False,
    }

    try:
        with yt_dlp.YoutubeDL(ydl_opts) as ydl:
            info = ydl.extract_info(url_or_path, download=False)
            return {
                "title": info.get("title", "Unknown"),
                "description": info.get("description", ""),
                "chapters": info.get("chapters", []),
                "duration": info.get("duration", 0),
                "url": url_or_path,
            }
    except Exception as e:
        logger.warning(f"Could not fetch metadata via yt-dlp: {e}")
        if os.path.isfile(url_or_path):
            return {
                "title": os.path.splitext(os.path.basename(url_or_path))[0],
                "description": "",
                "chapters": [],
                "duration": 0,
                "url": url_or_path,
            }
        return {}


def fetch_subtitles(url_or_path: str, temp_dir: str) -> str:
    """Download subtitles and return cleaned transcript text."""
    logger.info("Fetching subtitles...")

    if not check_command_exists("yt-dlp"):
        return ""

    try:
        import yt_dlp
    except ImportError:
        return ""

    ydl_opts = {
        "quiet": True,
        "no_warnings": True,
        "skip_download": True,
        "writesubtitles": True,
        "subtitlesformat": "vtt",
        "subtitleslangs": ["en"],
        "outtmpl": os.path.join(temp_dir, "%(title)s"),
    }

    try:
        with yt_dlp.YoutubeDL(ydl_opts) as ydl:
            ydl.extract_info(url_or_path, download=False)
    except Exception as e:
        logger.warning(f"Could not download subtitles: {e}")
        return ""

    vtt_files = list(Path(temp_dir).glob("*.en.vtt"))
    if not vtt_files:
        return ""

    transcript = ""
    try:
        with open(vtt_files[0], "r", encoding="utf-8") as f:
            content = f.read()
            lines = content.split("\n")
            for line in lines:
                if line.strip() and not line.startswith("WEBVTT") and not "-->" in line:
                    transcript += line.strip() + " "
    except Exception as e:
        logger.warning(f"Could not parse subtitles: {e}")

    return transcript.strip()


def download_video(url_or_path: str, temp_dir: str) -> str:
    """Download video at 720p and return path."""
    logger.info("Downloading video at 720p...")

    if os.path.isfile(url_or_path):
        logger.info(f"Using local video: {url_or_path}")
        return url_or_path

    if not check_command_exists("yt-dlp"):
        logger.error("yt-dlp not found")
        return ""

    try:
        import yt_dlp
    except ImportError:
        logger.error("yt-dlp module not found")
        return ""

    ydl_opts = {
        "format": "best[height<=720]",
        "quiet": False,
        "no_warnings": True,
        "outtmpl": os.path.join(temp_dir, "video.%(ext)s"),
    }

    try:
        with yt_dlp.YoutubeDL(ydl_opts) as ydl:
            ydl.download([url_or_path])

        video_files = list(Path(temp_dir).glob("video.*"))
        if video_files:
            return str(video_files[0])
    except Exception as e:
        logger.error(f"Could not download video: {e}")

    return ""


def extract_keyframes(video_path: str, output_dir: str, max_frames: int = 15) -> List[str]:
    """Extract keyframes using ffmpeg scene detection."""
    logger.info(f"Extracting keyframes from {video_path} (max {max_frames})...")

    if not check_command_exists("ffmpeg"):
        logger.warning("ffmpeg not found. Skipping keyframe extraction.")
        return []

    frames_dir = os.path.join(output_dir, "frames")
    os.makedirs(frames_dir, exist_ok=True)

    try:
        cmd = [
            "ffmpeg",
            "-i", video_path,
            "-vf", f"select='gt(scene,0.3)',fps=1/5",
            "-vsync", "vfr",
            "-frame_pts", "1",
            os.path.join(frames_dir, "frame_%04d.png"),
            "-y",
        ]

        subprocess.run(cmd, capture_output=True, text=True, check=False)

        frames = sorted(Path(frames_dir).glob("frame_*.png"))
        if len(frames) > max_frames:
            step = len(frames) // max_frames
            frames = frames[::step][:max_frames]

        logger.info(f"Extracted {len(frames)} keyframes")
        return [str(f) for f in frames]
    except Exception as e:
        logger.warning(f"Could not extract keyframes: {e}")
        return []


def ocr_frames(frame_paths: List[str]) -> Dict[str, List[str]]:
    """Run OCR on frames to detect URLs and text."""
    logger.info("Running OCR on keyframes...")

    ocr_results = {}

    try:
        import pytesseract
        from PIL import Image
    except ImportError:
        logger.warning("pytesseract or Pillow not installed. Skipping OCR.")
        return {}

    if not check_command_exists("tesseract"):
        logger.warning("tesseract not found. Skipping OCR.")
        return {}

    for frame_path in frame_paths:
        try:
            img = Image.open(frame_path)
            text = pytesseract.image_to_string(img)

            frame_name = os.path.basename(frame_path)
            urls = extract_urls_from_text(text)
            github_paths = extract_github_paths(text)

            ocr_results[frame_name] = {
                "urls": urls,
                "github": github_paths,
                "text_sample": text[:500] if text else "",
                "has_code": any(kw in text.lower() for kw in ["function", "class", "def ", "const ", "import"]),
            }
        except Exception as e:
            logger.warning(f"Could not OCR {frame_path}: {e}")

    return ocr_results


def build_summary(
    metadata: Dict[str, Any],
    transcript: str,
    frame_paths: List[str],
    ocr_results: Dict[str, Any],
) -> Dict[str, Any]:
    """Build comprehensive summary JSON."""

    desc_urls = extract_urls_from_text(metadata.get("description", ""))
    trans_urls = extract_urls_from_text(transcript)
    ocr_urls = []

    for frame_data in ocr_results.values():
        ocr_urls.extend(frame_data.get("urls", []))

    all_urls = list(dict.fromkeys(desc_urls + trans_urls + ocr_urls))

    return {
        "title": metadata.get("title", "Unknown"),
        "url": metadata.get("url", ""),
        "duration_seconds": metadata.get("duration", 0),
        "metadata": {
            "description": metadata.get("description", ""),
            "chapters": metadata.get("chapters", []),
        },
        "transcript": transcript[:2000] + "..." if len(transcript) > 2000 else transcript,
        "urls_discovered": {
            "total": len(all_urls),
            "from_description": desc_urls,
            "from_transcript": trans_urls,
            "from_ocr": list(dict.fromkeys(ocr_urls)),
        },
        "keyframes": {
            "total": len(frame_paths),
            "paths": [os.path.basename(p) for p in frame_paths],
            "ocr_analysis": ocr_results,
        },
    }


def main():
    """Main entry point."""
    if "--check-deps" in sys.argv:
        logger.info("Checking dependencies...")
        ok = check_deps()
        sys.exit(0 if ok else 1)

    if len(sys.argv) < 2:
        print(__doc__)
        sys.exit(1)

    url_or_path = sys.argv[1]
    output_dir = ".video-ref-cache"

    if "--output" in sys.argv:
        idx = sys.argv.index("--output")
        if idx + 1 < len(sys.argv):
            output_dir = sys.argv[idx + 1]

    os.makedirs(output_dir, exist_ok=True)

    with tempfile.TemporaryDirectory() as temp_dir:
        metadata = fetch_video_metadata(url_or_path)
        if not metadata:
            logger.error("Could not fetch metadata")
            sys.exit(1)

        transcript = fetch_subtitles(url_or_path, temp_dir)
        video_path = download_video(url_or_path, temp_dir)
        frame_paths = extract_keyframes(video_path, output_dir) if video_path else []
        ocr_results = ocr_frames(frame_paths) if frame_paths else {}

        summary = build_summary(metadata, transcript, frame_paths, ocr_results)

        summary_path = os.path.join(output_dir, "summary.json")
        with open(summary_path, "w", encoding="utf-8") as f:
            json.dump(summary, f, indent=2, ensure_ascii=False)

        logger.info(f"Summary written to {summary_path}")
        print(json.dumps({"status": "ok", "summary": summary_path}, indent=2))


if __name__ == "__main__":
    main()
