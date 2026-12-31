#Requires -Version 7.2
# Produces release assets only. No installation, network upload or modification of dist/VoiceWake.
# pwsh -File scripts/build-release.ps1
# pwsh -File scripts/build-release.ps1 -NoBuild -FdDir path/to/fd -ScDir path/to/sc -OutputDir path/to/assets
[CmdletBinding()]
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [string]$OutputDir,
  [string]$Version,
  [string]$Dotnet = 'dotnet',
  [switch]$NoBuild,
  [string]$FdDir,
  [string]$ScDir
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$Root = (Resolve-Path -LiteralPath $Root).ProviderPath
$project = Join-Path $Root 'src/VoiceWake/VoiceWake.csproj'
if (-not $Version) {
  $Version = ([xml](Get-Content -Raw -LiteralPath $project)).Project.PropertyGroup.Version
}
if ($Version -cnotmatch '^(0|[1-9][0-9]{0,8})\.(0|[1-9][0-9]{0,8})\.(0|[1-9][0-9]{0,8})$') {
  throw "Expected a stable X.Y.Z version, got '$Version'."
}
if (-not $OutputDir) { $OutputDir = Join-Path $Root "dist/releases/v$Version" }
$OutputDir = [IO.Path]::GetFullPath($OutputDir, $PWD.ProviderPath)
if ((Test-Path -LiteralPath $OutputDir) -and (Get-ChildItem -LiteralPath $OutputDir -Force | Select-Object -First 1)) {
  throw "Choose an empty release directory to avoid stale or unrelated assets: $OutputDir"
}

if ($NoBuild) {
  if (-not $FdDir -or -not $ScDir) { throw '-NoBuild requires both -FdDir and -ScDir.' }
} else {
  if ($FdDir -or $ScDir) { throw 'Use -NoBuild when specifying existing publish directories.' }
  $work = Join-Path ([IO.Path]::GetTempPath()) ('speakdive-build-' + [guid]::NewGuid().ToString('N'))
  $FdDir = Join-Path $work 'fd'
  $ScDir = Join-Path $work 'sc'
}

function Get-ReleaseFile([string]$Source, [string]$Path) {
  $item = Get-Item -LiteralPath $Source -Force
  if ($item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
      $item.Length -le 0 -or $item.Length -gt 384MB) {
    throw "Expected a nonempty regular file up to 384 MiB: $Path"
  }
  [pscustomobject]@{
    source = $item.FullName
    path = $Path
    size = $item.Length
    sha256 = (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
  }
}

function Get-ClientFiles([string]$Directory, [bool]$SelfContained) {
  $dir = Get-Item -LiteralPath $Directory
  if (-not $dir.PSIsContainer -or ($dir.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw "Not a publish directory: $Directory"
  }
  $protocol = Get-Content -LiteralPath (Join-Path $dir.FullName 'voicewake.protocol.json') -Raw | ConvertFrom-Json
  if ($protocol.protocol -ne 2) { throw "Incompatible protocol in $Directory" }
  foreach ($name in 'VoiceWake.exe','VoiceWake.dll','VoiceWake.deps.json','VoiceWake.runtimeconfig.json') {
    if ((Get-Item -LiteralPath (Join-Path $dir.FullName $name)).Length -le 0) { throw "Empty $name in $Directory" }
  }
  if ((Test-Path -LiteralPath (Join-Path $dir.FullName 'coreclr.dll') -PathType Leaf) -ne $SelfContained) {
    throw "Wrong runtime variant for $Directory"
  }
  foreach ($item in (Get-ChildItem -LiteralPath $dir.FullName -Recurse -Force | Sort-Object FullName)) {
    if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Unexpected link: $($item.Name)" }
    if ($item.PSIsContainer -or $item.Extension -eq '.pdb') { continue }
    $rel = [IO.Path]::GetRelativePath($dir.FullName, $item.FullName).Replace('\', '/')
    # Reject contaminated publish directories rather than packaging private files.
    if ($rel -notmatch '^(?:[a-z]{2,3}(?:-[a-z0-9]+)*/)?[a-z0-9_.-]+\.dll$|^(?:VoiceWake|createdump)\.exe$|^voicewake\.protocol\.json$|^[a-z0-9_.-]+\.(?:deps|runtimeconfig)\.json$') {
      throw "Unexpected publish file '$rel'. Use a clean win-x64 publish directory."
    }
    Get-ReleaseFile $item.FullName "dist/VoiceWake/$rel"
  }
}

function Write-ReleaseZip([string]$Name, [object[]]$Files, [switch]$Installer) {
  $target = Join-Path $OutputDir $Name
  $zip = [IO.Compression.ZipFile]::Open($target, [IO.Compression.ZipArchiveMode]::Create)
  try {
    foreach ($file in $Files) {
      # setup.ps1 expects a flat client root. Incremental packages use full install paths.
      $entryName = if ($Installer) { $file.path.Substring('dist/VoiceWake/'.Length) } else { $file.path }
      $entry = $zip.CreateEntry($entryName, [IO.Compression.CompressionLevel]::Optimal)
      $entry.LastWriteTime = [DateTimeOffset]::new(2000, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
      $source = [IO.File]::OpenRead($file.source)
      try {
        $dest = $entry.Open()
        try { $source.CopyTo($dest) } finally { $dest.Dispose() }
      } finally { $source.Dispose() }
    }
  } finally { $zip.Dispose() }

  # Read the finished ZIP back. A changed input or corrupt archive must stop publication.
  $zip = [IO.Compression.ZipFile]::OpenRead($target)
  try {
    if ($zip.Entries.Count -ne $Files.Count) { throw "Wrong file count in $Name" }
    foreach ($file in $Files) {
      $entryName = if ($Installer) { $file.path.Substring('dist/VoiceWake/'.Length) } else { $file.path }
      $entry = $zip.GetEntry($entryName)
      if (-not $entry -or $entry.Length -ne $file.size) { throw "Missing or incomplete $entryName in $Name" }
      $stream = $entry.Open()
      try { $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) }
      finally { $stream.Dispose() }
      if ($hash -ne $file.sha256) { throw "File changed while packaging: $entryName" }
    }
  } finally { $zip.Dispose() }
}

function New-Variant([string]$Directory, [bool]$SelfContained) {
  $client = @(Get-ClientFiles $Directory $SelfContained)
  $installer = if ($SelfContained) { 'VoiceWake-selfcontained-win-x64.zip' } else { 'VoiceWake-win-x64.zip' }
  Write-ReleaseZip $installer $client -Installer
  $groups = [ordered]@{}
  foreach ($file in ($client + $shared)) {
    $key = $file.path
    if ($SelfContained -and $key.StartsWith('dist/VoiceWake/') -and
        $key -notmatch '^dist/VoiceWake/(?:VoiceWake\.|NAudio|sherpa|onnxruntime)') {
      $key = 'runtime'
    }
    if (-not $groups.Contains($key)) { $groups[$key] = [Collections.Generic.List[object]]::new() }
    $groups[$key].Add($file)
  }
  foreach ($group in $groups.GetEnumerator()) {
    $files = $group.Value.ToArray()
    # A shared asset is reused only when both entry paths and contents are identical.
    $inventory = ($files | ForEach-Object { $_.path + ':' + $_.sha256 }) -join "|"
    $id = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($inventory))).ToLowerInvariant()
    $prefix = if ($group.Key -eq 'runtime') { 'part-runtime' } else { 'part' }
    $name = "$prefix-$id.zip"
    if (-not $assets.ContainsKey($name)) {
      Write-ReleaseZip $name $files
      $assets[$name] = Get-ReleaseFile (Join-Path $OutputDir $name) $name
    }
    $asset = $assets[$name]
    foreach ($file in $files) {
      [ordered]@{
        path = $file.path; sha256 = $file.sha256; size = $file.size
        asset = $name; assetSize = $asset.size; assetSha256 = $asset.sha256
      }
    }
  }
}

try {
  if (-not $NoBuild) {
    New-Item -ItemType Directory -Path $work | Out-Null
    foreach ($mode in 'fd','sc') {
      $target = Join-Path $work $mode
      $self = if ($mode -eq 'sc') { 'true' } else { 'false' }
      & $Dotnet publish $project -c Release -r win-x64 --self-contained $self -o $target --nologo "-p:Version=$Version" -p:ContinuousIntegrationBuild=true
      if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $mode ($LASTEXITCODE)" }
    }
  }
  New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
  $shared = @(
    foreach ($path in 'dsh-voice-bridge/index.js','dsh-voice-bridge/package.json','dsh-voice-bridge/icon.svg','scripts/edge_tts_helper.py') {
      Get-ReleaseFile (Join-Path $Root $path) $path
    }
    $locales = @(Get-ChildItem -LiteralPath (Join-Path $Root 'dsh-voice-bridge/locale') -Filter '*.json' -File | Sort-Object Name)
    if ($locales.Count -eq 0) { throw 'Missing bridge locales.' }
    foreach ($item in $locales) { Get-ReleaseFile $item.FullName "dsh-voice-bridge/locale/$($item.Name)" }
  )
  $assets = @{}
  $manifest = [ordered]@{
    schema = 1; version = $Version; protocol = 2
    variants = [ordered]@{ fd = @(New-Variant $FdDir $false); sc = @(New-Variant $ScDir $true) }
  }
  $manifest | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $OutputDir 'speakdive-update.json') -Encoding utf8NoBOM
  Write-Host "v$Version packaged: 2 installers, $($assets.Count) update packages and manifest in $OutputDir"
} finally {
  if (-not $NoBuild -and (Test-Path -LiteralPath $work)) {
    $temp = Get-Item -LiteralPath $work
    if ($temp.Parent.FullName -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and
        $temp.Name -match '^speakdive-build-[0-9a-f]{32}$' -and -not ($temp.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
      Remove-Item -LiteralPath $temp.FullName -Recurse -Force
    }
  }
}
