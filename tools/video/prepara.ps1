# Prepares a PC for the demonstration videos: ffmpeg and Python 3.13 checked, then the Kokoro voice (Apache 2.0, about
# 350 MB, downloaded once) with its Python packages into %LocalAppData%\RipienoVideo. Safe to run again.
$ErrorActionPreference = 'Stop'
$folder = Join-Path $env:LOCALAPPDATA 'RipienoVideo'
if (-not (Get-Command ffmpeg -ErrorAction SilentlyContinue)) { throw 'Manca ffmpeg: winget install Gyan.FFmpeg, poi riapri il terminale.' }
& py -3.13 --version
if ($LASTEXITCODE -ne 0) { throw 'Manca Python 3.13: winget install Python.Python.3.13' }
New-Item -ItemType Directory -Force $folder | Out-Null
$python = Join-Path $folder 'env\Scripts\python.exe'
if (-not (Test-Path $python)) { & py -3.13 -m venv (Join-Path $folder 'env') }
& $python -m pip install -q --disable-pip-version-check kokoro-onnx soundfile pillow
if ($LASTEXITCODE -ne 0) { throw 'Pacchetti Python non installati.' }
foreach ($file in 'kokoro-v1.0.onnx', 'voices-v1.0.bin') {
    $target = Join-Path $folder $file
    if (Test-Path $target) { continue }
    & curl.exe -L --fail -o "$target.part" "https://github.com/thewh1teagle/kokoro-onnx/releases/download/model-files-v1.0/$file"
    if ($LASTEXITCODE -ne 0) { throw "Download non riuscito: $file" }
    Move-Item "$target.part" $target
}
Write-Host "Pronto. Monta i video con: $python tools\video\make_video.py ..."
