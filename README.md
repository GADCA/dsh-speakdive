<div align="center">
  <img src="docs/images/logo.svg" width="72" height="72" alt="dsh-speakdive logo" />
  <h1>dsh-speakdive</h1>
  <p><strong>Windows 常驻后台的语音 Computer-Use 助手</strong></p>
  <p>本地唤醒词 · 本地 ASR · DeepSeek Harness CUA · Edge-TTS 语音回复</p>
  <p>
    <a href="https://github.com/GADCA/dsh-speakdive/releases"><img src="https://img.shields.io/github/v/release/GADCA/dsh-speakdive?label=Release&amp;color=2563eb" height="20" alt="Release" /></a>
    <a href="https://github.com/GADCA/dsh-speakdive/actions/workflows/ci.yml"><img src="https://img.shields.io/github/actions/workflow/status/GADCA/dsh-speakdive/ci.yml?label=CI" height="20" alt="CI" /></a>
    <a href="LICENSE"><img src="https://img.shields.io/github/license/GADCA/dsh-speakdive?label=License&amp;color=16a34a" height="20" alt="MIT License" /></a>
    <img src="https://img.shields.io/badge/Platform-Windows%2011%20x64-475569" height="20" alt="Platform: Windows 11 x64" />
    <img src="https://img.shields.io/badge/.NET-8-512BD4" height="20" alt=".NET 8" />
    <img src="https://img.shields.io/badge/Python-3.9%2B-3776AB" height="20" alt="Python 3.9+" />
    <img src="https://img.shields.io/badge/DSH-0.3.0--rc.2-0f172a" height="20" alt="DeepSeek Harness 0.3.0-rc.2" />
    <img src="https://img.shields.io/badge/Model-DeepSeek%20V4.1%20Flash%201214-2563eb" height="20" alt="DeepSeek V4.1 Flash 1214" />
  </p>
  <p>
    <a href="#功能">功能</a> |
    <a href="#界面预览">界面预览</a> |
    <a href="#安装">安装</a> |
    <a href="#使用">使用</a> |
    <a href="#配置">配置</a> |
    <a href="#安全与隐私">安全与隐私</a> |
    <a href="#文档">文档</a> |
    <a href="#协议与链接">协议与链接</a>
  </p>
</div>

<p align="center">
  <img src="docs/images/overlay-listening.png" alt="dsh-speakdive 悬浮窗：正在聆听" width="720" />
</p>

> dsh-speakdive 把本地语音唤醒、本地语音识别、DeepSeek Harness 的 computer use 与 Edge-TTS 语音回复串成一条无需鼠标键盘的 Windows 桌面工作流。
> 说一句「你好小艺」，电脑自己看屏幕、点击、输入，完成后用语音汇报结果。
> 当前为 Windows 11 实机验证的个人原型（2026-12-15），非 DeepSeek 官方项目。

## 功能

- **常驻语音唤醒**：本地 KWS 持续监听「你好小艺」（sherpa-onnx，3M，离线，不消耗模型 token）。
- **本地语音识别**：唤醒后 SenseVoice 离线转写，自适应 VAD 自动判停，胶囊实时显示转写文本。
- **操作任意软件**：通过 DeepSeek Harness 的 computer use 看屏、点击、输入、运行 PowerShell / 文件工具。
- **语音回复**：任务结束后胶囊再次出现，用 Edge-TTS（默认晓晓 `zh-CN-XiaoxiaoNeural`）按句合成并朗读回复。
- **成本控制**：只有唤醒后才调用模型；每条指令先判档（low / high / max），步数或错误达到阈值后自动升档。
- **长期记忆**：只记录用户明确要求记的事实；按指令召回相关条目注入当前消息，不常驻 system prompt。
- **免手动权限**：只为「语音助手」会话开启 `danger-full-access` 与 CUA 应用授权自动同意。
- **麦克风礼让 / 录屏共存**：只对语音输入法「闪电说」自动让路（`yieldOnlyProcesses`）；录屏、会议等应用共用麦克风时继续监听（WASAPI 共享模式）。托盘菜单提供「录屏时也监听（关闭自动让路）」开关；空闲 5 分钟自动卸载 ASR（约 400MB → 130MB）。
- **可配置**：唤醒词与阈值、TTS 音色与语速、思考档位与升档阈值、授权策略均可通过配置调整。

## 界面预览

<table>
  <tr>
    <th width="33%">正在聆听</th>
    <th width="33%">识别 / 思考中</th>
    <th width="33%">已识别</th>
  </tr>
  <tr>
    <td><img src="docs/images/overlay-listening.png" alt="正在聆听" width="100%" /></td>
    <td><img src="docs/images/overlay-thinking.png" alt="识别中 · 思考中" width="100%" /></td>
    <td><img src="docs/images/overlay-final.png" alt="已识别" width="100%" /></td>
  </tr>
  <tr>
    <td>说「你好小艺」后出现，开始收音与本地转写。</td>
    <td>本地识别与模型思考时显示流光。</td>
    <td>识别出的指令；随后交给 DeepSeek Harness 执行。</td>
  </tr>
</table>

## 安装

> 环境要求：Windows 11 x64；.NET 8 SDK；Python 3.9–3.14；DeepSeek Harness 桌面版 0.3.0-rc.2（已登录，具备 CUA 与可看图的模型）；麦克风与扬声器。完整要求见下方「系统要求」。

### 方式一：发给 AI Agent 自动安装（推荐）

将下面这段发给能执行本地命令、能操作桌面的 AI Agent：

> 请安装并验证 https://github.com/GADCA/dsh-speakdive 。先阅读仓库里的 `docs/INSTALL_FOR_AGENTS.md`，按其中的步骤逐步执行并完成验收；需要我操作的地方直接告诉我。

`docs/INSTALL_FOR_AGENTS.md` 包含前置检查、逐步命令、预期输出、验收清单、失败处理；根目录 [`AGENTS.md`](AGENTS.md) 也指向它。详细手动说明见 [docs/SETUP.md](docs/SETUP.md)。

### 方式二：命令行安装

```powershell
git clone https://github.com/GADCA/dsh-speakdive.git
cd dsh-speakdive

# 1) 下载模型（约 260MB）→ 2) 安装 edge-tts → 3) 构建 VoiceWake
powershell -ExecutionPolicy Bypass -File scripts\setup.ps1
```

等价的三个步骤，也可以单独执行：

```powershell
powershell -ExecutionPolicy Bypass -File scripts\download-models.ps1
python -m pip install -r scripts\requirements-tts.txt
powershell -ExecutionPolicy Bypass -File scripts\publish.ps1
```

模型不进入 Git，由脚本从官方源下载：

| 模型 | 大小 | 来源 |
|---|---|---|
| `sherpa-onnx-kws-zipformer-zh-en-3M-2025-12-20` | 31MB | https://github.com/k2-fsa/sherpa-onnx/releases/tag/kws-models |
| SenseVoice-small int8 + `tokens.txt` | 228MB | https://huggingface.co/csukuangfj/sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17 |

然后安装 DSH 插件（一次性）：

1. 打开 DeepSeek Harness 桌面版，保持运行；
2. 对 DSH 的助手说：`用 plugin_manager 把下面这个本地 bundle 安装并启用：<dsh-speakdive 绝对路径>\dsh-voice-bridge`；
3. 确认 `data\voice-bridge\bridge.log` 出现 `voice-wake-bridge ready (inbox=...)`。

或者通过 DSH 插件索引安装：打开「自定义插件索引」→ 发现 → 添加索引源
`https://gadca.github.io/dsh-speakdive/market/index.json` → 搜索 **dsh-speakdive voice bridge** → 安装。
该索引只包含语音桥插件；VoiceWake、模型和 edge-tts 仍需按上文执行 `scripts\setup.ps1`。

### 系统要求

| 项目 | 要求 |
|---|---|
| 操作系统 | Windows 11 x64（实测 26300） |
| 运行时 | [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)（构建）；[Python 3.9–3.14](https://www.python.org/downloads/)（TTS） |
| Agent 宿主 | [DeepSeek Harness](https://deepseek-harness.github.io/deepseek-harness/) 桌面版（实测 0.3.0-rc.2，需 CUA、`cordis` preset、plugin manager） |
| 模型 | 能看图、支持 reasoning effort；实测 DeepSeek V4.1 Flash 1214（`deepseek-v4.1-flash-1214`），已登录账号或配置好 provider |
| 硬件 | 麦克风 + 扬声器；无需 GPU。模型约 260MB，内存峰值约 500MB |

## 使用

1. 启动 DeepSeek Harness 桌面版（可最小化）。
2. 启动 `dist\VoiceWake\VoiceWake.exe`；托盘出现图标即正在监听。
3. 说「你好小艺」→ 胶囊出现 → 说指令（如「打开记事本」）→ 停顿约 0.8 秒自动结束。
4. 第一次发指令时，插件会自动创建会话「语音助手」，执行完成后胶囊再次出现并朗读回复。

日志：`logs\voicewake.*.log`（VoiceWake）与 `data\voice-bridge\bridge.log`（插件）。
手动控制：写 `data\voice-bridge\control.json`，`{"action":"cancel"}` 取消当前 turn，
`{"action":"new-session"}` 下次指令新建会话。详见 [docs/SETUP.md](docs/SETUP.md#5-配置)。

## 配置

主要配置在 [config/settings.json](config/settings.json)：

| 键 | 默认 | 说明 |
|---|---|---|
| `wakeWord` / `keywordsFile` | `你好小艺` / `config/keywords.txt` | 唤醒词及拼音 token 表 |
| `kws.threshold` / `kws.score` | `0.25` / `1.0` | 越低越容易唤醒，误触也越多 |
| `vad.silenceMs` | `800` | 静音判停时长 |
| `yieldToOtherMicApps` | `true` | 自动让路总开关；`false` = 与所有应用共用麦克风 |
| `yieldOnlyProcesses` | `["shandianshuo"]` | 只对这些进程名让路（空数组 = 所有应用）；录屏软件不在名单内，默认与 VoiceWake 共存 |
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

模块与目录：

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
- 长任务整体仍是「截图→模型→动作」的秒级循环，不是实时视频流方案。
- 仅支持 Windows 11；UAC 安全桌面、DRM 受保护窗口可能无法操作。
- 这是原型：没有安装器与 GUI 配置页；单机实测，未做多机兼容性测试。
- Edge-TTS 使用的是 Edge Read Aloud 的非官方通道，已锁定含 v2 token 修复的 commit 并带重试；上游如有变更可能需要更新。

更多数据与复现步骤见 [docs/TESTING.md](docs/TESTING.md)。Roadmap 和贡献方式见 [CONTRIBUTING.md](CONTRIBUTING.md)。

## 文档

- [docs/SETUP.md](docs/SETUP.md) — 手动安装、配置、排错
- [docs/INSTALL_FOR_AGENTS.md](docs/INSTALL_FOR_AGENTS.md) — 给 AI Agent 的安装与验收手册
- [docs/DESIGN-NOTES.md](docs/DESIGN-NOTES.md) — 架构决策与踩坑记录
- [docs/TESTING.md](docs/TESTING.md) — 实机验证数据
- [docs/PUBLISHING.md](docs/PUBLISHING.md) — DSH 插件索引与官方市场现状
- [CONTRIBUTING.md](CONTRIBUTING.md) — 参与贡献
- [AGENTS.md](AGENTS.md) — 给 AI 的仓库入口说明

## 协议与链接

- 本仓库代码：[MIT](LICENSE)
- 第三方组件与模型来源：[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)（sherpa-onnx Apache-2.0、SenseVoice MIT、NAudio MIT、edge-tts LGPL-3.0-only AND MIT、.NET 8 MIT）
- 问题反馈：[Issues](https://github.com/GADCA/dsh-speakdive/issues) · 贡献：[CONTRIBUTING.md](CONTRIBUTING.md)
- DSH 官方插件市场现状：目前**没有**第三方可投稿的中央市场（2026-12-15 查证，官方 2026-11 宣布将建设）；本仓库使用自定义插件索引分发，见 [docs/PUBLISHING.md](docs/PUBLISHING.md)
- 非 DeepSeek 官方项目；DeepSeek、DeepSeek Harness、Microsoft Edge 等名称归各自所有者。
