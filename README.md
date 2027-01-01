<div align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/brand-hero-dark.png" />
    <source media="(prefers-color-scheme: light)" srcset="docs/images/brand-hero-light.png" />
    <img src="docs/images/brand-hero-light.png" width="900" alt="dsh-speakdive · Windows 桌面语音助手" />
  </picture>
  <p>
    <a href="https://github.com/GADCA/dsh-speakdive/releases"><img src="https://img.shields.io/github/v/release/GADCA/dsh-speakdive?label=Release&amp;color=2563eb" height="20" alt="Release" /></a>
    <a href="https://github.com/GADCA/dsh-speakdive/actions/workflows/ci.yml"><img src="https://img.shields.io/github/actions/workflow/status/GADCA/dsh-speakdive/ci.yml?label=CI" height="20" alt="CI" /></a>
    <a href="LICENSE"><img src="https://img.shields.io/github/license/GADCA/dsh-speakdive?label=License&amp;color=16a34a" height="20" alt="MIT License" /></a>
    <img src="https://img.shields.io/badge/Windows-11%20x64-475569" height="20" alt="Windows 11 x64" />
    <img src="https://img.shields.io/badge/DSH-0.4.0--rc.1-0f172a" height="20" alt="DeepSeek Harness 0.4.0-rc.1" />
  </p>
  <p>
    <a href="#界面预览">界面预览</a> ·
    <a href="#边聊边办">边聊边办</a> ·
    <a href="#记忆库">记忆库</a> ·
    <a href="#安装">安装</a> ·
    <a href="#检查更新">检查更新</a> ·
    <a href="#使用">使用</a> ·
    <a href="#配置">配置</a> ·
    <a href="#安全与隐私">安全与隐私</a> ·
    <a href="#文档">文档</a>
  </p>
</div>

**说「你好小yi，开启边聊边办」。让助手在后台查资料，你可以继续提问，随时插话。**

dsh-speakdive 是一个 Windows 桌面语音助手。VoiceWake 在本机唤醒、识别语音并显示进度。语音桥可以直接启动常用应用、回答日期时间，复杂操作则交给 [DeepSeek Harness](https://deepseek-harness.github.io/deepseek-harness/)（DSH）执行。它可以查看屏幕、点击、输入和使用文件工具，完成后显示并朗读结果。

> **先了解权限。** 后台语音会话默认采用 `danger-full-access`，并自动同意该会话的电脑操作授权。「边聊边办」会先请你确认任务，普通模式和「连续对话」可以直接执行指令。旁人或扬声器也可能触发指令。使用前请阅读[安全与隐私](#安全与隐私)，离开电脑时暂停监听或退出。

## 界面预览

| 收音 | 执行 | 回复 |
|:---:|:---:|:---:|
| ![实时音量与转写](docs/images/capsule-listen.png) | ![当前动作与步骤](docs/images/capsule-work.png) | ![回复摘要与全文入口](docs/images/capsule-reply.png) |
| 看波形确认麦克风收到声音 | 看当前在做什么，随时停止 | 点正文查看完整回复 |

收音时，波形实时显示麦克风电平，一道蓝白反光沿胶囊内侧缓慢滑过，随说话声轻轻亮起。执行任务时小球转得稍快，回复时放缓。悬浮窗默认跟随当前窗口所在的显示器，可以在托盘设置里开启「减少动效」或固定到主屏。

在「设置 → 悬浮窗」选择小巧（82%）、标准（90%）或宽松（100%）。右键托盘图标，选择「更多 → 预览悬浮窗」即可用示例音量查看三个阶段。也可以在仓库根目录用 PowerShell 运行 `& .\dist\VoiceWake\VoiceWake.exe --preview`，单独预览时不会开启麦克风。详见[版本说明与验证记录](docs/TESTING.md)。

## 长回复和快速问答

在普通模式里试试「你能干什么」。胶囊会按播报进度翻页，滚轮可以回看，停留约 3 秒后继续跟读。点正文查看全文，能停止、重新播报或复制回答。重播只读回复，不会再执行一遍任务。

![同一条回答按播报进度翻页](docs/images/capsule-captions.png)

问候、报时和简单算式可以在本机回答。问「月亮为什么会发光」时，默认直接请模型简短回答。接着说「再讲深一点」，助手会带上前面的问题深入分析。需要联网、使用工具或多步推理的请求仍交给完整会话处理。

如果有文字却没听到声音，请查看胶囊提示，点正文进入「最近回复」重播。[了解分流方式和声音排查](docs/SETUP.md#快速问答和字幕)

想更快听到第一句，可以打开 **「设置 → 声音与播报 → 优先本机播报」**。开启后用 Windows 语音，音色会变化。默认保留原来的声音。点搜索按钮等明确的单个动作会省去额外判档，仍由 DSH 执行并核对结果。

## 电脑操作

先打开一个记事本，再说「切到记事本」，接着说「把它最大化」。窗口直达会在本机找到目标，并在操作后核对状态。也可以直接问「我现在在用什么应用」或「有几个浏览器窗口」。这些查询只看窗口状态，不截图、不读取标题或正文。

![电脑操作设置，口令为示例](docs/images/settings-desktop.png)

在 **设置 → 电脑操作** 里可以保存最多 3 个口令。例如把「写作」设为切换到记事本，保存后说「快捷口令，写作」。普通唤醒直接执行，边聊边办需要核对后确认。多个同名窗口时，请先选中目标再说「最大化当前窗口」。[了解支持范围和使用条件](docs/SETUP.md#窗口直达)

## 边聊边办

右键托盘图标点 **「边聊边办」**，或说「你好小yi，开启边聊边办」。看到胶囊后直接说话。想每次唤醒都进入这个模式，在「设置 → 边聊边办」打开「唤醒后自动进入」并保存。此项默认关闭。

![边聊边办](docs/images/capsule-duplex.png)

1. 说「新任务，帮我查三条杭州的骑行路线，列出里程和出处」。核对胶囊或「后台任务」里的文字，在 20 秒内说「确认执行」或点同名按钮。说「取消」可放弃这条建议。
2. 趁后台查资料，问「骑车为什么能保持平衡」，再说「讲得简单点」。回答时可以直接插话。外放回声大或没听清时，点胶囊小球或再说一次唤醒词。
3. 问「做到哪了」或「读一下结果」。也可点胶囊上方的后台进度，或从托盘打开「后台任务」查看排队情况和最近的结果。你说话时，后台结果会等前台空闲后再播报。

**想边听边问，可以试试「分三句话讲讲月亮为什么会发光」。** 从 VoiceWake 1.5.0 和语音桥 1.3.0 开始，前台可以在生成后文时先读第一句。胶囊跟随正在播放的句子，上方保留后台进度。升级后请在 DSH 重载语音桥或重启 DSH。旧桥仍能整段回答。

![胶囊同步显示正在播报的句子和后台进度](docs/images/capsule-speaking.png)

| 想做什么 | 直接说 |
|---|---|
| 再交一件事 | 「新任务，……」并确认。一次只执行一项，最多再排 3 项，每项等候超过 2 分钟就失效。 |
| 改口 | 「不对，改成切到微信」。仅替换待确认的草稿，重新核对后再说「确认执行」。 |
| 问任务数量和结果 | 「还有几个任务」「上一个任务的结果是什么」。 |
| 只打断回答 | 「停止播报」。后台任务继续。 |
| 稍后接着听 | 分句播报时说「暂停播报」，再说「继续播报」。从中断的那一句重新开始。 |
| 重听上句话 | 「再说一遍」。只重播回答，不会重复执行任务。 |
| 回答后台的追问 | 「回复后台，选第二个方案」，核对文字后再确认。 |
| 只取消等待中的任务 | 「清空队列」。正在执行的任务继续。 |
| 回到待唤醒状态 | 「结束聊天」。未确认和排队中的任务会清除，正在执行的任务继续。默认空闲 60 秒也会退出。 |
| 停止正在执行的任务 | 「取消后台任务」。同时清除排队，已执行的操作无法撤回。 |

前台对话只处理文字，不看屏幕或调用工具。需要操作时，助手会建议转交后台。麦克风、回声和网络都会影响插话与答复速度。[查看设置界面](docs/images/settings-duplex.png) · [模式区别与排错](docs/SETUP.md#边聊边办)

> **请配套更新。** 边聊边办需要 VoiceWake 1.4.0 或更高版本，以及心跳包含 `"duplex":1` 的 v2 语音桥。[自定义索引](docs/market/index.json) 仍固定在旧提交 `3ba917d`，要求 DSH `^0.3.0-rc.2`。请使用同一份仓库里的本地插件，按[安装说明](docs/SETUP.md#3-安装-dsh-插件)核验心跳。

## 记忆库

**临时事项和资料放在「随手记」，长期偏好放在「个人记忆」。** 从托盘点「随手记」，也可从「设置 → 记忆库 → 随手记」进入。示例内容均为虚构。

![随手记的合集、列表和原文](docs/images/library.png)

- 说「随手记，车停在 B2 区 18 号」，核对后说「确认收藏」。回来时问「我的车停在哪里」，点胶囊可查看原文。
- 说「提醒我交材料」，等助手追问时回答「明天下午三点」，核对后说「确认提醒」。也可以一次说完。
- 说「帮我记住这个」，或在随手记按 Ctrl+Shift+S。拖框选中文字，在本机识别后，校对草稿再保存。按 Esc 取消框选。也可以直接拖入 PDF、Word、PowerPoint 或文本文件。
- 想不起原话时，可以搜「打车报销」找网约车发票。点「问收藏」会先列出原文片段。移除不需要的片段，再决定是否把问题和剩余片段发给 DSH 模型。回答下方可打开编号对应的原文。

![语音收藏确认](docs/images/capsule-collection.png)

[查看随手记的导入限制、提醒和隐私设置](docs/SETUP.md#随手记)

### 今天有哪些安排

说「打开今日安排」，或点「随手记 → 今天」。按时间查看今天的定时待办和逾期事项，点日期旁的箭头看明天。

![今天的待办时间轴](docs/images/library-today.png)

- **每周组会**可以直接说「每周五下午三点提醒我开组会」，核对后说「确认提醒」。支持每天、工作日、每周和每月。工作日按周一到周五计算。
- **听取安排**可以问「今天还有什么事」「明天有哪些安排」或「下一个提醒是什么」。接着说「把第二项标为完成」，核对后说「确认完成」。
- **临时忙不开**可以在提醒弹出时说「半小时后再提醒我」。多项一起推迟时说「全部半小时后再提醒我」。

这些操作由本机处理。请保持助手运行。循环任务完成后会按原定时间安排下一次。[查看到期、漏提醒和撤销规则](docs/SETUP.md#今日安排与循环提醒)

### 从会议笔记到待办

说「打开会议笔记」，或点「随手记 → 会议」。可以手写、粘贴已有记录，也可以在全体参会人同意后点「开始转写」。转写只使用本机麦克风，按段显示文字，不保存音频。打开笔记窗口期间暂停语音指令。

![本机会议笔记](docs/images/meeting-notes.png)

点「保存并整理」，逐项核对原句、负责人和时间。下图演示手动选中两项的效果。默认一项都不勾选，点「添加」才会写入待办。以后从待办点「查看出处」可以回到原文。

![核对会议结论和两项待办](docs/images/meeting-review.png)

- **已经有记录**可以在随手记里选中一条收藏，点「整理笔记」。文字在屏幕上时，也可以说「整理屏幕上的待办」，框选并校对后点「保存并整理」。
- **下次开会前**说「打开会前准备」，可以找出下一场会议对应的笔记和未完成事项。想提前收到通知，可在「托盘 → 更多」勾选「会前 15 分钟提醒」。[查看使用范围和隐私说明](docs/SETUP.md#会议笔记和会前准备)

### 个人记忆

说 **「打开记忆库」**，或从「设置 → 记忆库」查找、分类和更正以前记下的内容。旧版 Markdown 笔记可直接读取。插图均为虚构示例。

![在设置里管理记忆](docs/images/settings-memory.png)

1. 说「记住，我喜欢喝不加糖的乌龙茶」。看清胶囊上的内容，再说「确认记住」。不想存就说「取消」。
2. 问「我喜欢喝什么？」客户端在本机查询。说「把刚才那条改成我喜欢喝茉莉花茶」，核对后说「确认修改」。
3. 在「边聊边办」里说「按我的偏好推荐一种饮料」。开启「允许模型参考」时，语音桥会选取最多三条相关偏好提供给模型，胶囊显示条数。
4. 说「忘掉茉莉花茶」，核对后说「确认删除」。匹配到多条时，请在记忆库选择。

![核对后再保存](docs/images/capsule-memory.png)

说「我喜欢喝咖啡」时，助手会询问是否记住。以后说「我现在不喝咖啡了」，可以核对原话再说「确认修改」。需要时可在设置关闭「主动建议」。短期信息可以这样说，「记住，我住在东区，有效到本月底」。到期后停止引用，保留原文供你核对。

记忆以明文保存在本机。「允许模型参考」默认开启，关闭后仍可在本机查改。请勿记录密码、验证码或密钥。[查看确认期限、隐私与兼容说明](docs/SETUP.md#记忆库)

## 安装

准备 Windows 11 x64、麦克风、播放设备和已登录的 DSH 桌面版。插件的 [`engines.dsh`](dsh-voice-bridge/package.json) 要求为 `^0.4.0-rc.1`。默认安装还会使用 Python 3.9+ 安装 Edge 备用语音。

### 一键准备 VoiceWake

```powershell
git clone https://github.com/GADCA/dsh-speakdive.git
Set-Location dsh-speakdive
powershell -ExecutionPolicy Bypass -File scripts\setup.ps1
```

脚本会下载唤醒和识别模型（约 260 MB）、安装备用语音依赖并下载预编译程序。已安装 .NET 8 Desktop Runtime 时选择轻量包，未检测到时选择自带运行时的包。正常预编译安装无需 SDK 或 NuGet 还原。

核对 `dist\VoiceWake\voicewake.protocol.json` 中的 `protocol` 为 `2`。[Release](https://github.com/GADCA/dsh-speakdive/releases) 可能晚于源码更新。若缺少配套预编译包，可在已安装 .NET 8 SDK 的电脑上退出旧客户端，再运行 `powershell -ExecutionPolicy Bypass -File scripts\setup.ps1 -FromSource`。

### 启用 DSH 语音桥

1. 打开 DSH 桌面版，让助手用 `plugin_manager` 安装并启用本地 bundle `<仓库绝对路径>\dsh-voice-bridge`。
2. 在插件页确认「语音唤醒桥」已启用，检查 `data\voice-bridge\heartbeat.json` 的 `version` 为 `2`、`duplex` 为 `1`、`instanceId` 非空，`at` 时间戳持续更新。
3. 保持 DSH 运行，启动 `dist\VoiceWake\VoiceWake.exe`。前台聊天可以直接使用已配置的模型。第一次需要模型的后台任务会创建或复用「语音助手」会话。

安装排错见[手动指南](docs/SETUP.md)。[旧版索引](https://gadca.github.io/dsh-speakdive/market/index.json)和[分发说明](docs/PUBLISHING.md)留作历史参考。

如果交给 AI 助手安装，可以直接发送下面这句话。

> 请在 Windows 上安装并验证 https://github.com/GADCA/dsh-speakdive 。先完整阅读仓库里的 `docs/INSTALL_FOR_AGENTS.md`，按步骤执行，并逐项报告验收结果和未完成项。

## 自定义语音助手

从托盘打开「设置」，按 **Ctrl+F** 搜索「唤醒」「停顿」「语速」等选项。数值可以直接输入，也可以用加减按钮微调。在「悬浮窗」里可以预览三档胶囊大小。按 **Ctrl+S** 一次保存多个页面的修改。详见[本机偏好与默认值](docs/SETUP.md#本机偏好与默认值)。

![唤醒与识别设置](docs/images/settings-recognition.png)

## 检查更新

从 1.3.3 起，托盘顶部显示**当前版本**。点击「检查更新」或「设置 → 软件更新」，即可查看可用版本、下载量、检查时间和安装结果。程序默认在启动约 20 秒后检查一次，此后每 12 小时检查。支持在这个页面关闭自动检查。只有点击「更新并重启」才会安装。

![软件更新页面，使用示例数据](docs/images/settings-update.png)

**VoiceWake 1.13.0 配套语音桥 1.9.0。** 「设置 → 软件更新」里的「DSH 语音桥」显示插件实际运行状态。若显示「待重载」，等当前任务结束，在 DSH 插件页重新启用「语音唤醒桥」，或者重启 DSH。看到「已连接 1.9.0」即可使用新功能。已有本地插件时无需重复安装。

1.3.0 至 1.3.2 若点击更新无响应，请在托盘退出后直接双击安装目录内的 `dist\VoiceWake\VoiceWake.exe`，再点「检查更新」。旧版请先关闭设置窗口。

检查时只读取 [GADCA/dsh-speakdive 最新稳定版](https://github.com/GADCA/dsh-speakdive/releases/latest)的 `speakdive-update.json`。发现新版本后，在本机比对 SHA-256。确认安装后才下载有变化的 ZIP 包，校验、自检并重启 VoiceWake。语音桥和 Edge 语音辅助脚本也可按需更新，保留 `cordis.patch.yml` 和个人偏好。

更新后若胶囊显示「仅本机问答」，请先确认 DSH 正在运行。若新版语音桥没有自动加载，在 DSH 中重载「语音唤醒桥」或重启 DSH，并核对心跳。旧版 v2 语音桥仍可处理普通任务，前台聊天不会自动改交给后台。[更新范围、备份与回退](docs/SETUP.md#版本检查与更新)

## 使用

| 想做什么 | 操作 |
|---|---|
| 开始说话 | 说「你好小yi」（读作 nǐ hǎo xiǎo yì），或双击托盘图标直接收音。 |
| 测试语音和模型 | 先说「现在几点了」，再问「请用一句话解释为什么有四季」。前者可由本地路径处理，后者可以验证模型会话。 |
| 继续对话 | 普通回复结束后默认等 5 秒，直接接着说即可。超时回到待唤醒状态。明确告别时，助手会根据上下文判断是否结束。 |
| 任务中途插问 | 再说唤醒词，或双击托盘图标。当前播报会停下，正在执行的任务会继续。要停止任务，请说「取消后台任务」或点托盘里同名选项。 |
| 长时间连续下指令 | 在托盘「更多 → 连续对话」开启。首次唤醒后每轮回复都可直接接话，静默时继续等。说「好的，停止吧」或用托盘关闭。连续对话本身不会启动持续截图。 |

## 配置

右键托盘打开设置。个人偏好写入 `data/settings.local.json`，优先于 [`config/settings.json`](config/settings.json)。保存设置不会改动仓库默认值。

| 设置页 | 常用选项 |
|---|---|
| 对话与输入 | 自动续听、续听等待时间、唤醒提示音、自动复制指令（默认关闭） |
| 边聊边办 | 唤醒后自动进入（默认关闭）、空闲后退出（默认 60 秒）、分句播报（默认开启，需朗读回复）、减少误打断（默认关闭）、使用示例 |
| 悬浮窗 | 胶囊大小、跟随当前窗口、减少动效 |
| 声音与播报 | 聆听时静音、朗读回复、优先本机播报、Edge 备用音色和语速 |
| 唤醒与识别 | 首次等待时间、说话停顿（默认 1100 毫秒）、句末停顿（默认 700 毫秒）、唤醒阈值（重启后生效） |
| 电脑操作 | 窗口直达、快捷口令（最多 3 个） |
| 记忆库 | 个人记忆与有效期、随手记、主动建议、允许模型参考 |
| 软件更新 | 当前版本、检查更新、自动检查、安装结果 |

DSH 语音桥使用 [`cordis.patch.yml`](dsh-voice-bridge/cordis.patch.yml)。默认采用 `standard` 预设，按任务选择思考档位。普通语音关闭实验性的 FastEye 单帧点击。完整参数、数据位置与故障处理见[配置说明](docs/SETUP.md#5-配置)。

## 安全与隐私

- 唤醒和语音转写在本机进行。普通续听、连续对话和边聊边办期间，附近说话声可能被收进下一轮。唤醒词和「确认执行」都不验证说话人身份。
- 边聊边办会将前台问题及部分近期对话发给 DSH 配置的模型。前台聊天与后台任务的上下文分开，交给后台时请说清具体操作和对象。
- 需要模型的指令会发送转写文字。执行电脑操作时，DSH 可能向模型提供方发送截图和工具结果。语音记忆保存在本机，按需检索到的内容可进入模型上下文。
- 朗读优先使用 DSH 的 DeepSeek 语音合成，部分本地回复和备用路径使用 Edge-TTS。启用朗读时，相应服务可能收到待播报文本。可在设置中关闭朗读。
- 默认收音和识别期间会暂时静音 Windows 全部活动播放设备，音乐、通话和通知都可能受影响。使用耳机或开会时，可关闭「聆听时静音」。
- 如需收紧权限，在插件配置中设置 `permissionPreset: workspace-write` 和 `autoApproveCuaAccess: false`，重载后核对实际语音会话权限。不要在无人看管的电脑上保持高权限连续监听。
- `data/` 和 `logs/` 可能含明文转写、回复、个人记忆、语音缓存及操作记录。不要公开这些目录、凭证或未脱敏的日志。

## 文档

- [安装与配置](docs/SETUP.md) · [AI 安装与验收](docs/INSTALL_FOR_AGENTS.md) · [开机自启](docs/AUTOSTART.md) · [DSH 0.4 迁移记录](docs/DSH_0.4_UPGRADE_2026-12-28.md)
- [架构设计](docs/DESIGN-NOTES.md) · [结束对话的判断](docs/CONVERSATION_END.md) · [语音播报文本处理](docs/TTS_CLEANUP.md)
- [历史测试记录](docs/TESTING.md) · [续听实验](docs/FOLLOWUP_TEST.md) · [成本和速度基准](docs/BENCHMARK.md) · [性能拆解](docs/SPEED_TEARDOWN.md)
- [参与贡献](CONTRIBUTING.md) · [仓库指引](AGENTS.md) · [反馈问题](https://github.com/GADCA/dsh-speakdive/issues)

<details>
<summary>历史界面、实验与演示资料</summary>

以下记录对应当时的代码、硬件及测试场景。旧图中的极光球、持续看屏、单帧点击和计时数据仅供追溯。

- 旧版界面 · [聆听](docs/images/overlay-listening.png) · [思考](docs/images/overlay-thinking.png) · [转写](docs/images/overlay-final.png) · [工作球](docs/images/overlay-working.png) · [悬停进度](docs/images/overlay-working-hover.png) · [回复](docs/images/overlay-reply.png) · [滚动回复](docs/images/overlay-reply-scroll.png) · [渲染方案](docs/overlay-aurora-archive.md)
- FastEye 实验 · [10 Hz 基准](docs/SKYDIVE_10HZ_BENCHMARK.md) · [只读原型](docs/FAST_EYE_PROTOTYPE.md) · [旧模式](docs/FAST_EYE_MODE.md) · [失败案例与重做](docs/FAST_EYE_REWORK.md)
- [其他方案调研](docs/ALTERNATIVES.md) · [OpenSky 首测](docs/OPENSKY_TRIAL_2026-12-16.md) · [后续复测](docs/OPENSKY_RETEST_2026-12-22.md)
- v1.2.0 录屏 · [竖版](https://github.com/GADCA/dsh-speakdive/releases/download/v1.2.0/dsh-speakdive_promo_v4_3x4_1080x1440.mp4) · [横版](https://github.com/GADCA/dsh-speakdive/releases/download/v1.2.0/dsh-speakdive_promo_v3_16x9_1080p.mp4) · [封面](https://github.com/GADCA/dsh-speakdive/releases/download/v1.2.0/dsh-speakdive_cover_v4_3x4.png) · [字幕](https://github.com/GADCA/dsh-speakdive/releases/download/v1.2.0/dsh-speakdive_promo_v4_zh.srt) · [文案](https://github.com/GADCA/dsh-speakdive/releases/download/v1.2.0/dsh-speakdive_promo_v4_copy_zh.md) · [核对记录](https://github.com/GADCA/dsh-speakdive/releases/download/v1.2.0/dsh-speakdive_promo_v4_verify_zh.md) · [预览](https://github.com/GADCA/dsh-speakdive/releases/download/v1.2.0/dsh-speakdive_promo_v4_preview.jpg)

</details>

## 协议与链接

本仓库代码按 [MIT](LICENSE) 发布。模型、组件和演示素材各有许可，见[第三方声明](THIRD_PARTY_NOTICES.md)与[名称、画面、音乐、字体及发布自查](docs/RIGHTS_REVIEW.md)。历史演示含真实录屏和 AI 合成旁白，再发布前请核对对应素材的署名、许可和平台要求。

dsh-speakdive 是独立社区项目，与 DeepSeek、OpenAI、腾讯、米哈游、华为等公司无关联、授权合作或背书关系。DeepSeek Harness、Windows、微信、原神、Microsoft Edge 等名称、商标与画面归各自权利人所有，仅用于兼容性演示。
