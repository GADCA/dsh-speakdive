# Windows 开机自启：VoiceWake + DSH 后台宿主

> **2026-12-23 19:27 修复（请以下面的新链路为准；下文旧 PowerShell Run 条目已被替换）**：
> 原 `HKCU\...\Run\VoiceWake` 直接跑 `powershell.exe -WindowStyle Hidden -File ...ps1`。
> Windows 11 的默认终端托管（Windows Terminal）会忽略这个隐藏标志，开机出现一个黑色
> “Windows PowerShell 5.1”窗口，里面是 DSH 的更新检查与 `dsh web:` 输出；同时
> `Start-Process DSH.exe -WindowStyle Minimized` 也被 Electron 自己的 `window.show()` 覆盖，
> DSH 主窗口仍弹出来。现改为 **wscript(VBS, SW_HIDE) → 隐藏 PowerShell → 启动 DSH →
> 主窗出现后立刻 CloseMainWindow() 让它走 DSH 自己的“关闭→隐藏到托盘”**；后台 host 和
> voice-wake-bridge 继续运行，DSH 的托盘图标仍在，重新打开 App 即可显示主窗口。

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

## 2026-12-23 19:27：静默启动（无黑窗、无 DSH 前台弹出）

### 现场证据（19:23 开机）

- 可见窗口：`WindowsTerminal pid=25632 title="Windows PowerShell 5.1"`，屏幕显示
  “Checking for update / Staging percentage / dsh web: http://127.0.0.1:65124/?token=…”
- 同时 DSH 主窗 `DeepSeek Harness` 可见（`Greeting — DeepSeek Harness`），
  `VoiceWake` 在 19:23:17 正常起来，launcher 日志写 `started DeepSeek Harness (minimized)`。
- 旧 Run 命令确实是 `powershell.exe ... -WindowStyle Hidden -File ...\start-voice-assistant.ps1`，
  但 Windows Terminal 仍然显示窗口；`-WindowStyle Minimized` 也没有阻止 DSH 的 show()。

### 新启动链

`HKCU\Software\Microsoft\Windows\CurrentVersion\Run\VoiceWake` =

```
"C:\Windows\System32\wscript.exe" //B //NoLogo "F:\AIWorkspace\Codex\test-deepseek2\scripts\start-voice-assistant.vbs"
```

1. `start-voice-assistant.vbs` 用 `WScript.Shell.Run(..., 0, False)` 启动 PowerShell（SW_HIDE）。
   wscript 是 GUI 子系统进程，且我们实测用同样方式启动一个隐藏 PowerShell `Start-Sleep`，
   **没有产生任何 WindowsTerminal 进程/窗口**。
2. 隐藏的 `start-voice-assistant.ps1` 若发现 DSH 没在运行：启动 `DeepSeek Harness.exe`，
   然后以 100ms 轮询其主窗口；一旦 `MainWindowHandle != 0`，调用
   `Process.CloseMainWindow()`（发 WM_CLOSE）。DSH 的 close handler 会 `window.hide()`
   到系统托盘（`background-close-confirmed` 标记存在），**不会退出 host**。
   只有脚本自己刚启动 DSH 时才做这一步；DSH 已经在运行时不会去隐藏用户当前窗口。
3. 继续轮询 `data\voice-bridge\bridge.log` 等 `voice-wake-bridge ready`（最多 60 秒），
   再启动 VoiceWake。每一步写入 `logs\voice-assistant-launcher.log`。
4. 手动重新打开 DSH（`DeepSeek Harness.exe`/快捷方式）会触发 single-instance 的
   `focusPrimaryWindow()` 显示隐藏的主窗；也可点托盘里的 Open。

### 本次修改

- 新增 `scripts/start-voice-assistant.vbs`（wscript SW_HIDE，无控制台）。
- `scripts/start-voice-assistant.ps1`：启动 DSH 时保存 Process 对象，循环中发 WM_CLOSE
  让其隐藏到托盘；保留等待 bridge ready 再启动 VoiceWake。
- `scripts/set-autostart.ps1` 和 `src/VoiceWake/TrayContext.cs` 的 `Autostart.Set(true)`
  都改为写 wscript VBS 的 Run 值；托盘“开机自启”开关以后不会再写回 PowerShell 旧命令。
- 已重新 build/publish VoiceWake，停止后通过 launcher 重启为 PID 2252；当前注册表已确认是
  wscript VBS 命令，不含 `powershell.exe -File`。

### 验证（不重启系统）

- 用同样的 `wscript.exe ... vbs` 启动隐藏 PowerShell：**WindowsTerminal=0 新窗口、0 个可见窗口**；
  隐藏脚本正常写入 marker 并运行。
- 在当前 DSH 上直接验证 `CloseMainWindow()`：主窗口 `visible` 从 True → False，进程/host 仍在；
  随后正常启动 `DeepSeek Harness.exe` 时（去掉 shell 里误设的 `ELECTRON_RUN_AS_NODE=1`）
  300ms 内主窗口恢复可见。测试后已恢复窗口可见，没有关闭 DSH 后端。
- 未实际重启 Windows 做整条开机链路 E2E；下次登录生效。配置和脚本版本已提交。
