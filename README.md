# DeepSpeak

Windows 上常驻后台的语音 Computer-Use 助手。说一句「你好小艺」，电脑自己看屏幕、点击、输入，完成后用语音汇报结果；全程不需要鼠标和键盘。

<img src="docs/images/overlay-listening.png" alt="DeepSpeak overlay - listening" width="720">

**状态**：可在 Windows 11 上跑通的个人原型（2026-12-15 实机验证），不是商业产品。DeepSpeak 是社区项目，与 DeepSeek 官方无关。

## 它能做什么

- **常驻语音唤醒**：本地 KWS 持续监听「你好小艺」（sherpa-onnx，离线，不消耗模型 token）。
- **本地语音识别**：唤醒后用 SenseVoice 离线转写，VAD 自动判停，胶囊实时显示文字。
- **操作任意软件**：通过 DeepSeek Harness 的 computer use 看屏、点击、输入、运行命令。
- **语音回复**：任务结束后胶囊再次出现，用 Edge-TTS（默认晓晓）按句合成并朗读最终回复。
- **成本控制**：只有唤醒后才调用模型；每条指令先判档（low / high / max），步数或错误超阈值自动升档。
- **长期记忆**：只记录用户明确要求记的事实，按指令召回；不常驻 system prompt。
- **全程免手动**：只为「语音助手」会话开启 `danger-full-access`，并自动同意 CUA 应用授权卡。
- **麦克风礼让**：其它应用在录音时自动暂停监听，结束后恢复。
- **空闲省内存**：ASR 闲置 5 分钟卸载（约 400MB → 130MB），下次唤醒自动重载。
- **可配置**：唤醒词、KWS 阈值、TTS 音色、思考档位阈值都可以在配置里改。

## 系统要求

| 项目 | 要求 |
|---|---|
| 操作系统 | Windows 11 x64（实测 26300） |
| 运行时 | [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)（构建）；[Python 3.9–3.14](https://www.python.org/downloads/)（TTS） |
| Agent 宿主 | [DeepSeek Harness](https://deepseek-harness.github.io/deepseek-harness/) 桌面版（实测 0.3.0-rc.2，需 CUA、`cordis` preset、plugin manager） |
| 模型 | 能看图、支持 reasoning effort；实测 DeepSeek V4.1 Flash 1214（`deepseek-v4.1-flash-1214`），已登录账号或配置好 provider |
| 硬件 | 麦克风 + 扬声器；无需 GPU。模型约 260MB，内存峰值约 500MB |

## 用 AI 安装（推荐）

如果这台 Windows 电脑上有能执行命令、能操作桌面的 AI agent，把下面这句话发给它：

> 请安装并验证 https://github.com/GADCA/DeepSpeak 。先阅读仓库里的 `docs/INSTALL_FOR_AGENTS.md`，按其中的步骤逐步执行并完成验收；需要我操作的地方直接告诉我。

`docs/INSTALL_FOR_AGENTS.md` 包含前置检查、命令、预期输出、验收标准和失败处理。根目录 [`AGENTS.md`](AGENTS.md) 也指向它。

## 手动安装

```powershell
git clone https://github.com/GADCA/DeepSpeak.git
cd DeepSpeak

# 1) 下载模型（约 260MB）→ 2) 安装 edge-tts → 3) 构建 VoiceWake
powershell -ExecutionPolicy Bypass -File scripts\setup.ps1
```

`setup.ps1` 等价于下面三条命令，也可以单独执行：

```powershell
powershell -ExecutionPolicy Bypass -File scripts\download-models.ps1
python -m pip install -r scripts\requirements-tts.txt
powershell -ExecutionPolicy Bypass -File scripts\publish.ps1
```

模型不会进入 Git，脚本从官方源下载：

| 模型 | 大小 | 来源 |
|---|---|---|
| `sherpa-onnx-kws-zipformer-zh-en-3M-2025-12-20` | 31MB | https://github.com/k2-fsa/sherpa-onnx/releases/tag/kws-models |
| SenseVoice-small int8 + `tokens.txt` | 228MB | https://huggingface.co/csukuangfj/sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17 |

然后安装 DSH 插件（一次性）：

1. 打开 DeepSeek Harness 桌面版，保持运行。
2. 对 DSH 的助手说：`用 plugin_manager 把下面这个本地 bundle 安装并启用：<DeepSpeak 绝对路径>\dsh-voice-bridge`
   （等价：`plugin_manager install_bundle` → `plugin_manager set_plugin`，目标 `include:voice-wake-bridge`）。
3. 确认 `data\voice-bridge\bridge.log` 出现 `voice-wake-bridge ready (inbox=...)`。

详细步骤、配置项和排错见 [docs/SETUP.md](docs/SETUP.md)。

## 首次使用

1. 启动 DeepSeek Harness 桌面版（可最小化）。
2. 启动 `dist\VoiceWake\VoiceWake.exe`。托盘出现图标 = 正在监听。
3. 说：「你好小艺」→ 胶囊出现 → 说指令（如「打开记事本」）→ 停顿约 0.8 秒自动结束。
4. 「语音助手」会话自动创建并执行；完成后胶囊再次出现，朗读回复。

第一次发指令时，插件会自动创建会话「语音助手」，并将其设为免审批全访问。日志位置：
`logs\voicewake.*.log`、`data\voice-bridge\bridge.log`。手动控制（取消 turn / 新建会话）见 [docs/SETUP.md](docs/SETUP.md#5-配置)。

## 配置

主要配置在 [config/settings.json](config/settings.json)：

| 键 | 默认 | 说明 |
|---|---|---|
| `wakeWord` / `keywordsFile` | `你好小艺` / `config/keywords.txt` | 唤醒词及拼音 token 表 |
| `kws.threshold` / `kws.score` | `0.25` / `1.0` | 越低越容易唤醒，误触也越多 |
| `vad.silenceMs` | `800` | 静音判停时长 |
| `yieldToOtherMicApps` | `true` | 其它应用录音时让路 |
| `asrIdleMinutes` | `5` | ASR 空闲卸载时间（0 = 不卸载） |
| `ttsEnabled` / `ttsVoice` / `ttsRate` | `true` / `zh-CN-XiaoxiaoNeural` / `+0%` | 回复朗读开关、音色、语速 |
| `ttsPython` | `""` | 指定 python.exe 路径；空 = 自动查找 |

DSH 插件配置在 [dsh-voice-bridge/cordis.patch.yml](dsh-voice-bridge/cordis.patch.yml)：`inboxDir`、`stateDir`、`workspacePath`（默认按插件位置自动推导）、`permissionPreset`、`autoApproveCuaAccess`、`effortRouter`、`escalateAfterErrors`、`escalateAfterSteps` 等。完整字段见 [docs/SETUP.md](docs/SETUP.md#5-配置)。

## 工作原理

```
麦克风 (WASAPI 共享模式 48kHz)
  -> 本地 KWS：「你好小艺」（离线，0 token）
  -> VoiceWake：VAD 判停 + SenseVoice 本地转写 -> data/inbox/cmd-*.json
  -> DSH 插件：轻量 LLM 判档 + 记忆召回 -> 固定会话「语音助手」
  -> DeepSeek V4.1 Flash 1214 + CUA：截图、点击、输入、PowerShell
  -> turn/end -> reply.json -> 胶囊再现 + Edge-TTS 晓晓朗读
```

模块与文件：

- `src/VoiceWake/`：.NET 8 WinForms 程序（唤醒、ASR、悬浮窗、TTS 播放）
- `dsh-voice-bridge/`：DSH Host 插件，纯 Node ESM，无第三方依赖
- `scripts/`：模型下载、构建、TTS 辅助、插件索引生成
- `docs/DESIGN-NOTES.md`：设计与踩坑记录；`docs/TESTING.md`：实机验证记录

## 安全与隐私

- 默认配置下，「语音助手」会话是 **`danger-full-access` + 免审批**，并自动同意 CUA 的
  「Allow for this session」。它能做的约等于你本人能做的。要收紧：把 `permissionPreset` 改为
  `workspace-write`，把 `autoApproveCuaAccess` 设为 `false`。
- 唤醒词检测与 ASR 在本机离线完成。唤醒后的转写文本和 CUA 截图会发送给你配置的模型提供方；
  TTS 开启时，回复文本会发送给 Microsoft Edge Read Aloud 服务。不需要可设 `ttsEnabled: false`。
- `data/` 与 `logs/` 包含转写、记忆、日志和缓存，均为明文且已被 `.gitignore` 排除，不要提交。
- 不要在仓库中提交 API Key、`.env`、个人记忆或日志。

## 实测与已知限制

- 唤醒词：TTS 正样本 7/7 命中，负样本 0/8 误报（干净音频基线）。
- 简单指令：判档约 0.3s + 模型约 0.7–0.9s；打开窗口类 CUA 操作约 5.7s；长任务实测 33 步 / 102s，过程中自动升档。
- TTS 一条 1.3 秒的回复，从回复生成到播完约 5.7s（含合成与播放）。
- 长任务整体仍是「截图→模型→动作」的秒级循环，不是 Skydive 那类实时视频流方案。
- 仅支持 Windows 11；UAC 安全桌面、DRM 受保护窗口可能无法操作。
- 这是原型：没有安装器与 GUI 配置页；单机实测，未做多机兼容性测试。
- Edge-TTS 使用的是 Edge Read Aloud 的非官方通道，已锁定含 v2 token 修复的 commit 并带重试；
  上游如有变更可能需要更新。

更多数据与复现步骤见 [docs/TESTING.md](docs/TESTING.md)。Roadmap 和贡献方式见 [CONTRIBUTING.md](CONTRIBUTING.md)。

## 发布

- DSH 官方目前没有第三方可投稿的中央插件市场（2026-12-15 查证）；本仓库准备了自定义插件索引，
  可通过 GitHub Pages 让用户在 DSH 的「发现 → 添加索引源」中搜索并点击安装。见 [docs/PUBLISHING.md](docs/PUBLISHING.md)。
- 本仓库的插件索引已发布：
  `https://gadca.github.io/DeepSpeak/market/index.json`。
  在 DSH 打开「自定义插件索引」→ 发现 → 添加索引源 → 搜索 **DeepSpeak voice bridge** → 安装。
  索引只包含语音桥插件；VoiceWake、模型和 edge-tts 仍需按上文运行 `scripts/setup.ps1`。
- 仓库 topics：`dsh-plugin`、`deepseek-harness`、`voice-assistant`、`computer-use`、`windows`。

## 许可

- 本仓库代码：[MIT](LICENSE)
- 第三方组件与模型来源：[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)
- 非 DeepSeek 官方项目；DeepSeek、DeepSeek Harness、Microsoft Edge 等名称归各自所有者。
