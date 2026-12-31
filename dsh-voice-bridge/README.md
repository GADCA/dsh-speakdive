# dsh-speakdive 语音桥 · `@local/voice-wake-bridge`

这是 [dsh-speakdive](../README.md) 在 DeepSeek Harness Desktop 中运行的 Host 插件。它接收 VoiceWake 已经识别好的文字，在本地处理简单指令，或交给固定的 DSH「语音助手」会话。唤醒、转写、浮窗和播放由 [VoiceWake](../src/VoiceWake/) 负责。

插件是 Node ESM，不依赖第三方 npm 包。当前 [package.json](package.json) 声明 `engines.dsh: ^0.4.0-rc.1`，工作区使用异步 `workspaceRegistry.resolveByPath()`，详情见 [DSH 0.4 迁移记录](../docs/DSH_0.4_UPGRADE_2026-12-28.md)。

## 日常使用

- **“现在几点了”“今天几号”“今天星期几”** 直接读取电脑的本地时间、日期和星期，无需模型。
- **“打开记事本”“把 AG 浏览器给我点开”** 只在整句匹配应用别名时启动对应程序。Windows 接受启动请求后才回复“正在启动记事本”。这不能证明窗口已出现或应用已就绪。路径错误时会报错，不会再次交给 DSH 尝试。
- **接着说“在里面写一份周末采购清单”或“把它最大化”** 如果上一条成功发起了本地启动，90 秒内的下一条指代性请求会带上应用名称和“尚未核实窗口状态”的说明。只在内存中暂存，不写入长期记忆。
- **“打开记事本然后输入一段话”** 等复合指令交给 DSH。语音会话使用 `standard` 预设，保留工具、联网和电脑操作能力。常规问答可直接回答，联网搜索与网页读取每轮默认合计最多 4 次。单帧 FastEye 语音点击默认关闭。
- **打断** 时，VoiceWake 可以按文件名取消一条指令。桥接在排队、判档、提交前和生成回复时检查取消。已经提交的任务会向 DSH 请求停止。已经执行的点击、启动或文件更改无法靠取消撤回。

本地指令也需要插件在运行。它们不调用对话模型，但启用朗读时 VoiceWake 仍可能通过联网语音服务播报。

## 安装和重载

1. 按 [安装说明](../docs/SETUP.md) 准备 VoiceWake，在 DSH 中用 `plugin_manager` 将本目录的绝对路径安装为 bundle。
2. 启用 `include:voice-wake-bridge`。修改插件后，可通过 `plugin_manager set_plugin` 重新启用该行以触发重载。
3. 检查 `data/voice-bridge/heartbeat.json` 中的 `version` 是否为 2，时间戳 `at` 是否持续增加。启动即写入，随后约每 5 秒更新一次。卸载或宿主退出后文件会保留，判断在线状态时需对比当前时间。
4. 如果心跳不更新，检查 DSH 的 `list_bundles` 是否出现 `incompatible-version`，再查 `bridge.log` 中的 `voice-wake-bridge ready` 和实际 inbox 目录。插件被复制到仓库之外时，需在 [cordis.patch.yml](cordis.patch.yml) 中显式指定路径。

首次启用且没有有效 `state.json` 时，插件会将 inbox 中遗留的文件移入 `skipped/`。等心跳就绪后再发送新指令。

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
| `heartbeat.json` | `{"at":<Unix 毫秒>,"version":2,"instanceId":"…"}`。每次加载生成新 ID。客户端把 ID 写入指令，语音桥重载后拒绝执行旧实例遗留的指令。 |
| `last-delivery.json` | 最新回执。含 `file`、`requestId`、`status`、`error`、`attempts`。收到有效指令即写 `accepted`，后续更新为 `delivered`、`error` 或 `cancelled`。 |
| `progress.json` | 最新进度。按 `file` 匹配，`state` 取 `working`、`done`、`error` 或 `cancelled`。工具进度使用简短动作说明，省略原始命令和参数。 |
| `reply.json` | 最新回复。含 `file`、`requestId`、`id`、`text`、`speechText`、`endConversation` 等，合成成功时有 `audioPath`。先按 `file` 匹配当前指令，再按 `id` 去重。若最后一个含工具结果的步骤中有明确报错，会标记 `resultUnconfirmed: true`，保留原回复并只朗读待核实提示。 |
| `cancel/<原指令文件名>` | 每条指令各写一个空文件，可连续取消多条。桥接处理后清除标志。 |
| `control.json` | 兼容 `{"action":"cancel","file":"cmd-001.json"}`。省略 `file` 取消当前任务。`{"action":"new-session"}` 归档旧会话，下一次需要模型时再创建。 |
| `state.json`、`session.json` | 持久会话标识、最近回执、已处理与已跳过文件记录。 |
| `delivered/`、`failed/`、`skipped/` | 已提交、失败、取消或过期指令归档。已提交后再取消，原投递归档可能仍在 `delivered/`。 |
| `memory/MEMORY.md` | 长期记忆。语音会话使用 `voice_memory` 按需检索，默认不逐轮注入全部内容。 |
| `tts/`、`tts-cache/` | 桥接预合成 WAV 和 VoiceWake 备用语音缓存。 |
| `bridge.log` | 插件诊断及分段耗时。 |

这些回执、进度和回复是最新值快照，允许跳过中间状态。例如快速启动可能直接读到 `delivered`。这表示指令已提交，操作结果以最终回复或错误进度为准。请求 ID 固定为 `voice-wake:<文件名>`。桥接本地串行排队，在前一条任务提交期间仍接收新文件和取消请求。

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
| `effortRouter` / `reasoningEffort` | `true` / `low` | 有可用会话模型时先判定 low、high、max，失败时使用默认档位 |
| `classifierTimeoutMs` / `classifierMaxTokens` | 6000 / 96 | 判档模型调用限制 |
| `escalateAfterErrors` / `escalateAfterSteps` | 2 / 8 | 执行中累计工具错误或步骤达到阈值后尝试升档 |
| `webToolCallBudget` | 4 | 每轮 `web_search` 与 `web_fetch` 共享额度 |
| `localFastOpen` / `fastEyeVoice` | `true` / `false` | 整句启动应用开启，实验性单帧点击关闭 |
| `deepseekTts` | `true` | 使用 DSH `textToSpeech` 合成音频，需启用 read-aloud-bundle |
| `conversationEndCheck` | `true` | 并行判断用户是否明确结束对话 |
| `clientTimeZone` | `Asia/Shanghai` | DSH 请求时区 |
| `memoryDir` | `<stateDir>/memory` | 长期记忆目录 |

若 DSH 会话已被删除，桥接会重新创建并在剩余次数内用原请求 ID 重试。应用启动失败不会自动换路径或转给 DSH。不要将历史归档直接复制回 inbox 重放。

## 回复与隐私

- 主模型可以返回隐藏标记 `[[END_CONVERSATION]]`。另有独立语言模型结合最近三轮上下文判断是否结束，默认继续监听。旧 `[[FOLLOW_UP]]` 标记仍会清理。具体流程见 [自动续听](../docs/CONVERSATION_END.md)。
- 正文和朗读文本分开，链接、代码等会从朗读文本中去除。完整句可在模型生成期间预取语音。关闭 `deepseekTts` 只停用桥接预合成，客户端仍可尝试 Edge-TTS。单条 `ttsEnabled: false` 会同时阻止预取和常规合成，客户端也应关闭播放。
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
