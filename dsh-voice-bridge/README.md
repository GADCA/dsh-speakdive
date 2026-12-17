# dsh-speakdive 语音唤醒桥 · `@local/voice-wake-bridge`

DeepSeek Harness（DSH）的 Host 插件（bundle）：把 **VoiceWake** 识别出的语音指令送进
DSH 里一个固定的会话 **「语音助手」**，由该会话的 agent 用 **computer use** 执行；
干完活后把最终文字回复写回 `reply.json`，VoiceWake 会让胶囊再次出现并用 **DeepSeek 流式 TTS** 朗读
（失败时回退 Edge-TTS 晓晓）。

> 这是 [dsh-speakdive](../README.md) 的一部分：完整的唤醒词、本地 ASR、悬浮窗、TTS 在 `src/VoiceWake/`。
> 本插件只做 DSH 这一侧的桥接，纯 Node ESM，**不依赖任何第三方 npm 包**。

## 数据流

```
你说话 → 你好小yi (本地 KWS) → SenseVoice 本地转写 → VoiceWake 写 data\inbox\cmd-*.json
       → 本插件（每 100ms 扫 inbox）→ 本地快路径（开 app 整句：0 模型）或送固定语音会话
       → ctx.sessionController.prompt() 到固定会话「语音助手」(standard preset，全工具) → 直接回答 / web_search / 必要时的 cua_run_code / pwsh
       → step/tool 事件 → data\voice-bridge\progress.json（最新一步 stage/detail）→ VoiceWake 工作态流光球
       → 模型流式文本（agent/assistant-stream）→ 完整句先做 TTS 预取
       → turn/end → 取最后一段 assistant 文字 → DeepSeek TTS 合成 PCM→WAV → reply.json 带 audioPath
       → VoiceWake：胶囊再现 + 播放 WAV（无 audioPath 时回退 Edge-TTS）
```

## 它做什么

- **固定会话**：第一次来指令时 `sessionController.create({ workspaceId, agentPreset: 'standard' })`，
  改名「语音助手」，之后所有语音指令都进同一个会话（上下文连续）；会话被删会自动重建。
- **免手权限**：给「语音助手」会话切 `permissionPreset: danger-full-access`；
  在 `user-questions/request`（`prepend: true`）里只对**该会话**的 CUA `cua-app-access` 授权卡
  自动选「Allow for this session」（不选 Always allow，不影响别的会话）。
- **语音助手系统提示**：`agent.ctx.systemPrompt.section` 注册为 `deployment:persona-prefix`（`complete:true`，同名覆盖 preset 的 persona；否则会 `multiple complete prompt sections`），只给该会话注入：语音转写可能有错字、直接执行别反问、**先判断用不用工具**（能凭大模型知识答就直接答；要查资料走 web_search / web_fetch；只有真的必须操作电脑才用 computer use）、**简短自然口语回复（会被朗读）**、速度要求、**CUA 速查**（listApps→getApp→getWindows→getScreenshot→click([x,y])→typeText→pressKey、app.show、pwsh Start-Process 开新应用；不要猜 API）。
- **全能力（默认）**：2026-12-17 晚按用户要求，`agentPreset` 从 6 工具的 `voice-fast` 实验版改为 shipped **`standard`**：该会话实际拿到 **35 个标准工具**（cua_run_code / pwsh / read_image / web_search / web_fetch / 文件读写与搜索 / jobs / skills / 子 agent / workflow / plugin_manager 等），再加上只在语音会话注册的 **`voice_memory`**，共 **36 个**（2026-12-17 16:51 清会话实测 request/header）。保留全部智能体和大模型能力。提示词仍强制先分派「直接答 / 联网查 / 才操作电脑」；普通知识不调工具（实测「17 乘 23」719ms），查天气 1 次 web_search 4.1s。`effortRouter:false` + `reasoningEffort:'off'` 保留；旧的 minimal 速度基线见 [docs/SPEED_TEARDOWN.md](../docs/SPEED_TEARDOWN.md) 和 [docs/TESTING.md §11.11](../docs/TESTING.md)。
- **联网查资料预算**：每轮语音最多执行 `webToolCallBudget`（默认 4）次 web_search/web_fetch；工具 pre-execute 硬闸会在用完后拒绝继续搜，要求模型立刻作答。另在系统提示里要求把不同说法合并到同一次 `queries`，摘要片段够用就别再 fetch；并优先采信期刊官网/出版社指南。实测从旧 118.7s / 21 步（CUA+pwsh）降到 17.6s / 4 步（web_search）。
- **本地快路径**：整句「打开/启动 微信/原神/记事本/计算器/资源管理器/Edge浏览器/设置/任务管理器/终端」→ 不发模型、0 token，直接 `spawn` 对应 app，再写 `reply.json`（inbox→reply 旧实测 203ms）。配置 `localFastOpen`（默认 true）/ `localApps`；只匹配整句，带后续任务的指令仍进 DSH。**未做微信测试**；微信/原神默认 path 仅按本机配置。
- **FastEye 语音点击快车道（默认开，`fastEyeVoice:true`）**：解析明确点击命令（点击/点一下/点开/按一下/选择 + 目标）。`FastEyeCapture.exe` 取当前最新一屏（1280×720）→ `deepseek-flash` 返回 `{action:"click",x,y,label}`（或 wait）→ 本地用 Win32 按真实屏幕比例换算坐标并点击 → 写带 TTS 的 `reply.json`（「好，点好了。」）；不经过 DSH agent/tool。**安全回退**：解析不匹配/拿不准/模型 wait/label 与目标不重叠/坐标越界/任何错误 → 原 `handleFile` 继续走 DSH。实测「点击阅读」：`tFinal→click 911ms`（模型首 token364ms、单步合计555ms），`tFinal→spoken 4.04s`；前一次「点击目标按钮」模型返回 wait 时回退 DSH，12.75s/7步。关闭：`fastEyeVoice:false`。
- **DeepSeek TTS + 流式预取（2026-12-17 16:xx 提速）**：启用了官方 `dsh-read-aloud-bundle` 后 `ctx.get('textToSpeech')` 提供 `deepseek-tts`（24kHz PCM 流）。`agent/assistant-stream` 的 `text-delta` 到达时，完整句（。！？!?…）且该 attempt 还没有 tool-call，就立刻并行合成这句；`writeReply` 时把预取 PCM 按顺序拼接、补 WAV 头写进 `data\voice-bridge\tts\<turn>-<ms>.wav`，`reply.json` 带 `audioPath` 与 `tts` 数据（`waitMs/totalMs/prefetched`）。VoiceWake 的 `ReplySpeaker.PlayAudioFileAsync` 直接播 WAV，失败/无 audioPath 时仍走旧的逐句 Edge-TTS。实测同一句 DeepSeek TTS 1.0–1.2s 全出（Edge 首包 2.7s）；两句话并行预取总等待 **2.30s→1.20s**。
- **计时**：VoiceWake 的 `CommandRecord` 加 `tFinal` / `speechEndAt` / `utteranceDoneAt`；bridge 用 `turn/start`/`agent/assistant-stream`/`turn/end` 记录 `turnStart→firstText→end` 和 `final→turnStart`（日志 `latency turn …`），`reply.json` 加 `modelMs` / `endToEndMs` / `tts`；VoiceWake 日志写 `tts: playing pre-synthesized audio …` → `assistant reply spoken`。`end-of-utterance` 日志现在带 `endpoint=350|800ms`。
- **可选慢档（判档/思考）**：仍保留 `classifyEffort`，要开启时设 `effortRouter:true` + `reasoningEffort:'low'`（`low/high/max`，步数 ≥8 或错误 ≥2 自动升档）。默认关掉，因为每条指令省一次 0.3–0.6s 的判档 LLM 往返，且 Opensky 的 DeepSeek 路线本来也关 thinking。
- **长期记忆「小本本」→ 按需 `voice_memory` 工具**：`data\voice-bridge\memory\MEMORY.md`。只有用户明确说「记…」时才允许写（`tools/pre-execute` 硬闸）。**不再每轮把 MEMORY.md 条目自动注入 user message**；改为在语音 agent 的 `agent.ctx.get('tools')` 上注册专属 `voice_memory` 工具（不是全局，名字 36 个之一）：`query` 传 1~3 个关键词 → 本地按 2-gram 匹配 `MEMORY.md` 的小本本条目，只返回最高分命中（最多 6 条）；`query:"*"` 只在用户明确问「你记得我什么」时列全部（最多 30 条）。系统提示明确说闲聊 / 通用知识 / 操作电脑 / 查资料不要调；搜不到照实说。实测「你记得我女朋友的生日吗？」→ 模型调用 `voice_memory {"query":"女朋友 生日"}` → 返回**仅** `[人物] 女朋友的生日：12 月 3 日` → 两句话答对（2 steps，1.3s）；「17 乘 23 等于多少？」→ **1 step、无记忆注入、无 voice_memory 调用**。新会话 user message 已无旧 `[长期记忆 · 按需召回]` 前缀。
- **回复回传**：`assistant/message` 记本轮最后一段文字，`turn/end` 且 `reason.kind==='completed'` 时
  写 `data\voice-bridge\reply.json`（`id`, `text`, `turn`, `effort`, `durationMs`, `at`）。
- **工作进度**：`turn/start` / `step/start` / `assistant/message`（tool-call）/ `tool/result` / `turn/end` 更新
  `data\voice-bridge\progress.json`，字段有 `file` / `turn` / `step` / `state`(`working`/`done`/`error`) /
  `stage` / `detail` / `startedAt`。`detail` 只取工具名 + 参数里的 `description` / `command` 摘要（不含模型思考）。
  VoiceWake 轮询它驱动工作态流光球；鼠标悬停时显示「第 N 步 · stage」+ detail；`turn/end` 后写 reply 并恢复胶囊。
- **投递可靠性**：`requestId = "voice-wake:<文件名>"`（session-controller 内去重）；成功移
  `delivered\`、失败移 `failed\`、首次启用把 inbox 遗留旧指令移到 `skipped\`（不重放）。
- **可选控制**：`data\voice-bridge\control.json`，`{"action":"cancel"}` 取消当前 turn，
  `{"action":"new-session"}` 下次指令换新会话。`{"action":"fast-eye"}` 是 **只读 shadow 原型**：10Hz 抓当前屏、只取最新帧、`deepseek-flash` 返回一个建议 JSON（不执行输入，最多4步，约3s）；状态/报告见 `fast-eye-report.json`。详见 [docs/FAST_EYE_PROTOTYPE.md](../docs/FAST_EYE_PROTOTYPE.md)。

## 配置（`cordis.patch.yml` 的 `config`）

默认值来自 `index.js` 的 `DEFAULTS`；也可以用 `cordis.patch.yml` 覆盖：

| 字段 | 默认 | 说明 |
|---|---|---|
| `inboxDir` | `<repo>\data\inbox` | VoiceWake 输出目录（`cmd-*.json`） |
| `stateDir` | `<repo>\data\voice-bridge` | 状态、日志、归档、回复、记忆 |
| `workspacePath` | `<repo>` | 语音会话所属 workspace |
| `sessionTitle` / `workspaceTitle` | `语音助手` | 会话名 |
| `agentPreset` | `standard` | 用 shipped `standard`（35 工具全开）；早期 `minimal`/`voice-fast` 实验仅作历史基线 |
| `permissionPreset` | `danger-full-access` | 免审批 + 全访问（见「安全」） |
| `pollMs` | `100` | 扫 inbox 间隔（同时 VoiceWake 的 reply/progress 轮询 400→100ms） |
| `deepseekTts` | `true` | 用 DSH `textToSpeech` 的 DeepSeek PCM 流先合成回复 WAV（需启用 read-aloud-bundle）；失败回退 VoiceWake 的 Edge-TTS |
| `autoApproveCuaAccess` | `true` | 自动同意语音会话的 CUA 应用授权卡 |
| `effortRouter` | `false` | 是否需要每条先跑一次轻量 LLM 判档；默认关（speed）。开时配合 `reasoningEffort: 'low'` |
| `reasoningEffort` | `off` | 语音会话固定思考档；默认 off（最快）；退路 `low/high/max` |
| `classifierTimeoutMs` / `classifierMaxTokens` | `6000` / `96` | 仅 `effortRouter:true` 时的一次判档限制 |
| `escalateAfterErrors` / `escalateAfterSteps` | `2` / `8` | 仅判档开启时的升档阈值（off 不会升档） |
| `webToolCallBudget` | `4` | 每轮语音最多 web_search/web_fetch 调用次数；超出由 tools/pre-execute 拒绝并要求立即回答 |
| `localFastOpen` | `true` | 启用零模型「打开/启动 app」本地快路径 |
| `localApps` | 微信/原神/记事本/计算器/资源管理器/Edge/设置/任务管理器/终端 | 别名、exe/lnk 目标、args、workdir、TTS 回复；可按机器改 |
| `maxAttempts` | `3` | 单条指令投递失败重试次数 |
| `clientTimeZone` | `Asia/Shanghai` | 传给 prompt 的时区 |
| `memoryDir` | `''`（= `<stateDir>\memory`） | 记忆文件目录 |

**路径**：默认 `REPO_ROOT` 由插件文件位置推出（`<repo>/dsh-voice-bridge/index.js` 的上一级）。
如果你把插件拷贝到别处安装，或日志里 `inbox=` 不是你的仓库路径，请在 `cordis.patch.yml` 的
`config` 里显式写 `inboxDir` / `stateDir` / `workspacePath`（示例见该文件注释）。

## 状态文件（`data\voice-bridge\`）

| 文件 | 内容 |
|---|---|
| `state.json` | `sessionId` / `workspaceId` / `processed[]` / `skipped[]` |
| `session.json` | 当前语音会话 |
| `last-delivery.json` | 最近投递回执（`status`, `text`, `recalled`, `effort`...） |
| `reply.json` | 最近一条 assistant 回复（VoiceWake 读这个 + TTS）；有 `audioPath` 时直接播 DeepSeek TTS WAV |
| `progress.json` | 最近一轮工作中的最新一步（`step` / `stage` / `detail` / `state`；VoiceWake 轮询显示流光球） |
| `bridge.log` | 插件日志 |
| `delivered\ failed\ skipped\` | inbox 归档 |
| `memory\MEMORY.md` | 长期记忆（首次自动创建空模板） |
| `tts-cache\` | VoiceWake 的 TTS 缓存（由 VoiceWake 管理） |
| `tts\` | bridge 预合成的 DeepSeek TTS WAV（`turn-…wav`，VoiceWake 播放） |

## 安装 / 重载

1. 在 DSH 里对助手说：用 `plugin_manager` 把本目录（绝对路径）安装为 bundle；
2. 启用 **语音唤醒桥**（行 id `include:voice-wake-bridge`）；
3. 看 `data\voice-bridge\bridge.log` 出现 `voice-wake-bridge ready (inbox=...)`。

改完 `index.js` 后：`plugin_manager set_plugin { target: "include:voice-wake-bridge", enabled: true }`
会触发 HMR 重载（等价的可以在 DSH 里让助手重载）。

## 安全 / 限制

- 「语音助手」会话是 **danger-full-access + 免审批**，并自动同意 CUA 的应用访问卡。它能做的
  ≈ 你本人能做的。想收回：`permissionPreset: workspace-write`、`autoApproveCuaAccess: false`。
- 需要用户自己在 DSH 里配置一个能看图、支持 reasoning effort 的模型（实测 `deepseek-v4.1-flash-1214`）。
- 依赖于 DSH 0.3.0-rc.2 的 Host API（`sessionController`, `agents`, `workspaceRegistry`,
  `ctx.llm.stream`, `agent.model.select`, `user-questions/request`, `tools/pre-execute`）。
  `package.json` 里声明了 `engines.dsh: "^0.3.0-rc.2"`；DSH 升级后若 API 有变需适配。
- 语音识别文本与截图会发给模型提供方；不配置 TTS 时不会有回复朗读（文字仍显示）。
- 新 DeepSeek TTS 走账号的 `textToSpeech`，官方说明按提交字符计费（中文一字按两字符）；如不想用：关 `deepseekTts:false`，即回退原来的 Edge-TTS。`dsh-read-aloud-bundle` 还顺带在对话列表启用了 Read aloud 按钮。
- 日志、记忆、转写均为明文，位于 `data\`（已 .gitignore），不要提交。
- 更完整的设计记录见 [../docs/DESIGN-NOTES.md](../docs/DESIGN-NOTES.md)。
