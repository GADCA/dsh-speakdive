# dsh-speakdive 安装与配置

VoiceWake 在 Windows 托盘中运行，负责本地唤醒、转写、悬浮窗和播放。语音桥在 DeepSeek Harness（DSH）桌面版中运行，分别处理前台聊天和后台任务。完整功能需要**两者都保持运行**。「边聊边办」中的时间、日期和部分控制口令可由 VoiceWake 在本机处理。

本页对应 **VoiceWake 1.8.0** 和 **语音桥 1.6.0**（v2 协议，支持 `duplex: 1`、`memory: 1` 和 `knowledge: 1`）。使用其他版本时请检查 [Release](https://github.com/GADCA/dsh-speakdive/releases) 的版本说明。交给 AI 助手安装请参阅 [INSTALL_FOR_AGENTS.md](INSTALL_FOR_AGENTS.md)。

> **请勿混用 v1 和 v2。** [仓库的自定义索引](market/index.json) 仍固定在提交 `3ba917d`，面向 DSH `^0.3.0-rc.2`。请安装当前仓库的本地语音桥。最新版预编译包也可能晚于源码更新，启动前核对下文的客户端标记和语音桥心跳。

> 默认「语音助手」会话具有 `danger-full-access` 权限，自动同意该会话的电脑操作授权。语音唤醒无法判断是谁在说话。开始测试前，请确认周围环境适合使用高权限语音操作，并阅读[数据和权限说明](#6-数据和权限)。

## 1. 前置条件

| 项目 | 要求 |
|---|---|
| 系统 | Windows 11 x64，麦克风及播放设备。无需独立显卡。 |
| [DeepSeek Harness 桌面版](https://deepseek-harness.github.io/deepseek-harness/) | [插件清单](../dsh-voice-bridge/package.json) 声明 `engines.dsh: ^0.4.0-rc.1`。需要插件管理、`standard` 预设和可用的电脑操作工具。 |
| 模型 | 在 DSH 登录并配置可用的模型。桌面操作需要看图和使用工具的能力，自动判档需要支持思考档位。 |
| [.NET 8](https://dotnet.microsoft.com/download/dotnet/8.0) | 预编译版自动选择已有 Desktop Runtime 或自带运行时的包。源码构建需要 .NET 8 SDK。 |
| [Python 3.9+](https://www.python.org/downloads/) | 默认安装脚本会用它安装 Edge-TTS 备用语音依赖。可用 `-Python` 指定解释器。 |
| 网络 | 初次下载程序和本地模型约需数百 MB 流量。唤醒和语音识别在本机运行，调用模型、联网搜索和云端合成语音需要网络。 |

## 2. 安装 VoiceWake

以下 PowerShell 命令从同一个仓库根目录运行。

```powershell
git clone https://github.com/GADCA/dsh-speakdive.git
Set-Location dsh-speakdive
powershell -ExecutionPolicy Bypass -File scripts\setup.ps1
```

[`setup.ps1`](../scripts/setup.ps1) 下载模型、用 pip 安装[固定版本的 edge-tts](../scripts/requirements-tts.txt)，再下载最新 Release 的 VoiceWake。

- 已有 .NET 8 Desktop Runtime 时，选择 `VoiceWake-win-x64.zip`。
- 否则选择 `VoiceWake-selfcontained-win-x64.zip`。也可加 `-SelfContainedPrebuilt` 强制使用自带运行时的包。
- 默认预编译包下载或验证失败时，脚本会尝试源码构建，这一步需要 SDK 和 NuGet。可用 `-PrebuiltZip <本地压缩包路径>` 指定已下载的发布包。
- `-SkipTts` 只跳过安装 Python 语音依赖。要停止朗读，在托盘设置里关闭「朗读回复」。

### 版本检查与更新

**从 1.3.3 起，在「设置 → 软件更新」中查看当前版本和可用更新。** 托盘的「检查更新」与通知点击都指向这一页。自动检查默认在启动约 20 秒后执行，此后每 12 小时一次。自动检查开关立即生效。运行中的 1.3.3 及以上版本也可用 `& .\dist\VoiceWake\VoiceWake.exe --updates` 唤出更新页。

若旧版（1.3.0 至 1.3.2）开机自启后点击更新没有弹窗，请在托盘退出，直接双击 `dist\VoiceWake\VoiceWake.exe` 启动，再点「检查更新」。旧版启动器可能让 Windows 隐藏第一个弹窗。

1. 检查时只从 [GADCA/dsh-speakdive 的最新稳定版](https://github.com/GADCA/dsh-speakdive/releases/latest)获取 `speakdive-update.json`。发现新版后，程序在本机比对文件的 SHA-256，显示变更数量和预计下载量。
2. 等待任务完成或明确取消，退出边聊边办或连续对话，保存设置。使用 1.3.0 至 1.3.2 时，还需关闭设置窗口。点击「更新并重启」后，程序只下载包含变更或缺失文件的 ZIP。自带运行时版（SC）的 .NET 运行时按组打包，组内有变化时下载整组。
3. VoiceWake 校验压缩包和解压文件，在暂存目录运行新版客户端自检，通过后替换并重启。更新前已暂停监听的，重启后仍暂停。SHA-256 用于核对文件与同一份发布清单是否一致。
4. 更新范围包括客户端、本地 `dsh-voice-bridge` 中的程序和资源、`scripts/edge_tts_helper.py`。模型、`cordis.patch.yml`、`config/` 和 `data/settings.local.json` 保留。若自行改过插件代码或 Python 脚本，请先备份改动。
5. VoiceWake 重启后，检查语音桥是否也已热重载。新版心跳的 `instanceId` 应变化，`at` 持续更新，`duplex` 为 `1`。若 DSH 未自动加载新版，在插件页重新启用「语音唤醒桥」或重启 DSH。如果 DSH 安装的是独立副本，请按[插件安装步骤](#3-安装-dsh-插件)更新该副本并核对目录。

**首次升级旧版或从源码构建。** 普通安装会保留已安装的可执行文件。先退出托盘里的 VoiceWake，再从仓库根目录执行下列命令之一。若缺少 `dist\VoiceWake\voicewake.protocol.json` 或其中的 `protocol` 不等于 `2`，请换用支持 v2 的发布包或从源码构建。旧版可能将新版自检参数当作普通启动，请先核对版本。

```powershell
# 只替换客户端为最新预编译版，语音桥需另行核对
powershell -ExecutionPolicy Bypass -File scripts\setup.ps1 -Update

# 准备依赖并从源码构建，也会重新构建已有程序
powershell -ExecutionPolicy Bypass -File scripts\setup.ps1 -FromSource

# 已有依赖，重新编译并发布本机程序
powershell -ExecutionPolicy Bypass -File scripts\publish.ps1
```

构建脚本可用 `-Dotnet <dotnet.exe 绝对路径>` 指定 SDK。首次还原可能较慢，上游 sherpa-onnx 包包含多个平台的运行时依赖。更新应用时也要重载与之配套的语音桥。

**备份与回退。** 托盘更新在替换或启动失败时会尝试恢复原文件。可在本机查看 `logs/updates.log`。手动回退前先退出客户端，另存当前 `dist\VoiceWake`，再将下表中直接包含 `VoiceWake.exe` 的目录完整恢复为 `dist\VoiceWake`，避免混用不同版本的运行时。

| 更新方式 | 旧程序的位置 | 语音桥和辅助脚本 |
|---|---|---|
| 托盘「更新并重启」 | `dist\VoiceWake-previous-<编号>\VoiceWake` | 被替换的旧文件按仓库相对路径保存在同一编号下。按原路径恢复后重载插件。 |
| `setup.ps1 -Update` 或源码构建 | `dist\VoiceWake-previous-<编号>` | 这份备份只含客户端。跨协议回退时还须切回配套的语音桥。 |

### 本地模型

| 文件 | 来源 |
|---|---|
| `models\sherpa-onnx-kws-zipformer-zh-en-3M-2025-12-20\` 下的 encoder、decoder、joiner 和 `tokens.txt` | [sherpa-onnx 唤醒模型](https://github.com/k2-fsa/sherpa-onnx/releases/tag/kws-models)，约 31 MB |
| `models\sensevoice-official\model.int8.onnx` 和 `tokens.txt` | [SenseVoice-small int8](https://huggingface.co/csukuangfj/sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17)，约 228 MB |

模型不随 Git 分发。下载异常、文件不完整或解压失败时，可单独运行 `powershell -ExecutionPolicy Bypass -File scripts\download-models.ps1 -Force` 重新下载。自备镜像可将 `-HfBase` 或 `-KwsUrl` 传给[模型脚本](../scripts/download-models.ps1)。

## 3. 安装 DSH 插件

在 DSH **桌面版**中，请助手执行下面这项操作，将占位符替换为本机路径。

> 用 `plugin_manager` 把本地目录 `<仓库绝对路径>\dsh-voice-bridge` 安装为 bundle，启用 `include:voice-wake-bridge`，并确认没有版本兼容错误。

也可以在插件页安装本地 bundle。使用本地目录可保证语音桥与 VoiceWake 来自同一版源码。旧版索引不适用于这套组合。

1. 在插件页确认「语音唤醒桥」已启用。bundle 名为 `@local/voice-wake-bridge`。
2. 检查 `data\voice-bridge\bridge.log` 中的 `voice-wake-bridge ready (inbox=...)`，确认地址指向此仓库。
3. 打开 `data\voice-bridge\heartbeat.json`，确认 `version` 为 `2`，`duplex` 为 `1`，`instanceId` 非空，`at` 大约每 5 秒更新一次。DSH 退出后文件仍会保留，要看时间是否在变化。每次重载会生成新的实例 ID。

| 核对结果 | 可以使用的功能 |
|---|---|
| VoiceWake 1.7.0 或更高版本，心跳为 v2 且有 `duplex: 1` 和 `knowledge: 1` | 随手记资料问答。旧桥或离线时仍可在本机收藏、搜索和查看原文。 |
| VoiceWake 1.4.0 或更高版本，心跳为 v2 且 `duplex: 1` | 普通任务与独立前台聊天。仍需配置可用的 DSH 模型。 |
| 新客户端，心跳为 v2 但没有 `duplex` 或其值为 0 | 普通任务仍可用。边聊边办显示「仅本机问答」，前台问题不会改为操作指令。若值为 0，检查 `data\voice-bridge\dialogue` 的写入权限。 |
| 旧版 v2 客户端搭配新版语音桥 | 仍按原协议处理任务。请更新客户端，旧版没有「边聊边办」入口。 |
| 心跳过期、缺少实例 ID 或仍为 v1 | 检查 DSH 是否已启动并启用了配套插件，先恢复连接。 |

默认路径根据插件位置推导。如果安装器将插件复制到其他目录，请在 DSH 实际加载的 [`cordis.patch.yml`](../dsh-voice-bridge/cordis.patch.yml) 的 `config` 下取消以下三行的注释，改为本机绝对路径，保持与 `sessionTitle` 相同的缩进。

```yaml
inboxDir: 'D:/dsh-speakdive/data/inbox'
stateDir: 'D:/dsh-speakdive/data/voice-bridge'
workspacePath: 'D:/dsh-speakdive'
```

使用 `plugin_manager set_plugin` 重新启用 `include:voice-wake-bridge`，或重启 DSH，并再次核对心跳。若出现 `incompatible-version`，先核对 [DSH 0.4 迁移记录](DSH_0.4_UPGRADE_2026-12-28.md) 和实际加载的插件版本。

## 4. 启动与验证

只看蓝白胶囊时，确认是带 v2 标记的新版程序，在仓库根目录运行 `& .\dist\VoiceWake\VoiceWake.exe --preview`。预览约 8 秒，采用示例文字和模拟音量，不启动语音引擎或 DSH，也不会实际查天气。

启动 `dist\VoiceWake\VoiceWake.exe`，等待托盘显示正在监听。先关掉可能被误操作的敏感窗口，再逐项验证。

| 操作 | 预期结果 |
|---|---|
| 说「你好小yi，现在几点了」 | 蓝白胶囊出现，波形跟随实际音量，显示识别和当前时间。此项走语音桥本地路径，不能验证模型访问。 |
| 双击托盘，直接说「请用一句话介绍月球」 | 无需唤醒词即可收音。语音桥创建或复用「语音助手」会话，返回模型回复。点回复正文查看全文。 |
| 回复结束后直接说「再短一点」 | 在普通续听窗口内接着问，保留同一会话上下文。没有接话时默认 5 秒后回到待唤醒状态。 |
| 收音时点停止 | 丢弃本轮输入，识别结果即使稍后返回也不应投递。 |
| 执行或播报中重新说唤醒词 | 打断当前回答并开始收音。正在执行的后台任务继续。需要停止任务时，明确说「取消后台任务」。 |
| 托盘打开「更多 → 连续对话」，唤醒并完成一轮后保持安静 | 不设续听起始超时，不因长时间静默而反复提交识别。说「好的，停止吧」或从托盘关闭。 |

普通模式由模型结合上下文判断用户是否明确告别，支持 `[[END_CONVERSATION]]`。关闭「自动续听」后，仅在回复含 `[[FOLLOW_UP]]` 时开始续听。连续对话保留本地停止词，详见[结束语义](CONVERSATION_END.md)。

### 边聊边办

**单次开启**可以右键托盘点「边聊边办」，或说「你好小yi，开启边聊边办」。等胶囊显示「边聊边办」再说下一句话。**每次唤醒都进入**可以在「设置 → 边聊边办」打开「唤醒后自动进入」，按 Ctrl+S 保存。该开关默认关闭。如果已勾选「更多 → 连续对话」，先将它关闭。

| 模式 | 怎样接话 | 怎样交办任务 |
|---|---|---|
| 普通模式 | 一般在回复后等 5 秒，超时需重新唤醒。已有任务时，重新唤醒可插问。 | 后台空闲时，可直接发出操作指令。 |
| 连续对话 | 首次唤醒后，每轮回复结束都可直接接话，静默时继续等。 | 可以逐轮直接发出操作指令。 |
| 边聊边办 | 等待回答或播报期间也可以插话。空闲后自动退出。 | 前台先给出任务建议，确认后才交给后台。允许排队。 |

#### 试一次边聊边办

1. 说「新任务，查一下杭州西湖周边的三条骑行路线，附上来源」。遇到「帮我查一下」「打开」等需要联网或操作电脑的请求，助手也可能主动询问是否交给后台。**核对完整文字**后，在建议出现的 20 秒内单独说「确认执行」，也可打开托盘「后台任务」点「确认执行」。说「取消」、换话题或等到超时，建议就会失效。
2. 后台工作时问「为什么骑车能保持平衡」，紧接着问「那慢速的时候呢」。前台可以接着上一个聊天问题回答。涉及屏幕、文件或实时信息时，请把要做的事和对象说完整，例如「新任务，打开记事本」。后台会收到核对后的这条指令，不会自动附上前台聊天记录。
3. 说「做到哪了」听当前进度，或点胶囊上方的后台进度打开「后台任务」。后台只运行一项，最多再排三项，按确认顺序启动。每项从排队起 2 分钟内未开始就会失效。任务报错、需要追问、结果待核实或返回结束信号时，会清除未开始的排队任务。
4. 聊天或收音时，后台结果会等前台空闲后再播报。多项接连完成时可能只播最新一项。说「读一下结果」可听最近一次结果。「后台任务」保留本次运行最近 6 项记录，支持复制全文。关掉这个窗口不会停止任务。

#### 插话、停止与退出

| 说法或操作 | 影响 |
|---|---|
| 直接开口、点胶囊小球、再说唤醒词 | 打断前台回答并开始新一轮收音。后台继续。 |
| 「停止播报」 | 停下当前回答，仍可直接接话。 |
| 「暂停播报」 → 「继续播报」 | 在前台分句播报中，从中断的那一句重新开始，跳过播完的部分。暂停期间仍接收后文，提前说「继续播报」会等回答就绪。请在退出聊天或提出新问题前继续。 |
| 「再说一遍」 | 重播本次聊天中最近的回答，不会重新执行电脑操作。 |
| 「回复后台，处理第二份文件」 | 回答后台的追问。核对内容后再说「确认执行」。 |
| 「清空队列」 | 清除等待执行的任务，正在执行的任务继续。 |
| 「结束聊天」或托盘「结束边聊边办」 | 停止免唤醒收音，清除待确认及排队任务。已开始的任务继续。空闲退出也按这个规则处理。 |
| 「取消后台任务」、托盘同名菜单或「后台任务 → 停止任务并清除排队」 | 请求停止当前任务并清除排队。已执行的点击、启动或文件修改无法撤回。若提示通知失败，请到 DSH 检查。 |

默认空闲 60 秒后回到待唤醒状态，可在「设置 → 边聊边办 → 空闲后退出」改成 10 到 300 秒。收音、前台回答和播报期间暂停计时。有待确认或排队任务时会先等它们处理或到期。后台单独执行任务时仍可自动退出聊天。

**让第一句先说出来。** VoiceWake 1.5.0 配合语音桥 1.3.0，在「声音与播报」开启「朗读回复」，并在「边聊边办」保留「分句播报」。更新后请在 DSH 重载语音桥或重启 DSH。试说「分三句话讲讲月亮为什么会发光」，看胶囊是否跟随每句切换。旧桥、缺少清晰句界或模型一次返回全文时，仍可能等到全文就绪。分句合成可能在全文生成前就将部分回答发送给 DeepSeek 语音服务，缺少音频时客户端尝试 Edge-TTS。关闭「朗读回复」可以只看文字。

**说一半想一想。** 最近一次转写若以「帮我把」「然后」「让我想想」等半句结尾，边聊边办会给这次停顿至少 3 秒。完整短问句也可以按「句末停顿」提前结束收音。判断依赖已识别的文字，仍受单句时长上限约束。普通模式和连续对话各自的停顿设置保持不变。

**身边有人讲话。** 在「边聊边办」打开「减少误打断」可降低较弱声音触发免唤醒收音的概率，单独的「嗯」「呃」也会被过滤。轻声说话时建议关闭。免唤醒时「我在自言自语」「刚才不是跟你说的」等明确说法会在本机跳过，不会撤回已发出的请求。转写前播报可能已经暂停。助手无法辨认说话人，离开时请暂停监听。

**播报时插不进话。** 助手会把麦克风声音与自己的播放音频做比较，尽量避开回声。音频参考暂时不可用时，播报中会暂停免唤醒插话检测。此时可点小球、双击托盘或说唤醒词。外放音量过大、环境噪声、耳机延迟和过短的语音都可能导致误触或漏听。建议用耳机或降低外放音量。语音仍需先分句转写，再生成回答和合成语音。

### 记忆库

**主动建议。** 默认开启。助手只在本机识别到特定的第一人称陈述时询问，例如「我喜欢喝咖啡」「我的专业是数学」。核对后 20 秒内说「确认记住」。改口说「我现在不喝咖啡了」时，核对前后两条再说「确认修改」。说「取消」、换话题或超时都不会写入。多条冲突时请到设置中选择。关闭「主动建议」后仍可明确说「记住」，其他对话按正常会话处理。此开关与「允许模型参考」独立。

**有效期。** 编辑时可以选长期、7 天、30 天或 90 天，设定当天计为第一天。说「记住，我住在东区，只记到今天」，也支持明天、后天、本周日、下周日、本月底或下月底。请核对草稿上的日期。按本机日期计算，次日零点起停止语音召回和模型检索，原文仍可在设置中续期或删除。语音修改保留原有期限。为避免覆盖长期记忆，缩短长期记忆的有效期需要在编辑器内操作。升级后请在 DSH 重载语音桥 1.6.0，旧桥不支持按日期过滤。

从托盘的「更多 → 记忆库」、设置侧栏或语音「打开记忆库」进入。键入关键词，可按分类缩小范围。Ctrl+N 添加，回车编辑选中条目，Delete 删除并再次核对，F5 刷新。在编辑框按 Ctrl+S 保存，单条限一行 240 个字符。记忆修改和「允许模型参考」开关立即生效，关闭设置不会撤回。不要用它保存密码或其他敏感信息。

| 说法 | 结果 |
|---|---|
| 记住，以后叫我小满 | 先显示原话，核对后说「确认记住」。说「取消」放弃。 |
| 你还记得我的昵称吗 | 在本机检索，可点胶囊看匹配结果。问「你记得我什么」只报告条数。 |
| 把记忆里的昵称改成小夏 | 核对新旧内容，说「确认修改」。昵称、本人生日等常见冲突也会提示修改。 |
| 把刚才那条改成我喜欢喝花茶 | 刚才只查到一条或刚保存一条时，30 秒内可接着指定那一条。改成后面请说完整事实。 |
| 忘掉我的昵称 | 匹配到一条后说「确认删除」。语音不能批量清空，也不能用「确认执行」代替。 |
| 按我的口味推荐一道菜 | 在「边聊边办」里，允许参考时最多提供 3 条相关偏好，胶囊显示参考条数。没有匹配时会提示。 |

![前台回答注明本次参考的记忆条数](images/capsule-personal.png)

**确认与查找。** 语音修改需要在 20 秒内确认。换话题、退出或文件已被其他编辑器更改时，旧确认失效。普通模式会短暂续听，错过收音可再次唤醒。语音口令不能验证说话人身份。检索依据中文关键词、常用称呼和主题规则，可能漏掉复杂说法。修改前请核对文字，必要时到设置里编辑。

**内容去向。** 识别为本机记忆操作的请求不投递给 DSH，不写任务历史或自动复制到剪贴板。开启「朗读回复」时，这些操作使用 Windows 本机中文语音 Huihui，在内存中合成，没有该音色时只显示文字。其他表达仍会按当前模式路由。个性化建议需要把筛选出的资料交给当前模型，生成的回答也可能经在线语音服务朗读。该轮不会加入后续前台对话历史。后台会话可以按需调用只读查询工具。

**控制与范围。** 「允许模型参考」默认开启。关闭时写入 `data/voice-bridge/memory-local-only.flag`，1.4.0 版语音桥会阻止后续前台和后台记忆检索，本机查改仍可用。开关和删除条目不会清理已经发送的对话、在途请求、缓存或备份。此项只控制记忆功能，无法限制其他有文件访问权限的程序。使用旧语音桥时请先重载插件。

**旧笔记与路径。** 默认文件为 `data/voice-bridge/memory/MEMORY.md`。按原有 UTF-8 Markdown 标题和列表读取。保存时保留其他内容，超过 1 MB、空白或格式损坏会提示检查文件。如已自定义语音桥的 `memoryDir`，请在客户端的 `data/settings.local.json` 也配置同一项，使用本机绝对目录，重启客户端并重载语音桥。两端目录不一致时先核对配置，客户端不会按心跳提供的新地址写入。

### 随手记

从托盘点「随手记」，从设置的「记忆库」点「随手记」，或说「打开知识库」。个人记忆沿用 Markdown 目录。收藏另存到本机 `data/voice-bridge/library/`，每条一份明文 JSON，独立于 `memoryDir`。删除无法撤销。助手不会自动读取剪贴板或抓取网页，不做云同步。

| 想做的事 | 操作 |
|---|---|
| 随口记 | 「随手记，车停在 B2 区 18 号」。核对后 20 秒内说「确认收藏」。说「取消」放弃。换话题也会撤销草稿。「确认执行」不能用来保存。|
| 框选文字 | 说「帮我记住这个」，或在随手记点「截图」、按 Ctrl+Shift+S。拖动鼠标左键，在松开时读取所选区域。Esc 或右键取消框选。只将本机 OCR 的文字放入草稿，核对后点保存。收藏里不保留截图。 |
| 设一次提醒 | 「明天下午三点提醒我交材料」「十分钟后提醒我喝水」。核对时间再说「确认收藏」。也可以在编辑器点「到期时间」选日期和时刻。 |
| 速记、粘贴 | Ctrl+N 新建。点「粘贴」或在列表中按 Ctrl+V，支持文字、网址、图片或本机文件。语音「收藏剪贴板」「收藏刚才的回答」也会先打开草稿。Ctrl+S 保存。 |
| 查找 | Ctrl+F，输入「昨天收藏的论文」「明天的待办」「组会时间」或标签。语音可说「我昨天收藏了什么」「我的车停在哪里」「在收藏里找组会」。点胶囊打开匹配结果。 |
| 整理 | 可置顶、改标题、修正合集与标签。在列表按回车编辑，Delete 核对后删除。点「加入个人记忆」会打开另一份草稿，长文以标题起草，手动核对后才写入个人记忆。 |

**本机提取文字。** 点「导入」或按 Ctrl+I，也可拖入一份文件。支持 TXT、MD、DOCX、PPTX、PDF、PNG、JPEG、BMP。单文件最多 24 MB，纯文本文件最多 512 KB，每条正文最多 64,000 个字符。文档仅提取可读文字，不复制原文件。图片和最多 24 页的 PDF 使用 Windows PowerShell 和本机 OCR 语言包识别。扫描件、公式、表格、跨栏文字和拼写可能识别错误，保存前请核对。导入期间按 Esc 可取消。网址只保留地址，分享链接可能带有访问凭证。

**查找和提醒。** 依据中文时间、关键词、别称和来源在本机匹配。分类与时间由规则建议，复杂说法请手动修改。「昨天收藏」看收录日期，「明天的待办」看到期日期。助手运行时约每 30 秒检查一次到期事项，重启后补查。提醒仅显示条数，点「查看待办」看详情，点「10 分钟后」或等 30 秒自动收起可延后提醒。手动关闭提示不会标为完成。已完成项目可在左侧恢复。提醒状态保存在 `data/voice-bridge/library-reminders.json`。系统休眠或助手退出期间无法准时弹出。

![随手记中管理待办](images/library-task.png)

![编辑收藏与待办](images/library-editor.png)

![只显示到期条数的提醒](images/reminder.png)

**换一种说法查找。** 比如搜「打车报销」找网约车发票。检索在本机组合中文短语、概念词、相关词的共现和 TF-IDF 权重，也能配合日期、来源、编号或引号内的原文筛选。词表和现有收藏会影响匹配结果。搜不到时，试试原文里的专有名词。点击标签可精确筛选。

**对照原文提问。** 可在当前列表点「问收藏」，在详情点「问这条」，或说「问收藏，组会讨论了什么」。按回车预览，也可输入「总结要点」。每次最多选取三条，每条一个不超过 680 个字符的片段。长文和大合集只覆盖预览范围。多条时可在右侧移除某个片段，重新查找会重置选择。点打开图标可核对完整原文。

![问收藏显示即将交给模型的片段](images/library-ask.png)

**内容去向。** 只有点「发送 N 个片段给模型」才通过独立的问答通道将问题和预览的正文片段交给当前 DSH 模型。该通道无桌面工具，不附带个人记忆或聊天历史。回答中的引文由语音桥逐字核对，无法核对时提示回看原文。引文匹配不保证模型推断正确。若 DSH 仍在运行旧插件，请重新启用语音桥。关闭「设置 → 记忆库 → 允许模型参考」会停用此问答，本机搜索仍可用。停止等待、关闭参考和删除收藏均不能撤回已发出的内容。敏感词识别仅作辅助，请勿保存或发送隐私凭证。规则只覆盖识别到的本机语音指令，普通聊天及桌面任务仍遵循各自的发送设置。

设计参考华为公开的[小艺帮记功能介绍](https://consumer.huawei.com/cn/support/content/zh-cn16091809/)及[小艺知识库说明](https://consumer.huawei.com/cn/support/content/zh-cn16051715/)。SpeakDive 在 Windows 本机独立实现这些交互，不连接华为账号或服务。

### 离线自检

在构建完成后运行。以下命令不使用真实麦克风，不发送语音指令，也不要求连接 DSH。Node 测试需要本机安装 Node.js。

```powershell
node --check dsh-voice-bridge/index.js
node dsh-voice-bridge/tests/followup.test.mjs
node dsh-voice-bridge/tests/bridge.test.mjs
$metadata = Get-Content -Raw .\dist\VoiceWake\voicewake.protocol.json | ConvertFrom-Json
if ($metadata.protocol -ne 2) { throw '请先安装协议 v2 客户端' }
$build = ((Get-Item .\dist\VoiceWake\VoiceWake.exe).VersionInfo.ProductVersion -split '\+')[0]
if ($build -notmatch '^\d+\.\d+\.\d+$' -or [version]$build -lt [version]'1.3.0') { throw '请先安装 1.3.0 或更高稳定版' }
foreach ($flag in '--selftest-followup', '--selftest-client', '--selftest-update') {
    $test = Start-Process -FilePath .\dist\VoiceWake\VoiceWake.exe -ArgumentList $flag -WindowStyle Hidden -Wait -PassThru
    if ($test.ExitCode -ne 0) { throw "$flag failed" }
}
Get-Content .\data\followup-selftest.txt
```

三项客户端自检应以 0 退出，输入自检报告应显示 `PASS` 和 `0 failed`。`--selftest-update` 使用模拟下载和临时目录检查增量选择、校验、替换和回退。麦克风、实际播报、桌面操作与 DSH 事件仍需实机验证。不要向正在使用的语音会话投放测试指令，以免触发自动续听、接收现场谈话。

若要另行**联网**验证更新源，核对上述版本后运行 `& .\dist\VoiceWake\VoiceWake.exe --check-update | Out-String`。它只读取远端清单并比较版本，不启动主界面，不下载更新包或安装。

## 5. 配置

### 本机偏好与默认值

右键托盘打开设置。VoiceWake 先读取 [`config/settings.json`](../config/settings.json)，再合并本机 `data/settings.local.json`。设置页只保存更改过的偏好，恢复某项默认值后会移除该项覆盖。手动编辑文件后请重启程序。若修改仓库默认值却无效，先检查个人覆盖。

从 1.3.5 起，按 **Ctrl+F** 搜索设置。输入「停顿」会同时列出说话停顿和句末停顿。用上下键选中结果，按 Enter 跳转，Esc 清除搜索。输入「更新」只会显示匹配项，进入「软件更新」页才会检查版本。

数值可以直接输入，也可以用减号、加号或上下方向键调整。超出范围时，红框和底部文字会指出问题。切换页面会保留正在编辑的内容，按 **Ctrl+S** 或点「保存」后继续停留在当前页面。关闭窗口前如有未保存的修改，程序会让你确认是否丢弃。自动检查更新开关单独保存，切换后立即生效。

| 设置页 | 内容 |
|---|---|
| 对话与输入 | 自动续听及等待时间、自动复制指令、唤醒提示音 |
| 边聊边办 | 唤醒后自动进入、空闲后退出、分句播报、减少误打断、使用示例 |
| 悬浮窗 | 胶囊大小和模拟预览、跟随当前窗口所在屏幕、减少动效 |
| 声音与播报 | 聆听时静音、朗读回复、Edge 备用音色和语速 |
| 唤醒与识别 | 首次等待时间、说话停顿、句末停顿、唤醒阈值。阈值修改需重启。 |
| 记忆库 | 搜索和管理个人记忆、打开随手记、允许模型参考。修改立即生效。 |
| 软件更新 | 当前版本、检查结果、自动检查、版本记录和增量更新 |

| 参数 | 默认值 | 作用 |
|---|---|---|
| `wakeWord` / `keywordsFile` | `你好小yi` / `config/keywords.txt` | 显示名称和唤醒音频的关键词表。改名时须同步调整两者。 |
| `kws.threshold` / `kws.score` | `0.25` / `1.0` | 降低阈值更容易唤醒，也可能增加误触。 |
| `kws.numThreads` / `asr.numThreads` | `1` / `2` | 唤醒和识别的模型线程数。 |
| `vad.noSpeechTimeoutMs` / `followUpWaitMs` | `5000` / `5000` | 首次唤醒后和普通续听时分别等待多久开始说话，互不影响。 |
| `vad.silenceMs` / `vad.earlySilenceMs` | `1100` / `700` | 普通停顿和识别到完整句末后的提前判停时间。后者为 0 时关闭提前判停。 |
| `vad.maxUtteranceMs` | `20000` | 从检测到说话开始计算的单句上限。 |
| `vad.fastEyeSilenceMs` / `vad.fastEyeEarlySilenceMs` | `1800` / `1300` | 连续对话使用更宽松的判停值，沿用原有配置名。 |
| `vad.fastEyeMaxUtteranceMs` / `vad.fastEyeNoSpeechTimeoutMs` | `45000` / `15000` | 连续模式单句上限和首次唤醒等待。后续静默不触发识别。 |
| `followUpAlways` / `followUpStopWords` | `true` / [词表](../config/settings.json) | 默认每轮可接话，模型明确结束时除外。额外停止词仅供连续模式本地判断。 |
| `duplexOnWake` / `duplexIdleSeconds` | `false` / `60` | 唤醒后自动进入边聊边办、空闲退出秒数（10 到 300）。手动单次开启不需要更改默认值。 |
| `duplexStreamSpeech` / `duplexNoiseGuard` | `true` / `false` | 前台分句播报（需同时开启朗读回复）、减少免唤醒误打断。 |
| `copyTranscript` | `false` | 开启会用识别文字覆盖剪贴板。 |
| `followActiveScreen` / `reduceMotion` | `true` / `false` | 默认跟随当前窗口，允许减少动画。 |
| `yieldToOtherMicApps` / `yieldOnlyProcesses` | `false` / `[]` | 默认使用 WASAPI 共享模式。启用让路后可指定需要让路的进程。 |
| `playCueSound` / `muteOtherSpeakersWhileListening` | `true` / `true` | 提示音和系统播放设备静音开关。收音及识别结束后恢复原静音状态。 |
| `asrIdleMinutes` | `5` | 本地识别模型空闲后释放，0 表示不卸载。 |
| `ttsEnabled` | `true` | 是否朗读回复。关闭后仍显示文字，随新指令通知语音桥跳过合成。 |
| `ttsVoice` / `ttsRate` / `ttsPython` | `zh-CN-XiaoxiaoNeural` / `+0%` / 自动查找 | 仅用于 Edge 语音，无法改变 DSH 预合成音频。 |

更换唤醒词时，同时修改 `config\keywords.txt` 中的拼音 token、显示名和 `wakeWord`。现有示例为 `n ǐ h ǎo x iǎo y ì @你好小yi`。拼音 token 须在 KWS 模型的 `tokens.txt` 中，改完后重启。

### 语音桥

修改 [`dsh-voice-bridge/cordis.patch.yml`](../dsh-voice-bridge/cordis.patch.yml) 后需要重载语音桥。参数名以插件的 [`index.js`](../dsh-voice-bridge/index.js) 为准。

| 字段 | 默认值 | 说明 |
|---|---|---|
| `sessionTitle` / `agentPreset` | `语音助手` / `standard` | 语音会话名称和工具预设 |
| `permissionPreset` / `autoApproveCuaAccess` | `danger-full-access` / `true` | 语音会话的权限和电脑操作授权 |
| `pollMs` / `commandTtlMs` | `100` / `30000` | 轮询周期和未提交指令的有效期，已提交的长任务不受该期限限制 |
| `maxAttempts` | `3` | 最多投递次数，含首次 |
| `localFastOpen` / `fastEyeVoice` | `true` / `false` | 启用整句打开应用，关闭实验性单帧点击 |
| `deepseekTts` | `true` | 优先使用 DSH 预合成，关闭后客户端仍能尝试 Edge-TTS |
| `effortRouter` / `reasoningEffort` | `true` / `low` | 语义判档和默认档位 |
| `classifierTimeoutMs` / `classifierMaxTokens` | `6000` / `96` | 判档调用限制 |
| `escalateAfterErrors` / `escalateAfterSteps` | `2` / `8` | 工具报错或步骤达到阈值时尝试升档 |
| `webToolCallBudget` | `4` | 每轮搜索与读取网页合计调用上限 |

应用路径和别名可单独放在 `data\voice-bridge\local-apps.json`。只配置可信的程序。例子与限制见[语音桥自定义应用](../dsh-voice-bridge/README.md#自定义应用)。

## 6. 数据和权限

- 默认语音会话可自动执行很多电脑操作。需要手动审批时可以改用 `permissionPreset: workspace-write`、`autoApproveCuaAccess: false`，重载后检查会话实际权限。离开电脑前请暂停或退出助手。暂停监听会停止处理输入，若要释放麦克风，请退出 VoiceWake。
- 唤醒和转写由本地模型完成。调用 DSH 模型时，指令、上下文、工具结果或屏幕截图可能离开设备。普通语音的 FastEye 单帧点击默认关闭，开启连续对话本身也不会持续截屏。DSH 仍可为具体电脑操作按需截图。
- 边聊边办期间会持续检测附近的声音。唤醒词和确认口令都不校验身份，周围人声或外放可能被当成指令。语音确认只代表将请求交给后台，任务仍按 DSH 会话权限执行。
- 前台聊天只使用文字模型，不调用工具或读取后台会话记录。需要模型的提问会附上近期前台问答，最多 50 轮、合计约 1.2 万字符。退出聊天后下次使用新的对话 ID。桥接在内存中保留短期上下文，空闲约 15 分钟清理，重载插件也会清除。临时文字、回复和音频可能留在 `data/voice-bridge/dialogue/`。开启「自动复制指令」还会覆盖剪贴板。
- 语音合成可能将回复文本发送到 DeepSeek 或 Microsoft Edge 的语音服务。只希望显示文字时，关闭「朗读回复」。只关闭 `deepseekTts` 仍可能使用 Edge 语音。
- `data/history.jsonl`、`data/inbox/`、语音桥的归档、回复、日志、音频，以及 `data/voice-bridge/memory/MEMORY.md` 可能包含个人信息。语音记忆按需检索，检索结果可以进入模型上下文。上述本地资料应视为明文敏感数据，勿提交到仓库或随截图公开。

## 7. 常见问题

**唤醒没有反应**

先双击托盘图标。如果手动收音有效，检查关键词表和阈值。若始终没有电平，检查 Windows 的默认输入设备、麦克风权限与独占模式，再检查模型文件和 `logs\voicewake.*.log`。如果启用了让路设置，检查是否有其他程序正在录音。

**话说到一半就提交**

先适当加大「句末停顿」，也可设为 0 关闭提前判停，再根据实际语速调整「说话停顿」。首次等待时间和续听等待时间只影响开始说话之前的等待。

**能转写，但没有结果**

查看 `heartbeat.json` 时间和 `bridge.log` 的目录，确认 DSH 正在运行且加载了同一版本的语音桥。按指令文件名核对 `last-delivery.json`、`progress.json`、`reply.json`。已接收、已提交和已完成是不同阶段。未提交的过期指令会被跳过，请确认原操作状态后再决定是否重试。

如果只有边聊边办无法回答，先按[插件安装步骤](#3-安装-dsh-插件)核验 `duplex` 和心跳，再检查 DSH 默认模型、网络或服务配额。时间、日期和简单算式可能在本机就能得到答案。改问「为什么有四季」可以验证前台模型连接。前台对话有单独的 `dialogue/out/` 回复目录，客户端读取后会清理对应文件。

停止命令时，客户端写入 `data/voice-bridge/cancel/<原指令文件名>`。手动控制仍支持在 `data/voice-bridge/control.json` 写入 `{"action":"cancel","file":"cmd-示例.json"}`，其中 `file` 要换成真实文件名。`{"action":"new-session"}` 会归档旧会话。完整协议见[语音桥说明](../dsh-voice-bridge/README.md#文件协议-v2)。

**有文字但没有声音**

确认「朗读回复」已打开，输出设备可用。检查 DSH 的语音合成服务和 `logs\voicewake.*.log`。Edge 备用语音可用 `python -c "import edge_tts"` 验证安装，必要时运行 `python -m pip install -r scripts\requirements-tts.txt` 并检查 `ttsPython`。本地应用启动或时间查询可以绕过对话模型，播放这些回复仍可能依赖联网语音服务。

**系统也没声音**

默认收音时会静音全部活动播放设备，会议声音也会受影响。异常退出后若未恢复，请检查 Windows 音量图标和对应设备。连续对话可能长时间等待，建议按需关闭「聆听时静音」。

**卸载或停用**

先取消托盘「更多」下的「开机自启」，退出 VoiceWake，再在 DSH 插件页停用或移除「语音唤醒桥」。DSH 会话、个人记忆和本地数据各自保留。清理 `data/`、`logs/`、`dist/` 或 `models/` 前，先备份需要的偏好、记忆和历史。开机启动细节见[自启记录](AUTOSTART.md)。

## 8. 许可

本仓库代码使用 [MIT](../LICENSE)。模型下载脚本只下载上游文件，使用和再分发时须遵守各模型卡及上游许可。组件和模型来源见[第三方声明](../THIRD_PARTY_NOTICES.md)。本项目独立开发，与 DeepSeek 及演示中涉及的厂商无授权合作或背书关系。
