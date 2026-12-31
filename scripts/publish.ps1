# dsh-speakdive - build & publish VoiceWake from source (win-x64).
#
# Usage:
#   powershell -ExecutionPolicy Bypass -File scripts\publish.ps1
#   powershell -ExecutionPolicy Bypass -File scripts\publish.ps1 -Dotnet C:\path\to\dotnet.exe
#   powershell -ExecutionPolicy Bypass -File scripts\publish.ps1 -SelfContained   # ~169 MB, no runtime needed
#
# Output: <repo>\dist\VoiceWake\VoiceWake.exe
#   - default: framework-dependent, ~23 MB; requires the .NET 8 Desktop Runtime
#   - -SelfContained: ~169 MB; needs no .NET Runtime on the target machine
#
# NOTE: the normal setup path does NOT run this script - scripts\setup.ps1 downloads a
# prebuilt VoiceWake release zip and avoids the .NET 8 SDK + a ~300 MB NuGet restore
# (the upstream org.k2fsa.sherpa.onnx package lists runtime packs for every platform).
# Use this script only when you want to build from source; requires the .NET 8 SDK:
#   https://dotnet.microsoft.com/download/dotnet/8.0
# If Microsoft's site/CDN is slow, the VS official CDN has the same SDK zips, or use:
#   winget install Microsoft.DotNet.SDK.8

param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [string]$Dotnet = '',
  [switch]$SelfContained
)

$ErrorActionPreference = 'Stop'
$Root = (Resolve-Path -LiteralPath $Root).ProviderPath
$out = Join-Path $Root 'dist\VoiceWake'
$eyeOut = Join-Path $Root 'dist\FastEyeCapture'
$targets = @((Join-Path $out 'VoiceWake.exe'), (Join-Path $eyeOut 'FastEyeCapture.exe'))
$running = Get-Process -Name VoiceWake,FastEyeCapture -ErrorAction SilentlyContinue |
  Where-Object { $targets -contains $_.Path }
if ($running) {
  throw "Exit VoiceWake and FastEyeCapture before publishing. Running in this checkout: $($running.Path -join ', ')"
}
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
    return [bool]($sdks | Where-Object { $_ -match '^(?:[89]|\d{2,})\.\d+\.\d+' })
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
  throw 'No dotnet SDK found. Easiest: run scripts\setup.ps1 (downloads prebuilt VoiceWake, no SDK needed). Or install .NET 8 SDK: https://dotnet.microsoft.com/download/dotnet/8.0 (then rerun or pass -Dotnet <path>).'
}
Write-Host "dotnet SDK: $chosen"

$project = Join-Path $Root 'src\VoiceWake\VoiceWake.csproj'
$stage = Join-Path $Root ('dist\VoiceWake-staging-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $stage | Out-Null

$self = if ($SelfContained) { 'true' } else { 'false' }
& $chosen publish $project -c Release -r win-x64 --self-contained $self -o $stage --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

# Optional capture helper for FastEye experiments.
$eyeProject = Join-Path $Root 'src\FastEyeCapture\FastEyeCapture.csproj'
New-Item -ItemType Directory -Force -Path $eyeOut | Out-Null
& $chosen publish $eyeProject -c Release -r win-x64 --self-contained $self -o $eyeOut --nologo
if ($LASTEXITCODE -ne 0) { throw "FastEyeCapture publish failed ($LASTEXITCODE)" }
if (-not (Test-Path -LiteralPath $targets[1] -PathType Leaf)) { throw 'Published FastEyeCapture executable missing.' }
. (Join-Path $PSScriptRoot 'activate-voicewake.ps1')
Install-StagedVoiceWake -Root $Root -Stage $stage

# NOTE: do NOT copy config/ into dist: VoiceWake walks up from its own folder to the repo root
# (the first ancestor that has both config\settings.json and models\).
Get-ChildItem $out | Select-Object Name, Length | Format-Table -AutoSize
$total = (Get-ChildItem $out -Recurse -File | Measure-Object Length -Sum).Sum
'dist size: {0:N1} MB' -f ($total / 1MB)
'Built: {0}' -f (Join-Path $out 'VoiceWake.exe')
