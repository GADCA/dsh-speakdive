# dsh-speakdive 语音桥 · `@local/voice-wake-bridge`

这是 [dsh-speakdive](../README.md) 在 DeepSeek Harness Desktop 中运行的 Host 插件。它接收 VoiceWake 识别好的文字。聊天和独立常识查询可直接调用文字模型，电脑操作由本机快捷路径或 DSH「语音助手」会话执行。查询无需等电脑操作完成。唤醒、转写、任务确认、浮窗和播放由 [VoiceWake](../src/VoiceWake/) 负责。

插件是 Node ESM，不依赖第三方 npm 包。当前 [package.json](package.json) 声明 `engines.dsh: ^0.4.0-rc.1`，工作区使用异步 `workspaceRegistry.resolveByPath()`，详情见 [DSH 0.4 迁移记录](../docs/DSH_0.4_UPGRADE_2026-12-28.md)。

## 快速问答与深度追问

VoiceWake 1.15.0 沿用语音桥 1.10.0 和 v2 协议。客户端能直接回答问候、时间、日期和简单算式。语音桥默认对普通模式里明确的闲聊和简短常识题跳过判档，使用一次无工具的文字流，指定 `reasoningEffort: 'off'`，最多 256 个输出 token。快速问答失败会给出提示，不会自动重试为电脑任务。

[长语音与停顿](../docs/SETUP.md#长语音与停顿)由客户端处理。三种对话模式的单次收音上限默认均为 120 秒，分段转写不会逐段投给模型。仅在边聊边办下，普通问题发出后 2.2 秒内开始的免唤醒补充（如「我的意思是……」）可在原回答尚未开始时取消原请求、合并后重新提问。原请求可能已经到达服务端。该机制不会自动确认或重复执行电脑操作。

配套的窗口直达由客户端通过 Windows 窗口接口执行。语音桥仅在 `localFastOpen` 与 `autoApproveCuaAccess` 均为 true、`permissionPreset` 为 `danger-full-access` 时发布 `windowActions: 1`。不会写回或放宽宿主配置。新客户端用随机 `windowEpoch` 区分本机窗口操作前后的指令，避免旧的启动提示影响下一次「在里面……」。标记不含应用名称或窗口内容。用「补充任务，……」回答上次操作的追问，仍须核对后确认。旧口令「回复后台」继续可用。

非启动语句在匹配应用配置之前会先筛选。可能启动应用时仍重新读取本机覆盖文件，内容未变才复用解析结果。文件变更、删除或损坏时不再使用上次的自定义命令。

对整句匹配的部分单次窗口操作和导航按钮，自动分流直接选择 `low`，免去判档和结束判断两个辅助请求。仍使用 DSH 的原会话、原指令、工具和权限。目录变更通知只提前触发原有扫描，保留轮询兜底。新客户端可在普通指令上发送 `preview: 1`，让合成期间的短预览提前出现。使用本机语音时，普通指令用 `ttsEnabled: false` 跳过预合成，聊天请求用 `localVoice: 1` 保留分句文本。

快速问答会在内存里保留最多 3 轮，供 90 秒内继续提问。说「再讲深一点」可切换到完整会话，只带上用户之前的问题。普通模式明确要求深入分析时用 `high`，严谨证明等使用 `max`。实时信息、个人资料、工具请求和复合任务不走快速问答。边聊边办中的聊天只处理文字，明确的深度问题也不会因此获得工具权限。

## 边聊边办

在托盘点「边聊边办」，或说「你好小yi，开启边聊边办」。问「北京和上海明天天气怎么样」，等结果时可以继续问「骑车为什么能保持平衡」。开启朗读后，查到的结果会在空闲时逐条播报。说「做到哪了」听进度，或在「最近活动」查看并重听。[完整使用说明](../docs/SETUP.md#边聊边办)

- 时间、日期和部分简单算式可在本机回答。聊天可通过 `ctx.get('llm').stream` 使用当前语音会话的模型，尚无会话时使用 DSH 默认模型。聊天本身不创建工具会话，不截屏或修改授权。
- 天气由客户端直接访问 [Open-Meteo](https://open-meteo.com/)。客户端用 [GeoNames](https://www.geonames.org/) 的城市中心坐标构造请求，不发送转写给预报接口。免费接口[仅限非商业用途](https://open-meteo.com/en/terms)。地名和预报经处理后按 [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) 署名。[覆盖范围和隐私](../docs/SETUP.md#天气和常识查询)
- 天气和部分常识查询共用两个名额，不用核对确认。「查一下光合作用是什么」等常识问题由独立文字模型请求回答，不访问网页，不获得工具权限。查询失败时不会自动改投电脑操作会话。
- 需要使用工具或操作电脑时，客户端可识别操作请求，模型也可返回 `[[TASK]]`。VoiceWake 展示用户原话供核对。20 秒内说「确认执行」或点击同名按钮才提交，明确取消或另起话题会使建议失效。
- 客户端最多暂存 3 个已确认的排队任务，等待超过 2 分钟就失效。轮到执行才写入任务目录。插话和重新唤醒不取消已开始的工作。「结束聊天」停止查询并清除待确认和排队中的任务，已开始的电脑操作继续。「取消当前任务」可请求停止当前操作并清除排队。

## 普通指令和电脑操作

以下行为适用于普通任务目录。普通模式和「更多 → 连续对话」中，指令可直接投递到此目录。边聊边办中需要先在客户端确认。

- **“现在几点了”“今天几号”“今天星期几”** 直接读取电脑的本地时间、日期和星期，无需模型。
- **“打开记事本”“把 AG 浏览器给我点开”** 只在整句匹配应用别名时启动对应程序。Windows 接受启动请求后才回复“正在启动记事本”。这不能证明窗口已出现或应用已就绪。路径错误时会报错，不会再次交给 DSH 尝试。
- **接着说“在里面写一份周末采购清单”或“把它最大化”** 如果上一条成功发起了本地启动，90 秒内的下一条指代性请求会带上应用名称和“尚未核实窗口状态”的说明。只在内存中暂存，不写入长期记忆。
- **“打开记事本然后输入一段话”** 等复合指令交给 DSH。语音会话使用 `standard` 预设，保留工具、联网和电脑操作能力。常规问答可直接回答，联网搜索与网页读取每轮默认合计最多 4 次。单帧 FastEye 语音点击默认关闭。
- **取消当前任务** 时，VoiceWake 按文件名请求停止。桥接在排队、判档、提交前和生成回复时检查取消。已经提交的任务会向 DSH 请求停止。已经执行的点击、启动或文件更改无法靠取消撤回。

本地启动应用需要插件在运行。启用朗读时 VoiceWake 仍可能通过联网语音服务播报。

## 安装和重载

1. 按 [安装说明](../docs/SETUP.md) 准备 VoiceWake，在 DSH 中用 `plugin_manager` 将本目录的绝对路径安装为 bundle。
2. 启用 `include:voice-wake-bridge`。更新后若没有热重载，可通过 `plugin_manager set_plugin` 重新启用该行，或重启 DSH。若 DSH 加载的是另一个目录的副本，请同步更新该副本。
3. 检查 `data/voice-bridge/heartbeat.json` 中的 `version` 为 `2`、`duplex` 为 `1`、`bridgeVersion` 为 `1.10.0`、`lookups` 为 `2`，启用语音合成时 `speech` 为 `1`。重载后 `instanceId` 已变化。启动即写入，随后约每 5 秒更新一次。卸载或宿主退出后文件会保留，判断在线状态时需确认时间戳 `at` 持续增加。
4. 如果心跳不更新，检查 DSH 的 `list_bundles` 是否出现 `incompatible-version`，再查 `bridge.log` 中的 `voice-wake-bridge ready` 和实际 inbox 目录。插件被复制到仓库之外时，需在 [cordis.patch.yml](cordis.patch.yml) 中显式指定路径。

首次启用且没有有效 `state.json` 时，插件会将 inbox 中遗留的文件移入 `skipped/`。等心跳就绪后再发送新指令。

旧版 v2 客户端可继续使用原任务目录。新版客户端连接旧版 v2 插件时，普通任务仍可用，其他能力取决于实际心跳。若 `duplex` 缺失或为 0，请检查插件版本和 `stateDir/dialogue/` 目录权限。若 `lookups` 缺失或为 0，检查 `lookup1/`、`lookup2/` 目录。若 `speech` 为 0，检查 `deepseekTts` 和 `speech/` 目录。心跳可用只表明插件能接收请求，实际生成和播放还取决于服务和设备。

## 自定义应用

可在 `<stateDir>/local-apps.json` 保存 UTF-8 JSON。该文件只放在本机，修改后下一次识别应用时读取，无需重载插件。

```json
{
  "edge": { "aliases": ["AG"] },
  "editor": {
    "aliases": ["我的编辑器", "文本编辑器"],
    "path": "D:\\Apps\\Editor.exe"
  }
}
```

- 同名应用追加别名。内置标识有 `wechat`、`genshin`、`notepad`、`calculator`、`explorer`、`edge`、`settings`、`taskmgr`、`terminal`。微信、游戏和浏览器路径可能与本机不同。
- 新应用要同时提供别名数组和本机盘符开头的绝对 `.exe` 路径。别名冲突时按应用顺序取首个命中，建议使用唯一名称。
- 覆盖层不接受自定义参数、工作目录或命令。替换路径时原有参数和工作目录也会清除。格式无效的条目跳过。请只配置自己信任的可执行文件。
- `localFastOpen: false` 可关闭整句启动应用的快捷路径，日期与时间查询仍在本地处理。

## 文件协议 v2

默认 `inboxDir` 为仓库下的 `data/inbox`，`stateDir` 为 `data/voice-bridge`。下表其余文件均相对于 `stateDir`。时间戳 `tFinal`、`speechEndAt`、`utteranceDoneAt`、心跳 `at` 使用 Unix 毫秒。回执和回复的 `at` 使用 ISO 8601。

| 文件 | 用途 |
|---|---|
| `<inboxDir>/cmd-*.json` | 每条指令用唯一文件名。必填 `text`，建议带 `tFinal` 和当前心跳的 `instanceId`，可带 `ts`、`speechEndAt`、`utteranceDoneAt`、`ttsEnabled`。建议先写临时文件再原子改名。 |
| `heartbeat.json` | `{"at":<Unix 毫秒>,"version":2,"bridgeVersion":"1.10.0","instanceId":"…","duplex":1,"lookups":2,"speech":1,"windowActions":1}`。`bridgeVersion` 来自运行中的模块。每次加载生成新 ID。客户端把 ID 写入指令，语音桥重载后拒绝执行旧实例遗留的指令。 |
| `last-delivery.json` | 最新回执。含 `file`、`requestId`、`status`、`error`、`attempts`。收到有效指令即写 `accepted`，后续更新为 `delivered`、`error` 或 `cancelled`。 |
| `progress.json` | 最新进度。按 `file` 匹配，`state` 取 `working`、`done`、`error` 或 `cancelled`。工具进度使用简短动作说明，省略原始命令和参数。 |
| `reply.json` | 最新回复。含 `file`、`requestId`、`id`、`text`、`speechText`、`endConversation` 等，合成成功时有 `audioPath`。先按 `file` 匹配当前指令，再按 `id` 去重。若最后一个含工具结果的步骤中有明确报错，会标记 `resultUnconfirmed: true`，保留原回复并只朗读待核实提示。 |
| `cancel/<原指令文件名>` | 每条指令各写一个空文件，可连续取消多条。桥接处理后清除标志。 |
| `control.json` | 兼容 `{"action":"cancel","file":"cmd-001.json"}`。省略 `file` 取消当前任务。`{"action":"new-session"}` 归档旧会话，下一次需要模型时再创建。 |
| `state.json`、`session.json` | 持久会话标识、最近回执、已处理与已跳过文件记录。 |
| `delivered/`、`failed/`、`skipped/` | 已提交、失败、取消或过期指令归档。已提交后再取消，原投递归档可能仍在 `delivered/`。 |
| `memory/MEMORY.md` | 长期记忆。由 VoiceWake 管理，`voice_memory` 按需只读查询。 |
| `memory-local-only.flag` | 该文件存在时，1.4.0 起关闭记忆检索，1.5.0 起同时禁用资料问答。客户端本机查询和编辑仍可用。 |
| `library/clip-*.json`、`library-reminders.json` | 客户端管理收藏和提醒，语音桥不扫描该库。 |
| `lookup1/`、`lookup2/`、`speech/` | 两个独立常识查询目录和单独的语音合成目录。每个目录各自包含 `inbox/`、`out/`、`cancel/` 和 `tts/`。 |
| `knowledge/{inbox,out,cancel}/cmd-*.json` | 资料问答独立通道。请求和回答短暂落盘，消费后移除。异常中断可能留有文件。 |
| `tts/`、`tts-cache/` | 桥接预合成 WAV 和 VoiceWake 备用语音缓存。 |
| `bridge.log` | 插件诊断及分段耗时。 |

这些回执、进度和回复是最新值快照，允许跳过中间状态。例如快速启动可能直接读到 `delivered`。这表示指令已提交，操作结果以最终回复或错误进度为准。请求 ID 固定为 `voice-wake:<文件名>`。桥接本地串行排队，在前一条任务提交期间仍接收新文件和取消请求。

### 独立聊天

心跳中的 `duplex: 1` 表示以下目录可用，均相对于 `stateDir`。聊天请求不会写入上述任务回执、进度、回复或取消文件。

| 路径 | 约定 |
|---|---|
| `dialogue/inbox/cmd-*.json` | 每次用新的文件名，先写临时文件再原子改名。必填当前 `instanceId`、`conversationId`（1 到 128 字符）、`text`（1 到 4096 字符）和 Unix 毫秒 `tFinal`。可带 `ttsEnabled` 等原指令字段。沿用 `commandTtlMs`，重复文件名会被忽略。 |
| `dialogue/out/<原文件名>` | 原子替换的单轮快照，含 `file`、`instanceId`、`updatedAt`（Unix 毫秒）和 `state`。按文件名与实例匹配，允许直接读到终态。 |
| `dialogue/cancel/<原文件名>` | 写空文件放弃该轮问题。客户端立即忽略迟到结果，语音桥中止该轮生成或合成。 |
| `dialogue/tts/dialogue-<UUID>.wav` | 聊天音频缓存，文件名与回复或分段的 `id` 对应。客户端只接受专用目录里匹配的 WAV。 |

`working` 含 `stage`、`action`，后者可显示去除控制标记的增量回答。每次快照都是当前累计文字。`done` 含 `id`、`text`、`speechText`、`endConversation`、`followUp` 和 `taskSuggested`，预合成成功时还含 `audioPath`。`taskSuggested: true` 时只返回任务建议，不预合成确认口令。`error` 含可显示的 `error` 消息。

从 VoiceWake 1.5.0 和语音桥 1.3.0 起，聊天请求同时设置 `streamSpeech: 1` 和 `ttsEnabled: true` 时，语音桥可在 `working` 和 `done` 中返回累计数组 `speechParts`。每段含唯一的 `id`（`dialogue-<UUID>`）、`text` 和可选的 `audioPath`。最多 8 段，同时合成最多 2 段，按顺序追加。客户端可跳过中间快照，只播放新增部分。已有段不允许改写，终态朗读内容须与分段相符。无此请求参数时沿用整段协议，旧版桥不返回分段时客户端仍可播放整段。

`dialogue/` 同时只处理一轮生成。新的有效问题会打断上一轮，独立查询和电脑操作继续。常规回答等待模型最多约 25 秒，深入分析最多约 35 秒。单段预合成等待约 1.8 秒，超时后剩余内容交由客户端合成。模型结束后预合成总共再等最多约 3.5 秒。VoiceWake 在 5 秒内未收到首个快照、45 秒内未收到终态、连接失效或实例变化时会放弃本轮，不自动重放。

### 独立常识查询与语音合成

1.10.0 新增的三个目录沿用聊天协议的文件名、实例 ID、对话 ID、时间戳、回复和取消规则。每个目录同时只处理一轮，新的有效请求只替换该目录内的旧请求。每条请求文件上限为 32 KiB，文本最多 600 字符。不得启用 `useMemory`、`streamSpeech` 或传入 `excerpts`。各目录都不写入聊天历史，也不会进入工具会话。

| 心跳 | 用法 |
|---|---|
| `lookups: 2` | 用 `lookup1/` 和 `lookup2/` 分别提交问题，每次使用新的 `conversationId`。只需文字时设置 `ttsEnabled: false`。客户端收到 `taskSuggested` 时提示需要核实，不自动提交操作。 |
| `speech: 1` | 用 `speech/` 只合成原文，不请求问答模型。要求 `ttsEnabled: true`，不启用 `localVoice`，请求发出不超过 1.5 秒。合成等待上限约 1.3 秒。客户端校验返回的 WAV，超时或无有效音频时可使用其他音色。 |

## 随手记问答

从 VoiceWake 1.7.0 和语音桥 1.5.0 起，v2 心跳支持 `knowledge: 1`。用户确认后向 `knowledge/inbox` 写入一条与聊天格式相同的请求，要求 `ttsEnabled: false`，问题最长 240 字符，附 `excerpts` 数组（一至三段，每段协议上限 700 字符）。客户端会缩至 680 字符，先展示、再逐条重新核对文件。连接不可用时保留本机预览，不转交桌面任务。

语音桥将问题和片段交给当前模型，单次回答不附加历史、工具或个人记忆。返回的每个引文必须能在指定片段中逐字找到，否则舍弃这次结论。终止和超时只影响本轮资料问答。工具钩子对显式指向资料路径的已知文件工具做额外检查，不能隔离整个文件系统。见[随手记使用说明](../docs/SETUP.md#随手记)。

## 记忆库

从 1.6.0 起，语音桥在读取个人记忆时解析行尾的 ` 〔到期 yyyy-MM-dd〕`。截至所标本机日期当天仍有效，之后聊天偏好和工具只读查询均跳过该条，原文件不变。没有标记的旧记录长期有效。语音桥读出的正文不含日期标记。升级后须重载插件。VoiceWake 从 1.8.0 起在本机给出偏好建议和修改预览，确认前不写入。关闭「主动建议」时创建 `memory-suggestions.off`，与模型参考开关分开管理。

心跳保留 v2，新增 `memory: 1` 和当前 `memoryDir` 的绝对路径。客户端匹配本地配置，拒绝来自心跳的路径重定向。语音新增、纠正、删除和直接查询由新版客户端本机处理。请同时更新客户端并重载插件。

- 聊天仅在收到 `useMemory: true` 且原话明确要求根据个人偏好给出建议时，按主题检索最多 3 条相关资料。条目作为只读资料提供，`working` 和 `done` 快照以 `memoryCount` 报告条数，未请求时省略。该轮不会写进聊天历史。没有匹配时要求模型说明，再给一般性建议。
- 任务会话中的 `voice_memory` 仅供当前有效语音任务按需查询。结果同时受用户原话和查询词限制，最多 4 条。明确要求列出时才可用 `*` 取最多 30 条。检索过滤部分敏感信息与控制词。请勿存入秘密。
- 工具钩子会拒绝已知通用文件工具对记忆文件的直接操作。应用层检查不提供进程隔离，也不能撤回已经发送的历史或第三方缓存。完整操作说明见[记忆库](../docs/SETUP.md#记忆库)。

## 配置和恢复

[cordis.patch.yml](cordis.patch.yml) 中的配置覆盖 [index.js](index.js) 默认值。

| 参数 | 默认值 | 作用 |
|---|---|---|
| `workspacePath` | 仓库根目录 | 固定语音会话所属工作区 |
| `sessionTitle` / `agentPreset` | `语音助手` / `standard` | 会话名称和工具预设 |
| `permissionPreset` / `autoApproveCuaAccess` | `danger-full-access` / `true` | 语音会话权限与 CUA 应用授权，风险说明见下文 |
| `pollMs` | 100 | 扫描周期，最短 50 毫秒 |
| `commandTtlMs` | 30000 | 尚未提交的指令有效期，按转写完成时间和文件修改时间中较早者计算。已提交的长任务不受此限制。 |
| `turnStartTimeoutMs` | 30000 | 提交后等待 DSH 发出 `turn/start` 的最长毫秒数。超时会请求停止，不自动重新提交。已开始执行的任务不限时。 |
| `maxAttempts` | 3 | 同一指令最多尝试投递的次数，含首次。失败后逐步延长间隔，超过限制移至 `failed/`。 |
| `effortRouter` / `reasoningEffort` | `true` / `low` | 普通模式按问题分流，判档失败使用默认值。关闭后跳过快速问答和自动判档 |
| `classifierTimeoutMs` / `classifierMaxTokens` | 1800 / 96 | 判档模型调用限制。升级保留现有配置文件中的自定义值 |
| `escalateAfterErrors` / `escalateAfterSteps` | 2 / 8 | 执行中累计工具错误或步骤达到阈值后尝试升档 |
| `webToolCallBudget` | 4 | 每轮 `web_search` 与 `web_fetch` 共享额度 |
| `localFastOpen` / `fastEyeVoice` | `true` / `false` | 整句启动应用开启，实验性单帧点击关闭 |
| `deepseekTts` | `true` | 使用 DSH `textToSpeech` 合成音频，需启用 read-aloud-bundle |
| `conversationEndCheck` | `true` | 并行判断用户是否明确结束对话 |
| `clientTimeZone` | `Asia/Shanghai` | DSH 请求时区 |
| `memoryDir` | `<stateDir>/memory` | 长期记忆目录 |

若 DSH 会话已被删除，桥接会重新创建并在剩余次数内用原请求 ID 重试。应用启动失败不会自动换路径或转给 DSH。不要将历史归档直接复制回 inbox 重放。

## 回复与隐私

- 普通任务的主模型可以返回隐藏标记 `[[END_CONVERSATION]]`。另有独立语言模型结合最近三轮上下文判断是否结束，默认继续监听。旧 `[[FOLLOW_UP]]` 标记仍会清理。聊天单独处理结束标记，工具会话的结束信号不会关闭正在进行的聊天。具体流程见[自动续听](../docs/CONVERSATION_END.md)。
- 聊天按 `conversationId` 在内存里保留最近 50 轮、合计最多 12000 字符的普通问答，最多保留 4 个对话。上下文随下一次聊天问题发送给模型。空闲约 15 分钟、收到该对话的结束标记或插件重载后清理。客户端退出聊天后下次使用新 ID。个性化建议的记忆处理见上文。
- 客户端读取终态或取消时会尝试清理对应回复文件。桥接运行期间定期清理聊天、独立查询和语音合成目录下 `out/`、`tts/` 中超过 10 分钟的快照和语音。异常退出时本机可能仍有明文内容。
- 正文和朗读文本分开，链接、代码等会从朗读文本中去除。完整句可在模型生成期间预取语音。普通模式文字就绪后额外等待合成的上限为快速问答 1300 毫秒、其他请求 1800 毫秒。关闭 `deepseekTts` 同时停用桥接预合成和独立语音合成。单条 `ttsEnabled: false` 阻止插件为该请求预取或合成音频。客户端仍可在本机朗读。
- 默认优先使用 DeepSeek 自然音色。客户端可通过 `speech/` 合成报时、天气等普通回答。普通语音缺少可用音频时，默认先尝试 Edge-TTS，最后尝试 Windows。启用「优先本机播报」时会跳过桥接合成，Windows 失败后仍可尝试 Edge。私密笔记和窗口清单只在本机朗读。
- 默认权限很高。该语音会话自动允许 CUA 的应用访问请求，其他会话不受影响。需要收紧时，可改为 `permissionPreset: workspace-write` 和 `autoApproveCuaAccess: false`。这会使部分操作需要手动批准。
- 语音转写、上下文、工具结果和截图可能发送给模型服务。朗读服务可能单独计费。归档、日志、记忆和音频可能含私人信息，不应提交到版本库或公开分享。

## 离线验证

在仓库根目录运行以下命令。集成测试使用内存文件系统和模拟的宿主、进程启动、模型、语音合成服务，不会操作真实桌面。

```powershell
node --check dsh-voice-bridge/index.js
node dsh-voice-bridge/tests/followup.test.mjs
node dsh-voice-bridge/tests/bridge.test.mjs
```

真实环境仍需核验 DSH 事件、麦克风唤醒、语音打断和播放。历史性能记录可查 [测试记录](../docs/TESTING.md) 与 [延迟分析](../docs/SPEED_TEARDOWN.md)。
