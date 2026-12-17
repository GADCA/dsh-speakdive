# Opensky 速度链路拆解 → dsh-speakdive 提速改造（2026-12-16 晚）

> 目的：不是继续比较功能，而是回答一个问题——**为什么 Opensky 感觉更快？哪些能学？学完到底快了多少？**
> 结论：Opensky 的“快”主要不是模型更快，而是 **上下文极小 + 每步只有一张新图 + 动作成批 + 本地短路 + 关 thinking**。我们已把这些里最能落地的部分做进语音桥，并把 Opensky 完整卸载。
> 实测环境与边界：Windows 11 x64、24 逻辑处理器、32GB、3840×2160、DeepSeek V4.1 Flash 1214（`deepseek-flash`）。旧语音会话是 `session-1617cfb1…`（`cordis` preset、`reasoningEffort=low`、`effortRouter=true`）；新测试会话是 `session-8515a1ad…`（`minimal` preset、`reasoningEffort=off`、`effortRouter=false`，带 CUA 速查；**测试结束后已随测试产物清理删除，数字取自当时日志**）。变更后尚未做多次统计性实验，数字为单次/对照日志。

> **2026-12-17 15:30 补：** 语音会话再升级为专用 `voice-fast` preset：保留原 minimal 的 4 个工具，加 `web_search` / `web_fetch` 和 `time-context`，共 6 个工具。系统提示现在要求先判断「直接答 / 联网查 / 才操作电脑」；`tools/pre-execute` 每轮最多放行 4 次联网工具。实测「17 乘 23」不调工具 **794ms**，上海天气 1 次 `web_search` **4.1s**；期刊摘要规则从 118.7s / 21 步的电脑操作降到 **17.6s / 4 步的 web_search**，不再打开浏览器/看屏幕。下面提到 `minimal`、4 工具、system 2,603 字符和输入 2,654–2,890 tokens 的数字是当时 baseline；新的 preset 细节见 [dsh-voice-bridge/README.md](../dsh-voice-bridge/README.md)。
>
> **2026-12-17 晚最终：** 用户又说「能用的都开放」：`agentPreset` 改为 shipped **`standard`**（35 个工具全开，含 web_search/web_fetch、文件读写搜索、jobs、skills、subagent、workflow 等），保留完整 agent 能力；`voice-fast` 实验 preset 已从 `cordis.patch.yml` 删除。先用提示词分派「直接答 / 联网查 / 才操作电脑」再执行；35 工具下的纯问答仍为 719ms。另：TTS 新旧回复改为串行取消（不会同时念两段）、说「你好小yi…」可打断 TTS 或取消工作中的 DSH turn 并立刻改口下新指令。
>
> **2026-12-17 16:45 时延优化（v29）：** 按 Skydive 调研把可抄的落地：Edge-TTS→**DeepSeek 流式 PCM TTS**（24k mono，WAV 给 VoiceWake 播，失败回退 Edge）、模型流式时按完整句**并行预取 TTS**、partial 完整句早收尾、bridge/VoiceWake poll 100ms、本地快路径加 Edge/设置/任务管理器/终端、分段计时（`firstText`、`tts`、`endToEndMs`）。同题口算语音路径 ~7.60→5.24s（−31%），播报阶段 5.86→2.89s（−51%）；详细日志与边界见 [TESTING.md §11.13](TESTING.md)。**19:55 用户反馈停顿被截断，早收尾从 350→700ms，普通静音 800→1100ms（§11.16）。** 实时音视频 token 输入依然做不到（DeepSeek 当前 API 不支持）；35 个工具 schema 没有裁。

## 1. Opensky 到底快在哪（按影响排序）

源码：[walidboulanouar/freefall](https://github.com/walidboulanouar/freefall) 是另一个项目；本报告只看 [saadkamal/opensky](https://github.com/saadkamal/opensky) main `934ab9f`。

1. **极小的模型上下文**
   - system prompt 只有约 **1,000 字符**（`app/realtime.js` 的 `instructions`）：身份 + 安全边界 + 桌面坐标/操作规则 + “Batch predictable steps, then inspect the result”。
   - 只有 **1 个工具** `desktop`（`app/commands.js` 的 `tool`，一次调用可带 1–8 个 `steps`）；没有几十个通用工具/skills 列表。
   - 实测：一次请求 **1,622–2,189 prompt tokens**（含 1 张 1440×810 截图 + 1k system + 历史）；同一时间我们的旧语音会话第一步是 **15,875 tokens**。
2. **只带当前一张截图，旧图立刻丢**
   - Opensky 每步抓一张 1440 最长边的 **JPEG 0.78**（`app/bar.js`：`Math.min(1, 1440 / Math.max(w,h))` + `toDataURL("image/jpeg", 0.78)`）。
   - 模型回 tool call 后，`app/chat-completions.js` 对上一张 user 消息执行 `messages.at(-1).content.splice(1)`，**把上一张图从历史里删掉**；只保留文字结果。最终完成时 conversation history 只留最近 **8 条**。
   - 视觉上下文不随步数滚雪球。
3. **动作成批 + 每批后只看一张屏（而不是一步一往返）**
   - 一个 `desktop` tool call 的 `steps` 数组可一次放最多 8 个有序动作（open/click/type/press/scroll/wait…）；执行完再取下一张图。循环上限 20。
   - 这是它和“每点一下都问一次模型”的本质差距之一。我们原来的系统提示虽鼓励合并，但缺少可照抄的 CUA 调用范式；新会话于是瞎猜 API、17 步绕圈（见 §3）。
4. **本地短路（0 token、无模型）**
   - 内置命令不需要模型：滚动/打开 app/计算器/浏览器/快捷键等（`app/commands.js`、`languages.js` 的多语言短语表）；本地命令后直接 `shortcuts.completed`、下一轮 15 秒内说「再滚动一点」还可继续。
   - 实测（Opensky）：本地滚动约 **266ms**；本地 Qwen3-VL 2B 找 7 个按钮 **1.14s**（M3 Max，源文；我们没启用本地视觉）。
5. **关 thinking，DeepSeek 路线更便宜/更快**
   - main 的 `app/deepseek.js` 给 DeepSeek Chat Completions 发 **`thinking: {type: "disabled"}`**；我们的代理对照中 stock（开 thinking）任务有 593 reasoning tokens，nothink 为 0。
6. **先做本地观察/校验，少花模型和重复动作**
   - `guard.observe(frame, shareControls)` 可以从 UIA 取最多 **48 个控件**的 `[role,label,x,y]` 作为 untrusted hint（需 shareControls=true；我们 trial 时为 false，所以没吃到这项）。
   - `guard.before/after` 做目标命中校验、操作后画面比较；`takeFrame` 有 **180ms** 的短缓存，避免不必要的截图；`after` 发现画面没变会等一下再读。
   - 注意：这套安全门在 Windows 上过严——打开新窗口常报 `Paused · The target changed`，直接终止任务；这是它“快但不好用”的一部分原因。
7. **其它细节**
   - 原生 DeepSeek provider 的 `stream=true`；我们 trial 用 CustomGateway（`stream=false`）所以没吃到流式状态更新。
   - 画面只在需要看时抓；DeepSeek 路线不是 30fps 连续视频（那是 Gemini Live / OpenAI Realtime 的路线）。
   - 审批关闭（reviewMode=never）才测到上面的速度；默认 all 会慢很多。

## 2. 我们的旧链路慢在哪（实测）

旧语音会话 `session-1617cfb1…` 的请求头：**35 个工具**的 JSON 为 **39,685 字符**；system message 为 **26,950 字符**（DSH coding 系统提示 + skills 列表 4,300 字符 + 语音提示 + 记忆提示）；第一步 **inputTokens = 15,875**。外加：

- 每条指令前先跑一次 **effort 分类器 LLM**（日志实测 282–640ms/次）+ 记忆选择；
- 为可切换思考档位，**语音会话全程开 thinking**（最低 low）；
- 长会话历史只增不减：第 59 轮 input 已到 **229,000 tokens**（累计 cacheRead 8M）；一个淘宝登录任务跑了 **158s / 28 步**；首次真实任务 turn 5 跑了 **102s / 33 步**；
- 语音提示鼓励“批量 await”，但没给准确 CUA API 速查；模型会猜错 `ex.launch`/`cua.launchApp`/`w.click({x,y})` 等，一次记事本任务可绕到 17 步。

## 3. 已落地的改造（active bridge / 公共仓库）

改动在 `dsh-voice-bridge/index.js` + `dsh-voice-bridge/cordis.patch.yml`（`test-deepseek2` 为实际被 profile link 的那份；已同步到 `Deepseek-workspace/dsh-speakdive` 仓库）：

| 改动 | 之前 | 之后 | 证据 |
|---|---|---|---|
| 语音专用 preset | `cordis`：35 工具、39,685 字符 schema、26,950 字符 system、skills 4,300 字符 | **`minimal`**：4 工具（`cua_run_code` / `pwsh` / `read_image` / `load_workspace_dependencies`）、6,542 字符 schema、2,603 字符 system（含语音提示 + 记忆路径 + CUA 速查）、无 skills | 测试会话 8515 的请求头、system message（会话已清理，数字见本文/`bridge.log`） |
| 系统提示接入 | `systemPrompt.section` 普通段 | 注册 **`deployment:persona-prefix`（complete:true）** 同名覆盖 minimal 的 persona（避免 multiple complete）；语音提示/记忆路径完整保留（2026-12-17 起自动续听改为每轮都有，不再依赖 FOLLOW_UP 标记） | 测试会话 8515：system=2,603，`complete:true`，voice? true（同上，已清理） |
| 思考档位 | 分类器 LLM + 默认 low；错误/步数升级 | **`effortRouter:false`**、固定 **`reasoningEffort:'off'`**；记忆改为本地全量召回（7 条）；不再有 classifier（省 0.3–0.6s/条） | bridge.log 无 classifier；新会话 config effort off；turn 1 `steps=1 dur=752ms` |
| 首步 inputTokens | 15,875 | **2,654–2,890**（−82%～−83%） | 新旧 session usage |
| CUA 速查 | 无（模型猜 API） | 在语音 prompt 里加入 listApps→getApp→getWindows→getScreenshot→click([x,y])→typeText→pressKey、app.show、pwsh Start-Process 开新应用、不要猜 API | 同一「打开记事本输入」任务：无速查 **25.97s/17 步/2 错** → 有速查 **5.62s/4 步/0 错** |
| 本地快路径 | 没进模型也要跑完整 DSH | 整句「打开/启动 微信/原神/记事本/计算器/资源管理器」→ bridge 直接 `spawn` + 写 `reply.json`，0 模型/0 token；配置 `localFastOpen` / `localApps` | inbox→reply **203ms**（处理 48ms），记事本已打开 |
| 记忆写入 | 提示让模型用 `edit` | 提示改用可用工具（`pwsh`/文件工具，UTF-8）；记忆文件不变 | prompt 更新；未做专门写入测试 |

旧→新关键数字：

- 工具：35 → 4；工具 schema：39,685 → 6,542 chars；system：26,950 → 2,603 chars。
- 第一步 input：15,875 → 2,654–2,890 tokens（**−82%～−83%**）。
- PONG（纯文字，干净新会话，off）：turn 1 **789ms**（总 inbox→reply 1006ms）；旧会话中 PONG 类在开 thinking 的首轮曾是 **3.5s**（同句 PONG、旧 session turn 60；`只回复 OK` 首轮另有 0.3s 的异常快样本，受缓存/网络影响，不能当作基线）。
- 「打开记事本，输入：语音助手很快」：旧会话首次真实任务为 102s/33 步（不同任务，仅作“首次有多慢”参考）；新 minimal 无速查 25.97s/17 步/2 错；**加 CUA 速查后 5.62s/4 步/0 错**；旧会话熟练后同类记事本任务 10.5s/2 步。结果文本写入正确（窗口标题 `*语音助手很快 - Notepad`）。
- 本地快路径：**0 token / 203ms**，对比旧链路「打开应用」需要 1–3 轮模型（8–10s）。
- 仍未量化：长会话历史增长；auto-listen/语音；本地视觉；UIA hints。
- 一条边界：为测速，我短暂改过 active bridge 的配置并创建了测试会话；测试会话（含微信测试）的日志、截图与相关附件已删除，不会带入后续语音对话。**没有拿微信作为成功案例；也不再做微信测试。**

## 4. 这些还没学/不建议照抄

- **动作安全门**：Opensky 的 `target changed` 立即终止导致我们在 Windows 上多次任务失败；我们保留 DSH 的授权/工具安全策略，不照抄它的“严格到无法继续”的门。
- **app 白名单 / press 限制**：直接导致微信/原神/计算器在 Opensky 失败（`Unsupported app`/`Unsupported shortcut`）；我们不采用。
- **本地视觉/Qwen3-VL 2B / Gemini Live**：需要本机视觉模型或云端实时流；我们当前 DeepSeek CUA 用截图即可，暂不引入。
- **UIA hints / shareControls**：可能进一步降步数，但增加 token 与复杂度，且暴露控件文本；保留为后续可选项。
- **每次只带一张图 / history 8 条**：我们的 DSH 会话仍会把历史（含工具结果）累计；长会话的 input 增长是下一项最值得做的优化（会话轮转/压缩），不是这次已解决的。`minimal` 自带 compaction + tool-result-pruner，但尚未长跑验证。

## 5. 证据位置

- `C:\Users\17288\.dsh\sessions\--F-AIWorkspace-Codex-test-deepseek2--\session-1617cfb1-…`（旧会话日志；59 轮、229k input 等）
- `…\session-8515a1ad-…`（**测试会话已在清理时删除**；删除前提取的数字：4 工具、2,603 system、2,654 input、4 步记事本任务——数字保留在本文与 `bridge.log`）
- `…\data\voice-bridge\bridge.log`（`local fast`, `effort stays off`, 无 classifier, turn 耗时）
- 对比来源：`docs/OPENSKY_TRIAL_2026-12-16.md`（Opensky 实测：prompt 1.6–2.2k、截图 1440×810、tool call 等）
- 卸载记录：见同目录 `OPENSKY_TRIAL_2026-12-16.md` 末尾“卸载与清理”。
