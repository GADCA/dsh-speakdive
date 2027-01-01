# Offline first-WAV benchmark. Run from any directory. No VoiceWake install required.
param([string]$Dotnet)
$ErrorActionPreference = 'Stop'
$node = (Get-Command node -CommandType Application | Select-Object -First 1).Source
$output = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
foreach ($name in 'dist', 'voice-latency') {
    $output = Join-Path $output $name
    if ([IO.Directory]::CreateDirectory($output).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "Expected a local output directory, found a link at $output"
    }
}
$temp = [IO.Directory]::CreateDirectory((Join-Path $output 'tmp')).FullName
$settings = @{
    TEMP = $temp; TMP = $temp; TMPDIR = $temp
    DOTNET_CLI_HOME = Join-Path $output '.cli'
    NUGET_PACKAGES = Join-Path $output '.packages'
    DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    DOTNET_NOLOGO = '1'
    DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
    DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = 'true'
    DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'false'
}
$previous = @{}
try {
    foreach ($name in $settings.Keys) {
        $previous[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name, $settings[$name])
    }
    if ($Dotnet) {
        $exe = (Get-Command $Dotnet -CommandType Application | Select-Object -First 1).Source
    } else {
        # PATH may point to a runtime-only install. Check the SDK locations used by publish.ps1.
        $exe = $null
        $candidates = @((Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue).Source)
        if ($env:DOTNET_ROOT) { $candidates += Join-Path $env:DOTNET_ROOT 'dotnet.exe' }
        $candidates += (Join-Path $HOME '.dotnet/dotnet.exe'), (Join-Path $HOME '.dotnet8/dotnet.exe')
        foreach ($candidate in $candidates) {
            if ($candidate -and (Test-Path -LiteralPath $candidate -PathType Leaf) -and
                ((& $candidate --list-sdks) -match '^8\.')) { $exe = $candidate; break }
        }
        if (-not $exe) { throw 'Install the .NET 8 SDK or pass -Dotnet <path to dotnet executable>.' }
    }

    # The only references are local source files and the SDK reference pack.
    & $exe build (Join-Path $PSScriptRoot 'Latency.csproj') -c Release --nologo --disable-build-servers `
        --source $PSScriptRoot -p:NuGetAudit=false --artifacts-path $output -o (Join-Path $output 'bin')
    if ($LASTEXITCODE) { throw "Latency build failed ($LASTEXITCODE)" }
    & $node (Join-Path $PSScriptRoot 'bench.mjs') $exe
    if ($LASTEXITCODE) { throw "Latency benchmark failed ($LASTEXITCODE)" }
} finally {
    foreach ($name in $previous.Keys) {
        # A missing variable and an empty string differ in PowerShell 7.5+.
        if ($null -eq $previous[$name]) { [Environment]::SetEnvironmentVariable($name, [NullString]::Value) }
        else { [Environment]::SetEnvironmentVariable($name, $previous[$name]) }
    }
}
