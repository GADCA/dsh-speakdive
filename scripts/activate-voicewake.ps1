# Swap only checked, sibling output directories. Keep the previous build for rollback.
# Copying into an existing folder mixes self-contained and framework-dependent runtimes.
function Install-StagedVoiceWake {
  param([Parameter(Mandatory)][string]$Root, [Parameter(Mandatory)][string]$Stage)
  $dist = Get-Item -LiteralPath (Join-Path $Root 'dist') -Force -ErrorAction Stop
  $source = Get-Item -LiteralPath $Stage -Force -ErrorAction Stop
  if (-not $dist.PSIsContainer -or -not $source.PSIsContainer -or
      ($dist.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
      ($source.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
      $source.Parent.FullName -ne $dist.FullName -or $source.Name -notmatch '^VoiceWake-staging-[0-9a-f]{32}$') {
    throw 'Unexpected VoiceWake staging directory.'
  }
  $target = Join-Path $dist.FullName 'VoiceWake'
  $exe = Join-Path $target 'VoiceWake.exe'
  $marker = Get-Content -LiteralPath (Join-Path $source.FullName 'voicewake.protocol.json') -Raw -Encoding UTF8 -ErrorAction Stop | ConvertFrom-Json
  if ($marker.protocol -ne 2 -or (Get-Item -LiteralPath (Join-Path $source.FullName 'VoiceWake.exe') -ErrorAction Stop).Length -le 0) {
    throw 'Invalid staged VoiceWake package.'
  }
  $backup = $null
  if (Test-Path -LiteralPath $target) {
    $old = Get-Item -LiteralPath $target -Force -ErrorAction Stop
    if (-not $old.PSIsContainer -or ($old.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
        $old.Parent.FullName -ne $dist.FullName) { throw 'Unexpected VoiceWake target.' }
    if (Get-Process -Name VoiceWake -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }) {
      throw 'Exit VoiceWake before updating the client.'
    }
    $backup = Join-Path $dist.FullName ('VoiceWake-previous-' + [guid]::NewGuid().ToString('N'))
    [IO.Directory]::Move($target, $backup)
    Write-Host "Previous build saved in $backup"
  }
  try { [IO.Directory]::Move($source.FullName, $target) }
  catch {
    if ($backup -and -not (Test-Path -LiteralPath $target)) { [IO.Directory]::Move($backup, $target) }
    throw
  }
}
