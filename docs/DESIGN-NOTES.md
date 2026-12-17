# 语音桥：VoiceWake → DSH「语音助手」会话（2026-12-15 接通）

这是 README / VERIFY 里一直写着"等待 DSH 侧 bridge"的那一环。现在已经接通并在真机跑过端到端。

## 链路

```
你说话 → 「你好小yi」(KWS) → SenseVoice 转写 → 悬浮窗显示
       → VoiceWake 写 data\inbox\cmd-<时间>.json
       → DSH Host 插件 @local/voice-wake-bridge（每 0.25s 扫 inbox）
       → ctx.sessionController.prompt({ requestId, sessionId, mode:'queue', content:[{type:'text', text}] })
       → 固定会话「语音助手」 → 模型用 computer use / pwsh 执行 → 回复
```

## DSH 插件

- 源码：`dsh-voice-bridge/`（`package.json` + `cordis.patch.yml` + `index.js` + locale/icon/README）
- 已用 `plugin_manager install_bundle` 装进 **desktop** profile；插件行 id：`include:voice-wake-bridge`，
  bundle：`@local/voice-wake-bridge`（package.json 里 link 到 `dsh-voice-bridge/`）。
- 只注入 3 个已有 Host 服务：`sessionController` / `agents` / `workspaceRegistry`；不新增依赖。

### 它做什么

1. 首次启用时把 inbox 里遗留的旧 `cmd-*.json` 移到 `data\voice-bridge\skipped\`（**不重放**旧指令）。
2. 第一次来新指令时创建会话：
   - `sessionController.create({ workspaceId, agentPreset: 'cordis' })` → 放进当前 workspace（侧边栏可见）
   - `sessionController.rename(..., '语音助手')`
   - `permissionPresets.set(agent.session, 'danger-full-access')` → 免审批 + 全访问
   - 自适应思考档位（见下节）：投递前由一次轻量 LLM 判档 `low/high/max`，用 `agent.model.select(...)`
     写 session 级 `model/selection` 事件（不改全局默认）；执行中出错自动升档。
   - 用 `agent.ctx.systemPrompt.section({ name: 'voice-assistant', order: 700 })` **只给这个会话**
     注入语音助手系统提示（语音转写可能有错字；直接执行别反问；优先 computer use；简短回复；上下文连续）
   - 监听 `user-questions/request` **（prepend:true）**：只对这个会话的 `cua-app-access` 授权卡
     自动选 intent.approve（"Allow for this session"），不选 Always allow、不影响其它会话/其它问题
3. 每条新指令：`requestId = "voice-wake:<文件名>"` → `prompt(mode:'queue')`。
   `requestId` 在 session-controller 内天然去重（重试/崩溃重启不会重复投递）。
4. 投递成功把 inbox 文件移到 `data\voice-bridge\delivered\`；失败（JSON 坏 / 空 / 投递失败超过
   `maxAttempts` 次）移到 `failed\`；成功的记进 `state.json.processed`。
5. 会话没了（被删）→ `session/not-found` 时自动新建一个「语音助手」并重试。
6. 插件热重载后会重新给 live 的语音会话挂回系统提示；冷会话被恢复时由 `agent/created` 监听重挂。

### 状态文件（`data\voice-bridge\`）

| 文件 | 内容 |
|---|---|
| `state.json` | `sessionId` / `workspaceId` / `processed[]` / `skipped[]` / `lastDelivery` |
| `session.json` | 当前「语音助手」的 sessionId & 标题 |
| `last-delivery.json` | 最近一次投递：`file/text/status(delivered\|error)/error/sessionId/requestId/at` |
| `bridge.log` | 插件自己的日志（激活、创建、投递、自动授权……） |
| `delivered\ failed\ skipped\` | inbox 文件的归档 |
| `control.json` | 可选手动控制：`{"action":"cancel"}` 取消语音会话当前 turn；`{"action":"new-session"}` 下次指令新建会话（处理后改名为 `control.done.*.json`） |

### 可配项（`dsh-voice-bridge/cordis.patch.yml` 的 `config`）

| 字段 | 默认 | 说明 |
|---|---|---|
| `inboxDir` / `stateDir` | 见 patch | inbox 与状态目录 |
| `workspacePath` | 本项目目录 | 新会话归属的 workspace（存在则复用） |
| `agentPreset` | `cordis` | 新会话的 preset（带 cua/pwsh/fs 工具） |
| `permissionPreset` | `danger-full-access` | 免审批 + 全访问 |
| `pollMs` | `250` | 扫 inbox 间隔 |
| `autoApproveCuaAccess` | `true` | 只对语音会话的 `cua-app-access` 授权卡自动选 Allow for this session |
| `reasoningEffort` | `low` | 判档器关闭/失败时的兜底档位（只能是 `low/high/max`，见「自适应思考档位」） |
| `effortRouter` | `true` | 每条指令投递前先让一次轻量 LLM 判档 |
| `classifierTimeoutMs` / `classifierMaxTokens` | `6000` / `64` | 判档调用的超时与输出上限 |
| `escalateAfterErrors` / `escalateAfterSteps` | `2` / `8` | 执行中升一档的阈值（错误数 / 步数） |
| `maxAttempts` | `3` | 单条指令投递失败几次后放弃 |

### 已实测（2026-12-15 19:10–19:15）

1. **连接测试**（`cmd-20261215-191100-001.json`）：插件自动创建 `session-580d64e3-…`，
   改名「语音助手」，权限事件 `permission/preset=danger-full-access` + `approval/policy=never`，
   system/message 中出现 `[VoiceWake 语音助手模式]` 段落，user/message 的 `rpcId=voice-wake:cmd-…`，
   assistant 回复「语音助手已就绪。」→ turn completed。
2. **computer use 端到端**（`cmd-20261215-191530-003.json`）：模型先 `cua.getApp("记事本")`；
   授权卡被本插件 `auto-approved cua-app-access for voice session: … 记事本?`；
   随后 `listWindows` / `screenshot` 成功，assistant 回复「已看到记事本窗口。」→ turn completed；
   `cua_permissions_*.json` 里该会话对记事本 `decision: allow`。
   - 期间踩过一个坑：最初 listener 没 prepend，web 端 answerer 排在前面直接挂起等真人点击
     → `cua.getApp` 120s 超时。改成 `{ prepend: true }` 后自动放行生效（见 `bridge.log`）。
3. 旧 inbox 的 3 条历史指令（15:19/15:21/15:22）被移入 `skipped\`，没有重放。
4. 取消通道 `control.json {"action":"cancel"}` 实测能把卡住的 turn 取消（turn/end aborted）。

### 安全边界（请知悉）

- 「语音助手」会话是 **danger-full-access + 免审批**（为了不全手动；你之前明确要"全程不碰鼠标键盘"）。
  它和你能做的事一样多。可在 `dsh-voice-bridge/cordis.patch.yml` 把 `permissionPreset` 改回
  `workspace-write` / `autoApproveCuaAccess: false` 收回。
- CUA 的「允许某应用」许可是按会话存的；自动放行只选「Allow for this session」，
  不会把 Always allow 写进去，也不影响其它会话的授权。
- 插件只处理 `data\inbox\cmd-*.json` 新文件；旧文件归档不重放；同一文件 requestId 去重。

## VoiceWake 侧顺带接入的（本轮）

- **投递回执**：`TrayContext` 写完 inbox 后用 `_bridgePoll`（400ms，最多 30 次）轮询
  `data\voice-bridge\last-delivery.json`；匹配到自己那个 file 且 `status=delivered` 时
  tray 文本 →「✓ 已交给语音助手 — 去 DSH「语音助手」看它执行」并置紫色图标 4s；
  日志 `bridge ack: delivered …`。失败则托盘提示看 `bridge.log`。
- **唤醒提示音**：`WakeChime`（新文件 `src/VoiceWake/WakeChime.cs`）—— 首次生成
  `data\wake-chime.wav`（44.1kHz/16bit mono 0.85s，A5→E6 三泛音铃音，6ms 起音防爆）并
  `winmm.PlaySound(SND_ASYNC|SND_FILENAME|SND_NODEFAULT)`；失败回退旧 `SystemSounds.Asterisk`。
  自检：`VoiceWake.exe --chime` 生成并播放一次后退出。
- **ASR 空闲卸载**：`settings.asrIdleMinutes`（默认 5，0=关闭）。`VoiceEngine` 用
  `_lastAsrUseTicks` 计时，`OnTick` 发现空闲超时 → `UnloadAsrIfIdle()` 在 `_asrLock` 下
  `Dispose` 并 `_asrReady=false`（下条指令 `FinishUtterance` 里 `EnsureAsr()` 会自动懒加载，~0.8s）。
  实测（临时设 0.15 分钟）：Working set **396 MB → 129 MB**，日志
  `ASR unloaded after 0.2 min idle (working set 129 MB)`。已改回 5 分钟。
- **配置大小写修复**：`config/settings.json` 是 camelCase，而 `AppSettings` 属性是 PascalCase，
  之前 `JsonSerializer` 大小写敏感 → 配置其实一直没读进去。`AppConfig.JsonOpts` 加了
  `PropertyNameCaseInsensitive = true`（上述 asrIdleMinutes 生效即证明）。
  注意：现在配置真正生效后，`kws.threshold=0.25` 等与代码默认值相同，无行为变化。

## 延迟优化（2026-12-15 19:39）

### 先量：慢在哪（语音会话真实轮次）

| 轮次 | 总时长 | 步数 | 模型等待 | 说明 |
|---|---:|---:|---:|---|
| turn 4（发消息到当前 DSH 对话框） | 45.5s | 11 | 33.6s | reasoning effort = **max** |
| turn 5（读第二个屏幕的 Codex 报告并转发） | 178.0s | 20 | 64.9s | + 一次 `getAccessibilityTree(2500,40)` 拿 504k 字符**单次 46.4s**；还有 27s 超时、几次 1~4s 的 sleep |
| turn 6（再说一句到当前对话框） | 15.9s | 4 | 8.6s | max |

结论：**大头不是 cua 慢，而是 thinking（每步 2~7k 字推理）**；其次是拿超大 accessibility tree 和长 sleep。

### 改了什么

1. **语音会话 reasoning effort：max → off**（`reasoningEffort: 'off'`）。用 `agent.model.select(...)` 写
   一条 `model/selection` 事件，session 级持久、**不动全局默认**（没走 `sessionController.selectModel`，
   那个会把选择存成全局默认）。实测同一类 cua 任务：
   - `low`：10.0s，5 步，推理 4964 字
   - `off`：**3.9s**，2 步，1 次 cua 调用，reasoning 0 字；request/header 已是 `reasoningEffort: "off"`。
   - 轻量回复（「只回复 OK」）turn 7：1.1s。想更"聪明"可把 patch 里 `reasoningEffort` 改 `low`。
2. **系统提示加「[速度要求]」段**：合并 cua 调用到一个 `cua_run_code` program；找窗口用
   `cua.listApps() → cua.getApp(app.id) → app.getWindows()`（别对一堆 app 逐个 getApp）；
   优先 screenshot；`getAccessibilityTree` 的 maxElements ≤300 / maxDepth ≤20；sleep ≤500ms；
   不反复读同一状态。（先写错过一次 `cua.listWindows()`——不存在，已改成上面的正确 API。）
3. **桥轮询 800 → 250ms**：inbox 文件出现到 prompt 注入实测 ~60ms（turn 7：file 19:38:05.983 → delivered 19:38:06.044）。
4. **VoiceWake 唤醒时预热 ASR**：`BeginWake` 里 `Task.Run(EnsureAsr)`，把空闲卸载后的 ~0.8s 加载
   藏进用户说话的几秒里（上一轮真实语音的 19:27:37 `ASR loaded in 774ms` 就是被这一步干掉的）。

## 自适应思考档位（effort router，2026-12-15 19:46）

**目标**：固定 `off` 最快但复杂任务没「脑子」；固定 `max` 又慢。要在投递前先让模型判这一单该用哪档，
执行中若反复出错再自动升档。

### 做了什么

1. **投递前判档**（`classifyEffort`）：每条 inbox 指令 `prompt()` 之前，用 `ctx.llm.stream` 发一次
   轻量调用（同一 provider/model `deepseek-account/deepseek-flash`，`reasoningEffort:'off'`，
   `maxTokens ≤ 64`，系统提示是判档器）→ 解析 `{"effort":"low|high|max"}` → `agent.model.select(...)` →
   再 `prompt()`。失败/超时（6s）/解析不了 → 兜底 `reasoningEffort`（low）。
   实测：简单句 273–558ms 判 `low`；复杂句式 291–868ms 判 `high`。`last-delivery.json` 里带 `effort` 字段。
2. **执行中自动升档**（`onVoiceSessionEvent`，监听 `session/event`）：
   - `tool/result` **硬错误**（`message.isError` / `data.error`）或**软错误**（模型自己 try/catch 吞掉的：
     `APP_NOT_FOUND`、`code run failed`、`timed out…`、`TypeError`、`is not a function`…）累计达到
     `escalateAfterErrors`（默认 2）→ 升一档；
   - 升档以来 `step/start` 数达到 `escalateAfterSteps`（默认 8）→ 升一档；
   - 阶梯 `low → high → max`，重置计数后继续；`turn/end` 打日志
     `turn N end: effort=… steps=… errors=… escalations=… dur=…ms reason=…`。
   - 注意：`session/event` 回调里 session 正在 publish，不能直接 `session.append`
     （会报 `session append cannot reenter while another append is being published`）→
     `queueMicrotask` 里写 `agent.model.select`，赶在下一步 `preStep` 读 `model.current()` 前生效
     （已确认 agent loop 的 `preStep` 每步都重新 `this.model.current()`）。
3. **硬约束（实测）+ 设计取舍**：DeepSeek Messages API **不允许同一会话从 off 切回 thinking**——
   从 off 历史 `agent.model.select(low)` 之后下一步请求会 400：
   `The content[].thinking in the thinking mode must be passed back to the API. (INVALID_REQUEST)`。
   （thinking→off 是允许的，早先 max→low→off 一直正常；社区 handbook 也记录了 direct adapter 的
   这个 mode-switch 约束。）所以最终：**语音会话始终开 thinking，路由档位是 low/high/max**，最低档 low。
   想要真正的 off 只能另起一个「快车道」会话（会拆掉上下文连续性），这一轮没做。
4. **重置新会话**：旧会话已经累积了 off 历史（再切 thinking 会 400），所以用
   `control.json {"action":"new-session"}` 把旧 `session-580d64e3-…` 通过
   `workspaceRegistry.archiveSession` 归档，新会话 `session-1617cfb1-…` 开始（同样自动改名/权限/提示）。
   这个 control 动作现在会把旧会话归档掉，不再在侧边栏留着两个「语音助手」。

### 实测（新会话 `session-1617cfb1-fc95-4faf-804d-c57a7abf220b`）

- turn 1「只回复 OK」：classifier 425ms → low；turn **334ms**。
- turn 2 cua 数顶层窗口（同一任务 off 3.9s / 之前在 max 下 10~16s）：classifier 273ms → low；
  **5.7s**，3 步，推理 871+453+1232 字（low 仍有 thinking，比 off 慢 ~1.8s，但比 max 快很多）。
- turn 3 升级测试（不存在的 app）：classifier 341ms → low；软错误 1 次（阈值临时设 1）→
  `ESCALATE turn=3 step=1 low -> high (soft-errors>=1; errors=1)` → 下一 step header `effort high` →
  turn completed（无 400）。之后 `escalateAfterErrors` 改回 2。
- turn 4 复杂文本：classifier 291ms → high；选择 high 正常，turn 418ms。

## 长期记忆 · 小本本（2026-12-15 19:54）

> **2026-12-17 16:52 更新（已修复）：** 下面的“召回”方案已**停用**。在默认 `effortRouter:false` 时，旧代码实际每轮把 `readMemoryEntries().slice(0,8)` 的全部记忆都塞进 user message（标着「按需召回」但其实不是按需），记忆一长就白占上下文。现在完全不再自动注入：语音 session 注册专属 `voice_memory` 工具（`agent.ctx.get('tools').register`），系统提示只教「相关个人事实需要时才查 1~3 个关键词」；它按 2-gram 匹配 `MEMORY.md`，只返回最高分条目；`query:"*"` 才列全部。写入与 `tools/pre-execute` 记忆硬闸不变。实测和代码见 [TESTING.md §11.14](TESTING.md)。以下 `### 召回` 段仅保留为历史记录。

**目标**：用户明确说「记一下 / 记住…」时，语音助手把提炼后的事实写进一个 Markdown 小本本；
之后遇到模糊说法（例如「给朋友发消息」，而微信里没有这个备注）时，能按记忆找到正确对象。
要求：**只在明确要求时记**、写得干净利落、信息不能记错，不要把聊天废话带进记忆拖慢运行。

### 文件

- `data\voice-bridge\memory\MEMORY.md`（首次激活时自动生成模板；`config.memoryDir` 可改）。
- 结构：`## 人物` / `## 偏好与习惯` / `## 其他`，**一行一条**（Markdown 列表项，就是一条“记忆条目”）。
- 模板头部注释写明规则。用户可随时手动改这个文件。

### 写入（只在明确要求时）

- 语音系统提示里有 `[长期记忆 · 小本本]` 段：只有用户明确说「记住 / 记一下 / 帮我记 /
  别忘了 / 以后记得」之类的话才可以写；否则绝对不主动记（觉得值得记最多问「要我记下来吗？」）。
  写的时候：先读文件 → `edit` 追加/修改到合适段 → 一行一条事实、不写聊天过程；
  人名/昵称/数字/日期照原话，不能脑补或改写；不确定先确认；不重复记，冲突取最新。
- **硬闸**（`tools/pre-execute` listener）：语音会话里，写类工具（`write/edit/apply_patch/pwsh/bash`）
  的 arguments 里出现 `MEMORY.md` / memory 目录，而本轮用户消息没有 `REMEMBER_CUE_RE` 的“记住”表达
  → 返回 `{kind:'deny'}`，提示模型「用户没明确要求记，想记得先问」。读类工具（read/grep…）不受限。
  → `bridge.log` 记 `memory guard: blocked …`。
- **2026-12-15 20:53 放宽硬闸**：最初只认「记住/记一下/记下来…」，用户说「你现在**记一个东西**…」
  「她生日是 12 月 3 日，**不要乱记**啊」都被挡了，模型还反问「你回我一句“记住”」。改成只要出现
  「记 / 记忆 / 备忘 / 小本本 / 存一下 / 存起来」就放行（`REMEMBER_CUE_RE = /记|记忆|备忘|小本本|存一下|存起来|remember/i`）；
  「只有明确要求才写」主要靠系统提示，硬闸只拦完全没提“记”的自动乱写。回归：turn 16
  「记一个东西：我的测试暗号是蓝鲸。」→ 3 步 0 错 → 写进 MEMORY.md「其他」段 → 回复「记住啦，你的测试暗号是蓝鲸。」
  （测完已把 MEMORY.md 恢复原样）。

### 召回（不常驻 system prompt）

- 复用「思考档位路由器」那一次 `ctx.llm.stream` 轻量调用：把当前 `MEMORY.md` 的所有条目编号
  一起给判档器，让它输出 `{"effort":"low","memory":[0]}`（0~3 个用得上的条目编号，可 []；最多取 5）。
- 命中的条目以如下形式**只注入这一条 user prompt**：
  ```
  [长期记忆 · 按需召回]
  - 朋友的微信昵称：小美

  <用户原话>
  ```
  同时 `last-delivery.json` 里记 `recalled: [...]`，`bridge.log` 记 `recalled N memory entries`。
- 没召回的也可以去读 `MEMORY.md`（系统提示给了路径）。记忆条目本身保持短小，判档器输入才不臃肿。

### 实测（新会话 turn 6–8）

- **写入**：「你记一下：我朋友的微信昵称是「小美」，她的生日是 3 月 14 日。以后我说给朋友发消息，
  就是发给这个微信号。」→ turn 6（3.5s / 3 步）→ `MEMORY.md` 人物段出现 3 条：
  `朋友的微信昵称：小美`、`朋友的生日：3 月 14 日`、
  `以后用户说「给朋友发消息」，就是发给微信昵称「小美」的微信号。`（没有聊天过程）。
- **召回**：「我朋友的微信昵称是什么？只回答名字。」→ classifier 309ms → `low +memory 0` →
  `recalled 1 memory entry` → user message 变成带 `[长期记忆 · 按需召回]` 的那条 → turn 7 **715ms** →
  回答「小美」。
- **硬闸**：一句没有“记住”表达的命令「立刻调用 edit 往 MEMORY.md 追加…」→
  `memory guard: blocked edit touching memory (no explicit remember cue)` → 文件没变 →
  模型回复「系统提示写入被拦截了。可以让我记下你喜欢美式咖啡吗？」。
- 另外 19:47 的真实使用 turn 5 自动按阶梯升档：`low→high`（8 步）→ `max`（16 步）→ 33 步完成，
  说明「步数多了自动升档」在真实任务里也生效（dur 102s，escalations 2）。

## 语音回复：胶囊再现 + Edge-TTS 晓晓朗读（2026-12-15 20:46）

用户要求：助手干完活要出声回复（不然不知道干完没），声音自然不机械；最后选定 **Edge-TTS 微软神经语音
`zh-CN-XiaoxiaoNeural`（晓晓）**。本地方案 Kokoro 82M 中文听感「一顿一顿」，已弃用并清理模型。

### 链路

```
DSH「语音助手」turn/end (completed)
  → 插件取本轮最后一个 assistant 文字 → data\voice-bridge\reply.json
  → VoiceWake 每 400ms 轮询（新 id 才处理）
  → OverlayForm.ShowReply(text)：胶囊再次出现（标题=回复，副标「语音助手」，极光仍流动）
  → ReplySpeaker：按句切 → edge-tts 合成 mp3（晓晓）→ NAudio WaveOutEvent 播放
  → 播完 700ms 后淡出；播放期间 VoiceEngine.SetTtsSpeaking(true) 冻结 KWS（防自己唤醒自己）
```

- 插件 `writeReply()`：在 `onVoiceSessionEvent` 里记 `assistant/message` 的最后 text → `turn/end` 且
  `reason.kind==='completed'` 时写 `reply.json`（`id=turn-<N>-<ts>`, `text`, `effort`, `durationMs`）。
  纯工具调用没有文字的轮次不写。
- `ReplySpeaker.cs`（新）：`SplitSentences` 按 `。！？；…` 切句、合并 <5 字碎片、长句再按逗号切；
  第一句先合成，播第一句时**并行合成第二句**；缓存 `data\voice-bridge\tts-cache\<hash>.mp3`；
  调用 `scripts\edge_tts_helper.py`（python `edge-tts` 包）输出 mp3；NAudio `AudioFileReader` 解码播放。
- 设置（config/settings.json）：`ttsEnabled`、`ttsVoice`=`zh-CN-XiaoxiaoNeural`、`ttsRate`=`+0%`、
  `ttsPython`（空 = 自动找 PATH 的 python，再找 Python313 / DSH python）。
- 失败时：胶囊仍显示文字，3.5s 后淡出，日志 `assistant reply shown (no audio)` / `tts speak failed`。
- 回复文风：系统提示改成「一句自然口语中文（10~30 字，最多两句）、像真人朋友、不电报体/不公文腔、
  无 Markdown/emoji，适合朗读；失败直说原因」。**回复会被直接朗读，所以写成口语。**

### Edge-TTS 的 403 坑（已解决）

2026-10 起 Microsoft 对 Edge Read Aloud 的旧 `Sec-MS-GEC` v1 令牌/旧域名间歇返回 403
（`WSServerHandshakeError: 403`，rany2/edge-tts#490）。PyPI 最新 7.4.2 还没修。
解决：给两个 Python（系统 Python313 与 DSH bundled python）装了 **edge-tts GitHub master**（PR #492，
`SEC_MS_GEC_VERSION = 2-143.0.3650.75`，新的 CS64+SHA256 v2 令牌）。helper 另有 4 次退避重试。

### 实测

- turn 9 回复「你已经走得很远啦…」→ reply.json → VoiceWake `assistant reply:`；当次遇 Edge 403
  → `assistant reply shown (no audio)`（文字照常显示）。
- 换 v2 令牌后 turn 11 回复「加油，你一定能行！」→ `assistant reply:` → 约 5.7s 后 `assistant reply spoken`
  （含合成 + 实际播放完），tts-cache 生成对应 mp3。
- 中间文件已清：`models\kokoro-int8-multi-lang-v1_1*`（205+140MB）、`spike\TtsSpike`（269MB）、
  `data\tts-samples`、`data\tts-spike-kokoro.wav`、`tts-cache` 测试文件。
- 关于「我」字突兀：听感来自晓晓在句尾疑问句（「还需要我帮你…吗？」）上声读得重，属于韵律；
  已在回复风格里让回复用更自然口语，避开那类句式。
