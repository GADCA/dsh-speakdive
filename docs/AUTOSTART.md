# Windows 开机自启：VoiceWake + DSH 后台宿主

## 问题

之前的 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\VoiceWake` 只启动
`VoiceWake.exe --autostart`。但 `voice-wake-bridge` 插件跑在 DeepSeek Harness Desktop
进程里；开机后如果用户不手动打开 DSH，VoiceWake 会把 inbox 指令发出去却没有 bridge 消费，
于是表现为“响应超时”。

## 现在的启动链

`HKCU\...\Run\VoiceWake` =

```
"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "F:\AIWorkspace\Codex\test-deepseek2\scripts\start-voice-assistant.ps1"
```

`scripts\start-voice-assistant.ps1` 在登录时（隐藏窗口）做：

1. 若没有 DeepSeek Harness 进程：用 `-WindowStyle Minimized` 启动 `DeepSeek Harness.exe`。
2. 若刚刚启动了 DSH：轮询 `data\voice-bridge\bridge.log`，等到新出现
   `voice-wake-bridge ready`（最多 60 秒），避免 VoiceWake 先起来后抢在 bridge 加载前发指令超时。
3. 若 VoiceWake 没在运行：启动 `dist\VoiceWake\VoiceWake.exe`。
4. 每一步写入 `logs\voice-assistant-launcher.log`。

如果 DSH 已在运行（如手动打开的），脚本会跳过等待直接启动 VoiceWake。两者都有单实例保护。

`set-autostart.ps1` 已改为写上面的 PowerShell launcher 命令；VoiceWake 托盘
“开机自启”的 `Autostart.Set(true)`（`src/VoiceWake/TrayContext.cs`）也写同一个 launcher，
所以用户取消/重新勾选托盘里的开机自启不会被改回旧的 VoiceWake-only 启动方式。

## 为什么不用 DSH CLI 直接起一个后台宿主

- 安装包里确有 CLI：`D:\DeepSeekHarness\Install\resources\runtime\cli\bin\dsh.cmd`，
  支持 `dsh web` / `dsh headless` 等。
- 但我们使用的 `desktop` profile 被 Electron 独占：执行
  `dsh --profile desktop --help` 会报
  `profile "desktop" is managed exclusively by the Electron application`。
- `web`/`headless` profile 不包含 `dsh-desktop-host` 和 desktop profile 的
  `@local/voice-wake-bridge` 安装（node_modules、模型、会话、插件授权都在 desktop profile）。
  要硬造一套 CLI profile 会复制/分叉整套 profile，存在双实例共享会话的冲突风险。
- 因此沿用官方支持的 `DeepSeek Harness.exe`（它内部就是 Electron 宿主运行 DSH），
  由开机脚本最小化启动并等待 bridge ready；既能工作，也不改变现有 profile 状态。

## 验证（2026-12-22 14:28）

- 注册表 `HKCU:\Software\Microsoft\Windows\CurrentVersion\Run\VoiceWake` 已替换为上述
  PowerShell launcher 命令（`mentions_launcher=True`）。
- 重建并 publish 修改后的 VoiceWake（`Autostart.Set`）。在 DSH 已运行的情况下执行
  `scripts\start-voice-assistant.ps1`：日志 `DeepSeek Harness already running` →
  `started VoiceWake` → `VoiceWake is running (pid 31204)`；脚本未重复启动 DSH。
- 没有实际重启 Windows / 杀掉当前 DSH 来做冷启动仿真（当前对话正由该 DSH 托管）。
  下一次登录时它会按脚本分支启动 DSH、等待 bridge、再起 VoiceWake。
