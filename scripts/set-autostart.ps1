param([switch]$Off)
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if ($Off) {
  Remove-ItemProperty -Path $runKey -Name 'VoiceWake' -ErrorAction SilentlyContinue
  "VoiceWake autostart removed"
  exit 0
}
$launcher = Join-Path $PSScriptRoot 'start-voice-assistant.ps1'
$psExe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
if (-not (Test-Path -LiteralPath $launcher)) { throw "launcher not found: $launcher" }
if (-not (Test-Path -LiteralPath $psExe)) { throw "PowerShell not found: $psExe" }
$value = '"' + $psExe + '" -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "' + $launcher + '"'
Set-ItemProperty -Path $runKey -Name 'VoiceWake' -Value $value -Type String
"VoiceWake autostart set -> launcher (starts DSH + bridge, waits for bridge, then VoiceWake): $launcher"
Get-ItemProperty -Path $runKey -Name 'VoiceWake' | Select-Object -ExpandProperty VoiceWake
