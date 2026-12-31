# Desktop shortcut and logon launcher. No registry changes or window management.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$logDir = Join-Path $root 'logs'
try { New-Item -ItemType Directory -Path $logDir -Force | Out-Null } catch {}
$logFile = Join-Path $logDir 'voice-assistant-launcher.log'
function Write-LaunchLog([string]$Message) {
  try { Add-Content -LiteralPath $logFile -Value ((Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + ' ' + $Message) -Encoding UTF8 } catch {}
}

function Find-HarnessDesktop {
  if (-not [string]::IsNullOrWhiteSpace($env:DSH_EXE)) {
    $explicit = [Environment]::ExpandEnvironmentVariables($env:DSH_EXE.Trim().Trim('"'))
    if ($explicit -match '^[a-z]:[\\/].+\.exe$' -and (Test-Path -LiteralPath $explicit -PathType Leaf)) {
      return (Resolve-Path -LiteralPath $explicit).ProviderPath
    }
    Write-LaunchLog 'Invalid DSH_EXE. Set it to the full path of the desktop executable.'
    return
  }

  # Only search known installation locations. Do not run a CLI from PATH.
  $folders = @()
  if ($env:LOCALAPPDATA) { $folders += Join-Path $env:LOCALAPPDATA 'Programs' }
  if ($env:ProgramFiles) { $folders += $env:ProgramFiles }
  foreach ($folder in $folders) {
    foreach ($subdir in 'DeepSeek Harness', 'DeepSeekHarness', 'DeepSeekHarness\Install') {
      $candidate = Join-Path $folder "$subdir\DeepSeek Harness.exe"
      if (Test-Path -LiteralPath $candidate -PathType Leaf) { return $candidate }
    }
  }
  $legacy = 'D:\DeepSeekHarness\Install\DeepSeek Harness.exe'
  if (Test-Path -LiteralPath $legacy -PathType Leaf -ErrorAction SilentlyContinue) { return $legacy }
  Write-LaunchLog 'DeepSeek Harness Desktop not found. Set DSH_EXE to its full path.'
}

function Test-BridgeHeartbeat([string]$Path, [long]$Since) {
  try {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return $false }
    $pulse = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($Path)) -ErrorAction Stop
    # Match BridgeClient.Heartbeat. A new host must produce a post-launch pulse.
    if (($pulse.version -isnot [int] -and $pulse.version -isnot [long]) -or $pulse.version -lt 2 -or
        $pulse.at -isnot [long] -or $pulse.at -lt $Since -or $pulse.instanceId -isnot [string] -or
        [string]::IsNullOrWhiteSpace($pulse.instanceId)) { return $false }
    $age = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - $pulse.at
    return ($age -ge -5000 -and $age -lt 18000)
  } catch { return $false }
}

Write-LaunchLog '--- shortcut launch ---'
$since = 0L
$hostRunning = $null -ne (Get-Process -Name 'DeepSeek Harness' -ErrorAction SilentlyContinue | Select-Object -First 1)
if ($hostRunning) {
  Write-LaunchLog 'DeepSeek Harness already running'
} else {
  try {
    $dshExe = Find-HarnessDesktop
    if ($dshExe) {
      $name = [IO.Path]::GetFileNameWithoutExtension($dshExe)
      $hostRunning = $null -ne (Get-Process -Name $name -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -eq $dshExe } | Select-Object -First 1)
      if (-not $hostRunning) {
        $since = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
        Start-Process -FilePath $dshExe -WorkingDirectory (Split-Path -Parent $dshExe) -WindowStyle Minimized
        $hostRunning = $true
        Write-LaunchLog 'started DeepSeek Harness (requested minimized)'
      }
    }
  } catch { Write-LaunchLog 'Failed to start DeepSeek Harness. Check the installation and DSH_EXE.' }
}

$vwExe = Join-Path $root 'dist\VoiceWake\VoiceWake.exe'
if (Get-Process -Name VoiceWake -ErrorAction SilentlyContinue) {
  Write-LaunchLog 'VoiceWake already running'
  return
}
if (-not (Test-Path -LiteralPath $vwExe -PathType Leaf)) {
  Write-LaunchLog 'VoiceWake.exe not found under dist\VoiceWake'
  return
}

if ($hostRunning) {
  $heartbeat = Join-Path $root 'data\voice-bridge\heartbeat.json'
  for ($i = 0; $i -lt 240; $i++) {
    if (Test-BridgeHeartbeat $heartbeat $since) { break }
    Start-Sleep -Milliseconds 250
  }
  if ($i -lt 240) { Write-LaunchLog 'voice-wake-bridge heartbeat is ready' }
  else { Write-LaunchLog 'No fresh v2 heartbeat after 60s. Starting VoiceWake offline.' }
}

# Another shortcut or logon task could have launched the client during the wait.
if (Get-Process -Name VoiceWake -ErrorAction SilentlyContinue) {
  Write-LaunchLog 'VoiceWake already running'
  return
}
try {
  Start-Process -FilePath $vwExe -WorkingDirectory (Split-Path -Parent $vwExe) -WindowStyle Hidden
  Write-LaunchLog 'started VoiceWake'
} catch {
  Write-LaunchLog 'Failed to start VoiceWake. Check the client installation.'
  return
}
Start-Sleep -Seconds 2
$vwAfter = Get-Process -Name VoiceWake -ErrorAction SilentlyContinue | Select-Object -First 1
if ($vwAfter) { Write-LaunchLog ('VoiceWake is running (pid ' + $vwAfter.Id + ')') }
else { Write-LaunchLog 'VoiceWake is NOT running after start' }
