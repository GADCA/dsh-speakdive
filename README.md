<div align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/brand-hero-dark.png" />
    <source media="(prefers-color-scheme: light)" srcset="docs/images/brand-hero-light.png" />
    <img src="docs/images/brand-hero-light.png" width="900" alt="dsh-speakdive — 说一句话，电脑自己干活。Windows 常驻语音 Computer-Use 助手" />
  </picture>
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
> 说一句「你好小yi」，电脑自己看屏幕、点击、输入，完成后用语音汇报结果。
> 当前为 Windows 11 实机验证的独立社区开源原型（MIT，2026-12-16），非 DeepSeek 官方项目。
> 唤醒词文本写作「你好小yi」（口语读音仍为 xiǎo yì）；本项目是独立的社区项目，与华为及其他厂商无关，也不暗示任何认可或授权。
> 本项目与 DeepSeek、OpenAI、腾讯、米哈游、华为均无关联或授权关系；演示中的第三方名称/画面仅作兼容性演示。名称、素材与发布自查见 [docs/RIGHTS_REVIEW.md](docs/RIGHTS_REVIEW.md)。

## 宣传片 · 小红书 v4（133 秒 · 原速全过程 · 黑绿酷炫版）

**当前主推**：黑底 + 电光蓝 + 酸性荧光绿；大字遮罩上推 / 逐词 / 数字滚动 / 原声波形 / 荧光跑马灯 / 搜索框打字 / 黑玻璃仓库卡。新 Hook「别碰鼠标。别碰键盘。说一句话，电脑自己干活。」+ 云健旁白 + Corporate Tower 配乐。
**微信 0–34s、原神 34–91.3s 仍以 1.0× 原速连续播放**：不加速、不跳剪、不裁切；画面常驻「原速 1.0× · 未加速」。旁白为 AI 合成（Yunjian），演示为真实录屏；无 QR / 外链。

- 视频（3:4 · 小红书）：[dsh-speakdive_promo_v4_3x4_1080x1440.mp4](https://github.com/GADCA/dsh-speakdive/releases/download/v1.2.0/dsh-speakdive_promo_v4_3x4_1080x1440.mp4)
- 物料：[封面 3:4](https://github.com/GADCA/dsh-speakdive/releases/download/v1.2.0/dsh-speakdive_cover_v4_3x4.png) · [字幕 SRT](https://github.com/GADCA/dsh-speakdive/releases/download/v1.2.0/dsh-speakdive_promo_v4_zh.srt) · [发布文案](https://github.com/GADCA/dsh-speakdive/releases/download/v1.2.0/dsh-speakdive_promo_v4_copy_zh.md) · [原速与数据核对](https://github.com/GADCA/dsh-speakdive/releases/download/v1.2.0/dsh-speakdive_promo_v4_verify_zh.md) · [画面预览](https://github.com/GADCA/dsh-speakdive/releases/download/v1.2.0/dsh-speakdive_promo_v4_preview.jpg)
- 旧版：16:9 v3 浅色版（B站）[dsh-speakdive_promo_v3_16x9_1080p.mp4](https://github.com/GADCA/dsh-speakdive/releases/download/v1.2.0/dsh-speakdive_promo_v3_16x9_1080p.mp4)；3:4 v3 浅色版归入旧版（本轮只重做竖版）。
- 数据与权利：`docs/BENCHMARK.md`、`docs/RIGHTS_REVIEW.md`。演示中的 Windows / 微信 / 原神 等名称与画面归各自权利人所有，仅作兼容性演示，无合作或背书关系；**商业投放前请先读权利自查 §3–§4**。

## 功能

- **常驻语音唤醒**：本地 KWS 持续监听「你好小yi」（sherpa-onnx，3M，离线，不消耗模型 token）。
- **本地语音识别**：唤醒后 SenseVoice 离线转写，自适应 VAD 自动判停，胶囊实时显示转写文本。
- **操作任意软件**：通过 DeepSeek Harness 的 computer use 看屏、点击、输入、运行 PowerShell / 文件工具。
- **语音回复**：任务结束后胶囊再次出现，优先用 **DeepSeek 流式 PCM TTS**（DSH `textToSpeech`，声音 `stella`）合成 WAV 播放；模型流式输出时已以句末标点结束的句子会并行预取。失败或 `deepseekTts:false` 时回退 Edge-TTS 晓晓（`zh-CN-XiaoxiaoNeural`）。
- **连续对话（自动续听）**：每轮回复播完后都会自动再开一轮 5 秒聆听窗，**不用再叫唤醒词**，直接说下一句就行；5 秒没说话自动关闭，说「不用了 / 算了 / 取消…」等停止词也会结束。可用 `followUpAlways:false` 切回旧的要 `[[FOLLOW_UP]]` 标记才续听的行为；旧标记仍兼容剥离。
- **极光思考球 + 工作进度**：所有胶囊状态的左侧图标都换成了极光思考球（不再是麦克风图标），底色是冰蓝→淡紫的**浅色毛玻璃**（文字为深蓝灰）。指令发出后进入工作态：简洁的浅色胶囊（左球 + 第 N 步进度），随后**胶囊收束进左侧的球，球滑到屏幕中央并略微变大**（约 0.8 秒）；AI 干活期间球一直在。鼠标悬停球时**不会改变球或胶囊的形状**，只在球上方弹出一个小气泡显示「第 N 步 · 正在做什么」和最新一步具体指令（如 `cua_run_code · 打开设置页`、`pwsh · …` 的命令摘要）；移开即收起。回复胶囊只显示回复正文，不再有「语音助手」副标题（[见两行回复截图](docs/images/overlay-reply.png)）。回复字放大并优先排成 1–2 行（一行 19.5px；放不下时在 19.5 / 17.5 / 16px 里选能排两行的最大字号）；两行能放下就不再滚动。只有连两行都放不下时才回退到单行慢速横向滚动，左右边缘各有一道渐隐遮罩（[滚动截图](docs/images/overlay-reply-scroll.png)）。回复文字从近黑改成深蓝灰 `#374666`。思考结束→回复是收束的倒放：球先滑回左侧，再展开成回复胶囊。回复结束进入自动续听时，旧的回复文字先淡出、聆听标题和波形再淡入（0.55s 两段式），胶囊不消失；「继续聆听」只显示标题，不再带副标题。聆听 / 思考态右侧只保留会随语音跳动的波形，原来的四芒星与三点菜单是纯装饰，已删除。外圈流光比上一版收紧：σ 最大 30→22、Cull 42→32，极光球外晕 ×1.45→×1.25。工作态胶囊用简洁静态边框，不再用外圈流光（旧特效完整保留，见 [docs/overlay-aurora-archive.md](docs/overlay-aurora-archive.md)）。桌面快捷方式已更名为 dsh-speakdive，图标用回 GitHub 原版 dsh-speakdive 蓝色 D 形品牌 logo。
- **成本控制**：只有唤醒后才调用模型；每条指令先判档（low / high / max），步数或错误达到阈值后自动升档。后台待机 **¥0**（本地唤醒，0 token）；实测多步任务中位 **¥0.06**、均值 **¥0.10**、复杂任务 ¥0.28（对外口径约 **¥0.15/任务**）。
- **长期记忆**：只记录用户明确要求记的事实。**不再每轮自动把所有记忆注入上下文**；语音会话有专属 `voice_memory` 工具，模型只在当前请求确实需要用户个人事实时用 1~3 个关键词检索（本地 2-gram，只返回最高分相关条目）；`query:"*"` 才列全部。隐私/上下文/速度都更好。
- **免手动权限**：只为「语音助手」会话开启 `danger-full-access` 与 CUA 应用授权自动同意。
- **麦克风完全共享**：与「闪电说」、录屏、会议等任何应用共用麦克风（WASAPI 共享模式）——不抢麦、不打断对方，也不因别家占麦而暂停 KWS。始终只监听唤醒词「你好小yi」，听到后再正常运行；空闲 5 分钟自动卸载 ASR（约 400MB → 130MB）。
- **监听时静音其他声音**：唤醒后等待/识别你这句话期间（Woken / Recognizing，含自动续听窗），自动把 Windows 所有活动**播放端点**静音（音乐/视频/通知都停），转去处理或播报前恢复原静音状态；原本就静音的端点保持静音。唤醒提示音播完约 900ms 后才静音，不吞提示音。配置 `muteOtherSpeakersWhileListening`（默认 `true`）。日志写 `speaker mute: ...`。
- **FastEye 语音点击快车道（2026-12-17 晚启用）**：说「点击阅读 / 点一下某某按钮…」时，bridge 在 DSH 之前用最新一屏 + `deepseek-flash` 直接定位坐标并本地点击，不跑 DSH agent/tool 循环，回复「好，点好了。」。实测「点击阅读」：从 `tFinal` 到点击 **911ms**，到播完 4.04s（含 TTS）；同一类点击若走 DSH 需要十几秒/多步。`fastEyeVoice:false` 可关；解析不匹配、模型 `wait` 或没把握时自动回退 DSH。
- **日常模式（Fast eye，2026-12-17 20:36）**：托盘右键勾选「日常模式」→ 第一次唤醒开始到说「好的，停止吧」：10Hz 主屏 watcher、连续续听无超时、VAD放宽到1800/1300ms。**21:27 重做后日常模式的操作直接走 DSH 的 1214 CUA 正式回路**（不再先试单帧猜坐标，避免假成功）。**`Fast 模式（快眼优先 · 1214 CUA 兜底）` 21:27 曾重新开放，但21:51真声复测又出现 wait→DSH 10s，用户说不好就算了 → 再次禁用，菜单显示“测试未达标 · 暂不可用”，当前不可用。**它先尝试快眼/本地窗口操作（点击后用前后截图 diff≥2.0% 验收（采样延迟≥220ms，必要时500ms后重算））；验收失败/没把握/任何异常 → 自动回退 DSH 1214 CUA，不再说“好点了”却没有生效。ASR 已补 A浏览器/age浏览器→Edge、微信“把X给我点出来”等。多屏 union 1920×1060 抓图和 screenX/Y 偏移已实现，但实测并屏快眼对可见 Notepad「文件」返回 wait；**21:31 起快眼 watcher 回退主屏1280×720（实测点击成功，diff25.1%，total888ms），多屏目标交给 DSH CUA**。重做记录与未完成测试见 [docs/FAST_EYE_REWORK.md](docs/FAST_EYE_REWORK.md)；详见 [docs/FAST_EYE_MODE.md](docs/FAST_EYE_MODE.md)。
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
    <td>说「你好小yi」后出现，开始收音与本地转写。</td>
    <td>本地识别与模型思考时显示流光。</td>
    <td>识别出的指令；随后交给 DeepSeek Harness 执行。</td>
  </tr>
</table>

<table>
  <tr>
    <th width="50%">AI 工作中：胶囊收束成流光球</th>
    <th width="50%">鼠标悬停：弹出当前进度小气泡</th>
  </tr>
  <tr>
    <td><img src="docs/images/overlay-working.png" alt="工作中：流光球" width="100%" /></td>
    <td><img src="docs/images/overlay-working-hover.png" alt="悬停显示最新一步" width="100%" /></td>
  </tr>
  <tr>
    <td>指令发出后球一直显示，流光表示正在思考 / 执行。</td>
    <td>「第 N 步 · 正在做什么」+ 最新一步的具体指令；球和胶囊保持不动，移开就收起。</td>
  </tr>
</table>

## 安装

> 环境要求：Windows 11 x64；Python 3.9–3.14（TTS）；DeepSeek Harness 桌面版 0.3.0-rc.2（已登录，具备 CUA 与可看图的模型）；麦克风与扬声器。**默认安装不需要 .NET SDK**：`setup.ps1` 会下载预编译 VoiceWake，直接跳过 SDK 下载与 NuGet 还原；只有显式 `-FromSource` 才需要 .NET 8 SDK。完整要求见下方「系统要求」。

### 方式一：发给 AI Agent 自动安装（推荐）

将下面这段发给能执行本地命令、能操作桌面的 AI Agent：

> 请安装并验证 https://github.com/GADCA/dsh-speakdive 。先阅读仓库里的 `docs/INSTALL_FOR_AGENTS.md`，按其中的步骤逐步执行并完成验收；需要我操作的地方直接告诉我。

`docs/INSTALL_FOR_AGENTS.md` 包含前置检查、逐步命令、预期输出、验收清单、失败处理；根目录 [`AGENTS.md`](AGENTS.md) 也指向它。详细手动说明见 [docs/SETUP.md](docs/SETUP.md)。

### 方式二：命令行安装

```powershell
git clone https://github.com/GADCA/dsh-speakdive.git
cd dsh-speakdive

# 默认快路径：模型 (~265MB) + edge-tts + 预编译 VoiceWake（约 9MB；不需要 .NET SDK / NuGet）
powershell -ExecutionPolicy Bypass -File scripts\setup.ps1

# 可选：从源码构建（需要 .NET 8 SDK；首次 NuGet restore 可能较慢）
powershell -ExecutionPolicy Bypass -File scripts\setup.ps1 -FromSource
```

`setup.ps1` 默认会：

- 下载两个模型；
- `pip install` 固定 commit 的 edge-tts；
- 从 [latest release](https://github.com/GADCA/dsh-speakdive/releases/latest) 下载预编译 VoiceWake 到 `dist\VoiceWake\`：
  - 已有 .NET 8 Desktop Runtime → `VoiceWake-win-x64.zip`（~9 MB）；
  - 没有检测到 Desktop Runtime → 自动改用 `VoiceWake-selfcontained-win-x64.zip`（~74 MB，自带运行时，**不需要安装 .NET**）；
- 预编译下载失败时才回退到源码构建（此时才需要 .NET SDK）。

等价的三个步骤，也可以单独执行：

```powershell
powershell -ExecutionPolicy Bypass -File scripts\download-models.ps1
python -m pip install -r scripts\requirements-tts.txt
powershell -ExecutionPolicy Bypass -File scripts\publish.ps1
```

> 预编译包由当前仓库源码构建（win-x64），包含 sherpa-onnx (Apache-2.0)、NAudio (MIT) 等第三方二进制；许可文本随 Release 一并提供。模型不打进包，仍由脚本从官方源下载（见下表）。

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

### 安装耗时与常见卡点

这些是另一台干净的 Windows 11 机器按本 README 安装后排查出的卡点；默认快路径已经避开其中最耗时的两项。

| 卡点 | 耗时 / 原因 | 解决方案 |
|---|---|---|
| .NET 8 SDK 下载 + NuGet 还原 | **旧路径的最大头，可占 20–30 分钟安装的大部分** | 默认快路径**不需要 SDK、不需要 NuGet**（`setup.ps1` 直接下载预编译 VoiceWake）。只有 `-FromSource` 才构建源码：Microsoft 直连下载可能很慢，请从 Visual Studio 官方 CDN 下 SDK zip 或 `winget install Microsoft.DotNet.SDK.8`，解压到 `%USERPROFILE%\.dotnet8`（`publish.ps1` 会自动找到），也可以 `-Dotnet <path>` 指定。 |
| NuGet restore 体积大 | 首次可能数分钟；上游 `org.k2fsa.sherpa.onnx` meta 包把 Android / Linux / macOS / Windows 各平台 runtime 都列为依赖（缓存全量约 330 MB，实际只用 win-x64 31 MB） | 用预编译包可直接跳过；源码构建时首次还原只能等（之后有缓存）。 |
| 模型 ~265 MB 下载慢 / 中断 | 网络而定，可能 5–15 分钟 | 重跑 `download-models.ps1` 会断点续传；HuggingFace 慢时加 `-HfBase 'https://hf-mirror.com/csukuangfj/sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17/resolve/main'`；KWS 也可用 `-KwsUrl <镜像地址>`。 |
| `edge-tts` 安装 | 约 1.4 MB 依赖，通常很快 | 固定了含 v2-token 修复的 commit；若 GitHub archive 抽风，重跑 `python -m pip install -r scripts\requirements-tts.txt`。 |
| TTS 回复很慢 | **运行期**约 5–20 秒/条，长回复更慢（实测 7s / 6s / 19s；最长一轮从唤醒到播完 ~31s），走 Edge-TTS 网络，不是安装卡住 | 提示词已限制回复 10–30 字、最多两句；回复越短越快；命中的句子会缓存；也可临时设 `ttsEnabled: false`（只显文字、不朗读）。 |
| 日志正常但系统没声音 | ① 闪电说等语音输入法**录音时会把系统输出设备静音**（`mute=True`），这是它自身行为。② VoiceWake 自己会在**等待/识别命令时**静音活动播放端点（默认开启），转 Showing/Listening 后自动恢复，日志 `speaker mute: restored N/N` | 先检查/解除系统静音（例如任务栏音量图标或音量合成器）。若 VoiceWake 异常退出没恢复，可手动取消静音；不想让它静音设 `muteOtherSpeakersWhileListening:false`。 |
| 安全边界 | 语音会话默认 `danger-full-access` + CUA 自动同意，约等于你本人权限 | **不在电脑旁时请暂停监听或退出 VoiceWake**；需要更保守可改 `permissionPreset` / 关闭 `autoApproveCuaAccess`（见“安全与隐私”）。 |

### 系统要求

| 项目 | 要求 |
|---|---|
| 操作系统 | Windows 11 x64（实测 26300） |
| VoiceWake 运行 | 默认用预编译包，**不需要 SDK**：[已有 .NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) 时下 9 MB 版，否则 `setup.ps1` 自动下 74 MB self-contained 版；仅 `-FromSource` 构建时需要 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) |
| Python | [Python 3.9–3.14](https://www.python.org/downloads/)（仅 Edge-TTS 语音回复需要） |
| Agent 宿主 | [DeepSeek Harness](https://deepseek-harness.github.io/deepseek-harness/) 桌面版（实测 0.3.0-rc.2，需 CUA、`cordis` preset、plugin manager） |
| 模型 | 能看图、支持 reasoning effort；实测 DeepSeek V4.1 Flash 1214（`deepseek-v4.1-flash-1214`），已登录账号或配置好 provider |
| 硬件 | 麦克风 + 扬声器；无需 GPU。模型约 260MB，内存峰值约 500MB |

## 使用

1. 启动 DeepSeek Harness 桌面版（可最小化）。
2. 启动 `dist\VoiceWake\VoiceWake.exe`；托盘出现图标即正在监听。
3. 说「你好小yi」→ 胶囊出现 → 说指令（如「打开记事本」）→ 停顿约 0.8 秒自动结束。
4. 第一次发指令时，插件会自动创建会话「语音助手」，执行完成后胶囊再次出现并朗读回复。

日志：`logs\voicewake.*.log`（VoiceWake）与 `data\voice-bridge\bridge.log`（插件）。
手动控制：写 `data\voice-bridge\control.json`，`{"action":"cancel"}` 取消当前 turn，
`{"action":"new-session"}` 下次指令新建会话。详见 [docs/SETUP.md](docs/SETUP.md#5-配置)。

## 配置

主要配置在 [config/settings.json](config/settings.json)：

| 键 | 默认 | 说明 |
|---|---|---|
| `wakeWord` / `keywordsFile` | `你好小yi` / `config/keywords.txt` | 唤醒词及拼音 token 表 |
| `kws.threshold` / `kws.score` | `0.25` / `1.0` | 越低越容易唤醒，误触也越多 |
| `vad.silenceMs` | `800` | 静音判停时长 |
| `vad.earlySilenceMs` | `700` | 流式识别结果已以句末标点结束时，提前判停的静音阈值（用户反馈350太急，已放宽；和 `silenceMs` 一样可调） |
| `muteOtherSpeakersWhileListening` | `true` | 等待/识别命令期间把全部活动播放端点静音，离开 Woken/Recognizing 时恢复（提示音后 900ms 才生效） |
| `followUpWaitMs` | `5000` | 每轮回复后自动续听窗的等待时长（毫秒）；超时自动关闭 |
| `followUpAlways` | `true` | 每轮回复后都自动续听 5 秒；`false` = 只有模型输出 `[[FOLLOW_UP]]` 标记才续听（旧行为） |
| `followUpStopWords` | 常见停止词列表 | 续听时额外停止词；内置还会识别 不用继续对话了 / 取消 / 停止 / 先这样 … 的常见变体 |
| `yieldToOtherMicApps` | `false` | 旧版「让路」开关；默认关闭 = 与所有应用完全共享麦克风，任何应用占麦时 KWS 都继续监听 |
| `yieldOnlyProcesses` | `[]` | 仅旧让路开关开启时才生效；默认空 |
| `asrIdleMinutes` | `5` | ASR 空闲卸载时间（0 = 不卸载） |
| `ttsEnabled` / `ttsVoice` / `ttsRate` | `true` / `zh-CN-XiaoxiaoNeural` / `+0%` | 回复朗读开关、音色、语速 |
| `ttsPython` | `""` | 指定 python.exe 路径；空 = 自动查找 |

DSH 插件配置在 [dsh-voice-bridge/cordis.patch.yml](dsh-voice-bridge/cordis.patch.yml)：`inboxDir`、`stateDir`、`workspacePath`（默认按插件位置自动推导）、`permissionPreset`、`autoApproveCuaAccess`、`effortRouter`、`escalateAfterErrors`、`escalateAfterSteps` 等。完整字段见 [docs/SETUP.md](docs/SETUP.md#5-配置)。

## 工作原理

```
麦克风 (WASAPI 共享模式 48kHz)
  -> 本地 KWS：「你好小yi」（离线，0 token）
  -> VoiceWake：VAD 判停 + SenseVoice 本地转写 -> data/inbox/cmd-*.json
  -> DSH 插件：可选判档 -> 固定会话「语音助手」（`voice_memory` 按需查记忆）
  -> DeepSeek V4.1 Flash 1214 + CUA：截图、点击、输入、PowerShell
  -> step/tool 事件 -> progress.json（最新一步）-> 工作态：胶囊(左侧球)+进度 → 收束入左侧球 → 球滑到中央；悬停反向展开
  -> turn/end -> DeepSeek TTS 预取/合成 -> reply.json(+audioPath) -> 胶囊再现 + 播放 -> 自动续听 5 秒（不用唤醒词）
```

模块与目录：

- `src/VoiceWake/`：.NET 8 WinForms 程序（唤醒、ASR、悬浮窗、TTS 播放）
- `dsh-voice-bridge/`：DSH Host 插件，纯 Node ESM，无第三方依赖
- `scripts/`：模型下载、构建、TTS 辅助、插件索引生成
- `docs/DESIGN-NOTES.md`：设计与踩坑记录；`docs/TESTING.md`：实机验证记录

## 安全与隐私

- 默认配置下，「语音助手」会话是 **`danger-full-access` + 免审批**，并自动同意 CUA 的
  「Allow for this session」。它能做的约等于你本人能做的。**不在电脑旁时请暂停监听或退出
  VoiceWake**（托盘菜单即可）；要收紧：把 `permissionPreset` 改为 `workspace-write`，
  把 `autoApproveCuaAccess` 设为 `false`。
- 唤醒词检测与 ASR 在本机离线完成。唤醒后的转写文本和 CUA 截图会发送给你配置的模型提供方；
  TTS 开启时，回复文本会发送给 Microsoft Edge Read Aloud 服务。不需要可设 `ttsEnabled: false`。
- `data/` 与 `logs/` 包含转写、记忆、日志和缓存，均为明文且已被 `.gitignore` 排除，不要提交。
- 不要在仓库中提交 API Key、`.env`、个人记忆或日志。

## 实测与已知限制

- 唤醒词：TTS 正样本 7/7 命中，负样本 0/8 误报（干净音频基线）。
- 简单指令：判档约 0.3s + 模型约 0.7–0.9s；打开窗口类 CUA 操作约 5.7s；长任务实测 33 步 / 102s，过程中自动升档。
- TTS 延迟取决于 Edge-TTS 网络：短回复实测 5–7s 播完；长回复可达 19s，最长一轮从唤醒到播完约 31s；回复越短越快。
- 长任务整体仍是「截图→模型→动作」的秒级循环，不是实时视频流方案。
- 仅支持 Windows 11；UAC 安全桌面、DRM 受保护窗口可能无法操作。
- 这是原型：没有安装器与 GUI 配置页；单机实测，未做多机兼容性测试。
- Edge-TTS 使用的是 Edge Read Aloud 的非官方通道，已锁定含 v2 token 修复的 commit 并带重试；上游如有变更可能需要更新。

更多数据与复现步骤见 [docs/TESTING.md](docs/TESTING.md)。Roadmap 和贡献方式见 [CONTRIBUTING.md](CONTRIBUTING.md)。

## 成本、速度与 OpenAI Skydive 对比

> **2026-12-16 晚已落地速度改造**：语音会话改 `minimal` preset（工具 35→4、system 26,950→2,603 字符、首步 input 15,875→2,654–2,890 tokens）、固定 `reasoningEffort: off`、去掉每条指令的 LLM 判档，并加本地「打开 app」快路径（0 token / 203ms）与 CUA 速查（同一记事本任务 25.97s/17 步 → 5.62s/4 步）。下方与 BENCHMARK 的数字是**改造前**的基准；拆解、改动与前后对照见 **[docs/SPEED_TEARDOWN.md](docs/SPEED_TEARDOWN.md)**。

> **2026-12-17 语音工具升级**：语音会话语义级先切 `voice-fast`（minimal + web_search / web_fetch + time-context，6 工具）做「只查资料、不开电脑」的限速实验；随后按用户「能用的都开放」改为 `standard` preset，**35 个工具全部可用**（cua_run_code / pwsh / read_image / web_search / web_fetch / 文件读写搜索 / jobs / skills / subagent / workflow / plugin_manager 等），验证过 request header 共 35 个 tool。提示词仍然先分派「直接答 / 联网查 / 才操作电脑」，每轮联网工具硬上限 4 次：纯问答 0.72–0.79s，天气 1 次 web_search 4.1s，期刊摘要规则从 118.7s / 21 步电脑操作降到 17.6s / 4 步 web_search。旧 minimal 数字保留为历史基线。

> **2026-12-17 16:45 时延优化（Skydive 调研后能抄的部分）**：① 语音回复改用 DSH `textToSpeech` 的 **DeepSeek 流式 PCM TTS**（读回 WAV，失败回退 Edge-TTS）；模型还在流式输出时，已经结束的**每一句**就并行预取 TTS；② 完整句早收尾（当时 350ms，后因用户反馈"有时话未说完就被截断"在 §11.16 放宽到 **700ms**；普通静音 1100ms）；③ bridge/VoiceWake 轮询 250/400ms→100ms；④ 本地快路径扩到 Edge/设置/任务管理器/终端；⑤ `CommandRecord` 与 bridge/reply 加 `tFinal/firstText/tts/endToEndMs` 分段计时。实测同一句口算从说话结束到播完 ~7.60s→5.24s（−31%），其中播报阶段 5.86s→2.89s（−51%）。详见 [docs/TESTING.md §11.13](docs/TESTING.md)。仍未做/做不到：实时音视频输入（当前模型 API 不支持）。35 个工具 schema 没裁（用户要求全开）。
>
> 2026-12-16 在本机真实语音会话实测（DeepSeek V4.1 Flash 1214，高峰价；48 个 completed turn，¥2.326 总成本）：

| 指标 | 实测 |
|---|---|
| 后台待机 | **¥0 / 0 token**：本地唤醒，不调用模型；空闲 5 分钟自动卸载 ASR |
| 单任务成本 | 对外保守口径 **约 ¥0.15**；19 个多步任务 **中位 ¥0.06、均值 ¥0.10**（区间 ¥0.06–0.28） |
| 模型执行段 | 多步任务平均 **33.7 秒**；微信发送 14–28 秒；启动原神 39.1 秒 |
| 语音端到端 | 说完 → 播报完：微信 **23–37 秒**、原神 **47–52 秒**（含 TTS） |

对比 OpenAI 最新同赛道产品 **Skydive**（2026-12-14 发布，**仅 macOS 26+**）：

- Pro 100 / Pro 200 / Pro 500（$100 / $200 / $500 每月）的周额度为 **5 / 10 / 25 小时**（全部额度用于 Skydive 的官方估算）；最快档仅 **2.7h/周**。
- **后台监听照扣额度**（不说话也算）；超额后按秒计 credits（默认 50 credits/分钟）。
- 官方 OSWorld 2.1 约 **2 分钟/任务**；我们的 14–39 秒是常见轻量桌面任务，**不同 benchmark，不能直接换算百分比**。
- 另外，OpenAI 12/12 发布的 **GPT-6.3 Astra** 官方称“最快前沿模型”、API 提速 25%；这是模型 token 速度，不是整任务时延。

完整公式、逐 turn 账本、来源与限制见 **[docs/BENCHMARK.md](docs/BENCHMARK.md)**。

## 权利、合规与发布注意

- **名称**：`dsh-speakdive`（DSH + SpeakDive）。旧名与同名项目/App 冲突，已全仓/全片替换；不简称 SpeakDive，避免与已有同名听写工具混淆；不是 DeepSeek 官方项目。
- **录屏内容**：演示片段为 1.0× 原速真实录屏，含 Windows 11、微信、原神 的界面与名称；属兼容性演示的指示性使用，**无授权合作/背书关系**。《原神》画面/商标风险最高：片尾已加免责声明、不将游戏画面用于封面、不使用游戏音频；**若付费投放，建议先将该段替换为系统/开源应用全过程演示**。
- **对比表述**：数字来自 OpenAI 官方公开页（2026-12-14/16 查询）与本机实测；已注明日期、来源与“不同 benchmark 不可直接换算”；不使用贬损性措辞。最新模型/竞品信息可能变化，发布前可复核。
- **AI 与授权**：旁白为 Edge-TTS 晓晓（AI 合成）；BGM 为 CC0 / CC BY 4.0（已署名）；字体为 OFL；代码 MIT。发布时请勾选平台的“AI 生成”标识；付费推广请依法标“广告”。
- **小红书版**：3:4 成片不放二维码/完整外链，只写「GitHub 搜 dsh-speakdive」；B 站 16:9 版保留 URL 与二维码。正文已按此写好。
- **完整自查**（含商标、唤醒词同音残留、微信自动化条款、音乐/字体授权、隐私、平台规则与整改清单）：[docs/RIGHTS_REVIEW.md](docs/RIGHTS_REVIEW.md)。

## 文档

- [docs/SETUP.md](docs/SETUP.md) — 手动安装、配置、排错
- [docs/INSTALL_FOR_AGENTS.md](docs/INSTALL_FOR_AGENTS.md) — 给 AI Agent 的安装与验收手册
- [docs/DESIGN-NOTES.md](docs/DESIGN-NOTES.md) — 架构决策与踩坑记录
- [docs/TESTING.md](docs/TESTING.md) — 实机验证数据
- [docs/SKYDIVE_10HZ_BENCHMARK.md](docs/SKYDIVE_10HZ_BENCHMARK.md) — 10Hz 视觉循环最小基准：deepseek-flash 单帧→动作约 0.55–0.75s（2026-12-17）
- [docs/FAST_EYE_PROTOTYPE.md](docs/FAST_EYE_PROTOTYPE.md) — Fast-eye 10Hz 只读 shadow 原型：4步真实屏幕实测均值618ms、只建议不点击
- [docs/FAST_EYE_MODE.md](docs/FAST_EYE_MODE.md) — Fast eye 模式（托盘开关）：持续10Hz看主屏、无超时连续续听、说「好的，停止吧」结束、费用模型
- [docs/FAST_EYE_REWORK.md](docs/FAST_EYE_REWORK.md) — Fast 模式禁用重做中：点击验收/回退进展与未完成清单
- [docs/FOLLOWUP_TEST.md](docs/FOLLOWUP_TEST.md) — 自动续听（`[[FOLLOW_UP]]`）的测试方案与实测记录
- [docs/BENCHMARK.md](docs/BENCHMARK.md) — 成本 / 速度实测，OpenAI Skydive 对比与社区项目调研
- [docs/SPEED_TEARDOWN.md](docs/SPEED_TEARDOWN.md) — Opensky 速度链路拆解 → 我们已落地的提速改造与前后实测（2026-12-16 晚）
- [docs/ALTERNATIVES.md](docs/ALTERNATIVES.md) — Freefall / Opensky 开源电脑 Agent 调研（2026-12-16 快照）
- [docs/OPENSKY_TRIAL_2026-12-16.md](docs/OPENSKY_TRIAL_2026-12-16.md) — Opensky main + DeepSeek 1214 实机实测：速度、token、常驻负载与失败记录
- [docs/RIGHTS_REVIEW.md](docs/RIGHTS_REVIEW.md) — 名称、画面、音乐、对比表述与国内平台发布自查
- [docs/PUBLISHING.md](docs/PUBLISHING.md) — DSH 插件索引与官方市场现状
- [CONTRIBUTING.md](CONTRIBUTING.md) — 参与贡献
- [AGENTS.md](AGENTS.md) — 给 AI 的仓库入口说明

## 协议与链接

- 本仓库代码：[MIT](LICENSE)
- 第三方组件与模型来源：[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)（sherpa-onnx Apache-2.0、SenseVoice MIT、NAudio MIT、edge-tts LGPL-3.0-only AND MIT、.NET 8 MIT）
- 问题反馈：[Issues](https://github.com/GADCA/dsh-speakdive/issues) · 贡献：[CONTRIBUTING.md](CONTRIBUTING.md)
- DSH 官方插件市场现状：目前**没有**第三方可投稿的中央市场（2026-12-15 查证，官方 2026-11 宣布将建设）；本仓库使用自定义插件索引分发，见 [docs/PUBLISHING.md](docs/PUBLISHING.md)
- 非 DeepSeek / OpenAI / 腾讯 / 米哈游 / 华为 官方项目；DeepSeek、DeepSeek Harness、Windows、微信、原神、OpenAI、Skydive、Microsoft Edge 等名称/画面归各自权利人所有，仅作兼容性演示，无合作或背书关系。
