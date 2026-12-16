# dsh-speakdive - one-command setup for a fresh Windows checkout.
#
#   powershell -ExecutionPolicy Bypass -File scripts\setup.ps1
#
# Default (fast path):
#   1. download the two local models (~265 MB) into models\
#   2. install edge-tts for the spoken replies (pinned commit; ~1.4 MB of downloads)
#   3. download the prebuilt VoiceWake from the latest GitHub Release into dist\VoiceWake\
#      -> no .NET SDK, no NuGet restore, no compile
#      -> uses the 9 MB framework-dependent zip when the .NET 8 Desktop Runtime is present,
#         otherwise the 74 MB self-contained zip (nothing else to install)
#
# Source build (optional):
#   ... -FromSource   -> runs scripts\publish.ps1 (needs the .NET 8 SDK; NuGet restore can be slow
#                        because upstream sherpa-onnx lists runtime packs for every platform)
#
# Switches: -SkipModels  -SkipTts  -SkipBuild  -FromSource  -SelfContainedPrebuilt
#           -Python <python.exe>  -PrebuiltBase <url-prefix>  -PrebuiltZip <local.zip>
# After this, install dsh-voice-bridge into DeepSeek Harness - see docs\SETUP.md.

param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [string]$Python = '',
  [switch]$SkipModels,
  [switch]$SkipTts,
  [switch]$SkipBuild,
  [switch]$FromSource,
  [switch]$SelfContainedPrebuilt,
  [string]$PrebuiltBase = 'https://github.com/GADCA/dsh-speakdive/releases/latest/download',
  [string]$PrebuiltZip = ''
)

$ErrorActionPreference = 'Stop'
Write-Host '=== dsh-speakdive setup ===' -ForegroundColor Cyan
Write-Host "repo root: $Root"

function Find-DotnetExe {
  $candidates = @()
  $cmd = Get-Command dotnet.exe -ErrorAction SilentlyContinue
  if ($cmd) { $candidates += $cmd.Source }
  $candidates += @(
    (Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'),
    (Join-Path $env:USERPROFILE '.dotnet8\dotnet.exe'),
    (Join-Path $env:USERPROFILE '.dotnet\dotnet.exe'),
    (Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe')
  )
  foreach ($c in $candidates) { if ($c -and (Test-Path $c)) { return $c } }
  return ''
}

function Test-DotnetDesktopRuntime8 {
  $exe = Find-DotnetExe
  if (-not $exe) { return $false }
  try {
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $runtimes = & $exe --list-runtimes 2>$null
    $ErrorActionPreference = $prev
    return [bool]($runtimes | Where-Object { $_ -match '^Microsoft\.WindowsDesktop\.App 8\.' })
  } catch { return $false }
}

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
  Write-Host '--- [3/3] VoiceWake ---' -ForegroundColor Cyan
  $out = Join-Path $Root 'dist\VoiceWake'
  $exe = Join-Path $out 'VoiceWake.exe'

  if (Test-Path $exe) {
    Write-Host "[skip] VoiceWake already present: $exe"
  } elseif ($FromSource) {
    Write-Host '[source] building VoiceWake; .NET 8 SDK + NuGet restore required...' -ForegroundColor Yellow
    & (Join-Path $PSScriptRoot 'publish.ps1') -Root $Root
  } else {
    # Prebuilt fast path: no .NET SDK / no NuGet restore.
    $variant = 'VoiceWake-selfcontained-win-x64.zip'
    $why = 'no .NET 8 Desktop Runtime detected -> self-contained (nothing else to install)'
    if ((-not $SelfContainedPrebuilt) -and (Test-DotnetDesktopRuntime8)) {
      $variant = 'VoiceWake-win-x64.zip'
      $why = '.NET 8 Desktop Runtime present -> lightweight framework-dependent build'
    }
    Write-Host "[prebuilt] $variant ($why)"
    try {
      $zip = $PrebuiltZip
      if (-not $zip) {
        $zip = Join-Path $Root 'dist\VoiceWake-prebuilt.zip'
        New-Item -ItemType Directory -Force -Path (Split-Path $zip) | Out-Null
        $url = ($PrebuiltBase.TrimEnd('/')) + '/' + $variant
        Write-Host "[download] $url"
        & curl.exe -L --fail --retry 3 --retry-delay 2 --connect-timeout 20 -o $zip $url
        if ($LASTEXITCODE -ne 0) { throw "curl failed ($LASTEXITCODE)" }
      }
      if (-not (Test-Path $zip)) { throw "prebuilt zip not found: $zip" }
      New-Item -ItemType Directory -Force -Path $out | Out-Null
      Expand-Archive -Path $zip -DestinationPath $out -Force
      if (-not (Test-Path $exe)) { throw "VoiceWake.exe missing after extracting $zip" }
      if (-not $PrebuiltZip) { Remove-Item $zip -Force -ErrorAction SilentlyContinue }
      Write-Host "[ok] prebuilt VoiceWake extracted to $out (no .NET SDK needed)"
    } catch {
      Write-Warning "prebuilt download/extract failed: $($_.Exception.Message)"
      Write-Warning 'falling back to source build (needs .NET 8 SDK; NuGet restore can be slow)...'
      & (Join-Path $PSScriptRoot 'publish.ps1') -Root $Root
    }
  }
}

Write-Host ''
Write-Host '=== Setup done ===' -ForegroundColor Green
Write-Host 'Next steps:'
Write-Host '  1. Install the DSH plugin dsh-voice-bridge into DeepSeek Harness (see docs\SETUP.md).'
Write-Host '  2. Start dist\VoiceWake\VoiceWake.exe and say: 你好小yi'
Write-Host '  3. Try: 你好小yi，打开记事本'
