# DeepSpeak

**Windows 上常驻后台的语音 Computer-Use 助手：说一句「你好小艺」，电脑自己看屏幕、点鼠标、敲键盘，干完活再开口告诉你结果。**

<p align="center">
  <img src="docs/images/overlay-listening.png" alt="DeepSpeak 悬浮窗 - 正在聆听" width="720">
</p>

> 用 **DeepSeek V4.1 Flash 1214** 的 computer use 能力 + 本地常驻唤醒（sherpa-onnx KWS）+
> 本地 SenseVoice 语音识别 + DSH 插件 + Edge-TTS 晓晓语音回复。
> **全流程不用鼠标键盘。**
>
> 当前是能在 Windows 11 上跑通的个人原型（2026-12-15 实机验证），不是商业产品。
> 非 DeepSeek 官方项目。

## 为什么做它

2026 年末，「能操作电脑的 AI」不少，但能把下面三件事同时做到的并不多：

| 方案 | 常驻语音唤醒（免按键） | 任意软件 computer use | 备注 |
|---|---|---|---|
| OpenAI Skydive | ❌ 要按快捷键才会「开始听」 | ✅ | macOS only；实时音视频流很耗 token |
| Hey Copilot / Siri / 小艺 / 小爱 | ✅ | ⚠️ 多局限自家生态或动作 | 系统助手，不是通用桌面 agent |
| 豆包工作 / AutoGLM / UI-TARS 等 | ❌ 先点开或按热键 | ✅ | 需要点一下，有些要订阅 |
| **DeepSpeak** | ✅ 本地 KWS 常驻听 | ✅ 通过 DeepSeek 的 CUA | 开源、可改；**只在唤醒后才花 token** |

DeepSpeak 把现成的开源件和 DeepSeek 的 computer use 接在一起：

- **本地唤醒**（sherpa-onnx KWS，3M 参数，离线）——常驻监听不花一毛 token；
- **本地 ASR**（SenseVoice-small，离线，int8）——唤醒后才开始转写；
- **DeepSeek Harness（DSH）agent**——用 `cua_run_code` 等工具看屏、点击、输入、跑命令；
- **自适应思考档位**——每条指令先用一次轻量 LLM 判 `low / high / max`，执行中卡住或报错就自动升档；
- **长期记忆「小本本」**——只记用户明确要求记的事实，按需召回（不常驻上下文）；
- **语音回复**——干完活后胶囊再次出现，Edge-TTS 晓晓按句合成并朗读，播放时冻结 KWS 防自唤醒。

## 它是怎么跑的

```
🎙 麦克风 (WASAPI 共享模式 48 kHz)
   │  常驻监听：本地 KWS 「你好小艺」——离线、0 token
   ▼
[VoiceWake.exe]  托盘常驻 + 底部极光胶囊
   │  VAD 判停 → SenseVoice 本地转写（partial + final）
   │  写 data/inbox/cmd-*.json
   ▼
DSH 插件 @local/voice-wake-bridge
   │  轻量 classifier：low / high / max（+ 召回长期记忆）
   ▼
固定的 DSH 会话「语音助手」 → DeepSeek V4.1 Flash 1214
   │  computer use：截图 → 点击 / 输入 / PowerShell
   ▼
turn/end → reply.json → 胶囊再现 + Edge-TTS 晓晓 → 语音播报
```

更细的设计记录见 [docs/DESIGN-NOTES.md](docs/DESIGN-NOTES.md)；验证记录见 [docs/TESTING.md](docs/TESTING.md)。

<p align="center">
  <img src="docs/images/overlay-thinking.png" alt="正在识别 · 思考中" width="360">
  <img src="docs/images/overlay-final.png" alt="已识别" width="360">
</p>

## 特性

- ✅ **常驻唤醒，完全免手**：WASAPI 共享模式监听，说「你好小艺」→ 悬浮窗 → 说完 0.8 秒静音自动判停。
- ✅ **本地离线唤醒 + 转写**：唤醒词和语音识别均在本机（sherpa-onnx），不把录音传到云端。
- ✅ **语音操作任意软件**：通过 DeepSeek Harness 的 CUA（screenshot → click / type / key / PowerShell），所见即可点。
- ✅ **成本控制**：常驻唤醒 0 token；只有唤醒后的指令才进模型；按任务复杂度自动选 `low / high / max`。
- ✅ **语音回复**：干完活后胶囊再出现并朗读（Edge-TTS 晓晓，按句合成，边播边合成下一句）。
- ✅ **长期记忆**：`data/voice-bridge/memory/MEMORY.md`；只在用户明确说「记住 / 记一下」时才写，按需召回。
- ✅ **自动授权**：只为「语音助手」会话自动切 `danger-full-access`，自动同意 CUA 的应用访问卡（可关）。
- ✅ **麦克风礼让**：检测到别的应用（如语音输入法）在录音时自动暂停，几秒内恢复。
- ✅ **空闲省内存**：ASR 闲置 5 分钟自动卸载（~400MB → ~129MB），下次唤醒再懒加载。
- ✅ **可扩展**：一条 YAML 配置改唤醒词、音色、档位阈值；模型/ASR/TTS 都能替换。

## 仓库结构

```
DeepSpeak/
├─ src/VoiceWake/             C# .NET 8 WinForms 应用（唤醒、ASR、悬浮窗、TTS 播放）
├─ dsh-voice-bridge/          DeepSeek Harness Host 插件（语音桥，纯 JS，无第三方依赖）
├─ scripts/
│  ├─ setup.ps1               一键：下载模型 + 装 edge-tts + 构建
│  ├─ download-models.ps1     从官方源下载两个本地模型（~260 MB）
│  ├─ requirements-tts.txt    edge-tts 固定版本（含 403 v2-token 修复）
│  ├─ publish.ps1             dotnet publish → dist\VoiceWake\
│  └─ edge_tts_helper.py      被 VoiceWake 调用的合成脚本
├─ config/
│  ├─ settings.json           全部可调参数
│  └─ keywords.txt            唤醒词拼音 token 表（「你好小艺」）
├─ docs/
│  ├─ SETUP.md                详细安装、配置、排错
│  ├─ DESIGN-NOTES.md         各模块设计记录 / 踩坑
│  ├─ TESTING.md              实机验证记录
│  ├─ PUBLISHING.md           如何发布到 DSH 插件索引
│  └─ images/                 悬浮窗截图
├─ docs\market\               插件市场索引（发布时由脚本生成 index.json）
└─ LICENSE                    MIT
```

## 快速开始

**前置**：Windows 11 x64、[.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)、
Python 3.9–3.14、[DeepSeek Harness](https://deepseek-harness.github.io/deepseek-harness/) 桌面版
（实测 0.3.0-rc.2，含 CUA / `cordis` preset / plugin manager）；能看图片的 DeepSeek 模型
（实测 `deepseek-v4.1-flash-1214`，走你已登录的 DeepSeek 账号或模型提供方）。

```powershell
git clone https://github.com/<your-name>/DeepSpeak.git
cd DeepSpeak

# 一键：下载模型 → 装 edge-tts → 构建 VoiceWake
powershell -ExecutionPolicy Bypass -File scripts\setup.ps1
```

`setup.ps1` 做三件事（也可单独跑对应脚本）：

1. **下载模型**到 `models/`（**不进 Git**，约 260MB）：
   - `sherpa-onnx-kws-zipformer-zh-en-3M-2025-12-20`（31MB，[官方 release](https://github.com/k2-fsa/sherpa-onnx/releases/tag/kws-models)）
   - `SenseVoice-small int8` + tokens（228MB，[Hugging Face](https://huggingface.co/csukuangfj/sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17)）
2. **安装 edge-tts**（从固定 commit 装，PyPI 7.4.2 有 403 问题，见下）
3. **构建** `dist\VoiceWake\VoiceWake.exe`

**然后安装 DSH 插件**（一次性）：把 `dsh-voice-bridge/` 安装进 DeepSeek Harness 并启用
（DSH 里对助手说「用 plugin_manager 安装本地 bundle：`<绝对路径>\dsh-voice-bridge`」即可）。
详细步骤、配置和排错见 **[docs/SETUP.md](docs/SETUP.md)**。

```powershell
# 启动（DeepSeek Harness 桌面版需开着；可最小化）
F:\...\DeepSpeak\dist\VoiceWake\VoiceWake.exe

# 试试说：
#   你好小艺，打开记事本
#   你好小艺，把浏览器打开，搜一下今天的天气
```

之后：胶囊提示「已识别」→ DeepSeek Harness 的「语音助手」会话自动看屏操作 → 干完胶囊再现并 **用晓晓的声音** 告诉你结果。

## 配置速查

`config/settings.json`：

| 键 | 默认 | 说明 |
|---|---|---|
| `wakeWord` | `你好小艺` | 唤醒词显示值；实际匹配用 `keywordsFile` 的拼音 token |
| `kws.threshold` / `kws.score` | `0.25` / `1.0` | 越低越容易唤醒（误触也↑） |
| `asr.model` / `asr.tokens` | SenseVoice | 本地 ASR 模型路径（相对仓库根） |
| `vad.silenceMs` | `800` | 说完后静音多久判停 |
| `yieldToOtherMicApps` | `true` | 别的应用在录音时自动让路 |
| `overlayMs` | `6000` | 「已识别」胶囊停留时长 |
| `asrIdleMinutes` | `5` | ASR 空闲多久卸载（0=不卸载） |
| `ttsEnabled` | `true` | 是否朗读助手回复；关掉则只显示文字 |
| `ttsVoice` | `zh-CN-XiaoxiaoNeural` | Edge-TTS 音色（晓晓） |
| `ttsRate` | `+0%` | 语速 |
| `ttsPython` | `""` | 空 = 自动找 PATH 的 python / Python313 / DSH python |

`dsh-voice-bridge/cordis.patch.yml` 的 `config` 还可以调：
`effortRouter`、`reasoningEffort`（兜底 low）、`escalateAfterErrors`（2）、`escalateAfterSteps`（8）、
`autoApproveCuaAccess`、`permissionPreset`（默认 `danger-full-access`）等。

## 安全与隐私（请先读）

- **「语音助手」会话被设为 `danger-full-access` + 免审批**，还会自动同意 CUA 的「Allow for this session」。
  这是为了做到「全程不碰鼠标键盘」。它能做的事 ≈ 你本人能做的事。不想这样：
  把 `cordis.patch.yml` 里的 `permissionPreset` 改回 `workspace-write`、`autoApproveCuaAccess` 设 `false`。
- **本地**：麦克风音频只在本机做 KWS/ASR；唤醒词检测离线。
- **云端**：唤醒后，转写文本（以及 CUA 截图）会发给 DeepSeek 模型；开 TTS 时回复文本会发给
  Microsoft Edge Read Aloud 服务。**模型和 TTS 都需要联网**；不想用 TTS 就把 `ttsEnabled` 设 `false`。
- **记忆与日志**：`data/` 下的 `voice-bridge/memory/MEMORY.md`、`bridge.log`、TTS 缓存、转写历史都是明文。
  `data/`、`logs/` 已在 `.gitignore` 中，**不要提交**。
- 请不要把 API Key、`.env`、个人记忆文件提交到 Git。

## 实测记录（2026-12-15，Windows 11 / i7-13700KF / 32GB / RTX 4070 Ti）

- KWS：TTS 合成正样本 **7/7** 命中、负样本 **0/8** 误报（干净音频基线；真人口音/噪音需继续调阈值）。
- 简单指令首字延迟：判档 0.28–0.38s + 模型 low 档 0.67–0.91s；CUA 开窗口等 ~5.7s。
- 长任务真实用例：**33 步 / 102s**，中途自动 `low→high→max`（步数/错误升档生效）。
- ASR 空闲卸载：Working Set **396→129MB**；重载约 0.84s。
- TTS：一句「加油，你一定能行！」从 reply 到播完约 **5.7s**（含合成与播放）。
- 记忆：写入 3 条事实 3.5s；按需召回 715ms；无「记住」表达的写入被硬闸拦下。

完整数据与过程见 [docs/TESTING.md](docs/TESTING.md)。

## 已知限制 / 下一步

- **只是原型**：单机跑通，没打包安装器；配置里写的是相对仓库根 + 自动推导，跨目录/拷贝安装需按 SETUP 改路径。
- **实时性一般**：不是 Skydive 那种流式视频驱动；「截图→模型→动作」的 loop 秒级响应，长任务更慢。
- **UI 自动化边界**：UAC 安全桌面、DRM/受保护窗口、部分游戏/自绘界面可能点不到。
- **KWS**：阈值需按你的麦克风/环境重调；目前中英混合唤醒词「你好小艺」。
- **Windows only**；Linux/macOS 需要移植唤醒/悬浮窗层。
- **Edge-TTS 非官方接口**：依赖微软 Edge Read Aloud，未来可能变更；已锁含 v2 token 的 commit 并带重试。
- 想要的方向：多语言唤醒词、配置 UI、pytest/CI、用无障碍树辅助截图、声音打断（barge-in）、
  Linux/macOS 移植、其它模型（Qwen/Claude 等）适配。

## 发布 / 社区

- DSH 目前**没有**第三方可投稿的官方中央插件市场（截至 2026-12-15 查证，官方 2026-11 宣布「将建设官方插件市场」）。
  现成的分发路径：DSH 的**自定义插件索引（发现 → 添加索引源）**。我们已准备索引模板与生成脚本，见
  [docs/PUBLISHING.md](docs/PUBLISHING.md)。
- 仓库建议加 GitHub topics：`dsh-plugin`、`deepseek-harness`、`voice-assistant`、`computer-use`。
- 欢迎 PR：见 [CONTRIBUTING.md](CONTRIBUTING.md)。

## 许可证 / 致谢

- 本项目代码：[MIT](LICENSE)
- 第三方组件与模型：[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)（sherpa-onnx Apache-2.0、SenseVoice MIT、
  NAudio MIT、edge-tts LGPL-3.0-only AND MIT、.NET 8 MIT）
- 感谢 [k2-fsa/sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx)、[SenseVoice](https://github.com/FunAudioLLM/SenseVoice)、
  [NAudio](https://github.com/naudio/NAudio)、[edge-tts](https://github.com/rany2/edge-tts)、DeepSeek Harness 与 DeepSeek V4.1 Flash 1214。
- **非官方项目**：DeepSpeak 与 DeepSeek 官方无关，未获其背书。
