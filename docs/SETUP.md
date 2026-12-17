# dsh-speakdive 安装与配置

目标：在 **Windows 11** 上跑通「说一句『你好小yi』→ 电脑自己操作 → 晓晓语音汇报」。

> 想把安装交给 AI agent：直接把仓库交给它，并让它阅读 [INSTALL_FOR_AGENTS.md](INSTALL_FOR_AGENTS.md)。

> 这套东西由两部分组成：
> 1. **VoiceWake.exe**（本仓库 `src/VoiceWake`）：本地唤醒 + 本地 ASR + 悬浮窗 + 朗读；
> 2. **DSH 插件**（`dsh-voice-bridge/`）：把语音指令送进 DeepSeek Harness 的 agent 执行，并把回复写回来。
>
> **DeepSeek Harness 桌面版必须开着**（可以最小化）。它才是真正调用模型、看屏幕、点鼠标的那一半。

## 1. 前置条件

| 需要 | 说明 |
|---|---|
| Windows 11 x64 | 实测 Windows 11（26300）；Win10 理论可但未测 |
| .NET 8 | **默认不需要 SDK**：预编译 VoiceWake 在已有 .NET 8 Desktop Runtime 时约 9MB，没有时 `setup.ps1` 自动用自带运行时的 ~74MB self-contained 包；仅 `-FromSource` 源码构建时才需要 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) |
| Python 3.9–3.14 | TTS 用（实测 3.13）；`scripts/setup.ps1` 会 `pip install` edge-tts |
| [DeepSeek Harness](https://deepseek-harness.github.io/deepseek-harness/) 桌面版 | 实测 **0.3.0-rc.2**；需要有 CUA（computer use）和 `cordis` agent preset、plugin manager |
| 可用模型 | **能看图、支持 reasoning effort**。实测 `deepseek-v4.1-flash-1214`（DeepSeek V4.1 Flash 1214，computer use 是它的重点能力）；已登录 DeepSeek 账号或模型提供方 |
| 麦克风 + 扬声器 | 普通 USB 麦/耳麦即可；TTS 从默认输出设备播放 |
| 网络 | 下载模型、模型 API、Edge-TTS 需要；唤醒词检测和 ASR 本地离线 |
| 硬件 | 无 GPU 要求（实测机：i7-13700KF / 32GB / RTX 4070 Ti 12GB）。模型合计约 260MB |

## 2. 拉代码 + 一键准备

```powershell
git clone https://github.com/<your-name>/dsh-speakdive.git
cd dsh-speakdive
powershell -ExecutionPolicy Bypass -File scripts\setup.ps1
```

`setup.ps1` 默认依次执行：① 下载模型 → ② 安装 edge-tts → ③ **下载预编译 VoiceWake**（从 latest release；不需要 .NET SDK、不需要 NuGet 还原）。等价的单步命令如下：

```powershell
# ① 从官方源下载两个模型到 models\（约 260MB，不进 Git）
powershell -ExecutionPolicy Bypass -File scripts\download-models.ps1

# ② 安装 edge-tts（从固定 commit；PyPI 7.4.2 有 403 问题）
python -m pip install -r scripts\requirements-tts.txt

# ③ 下载预编译包 → dist\VoiceWake\VoiceWake.exe（快；无需 SDK/NuGet）
#    一般直接用 setup.ps1；如只想单独做这一步，可看 release 里的 VoiceWake-win-x64.zip

# 可选：从源码构建（需要 .NET 8 SDK；首次 NuGet restore 可能数分钟）
powershell -ExecutionPolicy Bypass -File scripts\setup.ps1 -FromSource
```

**安装慢在哪**：.NET 8 SDK 获取 + NuGet restore 是最容易拖到 20–30 分钟的两步；默认快路径已跳过。
上游 `org.k2fsa.sherpa.onnx` 会拉全平台 runtime（约 330MB，实际只用 win-x64），
所以源码构建首次还原偏慢。模型 265MB 慢时可加 `-HfBase https://hf-mirror.com/csukuangfj/sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17/resolve/main`；
下载中断后重跑会续传。运行期 Edge-TTS 约 5–20 秒/条，属于网络延迟，不是安装卡住。

模型清单（下载脚本会自动处理）：

| 模型 | 大小 | 官方来源 |
|---|---|---|
| `sherpa-onnx-kws-zipformer-zh-en-3M-2025-12-20`（唤醒词） | 31MB | https://github.com/k2-fsa/sherpa-onnx/releases/tag/kws-models |
| SenseVoice-small int8（ASR） | 228MB | https://huggingface.co/csukuangfj/sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17 |
| SenseVoice `tokens.txt` | 0.3MB | 同上 |

下载后目录应为：

```
models\sherpa-onnx-kws-zipformer-zh-en-3M-2025-12-20\
  encoder-epoch-13-avg-2-chunk-16-left-64.int8.onnx   ← 默认使用 int8 + chunk-16
  decoder-epoch-13-avg-2-chunk-16-left-64.onnx
  joiner-epoch-13-avg-2-chunk-16-left-64.int8.onnx
  tokens.txt
models\sensevoice-official\
  model.int8.onnx
  tokens.txt
```

> 若 GitHub/HF 下载慢：可自行用代理/镜像下载，只要文件名、相对路径与上面一致即可
> （`config/settings.json` 里写的是相对仓库根的路径）。

## 3. 安装 DSH 插件

**方式 A（推荐，不用命令行）：在 DeepSeek Harness 里对助手说**

> 用 `plugin_manager` 把本地的 `<dsh-speakdive 绝对路径>\dsh-voice-bridge` 安装成 bundle，然后启用它。

等价于工具调用：

```
plugin_manager { action: "install_bundle", target: "F:\\...\\dsh-speakdive\\dsh-voice-bridge" }
```

装好后 DSH 的插件页会出现 **语音唤醒桥**（bundle 名 `@local/voice-wake-bridge`，行 id
`include:voice-wake-bridge`）。确认它是**启用**状态；没有的话在插件页打开开关（或让助手调用
`plugin_manager { action: "set_plugin", target: "include:voice-wake-bridge", enabled: true }`）。

**方式 B：DSH CLI**（如果 `dsh` 在 PATH 上）

```powershell
dsh plugin --profile desktop add "F:\...\dsh-speakdive\dsh-voice-bridge"
```

**插件配置**：`dsh-voice-bridge/cordis.patch.yml`。默认路径按「插件所在仓库根」自动推导
（`<repo>\data\inbox`、`<repo>\data\voice-bridge`、`workspacePath = <repo>`）。
**如果 DSH 是拷贝安装、或日志里的 inbox 不是你的 dsh-speakdive 目录**，把下面三行取消注释并改成绝对路径：

```yaml
inboxDir: 'D:/dsh-speakdive/data/inbox'
stateDir: 'D:/dsh-speakdive/data/voice-bridge'
workspacePath: 'D:/dsh-speakdive'
```

改完让 DSH 重载插件（或重启 DSH）。安装成功的标志：`data\voice-bridge\bridge.log` 出现
`voice-wake-bridge ready (inbox=...)`，且 `插件` 页显示「语音唤醒桥」。

> **装完插件后，第一次发语音指令时**，插件会自动新建一个叫「语音助手」的 DSH 会话
> （`agentPreset: cordis`），把它设为 `danger-full-access`，并注入语音助手系统提示。
> 这个会话就是之后所有语音指令的容器；在 DSH 侧边栏能看到它。

## 4. 启动 & 第一次试

1. 先开 **DeepSeek Harness 桌面版**（登录、能正常用 `cordis` 会话）。
2. 启动 **`dist\VoiceWake\VoiceWake.exe`**（或 `dotnet run --project src\VoiceWake\VoiceWake.csproj -c Release`）。
   托盘出现蓝色图标 = 监听中。右键菜单可：开机自启、预览悬浮窗、打开数据/日志目录、暂停、退出。
3. 对麦克风说：**「你好小yi」** → 底部胶囊弹出「正在聆听」→ 说指令（如「打开记事本」）→
   停顿 0.8s 自动结束 → 胶囊显示识别文字 → `data\inbox\cmd-*.json` → 插件投递 → DSH「语音助手」执行。
4. 干完后胶囊**再次出现**并朗读回复（默认晓晓）。

排查入口：

- VoiceWake 日志：`logs\voicewake.YYYY-MM-DD.log`
- 插件日志：`data\voice-bridge\bridge.log`
- 最近一次投递：`data\voice-bridge\last-delivery.json`
- 最近一条回复：`data\voice-bridge\reply.json`
- 手动控制（可选）：写 `data\voice-bridge\control.json`，`{"action":"cancel"}` 取消当前 turn，
  `{"action":"new-session"}` 下次指令新建会话。

## 5. 配置

### `config\settings.json`

| 键 | 默认 | 说明 |
|---|---|---|
| `wakeWord` | `你好小yi` | 显示用唤醒词（真正的匹配看 `keywordsFile` 拼音） |
| `keywordsFile` | `config/keywords.txt` | KWS 关键词表 |
| `kws.threshold` / `kws.score` | `0.25` / `1.0` | 阈值越小越容易唤醒（误触也↑） |
| `kws.numThreads` | `1` | KWS 线程 |
| `asr.model` / `asr.tokens` | 见 settings | SenseVoice 模型 + tokens |
| `asr.numThreads` | `2` | ASR 线程 |
| `vad.silenceMs` | `1100` | 停顿多久算说完（用户反馈截断太快，从800放宽到1100） |
| `vad.earlySilenceMs` | `700` | partial 以句末标点结尾时提前判停的静音阈值（从350放宽到700） |
| `vad.maxUtteranceMs` | `20000` | 最长一句 |
| `vad.noSpeechTimeoutMs` | `5000` | 唤醒后多久没说话就取消 |
| `followUpWaitMs` | `5000` | 每轮回复后自动续听窗的等待时长（毫秒）；超时自动关闭 |
| `followUpAlways` | `true` | 每轮回复后都自动续听 5 秒；`false` = 只在模型输出 `[[FOLLOW_UP]]` 时续听（旧行为） |
| `followUpStopWords` | 常见停止词列表 | 续听时额外停止词；内置识别「不用继续对话了 / 取消 / 停止 / 先这样…」等变体 |
| `yieldToOtherMicApps` | `false` | 旧版「让路」开关；默认完全共享（任何应用占麦时 KWS 都继续监听、不抢麦、不打断） |
| `yieldOnlyProcesses` | `[]` | 仅旧让路开关开启时才生效；默认空 |
| `playCueSound` | `true` | 唤醒提示音（`data\wake-chime.wav`，第一次自动生成） |
| `muteOtherSpeakersWhileListening` | `true` | 等待/识别命令期间自动静音所有活动播放端点，离开后恢复原静音状态；唤醒提示音播完约 900ms 后生效 |
| `overlayMs` | `6000` | 「已识别」胶囊停留时长 |
| `asrIdleMinutes` | `5` | ASR 空闲多少分钟卸载（0=不卸载） |
| `ttsEnabled` | `true` | 是否朗读回复；`false` = 只显示文字 |
| `ttsVoice` | `zh-CN-XiaoxiaoNeural` | Edge-TTS 音色（晓晓）。`edge-tts --list-voices` 可看别的 |
| `ttsRate` | `+0%` | 语速，如 `+10%` |
| `ttsPython` | `""` | 指定哪个 python（`python.exe` 绝对路径）；空=自动找 |

**换唤醒词**：改 `config\keywords.txt` 的拼音 token 行 + `wakeWord`。例如 `你好小yi` 是
`n ǐ h ǎo x iǎo y ì @你好小yi`；token 表来自 KWS 模型的 `tokens.txt`。改完重启 VoiceWake。
阈值建议按自己的麦克风实测再调（默认 0.25 是模型默认值）。

### `dsh-voice-bridge/cordis.patch.yml`

| 字段 | 默认 | 说明 |
|---|---|---|
| `inboxDir` / `stateDir` / `workspacePath` | 自动推导 | 见上文；拷贝安装时手动指定 |
| `sessionTitle` | `语音助手` | 会话名 |
| `agentPreset` | `cordis` | 带 cua/pwsh/fs 工具的 preset |
| `permissionPreset` | `danger-full-access` | 免审批 + 全访问（**要看安全说明**） |
| `autoApproveCuaAccess` | `true` | 只对语音会话的 CUA 应用授权卡自动选「Allow for this session」 |
| `effortRouter` | `true` | 每条指令先让轻量 LLM 判档 low/high/max |
| `reasoningEffort` | `low` | 判档失败时的兜底档位 |
| `escalateAfterErrors` / `escalateAfterSteps` | `2` / `8` | 执行中错误数/步数达到就升一档 |
| `pollMs` | `250` | inbox 轮询间隔 |
| `classifierTimeoutMs` / `classifierMaxTokens` | `6000` / `96` | 判档调用限制 |
| `maxAttempts` | `3` | 单条指令投递失败重试次数 |

## 6. 常见问题

**唤醒没反应 / 不弹胶囊**
- 看 `logs\voicewake.*.log` 是否在监听；默认用 WASAPI **共享模式**与其他应用共用麦克风，
  不会因闪电说/录屏/会议占麦而让路。若麦克风被别的程序设成**独占**，共享采集会失败，请把对方改回共享模式。
- `models\sherpa-onnx-kws-...` 是否存在、文件是否齐（`scripts\download-models.ps1 -Force`）。
- 调低 `kws.threshold`（例如 0.15）再试；或换 `config\keywords.txt` 为一个你读得更顺的词。

**闪电说 / 录屏 / 会议占用麦克风时，VoiceWake 怎么工作**
- 默认完全共享：VoiceWake 用 WASAPI **共享模式**只监听唤醒词「你好小yi」，不抢麦、不打断对方，
  也不因闪电说占麦而暂停 KWS（`yieldToOtherMicApps` 默认 `false`、`yieldOnlyProcesses` 默认 `[]`）。
  听到唤醒词后才开始正常录音/识别/执行。旧版 `yield: ...` 日志默认不再出现。
- 若录屏软件把麦克风设为「独占模式」，共享采集会失败：在录屏软件里改回共享模式，或关闭它的麦克风。
- 闪电说录音时可能把**系统输出**静音（不是麦克风共享的问题）：这时回复可能没声音，先解除系统静音/等它结束录音。

**说了话但没有交给 DeepSeek**
- `data\voice-bridge\bridge.log` 有没有 `delivered cmd-...`？没有 → 插件没装好/没启用，看第 3 步。
- `data\voice-bridge\bridge.log` 的 `inbox=` 路径是否等于你的 `dsh-speakdive\data\inbox`？不是 → 改 cordis.patch.yml 路径。
- DeepSeek Harness 要开着；插件跑在它的 Host 里。

**有回复但没声音**
- `logs\voicewake.*.log` 有 `assistant reply shown (no audio)` 或 `tts speak failed` → TTS 失败（保留文字）。
- 先手动测：`python scripts\edge_tts_helper.py --voice zh-CN-XiaoxiaoNeural --rate +0% --text-file 某个utf8.txt --out test.mp3`。
  若 403：`python -m pip install -r scripts\requirements-tts.txt`（必须这个 commit，PyPI 7.4.2 会 403）。
- `ttsPython` 指到你装 edge-tts 的那个 python；`python -c "import edge_tts"` 应成功。
- DeepSeek Harness 的回复是否为空？纯工具调用轮次不会触发朗读。
- **整个系统都没声音**：一些语音输入软件（如「闪电说」）录音时会把默认输出设备静音（mute=true / vol=0），
  正常结束录音会恢复；如果它卡死就会一直静音。检查系统音量/输出设备，必要时结束卡住的录音进程并取消静音。
  **另外** VoiceWake 自己默认在等待/识别命令时主动静音所有活动播放端点（`speaker mute: listening ...`），
  转去处理或播报时会恢复（`speaker mute: restored N/N`）；若它异常退出未恢复，可手动取消静音，或设
  `muteOtherSpeakersWhileListening:false`。VoiceWake 仍共享麦克风、不抢麦。

**弹了授权 / 没权限操作**
- 语音会话应自动 `danger-full-access` + 自动同意 CUA 应用授权；若你改过 `permissionPreset` 或
  `autoApproveCuaAccess`，恢复默认或到 DSH 里手动批准。
- DSH 的 CUA 功能需要启用并能正常截图/点击。

**ASR 加载慢/占内存**
- 首次唤醒要加载 SenseVoice（约 0.8s+）；常驻约 400MB，空闲 `asrIdleMinutes` 后卸载（≈129MB）。
- 不要设 `asrIdleMinutes=0` 除非内存很充裕。

**插件版本不兼容**
- `package.json` 的 `engines.dsh` 是 `^0.3.0-rc.2`（开发时的 DSH 版本）。升级 DSH 后若提示不兼容，
  改 `engines.dsh` 或在 DSH 中更新插件。

**完全卸载**
- 插件页停用/移除「语音唤醒桥」；删掉刚建的「语音助手」会话（可选）。
- 退出 VoiceWake；若设过开机自启，关掉托盘「开机自启」或删除
  `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\VoiceWake`。
- 删除 `data\`、`logs\`、`dist\`、`models\` 即可（都是运行产物）。

## 7. 许可

- 本仓库代码 MIT；第三方见 [THIRD_PARTY_NOTICES.md](../THIRD_PARTY_NOTICES.md)。
- 模型下载脚本只下载上游文件；使用/再分发请遵守各模型卡与上游仓库许可。
- **非 DeepSeek 官方项目**；DeepSeek Harness 与 DeepSeek 模型的使用条款归各自所有方。
