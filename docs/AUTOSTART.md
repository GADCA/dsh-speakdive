# Windows 登录时启动 dsh-speakdive

可以在 VoiceWake 托盘菜单的「更多」中勾选或取消「开机自启」。它只影响当前用户，登录 Windows 时生效。也可在仓库根目录用 Windows PowerShell 5.1 操作。

```powershell
# 启用
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\set-autostart.ps1

# 关闭
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\set-autostart.ps1 -Off
```

## 指定 DeepSeek Harness 桌面版

如果 DSH 已在运行，启动器沿用当前进程，不操作现有窗口。若要使用自定义安装目录，请把用户环境变量 `DSH_EXE` 设为桌面版可执行文件的完整本地路径。以下示例请替换为自己的实际安装位置。

```powershell
$env:DSH_EXE = 'C:\Apps\DeepSeek Harness\DeepSeek Harness.exe'
[Environment]::SetEnvironmentVariable('DSH_EXE', $env:DSH_EXE, 'User')
```

第一行仅影响当前 PowerShell 及子进程，第二行让该设置在下次登录时也可用。显式路径无效时会记入日志，避免误启动其他安装副本。要恢复自动查找，可在 Windows 用户环境变量中删除 `DSH_EXE` 并重新登录。

没有设置 `DSH_EXE` 时，脚本依次在 `%LOCALAPPDATA%\Programs` 和 `%ProgramFiles%` 下查找 `DeepSeek Harness`、`DeepSeekHarness`、`DeepSeekHarness\Install` 子目录中的 `DeepSeek Harness.exe`，最后兼容旧路径 `D:\DeepSeekHarness\Install\DeepSeek Harness.exe`。需要在桌面版的 desktop 配置中安装并启用语音桥。启动器不会调用命令行版 DSH。

## 登录后会发生什么

1. 当前用户注册表 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 中的 `VoiceWake` 项通过 `wscript.exe` 调用 [start-voice-assistant.vbs](../scripts/start-voice-assistant.vbs)，再隐藏运行 [start-voice-assistant.ps1](../scripts/start-voice-assistant.ps1)。
2. 如果 DSH 尚未运行，脚本请求以最小化方式启动。应用自身可能显示主窗口。脚本不会关闭窗口，也不会强制将 DSH 隐藏到托盘。
3. 如果 VoiceWake 未运行且 DSH 已启动，脚本最多等待 60 秒，检查 `data\voice-bridge\heartbeat.json`。有效心跳须包含不低于 2 的协议版本、非空的 `instanceId` 和毫秒时间戳 `at`。时间戳距当前时间须小于 18 秒，允许最多 5 秒的时钟超前。刚启动 DSH 时还要求心跳来自本次启动之后。
4. 脚本启动 `dist\VoiceWake\VoiceWake.exe`。若找不到 DSH 或心跳超时，VoiceWake 仍可进入托盘，语音桥恢复连接前无法提交指令。已有 VoiceWake 实例时不会重复启动。

## 检查和排错

可从仓库根目录手动运行同一启动器，然后查看启动日志。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\start-voice-assistant.ps1
Get-Content -LiteralPath logs\voice-assistant-launcher.log -Tail 15
```

- 出现 `Invalid DSH_EXE` 或 `Desktop not found` 时检查桌面版路径和用户环境变量。
- 出现 `No fresh v2 heartbeat` 时，确认 DSH 已登录、语音桥已启用，并检查插件与客户端是否使用同一仓库的 `data\voice-bridge`。详情见[安装与排错](SETUP.md)。
- 如果移动过仓库，请重新启用一次「开机自启」，使登录项指向新位置。
