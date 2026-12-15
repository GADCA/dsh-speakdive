# dsh-speakdive - one-command setup for a fresh Windows checkout.
#
#   powershell -ExecutionPolicy Bypass -File scripts\setup.ps1
#
# It will:
#   1. download the two local models (~260 MB) into models\      [scripts\download-models.ps1]
#   2. install edge-tts for the spoken replies (pinned commit)    [scripts\requirements-tts.txt]
#   3. build VoiceWake and publish to dist\VoiceWake\             [scripts\publish.ps1]
#
# Switches: -SkipModels  -SkipTts  -SkipBuild   -Python <python.exe>
# After this, install dsh-voice-bridge into DeepSeek Harness - see docs\SETUP.md.

param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [string]$Python = '',
  [switch]$SkipModels,
  [switch]$SkipTts,
  [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'
Write-Host '=== dsh-speakdive setup ===' -ForegroundColor Cyan
Write-Host "repo root: $Root"

if (-not $SkipModels) {
  Write-Host ''
  Write-Host '--- [1/3] models ---' -ForegroundColor Cyan
  & (Join-Path $PSScriptRoot 'download-models.ps1') -Root $Root
  if ($LASTEXITCODE -ne 0) { throw 'model download failed' }
}

if (-not $SkipTts) {
  Write-Host ''
  Write-Host '--- [2/3] edge-tts (Python) ---' -ForegroundColor Cyan
  if (-not $Python) {
    $cmd = Get-Command python.exe -ErrorAction SilentlyContinue
    if ($cmd) { $Python = $cmd.Source }
  }
  if (-not $Python) {
    $cmd = Get-Command py.exe -ErrorAction SilentlyContinue
    if ($cmd) { $Python = $cmd.Source; $pyPrefix = @('-3') }
  }
  if (-not $Python) {
    Write-Warning 'Python not found. Install Python 3.9+ or rerun with -Python <path>, or use -SkipTts (no spoken replies).'
  } else {
    $req = Join-Path $PSScriptRoot 'requirements-tts.txt'
    $args2 = @()
    if ($pyPrefix) { $args2 += $pyPrefix }
    $args2 += @('-m', 'pip', 'install', '--disable-pip-version-check', '-r', $req)
    & $Python @args2
    if ($LASTEXITCODE -ne 0) { throw 'pip install edge-tts failed' }
    & $Python -c "import edge_tts; print('edge-tts import OK')"
    if ($LASTEXITCODE -ne 0) { throw 'edge_tts import check failed' }
  }
}

if (-not $SkipBuild) {
  Write-Host ''
  Write-Host '--- [3/3] build VoiceWake ---' -ForegroundColor Cyan
  & (Join-Path $PSScriptRoot 'publish.ps1') -Root $Root
  if ($LASTEXITCODE -ne 0) { throw 'build failed' }
}

Write-Host ''
Write-Host '=== Setup done ===' -ForegroundColor Green
Write-Host 'Next steps:'
Write-Host '  1. Install the DSH plugin dsh-voice-bridge into DeepSeek Harness (see docs\SETUP.md).'
Write-Host '  2. Start dist\VoiceWake\VoiceWake.exe and say: 你好小艺'
Write-Host '  3. Try: 你好小艺，打开记事本'
