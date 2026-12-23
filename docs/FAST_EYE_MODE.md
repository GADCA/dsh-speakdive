# Fast eye 模式（托盘菜单 · 持续看屏 · 连续指令）— 2026-12-17 20:36

> 后续更正（2026-12-23）：下文历史上把「好的，你退一下吧」当窗口最小化快路的描述已废弃。
> 这会抢在 DSH 语义判断前把「语音助手」/Edge 窗口最小化，用户只是在让助手退下。
> 该映射已删除，见 [CONVERSATION_END.md](CONVERSATION_END.md) 的 2026-12-23 15:07 节。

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

## 20:48 复盘：为什么用户看到还是 computer use，以及 20:50 的补强

日志证明用户确实成功启用了模式并把连续语音走通了：`20:40:28 fast-eye mode: ARMED` → `20:40:34 voice engine: fast-eye mode -> ON` + `10Hz watcher started pid=11216` → 之后 5 次 `fast-eye: persistent follow-up -> listening (no timeout)` → 到 `20:42:04` 用户手动取消勾选 `fast-eye mode: OFF (menu unchecked)`。模式本身已生效。

但**快车道当时只接受“句首 点击/点一下/… + 目标”**。用户实际说的是：

| 时间 | ASR 文本 | 旧版行为 |
|---|---|---|
| 20:40:38 | 点开我下面的微信。 | 命中旧 click parser，但把「我下面的微信」整个当目标；视觉模型返回 `wait`（679ms首token/723ms），**回退 DSH** |
| 20:40:56 | 把我的DBC harnessney最小化。 | 不以点击动词开头 → 不命中 → DSH（4.1s） |
| 20:41:08 | 再把我的paperthink最小化。 | 不命中 → DSH（4.5s） |
| 20:41:22 | 你现在在点开我的paperthink。 | 前缀“你现在在”挡掉 → 不命中 → DSH（4.7s） |
| 20:41:37 | 很好，你再把我的deept也点开。 | 嘴碎前缀 + 宾语在前 → 不命中 → DSH（3.4s） |
| 20:41:51 | 好的，你退一下吧。 | 不是点击句 → 不命中 → DSH（4.9s） |

**结论：`fast-eye mode` 管的是“持续看屏 + 连续续听 + 放宽 VAD”；真正绕过 DSH 的只有 `fastEyeVoice` 的点击快车道，而且旧匹配器太窄。它不是“所有操作都直接接管鼠标”，所以用户体感仍然是 computer use。**

### 20:50 已补强（bridge 已 reload；FastEyeCapture 已重新 publish；不重启 VoiceWake）

- `normalizeFastUtterance` 去掉“好的/很好/你/现在/在/再/帮我”等口癖；`parseFastVoiceIntent` 支持「点击/点一下/点开/打开/最小化/最大化/恢复/激活/切到/显示/唤起」+对象的自然说法，也支持「把 X 最小化」「把我的 deept 也点开」「好的，你退一下吧」。目标清理掉“我的/我下面的/屏幕上的”等指示词。
- 新 **窗口级快路（无模型、无截图）**：`FastEyeCapture.exe --window-action minimize|maximize|activate --query <title/进程名>`，EnumWindows + 不区分大小写/去符号匹配 + 最长公共子串模糊匹配（≥4 字）。`--window-action find` 只读验证：`DBC harnessney → Greeting — DeepSeek Harness score .638`、`deept → DeepSeek Harness .73`、`paperthink → PaperThink 1`、`微信 → 微信 1（当时 minimized）`。
- 「点开/打开 X」先尝试窗口激活（恢复最小化 + SetForegroundWindow/SwitchToThisWindow）；没有命中才走原来的单帧视觉点击/回退 DSH。「最小化/最大化/激活」失败就 return false 回退 DSH。「好的，你退一下吧」→ `minimize-foreground`：直接最小化当前前台窗口。
- 解析回归（6 条真实失败句）现在：`点开下面的微信→open微信`、`把…DBC harnessney最小化→minimize`、`…paperthink最小化→minimize`、`你现在在点开…paperthink→open paperthink`、`…deept也点开→open deept`、`好的，你退一下吧→minimize_foreground`；「把音量调小」仍 null→DSH。
- 端到端（inbox，Notepad 测试窗）：「把notepad最小化」→ `fast-eye window: minimize "notepad" elapsed=86ms result.ok=true minimizedAfter=true` → reply「好，最小化了。」e2e=1394ms（含 TTS 合成）；「点开notepad」→ `activate ... elapsed=110ms ... minimizedBefore=true minimizedAfter=false` →「好，打开了。」e2e=1289ms。相比刚才 DSH 3.4–4.9s 的模型时间，窗口动作本身 0.09–0.11s。
- **尚未覆盖**：更复杂的任务（找菜单、输入文字、点击非点击类多步）仍走 DSH；`退一下` 仅最小化当前前台窗口（不是“撤销操作”）；中文“记事本”窗口标题是英文 “Notepad”，本模糊匹配未做中英应用别名词表（说“打开记事本”之前仍会走 localFastOpen/DSH）。**不能声称全部操作都改走鼠标。**
- **测试失误记录**：这次用 inbox 直接驱动 VoiceWake 的普通（非 FastEye）快路后，回复完的 5 秒自动续听窗把用户在旁边说的话也当成指令送给了 DSH（turn37–39，包括“没事，没跟你说话，你退下吧。”）；用户说“拜拜。”命中 stop word 退出。之后立即停止 inbox 测试、关了测试 Notepad，VoiceWake 回普通监听。教训：**不要对运行中的当前语音会话发 inbox 测试消息；会留下自动续听窗并误收现场语音**。

## 21:00 新增 Fast 模式（全程快眼 · 直接鼠标）；原模式改名“日常模式”

托盘现在有两个互斥的模式勾选项：

- **`Fast 模式（全程快眼 · 直接鼠标）`**：用户说的“我要的 Fast”。第一次唤醒进入 ACTIVE 后，**该模式的任何语音指令都不再投给 DSH computer use**；要么直接鼠标/窗口快操作，要么单帧 `deepseek-flash` 给出 click/reply/wait。找不到就回一句“没看清”，不会再让 DSH 接管。
- **`日常模式（Fast eye 看屏 · 连续指令）`**：原 Fast eye 模式改名；仍保留复杂任务回退 DSH。

两者共用同一套 FastEye 会话底座（第一次唤醒→10Hz watcher→`live.jpg`→连续无超时续听→VAD 1800/1300→「好的，停止吧」停止→取消勾选）。`_fastEyeModeKind` 区分 `daily`/`fast`，`ArmFastEyeMode` 互斥切换（点另一个模式会先停止旧的重新待命）；首次 Woken 时 `EnsureFastEyeActiveFromWake()`。

### 状态文件（VoiceWake → bridge）

- TrayContext 在 `_fastEyeActive` 时写 `data\voice-bridge\fast-eye-mode.json`：`{"mode":"fast"|"daily","active":true,"at":"…"}`；Stop/退出/切换/未激活时删除。启动时也会删旧文件避免崩溃残留。
- bridge `readFastEyeModeState()`：读到 `fast` 就走 Fast 模式路由。

### bridge 路由

- `handleFile` 的本地 app 快路（0 token，比如“打开微信”）仍先跑，这也不走 DSH。
- 接着 `handleFastEyeVoiceClick`：支持我们补强过的自然点击/窗口操作（`把X最小化/点开X/退一下`等）。
- 若前一步没接住且状态=`fast`：调用 **`handleFastModeVoice(text, rec)`** —— 复用 `live.jpg`（要求 mtime<1500ms）→ `ctx.llm.stream(deepseek-flash, reasoningEffort:off, maxTokens:160, temperature:0)` 给“一帧 + 用户原话 → `{"action":"click","x":…,"y":…,"label":"…"}` 或 `{"action":"reply","text":"…"}` 或 `{"action":"wait"}`” → click 坐标验证并按 `.meta` 换算后 `FastEyeCapture --click sx sy`；reply 直接回。
- **Fast 模式绝不往下走 DSH**：`handleFastModeVoice` 成功/失败（无帧、模型 wait、JSON坏、坐标越界等）都写 reply（失败话术「我没看清要点的东西，再说一次吧。」/「Fast 模式这次没看清，再说一次吧。」）并 return。`fastEyeRunning` 互斥仍保护。
- 局限：planner 是**一步**（不会像 DSH 那样多条工具/多截图闭环）；用户要求“直接看就点”的简单指令可覆盖，复杂任务在 Fast 模式会得到“没看清”而不会自动改用 DSH。

### 验证

- `dotnet build VoiceWake` 0 errors + publish；VoiceWake重启 PID6228 (20:59:42)。重启时已经删掉旧状态文件。
- 为防再次把用户现场说话带入自动续听，**这次测试期间停在 VoiceWake 未启动状态**（避免 TTS/follow-up）: 手动起 `FastEyeCapture` watcher + 写状态文件 `{"mode":"fast","active":true}` + inbox 一条**不命中语法**的句子「现在看一下我的屏幕，告诉我是什么软件」→ 日志：
  `fast-mode voice: text="现在看一下我的屏幕，告诉我是什么软件" first=807ms total=1096ms usage={"inputTokens":904,"outputTokens":38,...} reply={"action":"reply","text":"当前屏幕显示的是 PaperThink（…）…"}`；
  同时 bridge 时间线里 **没有 `turn N start` / DSH**。证明 Fast 模式在语法没命中时会调用单帧 fast planner 而不是 computer use。然后手动杀 watcher/删状态文件，启动 VoiceWake；启动后读到最后 reply id，没有重播测试 reply，也没有自动续听。
- 未用系统托盘鼠标完整点击验证“勾选 Fast → 第一次唤醒 → ACTIVE 写状态文件”（CUA systemInput=false）；代码编译/状态写删逻辑已审过。其具体 Fast click 分支沿用之前已实测的强制换算+`--click` 方式；新的 planner click 分支这次没有真实点击测试（只测了 unmatched→reply 这条分支）。**用户首次用 Fast 模式试时请从「点击阅读」这类安全目标开始**。
