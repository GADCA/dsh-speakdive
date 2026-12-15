# dsh-speakdive - build & publish VoiceWake (framework-dependent, win-x64).
#
# Usage:
#   powershell -ExecutionPolicy Bypass -File scripts\publish.ps1
#   powershell -ExecutionPolicy Bypass -File scripts\publish.ps1 -Dotnet C:\path\to\dotnet.exe
#
# Output: <repo>\dist\VoiceWake\VoiceWake.exe (+ dlls, ~23 MB).
# Requires the .NET 8 SDK (https://dotnet.microsoft.com/download/dotnet/8.0).
# Running the built exe requires the .NET 8 Desktop Runtime (same page).

param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [string]$Dotnet = ''
)

$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_HOME = Join-Path $Root '.dotnet_home'
New-Item -ItemType Directory -Force -Path $env:DOTNET_CLI_HOME | Out-Null

function Test-DotnetSdk([string]$exe) {
  if (-not $exe) { return $false }
  try {
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    $sdks = & $exe --list-sdks 2>$null
    $ErrorActionPreference = $prev
    return [bool]($sdks | Where-Object { $_ -match '\d+\.\d+\.\d+' })
  } catch { return $false }
}

$candidates = @()
if ($Dotnet) { $candidates += $Dotnet }
$c = Get-Command dotnet.exe -ErrorAction SilentlyContinue
if ($c) { $candidates += $c.Source }
$candidates += @(
  (Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'),
  (Join-Path $env:USERPROFILE '.dotnet8\dotnet.exe'),
  (Join-Path $env:USERPROFILE '.dotnet\dotnet.exe'),
  (Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe')
)

$chosen = ''
foreach ($cand in $candidates) {
  if ($cand -and (Test-Path $cand) -and (Test-DotnetSdk $cand)) { $chosen = $cand; break }
}
if (-not $chosen) {
  throw 'No dotnet SDK found. Install .NET 8 SDK: https://dotnet.microsoft.com/download/dotnet/8.0  (then rerun or pass -Dotnet <path>)'
}
Write-Host "dotnet SDK: $chosen"

$out = Join-Path $Root 'dist\VoiceWake'
$project = Join-Path $Root 'src\VoiceWake\VoiceWake.csproj'
New-Item -ItemType Directory -Force -Path $out | Out-Null

& $chosen publish $project -c Release -r win-x64 --self-contained false -o $out --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

# NOTE: do NOT copy config/ into dist: VoiceWake walks up from its own folder to the repo root
# (the first ancestor that has both config\settings.json and models\).
Get-ChildItem $out | Select-Object Name, Length | Format-Table -AutoSize
$total = (Get-ChildItem $out -Recurse -File | Measure-Object Length -Sum).Sum
'dist size: {0:N1} MB' -f ($total / 1MB)
'Built: {0}' -f (Join-Path $out 'VoiceWake.exe')
