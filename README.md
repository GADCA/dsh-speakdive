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
    <a href="#安装">安装</a> ·
    <a href="#检查更新">检查更新</a> ·
    <a href="#使用">使用</a> ·
    <a href="#配置">配置</a> ·
    <a href="#安全与隐私">安全与隐私</a> ·
    <a href="#文档">文档</a>
  </p>
</div>

**说「你好小yi，打开记事本」，等助手回应后，直接接着说「在里面写一份周末采购清单」。**

dsh-speakdive 是一个 Windows 桌面语音助手。VoiceWake 在本机唤醒、识别语音并显示进度。语音桥可以直接启动常用应用、回答日期时间，复杂操作则交给 [DeepSeek Harness](https://deepseek-harness.github.io/deepseek-harness/)（DSH）执行。它可以查看屏幕、点击、输入和使用文件工具，完成后显示并朗读结果。

> **先了解权限。** 默认语音会话采用 `danger-full-access`，并自动同意该会话的电脑操作授权。旁人或扬声器也可能触发指令。使用前请阅读[安全与隐私](#安全与隐私)，离开电脑时暂停监听或退出。

## 界面预览

| 收音 | 执行 | 回复 |
|:---:|:---:|:---:|
| ![实时音量与转写](docs/images/capsule-listen.png) | ![当前动作与步骤](docs/images/capsule-work.png) | ![回复摘要与全文入口](docs/images/capsule-reply.png) |
| 看波形确认麦克风收到声音 | 看当前在做什么，随时停止 | 点正文查看完整回复 |

收音时，波形实时显示麦克风电平，一道蓝白反光沿胶囊内侧缓慢滑过，随说话声轻轻亮起。执行任务时小球转得稍快，回复时放缓。悬浮窗默认跟随当前窗口所在的显示器，可以在托盘设置里开启「减少动效」或固定到主屏。

在「设置 → 悬浮窗」选择小巧（82%）、标准（90%）或宽松（100%）。右键托盘图标，选择「更多 → 预览悬浮窗」即可用示例音量查看三个阶段。也可以在仓库根目录用 PowerShell 运行 `& .\dist\VoiceWake\VoiceWake.exe --preview`，单独预览时不会开启麦克风。详见[版本说明与验证记录](docs/TESTING.md)。

> **本页对应文件协议 v2，客户端与语音桥需要配套更新。** [自定义索引](docs/market/index.json) 固定在旧提交 `3ba917d`，要求 DSH `^0.3.0-rc.2`。请勿将该索引中的旧插件或不带 v2 标记的旧预编译包与当前源码混用。使用同一份仓库里的本地插件，按[安装说明](docs/SETUP.md#2-安装-voicewake)核验两端版本。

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
2. 在插件页确认「语音唤醒桥」已启用，检查 `data\voice-bridge\heartbeat.json` 的 `version` 为 `2`，`instanceId` 非空，`at` 时间戳持续更新。
3. 保持 DSH 运行，启动 `dist\VoiceWake\VoiceWake.exe`。第一次需要模型的指令会创建或复用「语音助手」会话。

安装排错见[手动指南](docs/SETUP.md)。[旧版索引](https://gadca.github.io/dsh-speakdive/market/index.json)和[分发说明](docs/PUBLISHING.md)留作历史参考。

如果交给 AI 助手安装，可以直接发送下面这句话。

> 请在 Windows 上安装并验证 https://github.com/GADCA/dsh-speakdive 。先完整阅读仓库里的 `docs/INSTALL_FOR_AGENTS.md`，按步骤执行，并逐项报告验收结果和未完成项。

## 自定义语音助手

从托盘打开「设置」，按 **Ctrl+F** 搜索「唤醒」「停顿」「语速」等选项。数值可以直接输入，也可以用加减按钮微调。在「悬浮窗」里可以预览三档胶囊大小。按 **Ctrl+S** 一次保存多个页面的修改。详见[本机偏好与默认值](docs/SETUP.md#本机偏好与默认值)。

![唤醒与识别设置](docs/images/settings-recognition.png)

## 检查更新

从 1.3.3 起，托盘顶部显示**当前版本**。点击「检查更新」或「设置 → 软件更新」，即可查看可用版本、下载量、检查时间和安装结果。程序默认在启动约 20 秒后检查一次，此后每 12 小时检查。支持在这个页面关闭自动检查。只有点击「更新并重启」才会安装。

![软件更新页面，使用示例数据](docs/images/settings-update.png)

1.3.0 至 1.3.2 若点击更新无响应，请在托盘退出后直接双击安装目录内的 `dist\VoiceWake\VoiceWake.exe`，再点「检查更新」。旧版请先关闭设置窗口。

检查时只读取 [GADCA/dsh-speakdive 最新稳定版](https://github.com/GADCA/dsh-speakdive/releases/latest)的 `speakdive-update.json`。发现新版本后，在本机比对 SHA-256。确认安装后才下载有变化的 ZIP 包，校验、自检并重启 VoiceWake。语音桥和 Edge 语音辅助脚本也可按需更新，保留 `cordis.patch.yml` 和个人偏好。

如果语音桥没有自动加载新版，请在 DSH 中重载「语音唤醒桥」或重启 DSH。[更新范围、备份与回退](docs/SETUP.md#版本检查与更新)

## 使用

| 想做什么 | 操作 |
|---|---|
| 开始说话 | 说「你好小yi」（读作 nǐ hǎo xiǎo yì），或双击托盘图标直接收音。 |
| 测试语音和模型 | 先说「现在几点了」，再问「请用一句话解释为什么有四季」。前者可由本地路径处理，后者可以验证模型会话。 |
| 继续对话 | 普通回复结束后默认等 5 秒，直接接着说即可。超时回到待唤醒状态。明确告别时，助手会根据上下文判断是否结束。 |
| 打断或改口 | 执行或播报时再说一次唤醒词，然后给出新的指令。也可以点悬浮窗的停止按钮。取消无法撤销已完成的动作。 |
| 长时间连续下指令 | 在托盘打开连续对话，首次唤醒后每轮回复都可直接接话，静默时继续等。说「好的，停止吧」或用托盘关闭。连续对话本身不会启动持续截图。 |

## 配置

右键托盘打开设置。个人偏好写入 `data/settings.local.json`，优先于 [`config/settings.json`](config/settings.json)。保存设置不会改动仓库默认值。

| 设置页 | 常用选项 |
|---|---|
| 对话与显示 | 自动续听、续听等待时间、跟随当前窗口、减少动效、自动复制指令（默认关闭） |
| 声音与播报 | 提示音、聆听时静音、朗读回复、Edge 备用音色和语速 |
| 唤醒与识别 | 首次等待时间、说话停顿（默认 1100 毫秒）、句末停顿（默认 700 毫秒）、唤醒阈值（重启后生效） |

DSH 语音桥使用 [`cordis.patch.yml`](dsh-voice-bridge/cordis.patch.yml)。默认采用 `standard` 预设，按任务选择思考档位。普通语音关闭实验性的 FastEye 单帧点击。完整参数、数据位置与故障处理见[配置说明](docs/SETUP.md#5-配置)。

## 安全与隐私

- 唤醒和语音转写在本机进行。普通续听窗口及连续对话期间，附近说话声可能直接成为下一条指令。唤醒词不验证说话人身份。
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
