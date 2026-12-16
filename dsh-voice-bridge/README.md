# dsh-speakdive 语音唤醒桥 · `@local/voice-wake-bridge`

DeepSeek Harness（DSH）的 Host 插件（bundle）：把 **VoiceWake** 识别出的语音指令送进
DSH 里一个固定的会话 **「语音助手」**，由该会话的 agent 用 **computer use** 执行；
干完活后把最终文字回复写回 `reply.json`，VoiceWake 会让胶囊再次出现并用 Edge-TTS 晓晓朗读。

> 这是 [dsh-speakdive](../README.md) 的一部分：完整的唤醒词、本地 ASR、悬浮窗、TTS 在 `src/VoiceWake/`。
> 本插件只做 DSH 这一侧的桥接，纯 Node ESM，**不依赖任何第三方 npm 包**。

## 数据流

```
你说话 → 你好小yi (本地 KWS) → SenseVoice 本地转写 → VoiceWake 写 data\inbox\cmd-*.json
       → 本插件（每 250ms 扫 inbox）→ 一次轻量 LLM 判档（low/high/max）→ 召回长期记忆
       → ctx.sessionController.prompt() 到固定会话「语音助手」→ agent 用 CUA / pwsh 执行
       → turn/end → 取最后一段 assistant 文字 → data\voice-bridge\reply.json
       → VoiceWake：胶囊再现 + Edge-TTS 朗读
```

## 它做什么

- **固定会话**：第一次来指令时 `sessionController.create({ workspaceId, agentPreset: 'cordis' })`，
  改名「语音助手」，之后所有语音指令都进同一个会话（上下文连续）；会话被删会自动重建。
- **免手权限**：给「语音助手」会话切 `permissionPreset: danger-full-access`；
  在 `user-questions/request`（`prepend: true`）里只对**该会话**的 CUA `cua-app-access` 授权卡
  自动选「Allow for this session」（不选 Always allow，不影响别的会话）。
- **语音助手系统提示**：通过 `agent.ctx.systemPrompt.section` 只给该会话注入：
  语音转写可能有错字、直接执行别反问、优先 computer use、**简短自然口语回复（会被朗读）**、速度要求。
- **自适应思考档位**：每条指令先调一次 `ctx.llm.stream`（`reasoningEffort: 'off'`，≤96 token）判断
  `low / high / max`，用 session 级 `agent.model.select(...)` 生效；执行中步数 ≥8 或错误 ≥2 自动升一档。
  判档调用同时做**长期记忆召回**：返回 `{"effort":"low","memory":[0]}`。
- **长期记忆「小本本」**：`data\voice-bridge\memory\MEMORY.md`。只有用户明确说「记…」时才允许写
  （`tools/pre-execute` 硬闸）；命中的条目只注入到当前这一条 user message，不常驻 system prompt。
- **回复回传**：`assistant/message` 记本轮最后一段文字，`turn/end` 且 `reason.kind==='completed'` 时
  写 `data\voice-bridge\reply.json`（`id`, `text`, `turn`, `effort`, `durationMs`, `at`）。
- **投递可靠性**：`requestId = "voice-wake:<文件名>"`（session-controller 内去重）；成功移
  `delivered\`、失败移 `failed\`、首次启用把 inbox 遗留旧指令移到 `skipped\`（不重放）。
- **可选控制**：`data\voice-bridge\control.json`，`{"action":"cancel"}` 取消当前 turn，
  `{"action":"new-session"}` 下次指令换新会话。

## 配置（`cordis.patch.yml` 的 `config`）

默认值来自 `index.js` 的 `DEFAULTS`；也可以用 `cordis.patch.yml` 覆盖：

| 字段 | 默认 | 说明 |
|---|---|---|
| `inboxDir` | `<repo>\data\inbox` | VoiceWake 输出目录（`cmd-*.json`） |
| `stateDir` | `<repo>\data\voice-bridge` | 状态、日志、归档、回复、记忆 |
| `workspacePath` | `<repo>` | 语音会话所属 workspace |
| `sessionTitle` / `workspaceTitle` | `语音助手` | 会话名 |
| `agentPreset` | `cordis` | 带 cua / pwsh / fs 工具的 agent preset |
| `permissionPreset` | `danger-full-access` | 免审批 + 全访问（见「安全」） |
| `pollMs` | `250` | 扫 inbox 间隔 |
| `autoApproveCuaAccess` | `true` | 自动同意语音会话的 CUA 应用授权卡 |
| `effortRouter` | `true` | 启用判档 |
| `reasoningEffort` | `low` | 判档失败/关掉时的兜底档（只能是 low/high/max） |
| `classifierTimeoutMs` / `classifierMaxTokens` | `6000` / `96` | 一次判档调用的限制 |
| `escalateAfterErrors` / `escalateAfterSteps` | `2` / `8` | 升档阈值（累计错误数 / 步数） |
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
| `reply.json` | 最近一条 assistant 回复（VoiceWake 读这个 + TTS） |
| `bridge.log` | 插件日志 |
| `delivered\ failed\ skipped\` | inbox 归档 |
| `memory\MEMORY.md` | 长期记忆（首次自动创建空模板） |
| `tts-cache\` | VoiceWake 的 TTS 缓存（由 VoiceWake 管理） |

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
- 日志、记忆、转写均为明文，位于 `data\`（已 .gitignore），不要提交。
- 更完整的设计记录见 [../docs/DESIGN-NOTES.md](../docs/DESIGN-NOTES.md)。
