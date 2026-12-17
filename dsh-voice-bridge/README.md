# dsh-speakdive 语音唤醒桥 · `@local/voice-wake-bridge`

DeepSeek Harness（DSH）的 Host 插件（bundle）：把 **VoiceWake** 识别出的语音指令送进
DSH 里一个固定的会话 **「语音助手」**，由该会话的 agent 用 **computer use** 执行；
干完活后把最终文字回复写回 `reply.json`，VoiceWake 会让胶囊再次出现并用 Edge-TTS 晓晓朗读。

> 这是 [dsh-speakdive](../README.md) 的一部分：完整的唤醒词、本地 ASR、悬浮窗、TTS 在 `src/VoiceWake/`。
> 本插件只做 DSH 这一侧的桥接，纯 Node ESM，**不依赖任何第三方 npm 包**。

## 数据流

```
你说话 → 你好小yi (本地 KWS) → SenseVoice 本地转写 → VoiceWake 写 data\inbox\cmd-*.json
       → 本插件（每 250ms 扫 inbox）→ 本地快路径（开 app 整句：0 模型）或 本地记忆召回
       → ctx.sessionController.prompt() 到固定会话「语音助手」(voice-fast preset) → 直接回答 / web_search / 必要时的 cua_run_code / pwsh
       → step/tool 事件 → data\voice-bridge\progress.json（最新一步 stage/detail）→ VoiceWake 工作态流光球
       → turn/end → 取最后一段 assistant 文字 → data\voice-bridge\reply.json
       → VoiceWake：胶囊再现 + Edge-TTS 朗读
```

## 它做什么

- **固定会话**：第一次来指令时 `sessionController.create({ workspaceId, agentPreset: 'voice-fast' })`，
  改名「语音助手」，之后所有语音指令都进同一个会话（上下文连续）；会话被删会自动重建。
- **免手权限**：给「语音助手」会话切 `permissionPreset: danger-full-access`；
  在 `user-questions/request`（`prepend: true`）里只对**该会话**的 CUA `cua-app-access` 授权卡
  自动选「Allow for this session」（不选 Always allow，不影响别的会话）。
- **语音助手系统提示**：`agent.ctx.systemPrompt.section` 注册为 `deployment:persona-prefix`（`complete:true`，同名覆盖 preset 的 persona；否则会 `multiple complete prompt sections`），只给该会话注入：语音转写可能有错字、直接执行别反问、**先判断用不用工具**（能凭大模型知识答就直接答；要查资料走 web_search / web_fetch；只有真的必须操作电脑才用 computer use）、**简短自然口语回复（会被朗读）**、速度要求、**CUA 速查**（listApps→getApp→getWindows→getScreenshot→click([x,y])→typeText→pressKey、app.show、pwsh Start-Process 开新应用；不要猜 API）。
- **速度模式（默认）**：`agentPreset: 'voice-fast'` + `effortRouter: false` + `reasoningEffort: 'off'`。`voice-fast` 在本文件的同一 bundle patch 里声明：继承 minimal 的 4 个工具（cua_run_code / pwsh / read_image / load_workspace_dependencies）再加 **web_search / web_fetch + time-context**，共 6 个工具；不加载 skills。普通知识不调工具（实测「17 乘 23」794ms），查天气 1 次 web_search 4.1s，查期刊摘要规则走 web_search 不再开浏览器/看屏。默认不跑判档、不升档。长期记忆改为**本地整表召回**（≤8 条）注入 user message，不常驻 system prompt。旧的 minimal 速度基线见 [docs/SPEED_TEARDOWN.md](../docs/SPEED_TEARDOWN.md)。
- **联网查资料预算**：每轮语音最多执行 `webToolCallBudget`（默认 4）次 web_search/web_fetch；工具 pre-execute 硬闸会在用完后拒绝继续搜，要求模型立刻作答。另在系统提示里要求把不同说法合并到同一次 `queries`，摘要片段够用就别再 fetch；并优先采信期刊官网/出版社指南。实测从旧 118.7s / 21 步（CUA+pwsh）降到 17.6s / 4 步（web_search）。
- **本地快路径**：整句「打开/启动 微信/原神/记事本/计算器/资源管理器」→ 不发模型、0 token，直接 `spawn` 对应 app，再写 `reply.json`（inbox→reply 实测 203ms）。配置 `localFastOpen`（默认 true）/ `localApps`；只匹配整句，带后续任务的指令仍进 DSH。**未做微信测试**；微信/原神默认 path 仅按本机配置。
- **可选慢档（判档/思考）**：仍保留 `classifyEffort`，要开启时设 `effortRouter:true` + `reasoningEffort:'low'`（`low/high/max`，步数 ≥8 或错误 ≥2 自动升档，记忆由判档器选 0–3 条）。默认关掉，因为每条指令省一次 0.3–0.6s 的判档 LLM 往返，且 Opensky 的 DeepSeek 路线本来也关 thinking。
- **长期记忆「小本本」**：`data\voice-bridge\memory\MEMORY.md`。只有用户明确说「记…」时才允许写
  （`tools/pre-execute` 硬闸）；命中的条目只注入到当前这一条 user message，不常驻 system prompt。
- **回复回传**：`assistant/message` 记本轮最后一段文字，`turn/end` 且 `reason.kind==='completed'` 时
  写 `data\voice-bridge\reply.json`（`id`, `text`, `turn`, `effort`, `durationMs`, `at`）。
- **工作进度**：`turn/start` / `step/start` / `assistant/message`（tool-call）/ `tool/result` / `turn/end` 更新
  `data\voice-bridge\progress.json`，字段有 `file` / `turn` / `step` / `state`(`working`/`done`/`error`) /
  `stage` / `detail` / `startedAt`。`detail` 只取工具名 + 参数里的 `description` / `command` 摘要（不含模型思考）。
  VoiceWake 轮询它驱动工作态流光球；鼠标悬停时显示「第 N 步 · stage」+ detail；`turn/end` 后写 reply 并恢复胶囊。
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
| `agentPreset` | `voice-fast` | 语音专用 preset（见 cordis.patch.yml）：原 minimal 4 工具 + web_search / web_fetch + time-context；`cua_run_code` 由 Host 级 ui-cua 提供 |
| `permissionPreset` | `danger-full-access` | 免审批 + 全访问（见「安全」） |
| `pollMs` | `250` | 扫 inbox 间隔 |
| `autoApproveCuaAccess` | `true` | 自动同意语音会话的 CUA 应用授权卡 |
| `effortRouter` | `false` | 是否需要每条先跑一次轻量 LLM 判档；默认关（speed）。开时配合 `reasoningEffort: 'low'` |
| `reasoningEffort` | `off` | 语音会话固定思考档；默认 off（最快）；退路 `low/high/max` |
| `classifierTimeoutMs` / `classifierMaxTokens` | `6000` / `96` | 仅 `effortRouter:true` 时的一次判档限制 |
| `escalateAfterErrors` / `escalateAfterSteps` | `2` / `8` | 仅判档开启时的升档阈值（off 不会升档） |
| `webToolCallBudget` | `4` | 每轮语音最多 web_search/web_fetch 调用次数；超出由 tools/pre-execute 拒绝并要求立即回答 |
| `localFastOpen` | `true` | 启用零模型「打开/启动 app」本地快路径 |
| `localApps` | 微信/原神/记事本/计算器/资源管理器 | 别名、exe/lnk 目标、args、workdir、TTS 回复；可按机器改 |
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
| `progress.json` | 最近一轮工作中的最新一步（`step` / `stage` / `detail` / `state`；VoiceWake 轮询显示流光球） |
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
