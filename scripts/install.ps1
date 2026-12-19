$ErrorActionPreference = "Stop"

Write-Host "================================"
Write-Host "Claude Video Reference Installer"
Write-Host "================================"
Write-Host ""

$global_install = $false
$local_install = $false

if ($args.Count -eq 0) {
    Write-Host "Choose installation scope:"
    Write-Host "  1) Global (%USERPROFILE%\.claude\skills\video-ref)"
    Write-Host "  2) Local project (.claude\skills\video-ref)"
    $choice = Read-Host "Select [1-2]"
    switch ($choice) {
        "1" { $global_install = $true }
        "2" { $local_install = $true }
        default { Write-Host "Invalid choice"; exit 1 }
    }
} elseif ($args[0] -eq "--global") {
    $global_install = $true
} elseif ($args[0] -eq "--local") {
    $local_install = $true
} else {
    Write-Host "Usage: .\install.ps1 [--global|--local]"
    exit 1
}

Write-Host ""
Write-Host "Checking system dependencies..."
Write-Host ""

# Check ffmpeg
$ffmpeg_check = Get-Command ffmpeg -ErrorAction SilentlyContinue
if ($ffmpeg_check) {
    Write-Host "✓ ffmpeg is installed"
} else {
    Write-Host "✗ ffmpeg not found. Install with:"
    Write-Host "  Windows: choco install ffmpeg  (via Chocolatey)"
    Write-Host "  or download from https://ffmpeg.org/download.html"
    Write-Host ""
}

# Check tesseract
$tesseract_check = Get-Command tesseract -ErrorAction SilentlyContinue
if ($tesseract_check) {
    Write-Host "✓ tesseract is installed"
} else {
    Write-Host "✗ tesseract not found. Install with:"
    Write-Host "  Windows: choco install tesseract  (via Chocolatey)"
    Write-Host "  or download from https://github.com/UB-Mannheim/tesseract/wiki"
    Write-Host ""
}

# Check Python 3
$python_check = Get-Command python -ErrorAction SilentlyContinue
if ($python_check) {
    $py_version = & python --version 2>&1
    Write-Host "✓ Python 3 is installed ($py_version)"
} else {
    Write-Host "✗ Python 3 not found. Install from https://www.python.org/"
    exit 1
}

Write-Host ""
Write-Host "Installing Python dependencies..."
& python -m pip install -q yt-dlp pytesseract pillow 2>$null
Write-Host "✓ Python packages installed (yt-dlp, pytesseract, pillow)"

Write-Host ""
Write-Host "Installing skill files..."

$script_dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repo_root = Split-Path -Parent $script_dir

if ($global_install) {
    $target_dir = Join-Path $env:USERPROFILE ".claude\skills\video-ref"
} else {
    $target_dir = Join-Path $repo_root ".claude\skills\video-ref"
}

New-Item -ItemType Directory -Force -Path $target_dir | Out-Null

Copy-Item -Path (Join-Path $repo_root ".claude\skills\video-ref\*") -Destination $target_dir -Recurse -Force 2>$null
Copy-Item -Path (Join-Path $script_dir "extract_video_ref.py") -Destination $target_dir -Force 2>$null

Write-Host "✓ Installed to $target_dir"

Write-Host ""
Write-Host "Verifying installation..."
& python (Join-Path $repo_root "scripts\extract_video_ref.py") --check-deps
Write-Host ""
Write-Host "================================"
Write-Host "✓ Installation complete!"
Write-Host "================================"
Write-Host ""
Write-Host "Usage:"
Write-Host "  /video-ref https://www.youtube.com/watch?v=..."
Write-Host "  /video-ref ./local-video.mp4"
Write-Host ""
