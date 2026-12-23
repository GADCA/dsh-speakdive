' Silent logon launcher. Windows' default terminal host can ignore PowerShell's -WindowStyle Hidden,
' which used to leave a black Windows Terminal window showing DSH's update banner at every boot.
' wscript is a GUI-subsystem process and Shell.Run(..., 0) starts PowerShell with SW_HIDE,
' so no terminal window is created. The PowerShell script then starts DSH and immediately
' asks its main window to close -> DSH's own close handler hides it to the system tray.
Option Explicit
Dim fso, sh, dir, ps, script, cmd
Set fso = CreateObject("Scripting.FileSystemObject")
Set sh = CreateObject("WScript.Shell")
dir = fso.GetParentFolderName(WScript.ScriptFullName)
ps = fso.BuildPath(sh.ExpandEnvironmentStrings("%SystemRoot%"), "System32\WindowsPowerShell\v1.0\powershell.exe")
script = fso.BuildPath(dir, "start-voice-assistant.ps1")
cmd = """" & ps & """ -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File """ & script & """"
sh.Run cmd, 0, False
