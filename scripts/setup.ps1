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
# Existing install: -Update replaces the prebuilt client; -FromSource always rebuilds.
# Switches: -SkipModels  -SkipTts  -SkipBuild  -FromSource  -Update  -SelfContainedPrebuilt
#           -Python <python.exe>  -PrebuiltBase <url-prefix>  -PrebuiltZip <local.zip>
# After this, install dsh-voice-bridge into DeepSeek Harness - see docs\SETUP.md.

param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [string]$Python = '',
  [switch]$SkipModels,
  [switch]$SkipTts,
  [switch]$SkipBuild,
  [switch]$FromSource,
  [switch]$Update,
  [switch]$SelfContainedPrebuilt,
  [string]$PrebuiltBase = 'https://github.com/GADCA/dsh-speakdive/releases/latest/download',
  [string]$PrebuiltZip = ''
)

$ErrorActionPreference = 'Stop'
$Root = (Resolve-Path -LiteralPath $Root).ProviderPath
$out = Join-Path $Root 'dist\VoiceWake'
$exe = Join-Path $out 'VoiceWake.exe'
if ($SkipBuild -and ($FromSource -or $Update)) {
  throw 'Choose -SkipBuild or an installation option (-Update / -FromSource), not both.'
}
function Assert-VoiceWakeStopped {
  $running = Get-Process -Name VoiceWake -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }
  if ($running) { throw "Exit VoiceWake from the tray before replacing the running client: $exe" }
}

function Test-VoiceWakeProtocol([string]$Json) {
  try {
    $marker = ConvertFrom-Json -InputObject $Json -ErrorAction Stop
    return (($marker.protocol -is [int] -or $marker.protocol -is [long]) -and $marker.protocol -eq 2)
  } catch { return $false }
}

function Test-InstalledVoiceWake([string]$Directory = $out) {
  $path = Join-Path $Directory 'voicewake.protocol.json'
  if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { return $false }
  try { return Test-VoiceWakeProtocol ([IO.File]::ReadAllText($path)) }
  catch { return $false }
}

function Assert-VoiceWakeArchive([string]$Path) {
  # Inspect the archive, not the old executable or marker that an update would overwrite.
  Add-Type -AssemblyName System.IO.Compression.FileSystem
  $archive = [IO.Compression.ZipFile]::OpenRead($Path)
  try {
    $entry = $archive.GetEntry('VoiceWake.exe')
    if (-not $entry -or $entry.Length -eq 0) { throw "VoiceWake.exe missing or empty in $Path" }
    $marker = $archive.GetEntry('voicewake.protocol.json')
    if ($marker -and $marker.Length -le 4096) {
      $reader = [IO.StreamReader]::new($marker.Open())
      try { if (Test-VoiceWakeProtocol ($reader.ReadToEnd())) { return } }
      finally { $reader.Dispose() }
    }
    throw 'Incompatible VoiceWake package. This bridge needs voicewake.protocol.json with protocol 2 at the archive root. Use a matching build or -FromSource.'
  } finally { $archive.Dispose() }
}

if (-not $SkipBuild -and ($FromSource -or $Update)) { Assert-VoiceWakeStopped }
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
    Write-Warning 'Python not found. Install Python 3.9+ or rerun with -Python <path> for Edge-TTS fallback.'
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

  if ($FromSource) {
    Write-Host '[source] building VoiceWake; .NET 8 SDK + NuGet restore required...' -ForegroundColor Yellow
    & (Join-Path $PSScriptRoot 'publish.ps1') -Root $Root
  } elseif ((Test-Path -LiteralPath $exe -PathType Leaf) -and -not $Update) {
    Write-Host "[skip] keeping the installed VoiceWake: $exe"
    if (-not (Test-InstalledVoiceWake)) {
      Write-Warning 'Existing VoiceWake is missing a valid protocol 2 marker and may be incompatible with this bridge. Exit VoiceWake and rerun with -FromSource or -Update.'
    } else {
      Write-Host 'Protocol 2 detected. This binary may differ from this checkout. Exit VoiceWake, then use -Update for the release or -FromSource for this checkout.'
    }
  } else {
    # Prebuilt fast path: no .NET SDK / no NuGet restore.
    $zip = $PrebuiltZip
    $download = ''
    $stage = ''
    $validated = $false
    try {
      if (-not $zip) {
        $variant = 'VoiceWake-selfcontained-win-x64.zip'
        if ((-not $SelfContainedPrebuilt) -and (Test-DotnetDesktopRuntime8)) {
          $variant = 'VoiceWake-win-x64.zip'
        }
        $zip = Join-Path $Root ("dist\VoiceWake-" + [guid]::NewGuid().ToString('N') + ".zip")
        $download = $zip
        New-Item -ItemType Directory -Force -Path (Split-Path $zip) | Out-Null
        $url = ($PrebuiltBase.TrimEnd('/')) + '/' + $variant
        Write-Host "[download] $url"
        & curl.exe -L --fail --retry 3 --retry-delay 2 --connect-timeout 20 -o $zip $url
        if ($LASTEXITCODE -ne 0) { throw "curl failed ($LASTEXITCODE)" }
      }
      $zip = (Resolve-Path -LiteralPath $zip).ProviderPath
      Assert-VoiceWakeArchive $zip
      # Fully extract first. Invalid or truncated user-supplied archives must not
      # partially overwrite a working client, even if their metadata checks out.
      $dist = (New-Item -ItemType Directory -Force -Path (Join-Path $Root 'dist')).FullName
      $stageName = 'VoiceWake-staging-' + [guid]::NewGuid().ToString('N')
      $stage = (New-Item -ItemType Directory -Path (Join-Path $dist $stageName)).FullName
      Expand-Archive -LiteralPath $zip -DestinationPath $stage
      if (-not (Test-Path -LiteralPath (Join-Path $stage 'VoiceWake.exe') -PathType Leaf) -or
          -not (Test-InstalledVoiceWake $stage)) { throw 'Incomplete VoiceWake package after extraction.' }
      $validated = $true
      Assert-VoiceWakeStopped
      . (Join-Path $PSScriptRoot 'activate-voicewake.ps1')
      Install-StagedVoiceWake -Root $Root -Stage $stage
      if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { throw "VoiceWake.exe missing after extracting $zip" }
      if (-not (Test-InstalledVoiceWake)) { throw 'VoiceWake protocol marker verification failed after extraction.' }
      Write-Host "[ok] prebuilt VoiceWake extracted to $out (no .NET SDK needed)"
      Write-Host 'Prebuilt releases may lag the source checkout. Use -FromSource to build the current code.'
    } catch {
      if ($PrebuiltZip -or $validated) { throw }
      Write-Warning "prebuilt download, validation or extraction failed: $($_.Exception.Message)"
      Write-Warning 'falling back to source build (needs .NET 8 SDK; NuGet restore can be slow)...'
      & (Join-Path $PSScriptRoot 'publish.ps1') -Root $Root
    } finally {
      if ($download) { Remove-Item -LiteralPath $download -Force -ErrorAction SilentlyContinue }
      if ($stage) {
        $temp = Get-Item -LiteralPath $stage -ErrorAction SilentlyContinue
        if ($temp -and $temp.Parent.FullName -eq $dist -and $temp.Name -eq $stageName -and
            -not ($temp.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
          Remove-Item -LiteralPath $temp.FullName -Recurse -Force -ErrorAction SilentlyContinue
        }
      }
    }
  }
}

Write-Host ''
Write-Host '=== Setup done ===' -ForegroundColor Green
Write-Host 'Next steps:'
Write-Host '  1. Install the DSH plugin dsh-voice-bridge into DeepSeek Harness (see docs\SETUP.md).'
Write-Host '  2. Start dist\VoiceWake\VoiceWake.exe and say: 你好小yi'
Write-Host '  3. Try: 你好小yi，打开记事本'
