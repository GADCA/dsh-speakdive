# Fast eye 模式（托盘菜单 · 持续看屏 · 连续指令）— 2026-12-17 20:36

## 怎么用

1. 托盘图标右键 → 勾选 **「Fast eye 模式（持续看屏 · 连续指令）」**。此时只是待命，状态条变成“Fast eye 待唤醒”。
2. **第一次唤醒**说「你好小yi」→ 模式真正 ACTIVE：
   - VoiceWake 立即在后台启动一个 `FastEyeCapture.exe`，以约 **10Hz** 持续抓 PrimaryScreen，缩放 1280×720 JPEG 写到 `data\voice-bridge\fast-eye\live.jpg`；只读、不注入。它从这次唤醒一直运行，**直到你说停止**。
   - 你的那句指令照常处理（如「点击阅读」：bridge 直接复用刚写出的 `live.jpg`，不再临时启动抓屏，见下）。
3. 回复播完 700ms 后自动进入续听，**不用再唤醒**；在 Fast eye 模式下这个续听**没有5秒超时**，可以一会儿说一句、一会儿再下一句。
4. **说「好的，停止吧」**（或「不用了」「停止监听」「算了」等 FollowUp 停止词）→ VoiceEngine 识别为结束语：不送 bridge/DSH，显示「好，Fast eye 模式停止了。」；TrayContext 自动取消菜单勾选、`fastEyeMode=false`、杀掉抓屏进程、删 `live.jpg`。之后回到普通监听（仍需唤醒词）。
   也支持同时取消托盘菜单、按托盘“暂停监听”退出（都会清理 watcher）。
5. 重新勾选才会再进入下一次 Fast eye 会话。**不持久化**：重启 VoiceWake 后默认关闭。

### 更宽松的语音判定（仅 Fast eye ACTIVE 时）

| 参数 | 普通 | Fast eye |
|---|---:|---:|
| 正常说完后的静音判定 `silenceMs` | 1100ms | **1800ms** |
| 句末已带标点时的 early 判定 | 700ms | **1300ms** |
| 唤醒后第一次说话的最长等待 | 5000ms | **15000ms** |
| 单句最长录音 | 20000ms | **45000ms** |
| 回复后的自动续听 | 5000ms 后结束 | **无超时，直到停止语** |

参数在 `config/settings.json → vad.fastEyeSilenceMs / fastEyeEarlySilenceMs / fastEyeNoSpeechTimeoutMs / fastEyeMaxUtteranceMs`；缺省值在 `AppSettings.VadSettings` 中同样存在（1800/1300/15000/45000）。`FollowUpAlways` 默认已是 true；即使它不是 true，Fast eye ACTIVE 时 `FinishReply` 也强制续听。

空白 ASR（例如杂音/回音被转成「。」）在 Fast eye 续听里**不会结束连续模式**：`VoiceEngine.FinishUtterance` 的清空分支会继续 Woken，保留 `_followUp=true`；普通模式不变。

## 实现位置

- `src/VoiceWake/TrayContext.cs`
  - 菜单项 `_fastEyeItem`（CheckOnClick）；字段 `_fastEyeModeArmed`（勾选待命） / `_fastEyeActive`（第一次唤醒后） / `_fastEyeCapture` watcher 进程。
  - `OnFastEyeMenuClick()` → `EnsureFastEyeActiveFromWake()`（从 `OnStateChanged(Woken)` 调用，仅首次）→ `StartFastEyeWatcher()`（`AppPaths.DataDir\voice-bridge\fast-eye\live.jpg`, interval100ms, duration1h，停止时主动 Kill）。
  - `_engine.FastEyeStopped += ... Ui(StopFastEyeMode("stop phrase"))`；菜单取消、暂停、退出都会 `StopFastEyeMode` → `SetFastEyeMode(false)`（清标志），杀 watcher、删图、取消勾选。
  - 状态文本：待唤醒 `● Fast eye 待唤醒 — 说「…」开始连续看屏`；ACTIVE 续听 `Fast eye 续听中 — 直接说，说「好的，停止吧」结束`。
- `src/VoiceWake/VoiceEngine.cs`
  - 新事件 `FastEyeStopped`，bool `_fastEyeMode`，`SetFastEyeMode(bool)`。
  - `OnTick`：ACTIVE 时用 `FastEyeSilenceMs`/`FastEyeEarlySilenceMs`；无语音等待用 `FastEyeNoSpeechTimeoutMs`；句长用 `FastEyeMaxUtteranceMs`；**followUp + fastEye 时跳过 `followUpWait` 超时**（唯一让连续模式停下来的途径是停止语/菜单/暂停/退出）。
  - `FinishUtterance`：`(wasFollowUp || fastEye) && FollowUp.LooksLikeStopWord(...)` 时若 fastEye：清标志、`CancelUtterance("好，Fast eye 模式停止了。")`、触发 `FastEyeStopped`；否则原 followUp 行为不变。`FollowUp` 已有正则识别「好的，停止吧」→ 已加自测用例（82 passed，0 failed）。
- `dsh-voice-bridge/index.js`
  - `handleFastEyeVoiceClick` 优先复用最近1500ms内更新的 `fast-eye\live.jpg`+`.meta`（日志 `frame=live`）；不存在或过期时仍走原来的单次抓屏（`frame=oneshot`）。
  - 模式里的语音命令仍由原 `handleFile` 处理；「点击X」走 FastEye 快车道，其他仍 DSH。没有改「手动 fast-eye shadow」控制。
- `dist/FastEyeCapture` 重新 publish（`--click x y` 与 `.meta` 的 screenWidth/Height/frameWidth/Height 在之前的版本已有）。

## 验证记录（2026-12-17 20:36–20:38）

- `dotnet build VoiceWake` OK；`--selftest-followup`：**82 passed, 0 failed**（含「好的，停止吧」「好的停止吧。」「好，停吧」「可以停了」）。
- 重启 VoiceWake PID31256 (20:36:33)，`TrayContext started`；加载新设置；插件 manager 重新激活 voice-wake-bridge。
- 由于无法在不影响用户时自动点右上角托盘菜单（CUA `systemInput:false` 且 Tray 不是普通窗口），**菜单点击→第一次语音唤醒这一段没有用机器自动化走通**，需要用户手动看勾选/唤醒；但两条核心新路径分别验证：
  - watcher 兼容：手动启动 `FastEyeCapture.exe --out live.jpg --interval 100 --duration 30000 ...`（对应 VoiceWake 启动的相同参数）；截图文件持续刷新（长度约140KB，`.meta` 屏幕2560×1440）。
  - bridge live 复用：有 `live.jpg` 时发 inbox「点击阅读」→ 日志 `fast-eye voice: target="阅读" first=691ms total=797ms frame=live ... {"action":"click","x":392,"y":39,"label":"阅读"}` → `CLICKED screen=(784,78) total=924ms` → TTS「好，点好了。」。证实优先用常驻帧而不是临时启动抓屏。（这一轮首token691ms，比上次364ms慢，是网络波动；仍约1s点完。）
  - 测试完停止模拟 watcher / 清理 live 文件；没有遗留 FastEyeCapture 进程。
- `VoiceEngine` 的连续模式分支以代码 + 自测覆盖停止词；真实麦克风连续说多句直到「好的，停止吧」的体验需用户在托盘启用后验证。

## 费用（是否每秒都在花 API 钱？）

**不按每秒计费，也不在“看屏”本身调用模型。**
- ACTIVE 时的 10Hz watcher 只是本地 `CopyFromScreen + 缩放 + JPEG`（实测约35ms/帧，本机一个核心的一部分 + 约1.4MB/s 临时文件写）；**0 token、0 API 费用**。
- 只有你发出并成功识别一条指令（例如「点击阅读」），bridge 才把**一帧** + 短提示送 `deepseek-flash`；这条快车道约1次模型调用，加一条 TTS。没有语音/没命中“点击X”就只本地抓屏，不发模型。如果你说非点击复杂任务，DSH 原流程照常计费。
- 以实测单帧约850 input + 约18 output tokens为例，按 DeepSeek 官方 2026-12-17 价格（deepseek-flash：缓存未命中 input 空闲1元/高峰2元/百万；output 空闲4元/高峰8元/百万）：一次约 **0.00092元（空闲）/0.00184元（高峰）**，也就是约 **0.09–0.18分/次**。TTS另几厘。每次具体token以 usage 日志/账单为准。
- 假如不是“只 locally 看”，而是真的把10Hz每一帧都送模型（本模式**没有**这么做）：850tok×10fps=8500 input tok/s → 仅输入约 **0.0085元/s（空闲）～0.017元/s（高峰）**，约 **30–60元/小时**，还没算输出/TTS。这个对比说明为什么“10Hz本地看屏 + 指令才调用”很省：常开看屏只花本机CPU，API按你真正发出的指令算。
- 官方价格页：https://api-docs.deepseek.com/zh-cn/quick_start/pricing/

## 回滚

- 上一个已验证版本：**tag `pre-fast-eye-mode-20261217` = commit `97e6609`**（语音点击快车道、无 Fast Eye 模式）。
- 更早只读原型：`pre-fast-eye-live-20261217` = `2131446`。
- 模式提交后若 tray 菜单异常：`git checkout pre-fast-eye-mode-20261217` 后重新 publish + 重启 VoiceWake 即可回到没有 Fast Eye 模式的版本。
