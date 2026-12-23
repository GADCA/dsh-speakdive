param([switch]$Off)
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if ($Off) {
  Remove-ItemProperty -Path $runKey -Name 'VoiceWake' -ErrorAction SilentlyContinue
  "VoiceWake autostart removed"
  exit 0
}
$launcher = Join-Path $PSScriptRoot 'start-voice-assistant.vbs'
$wscriptExe = Join-Path $env:SystemRoot 'System32\wscript.exe'
if (-not (Test-Path -LiteralPath $launcher)) { throw "launcher not found: $launcher" }
if (-not (Test-Path -LiteralPath $wscriptExe)) { throw "wscript not found: $wscriptExe" }
# wscript is a GUI-subsystem process; it runs PowerShell with SW_HIDE so Windows Terminal does
# not show a console window. The PS1 starts DSH and hides its window to the tray, then VoiceWake.
$value = '"' + $wscriptExe + '" //B //NoLogo "' + $launcher + '"'
Set-ItemProperty -Path $runKey -Name 'VoiceWake' -Value $value -Type String
"VoiceWake autostart set -> silent wscript launcher: $launcher"
Get-ItemProperty -Path $runKey -Name 'VoiceWake' | Select-Object -ExpandProperty VoiceWake
