# dsh-speakdive - one-click model downloader.
#
# Models are NOT stored in this repository (about 260 MB total). This script fetches them
# from their official upstream sources into <repo>\models\, which is what config\settings.json
# and VoiceWake expect:
#
#   models\sherpa-onnx-kws-zipformer-zh-en-3M-2025-12-20\   (~31 MB, k2-fsa/sherpa-onnx)
#   models\sensevoice-official\model.int8.onnx              (~228 MB, SenseVoice / sherpa-onnx)
#   models\sensevoice-official\tokens.txt
#
# Usage:
#   powershell -ExecutionPolicy Bypass -File scripts\download-models.ps1
#   powershell -ExecutionPolicy Bypass -File scripts\download-models.ps1 -Force
#   # Hugging Face is slow? use the mirror for the ASR model:
#   powershell -ExecutionPolicy Bypass -File scripts\download-models.ps1 `
#     -HfBase 'https://hf-mirror.com/csukuangfj/sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17/resolve/main'
#   # custom KWS URL (e.g. your own mirror):
#   ... -KwsUrl 'https://example.com/sherpa-onnx-kws-zipformer-zh-en-3M-2025-12-20.tar.bz2'
# Re-running after a network drop resumes partial downloads (curl -C -).
#
# Requires Windows' built-in curl.exe and tar.exe (Windows 10 1803+).

param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Force,
  [string]$HfBase = 'https://huggingface.co/csukuangfj/sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17/resolve/main',
  [string]$KwsUrl = 'https://github.com/k2-fsa/sherpa-onnx/releases/download/kws-models/sherpa-onnx-kws-zipformer-zh-en-3M-2025-12-20.tar.bz2'
)

$ErrorActionPreference = 'Stop'

$curl = (Get-Command curl.exe -ErrorAction SilentlyContinue).Source
if (-not $curl) { throw 'curl.exe not found (Windows 10 1803+ includes it).' }
$tar = (Get-Command tar.exe -ErrorAction SilentlyContinue).Source
if (-not $tar) { throw 'tar.exe not found (Windows 10 1803+ includes it).' }

$models = Join-Path $Root 'models'
New-Item -ItemType Directory -Force -Path $models | Out-Null

function Get-RemoteFile([string]$Url, [string]$Dest, [string]$Label) {
    if ((Test-Path $Dest) -and (-not $Force)) {
        Write-Host "[skip] $Label already exists: $Dest"
        return
    }
    if ($Force -and (Test-Path $Dest)) { Remove-Item $Dest -Force -ErrorAction SilentlyContinue }
    Write-Host "[download] $Label -> $Dest"
  Write-Host '  (large file; interrupted downloads resume when you rerun this script)'
  & $curl -L --fail --retry 3 --retry-delay 2 --connect-timeout 20 -C - -o $Dest $Url
  if ($LASTEXITCODE -ne 0) { throw "download failed ($LASTEXITCODE): $Url" }
}

# ---------------------------------------------------------------------------
# 1) KWS (keyword spotting) model - k2-fsa/sherpa-onnx GitHub release
# ---------------------------------------------------------------------------
$kwsName = 'sherpa-onnx-kws-zipformer-zh-en-3M-2025-12-20'
$kwsDir  = Join-Path $models $kwsName
$kwsEnc  = Join-Path $kwsDir 'encoder-epoch-13-avg-2-chunk-16-left-64.int8.onnx'
$kwsTar  = Join-Path $models "$kwsName.tar.bz2"

if ($Force -or -not (Test-Path $kwsEnc)) {
  Get-RemoteFile $KwsUrl $kwsTar "KWS model ($kwsName)"
  Write-Host "[extract] $kwsTar"
  & $tar -xjf $kwsTar -C $models
  if ($LASTEXITCODE -ne 0) { throw 'failed to extract KWS archive' }
  if (-not (Test-Path $kwsEnc)) { throw "KWS model missing after extract: $kwsEnc" }
  Remove-Item $kwsTar -Force -ErrorAction SilentlyContinue
} else {
  Write-Host "[skip] KWS model already present: $kwsDir"
}

# ---------------------------------------------------------------------------
# 2) SenseVoice-small int8 ASR model + tokens - csukuangfj/sherpa-onnx HF repo
# ---------------------------------------------------------------------------
$svDir    = Join-Path $models 'sensevoice-official'
$svModel  = Join-Path $svDir 'model.int8.onnx'
$svTokens = Join-Path $svDir 'tokens.txt'
$svBase   = $HfBase.TrimEnd('/')
New-Item -ItemType Directory -Force -Path $svDir | Out-Null

$modelOk = (Test-Path $svModel) -and ((Get-Item $svModel).Length -gt 200MB)
if ($Force -or -not $modelOk) {
  Get-RemoteFile "$svBase/model.int8.onnx" $svModel 'SenseVoice int8 model'
  if ((Get-Item $svModel).Length -lt 200MB) { throw 'SenseVoice model looks incomplete (expected ~228 MB)' }
} else {
  Write-Host "[skip] SenseVoice model already present: $svModel"
}

$tokensOk = (Test-Path $svTokens) -and ((Get-Item $svTokens).Length -gt 200KB)
if ($Force -or -not $tokensOk) {
  Get-RemoteFile "$svBase/tokens.txt" $svTokens 'SenseVoice tokens.txt'
} else {
  Write-Host "[skip] SenseVoice tokens already present: $svTokens"
}

Write-Host ''
Write-Host 'Models are ready:'
Write-Host "  $kwsDir"
Write-Host "  $svDir"
Write-Host ''
Write-Host 'Next: powershell -ExecutionPolicy Bypass -File scripts\publish.ps1'
