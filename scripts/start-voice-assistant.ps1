# Manual launcher for the voice assistant.
# Called by the desktop shortcut "dsh-speakdive.lnk".
# It only starts the two pieces that must be running:
#   1. DeepSeek Harness Desktop (hosts the voice-wake-bridge plugin)
#   2. VoiceWake.exe (tray app: wake word, ASR, overlay, TTS)
# Starting an already-running piece is a harmless no-op (both have single-instance guards).
$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $PSScriptRoot
$logDir = Join-Path $root 'logs'
try { if (-not (Test-Path -LiteralPath $logDir)) { New-Item -ItemType Directory -Path $logDir -Force | Out-Null } } catch {}
$logFile = Join-Path $logDir 'voice-assistant-launcher.log'
function Write-LaunchLog([string]$msg) {
  try { Add-Content -LiteralPath $logFile -Value ((Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + ' ' + $msg) -Encoding UTF8 } catch {}
}

Write-LaunchLog '--- shortcut launch ---'

$dshExe = 'D:\DeepSeekHarness\Install\DeepSeek Harness.exe'
$bridgeLog = Join-Path $root 'data\voice-bridge\bridge.log'
$bridgeStamp = if (Test-Path -LiteralPath $bridgeLog) { (Get-Item -LiteralPath $bridgeLog).LastWriteTimeUtc } else { [DateTime]::MinValue }
$dshRunning = $null -ne (Get-Process -Name 'DeepSeek Harness' -ErrorAction SilentlyContinue | Select-Object -First 1)
if ($dshRunning) {
  Write-LaunchLog 'DeepSeek Harness already running'
} elseif (Test-Path -LiteralPath $dshExe) {
  try {
    Start-Process -FilePath $dshExe -WindowStyle Minimized
    Write-LaunchLog 'started DeepSeek Harness (minimized)'
    # Wait for the voice-wake-bridge plugin to report ready before starting VoiceWake.
    # Between boot and plugin activation VoiceWake used to send inbox commands that got no reply
    # ("response timeout"). Poll the bridge log instead of racing the Electron app.
    $bridgeReady = $false
    for ($i = 0; $i -lt 120; $i++) {
      Start-Sleep -Milliseconds 500
      if (Test-Path -LiteralPath $bridgeLog) {
        $fi = Get-Item -LiteralPath $bridgeLog
        if ($fi.LastWriteTimeUtc -gt $bridgeStamp) {
          $tail = Get-Content -LiteralPath $bridgeLog -Encoding UTF8 -Tail 30 -ErrorAction SilentlyContinue
          if ($tail -match 'voice-wake-bridge ready') { $bridgeReady = $true; break }
        }
      }
    }
    if ($bridgeReady) { Write-LaunchLog 'voice-wake-bridge is ready' }
    else { Write-LaunchLog 'voice-wake-bridge not ready after 60s; starting VoiceWake anyway' }
  }
  catch { Write-LaunchLog ('failed to start DeepSeek Harness: ' + $_.Exception.Message) }
} else {
  Write-LaunchLog ('DeepSeek Harness exe not found: ' + $dshExe)
}

$vwExe = Join-Path $root 'dist\VoiceWake\VoiceWake.exe'
$vwRunning = $null -ne (Get-Process -Name 'VoiceWake' -ErrorAction SilentlyContinue | Select-Object -First 1)
if ($vwRunning) {
  Write-LaunchLog 'VoiceWake already running'
} elseif (Test-Path -LiteralPath $vwExe) {
  try { Start-Process -FilePath $vwExe -WorkingDirectory (Split-Path -Parent $vwExe); Write-LaunchLog 'started VoiceWake' }
  catch { Write-LaunchLog ('failed to start VoiceWake: ' + $_.Exception.Message) }
} else {
  Write-LaunchLog ('VoiceWake exe not found: ' + $vwExe)
}

Start-Sleep -Seconds 2
$vwAfter = Get-Process -Name 'VoiceWake' -ErrorAction SilentlyContinue | Select-Object -First 1
if ($vwAfter) { Write-LaunchLog ('VoiceWake is running (pid ' + $vwAfter.Id + ')') }
else { Write-LaunchLog 'VoiceWake is NOT running after start' }
