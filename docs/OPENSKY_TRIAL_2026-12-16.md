# Opensky main + DeepSeek V4.1 Flash 1214 实机实测（2026-12-16 晚）

> 目标：不是继续看 README，而是把 [Opensky](https://github.com/saadkamal/opensky) 真正装起来，用**我们的** `deepseek-v4.1-flash-1214` 跑：能兼容吗？快吗？能后台常驻吗？常驻占多少 CPU/内存/GPU？耗不耗 token？
> 结论先行：**装得上、调得通、模型调用能走通；但用它做我们的真实任务（微信/原神/记事本）在本次 6 次 nothink 尝试里 0 次完整成功；不推荐替换 dsh-speakdive。托盘常驻 + 热键可用，待机 0 token、CPU 0.08% 单核、内存 503.9 MB。**
> 实测环境：Windows 11 x64 · 3840×2160 · 24 逻辑处理器 · 32 GB RAM · RTX 4070 Ti · Node 24.12.0 · npm 11.16.0 · Electron 45.7.0。
> 测试对象：`F:\AIWorkspace\Deepseek-workspace\opensky`，main `934ab9f`（2026-12-16 20:03 北京），package version 0.7.0 + 0.7.0 之后的全部修复/DeepSeek 接入。

> **2026-12-16 晚更新：已按要求把 Opensky 完整卸载（进程、自启项、配置、源码与试用资产），实测证据保留在仓库 docs；卸载与清理记录见 §9。**

## 1. 安装与 DeepSeek 接法（实际做了什么）

1. `git clone --depth 1 https://github.com/saadkamal/opensky.git` 到 `F:\AIWorkspace\Deepseek-workspace\opensky`；`npm ci`（271 包，约 2 分钟）。
2. Electron 45.7.0 的首次二进制下载（GitHub 直连太慢）改用 `ELECTRON_MIRROR=https://npmmirror.com/mirrors/electron/` 下载。
3. 没有官方 `platform.deepseek.com` API key（DSH 只有 `deepseek-account` OAuth grant + `DMXAPI_API_KEY`）；因此用 **DMXAPI 的 `deepseek-v4.1-flash-1214`**——就是 `docs/BENCHMARK.md` 里那一个 1214 模型。
4. 接线：Opensky **OpenAI-compatible（CustomGateway）** → 本机日志代理 `127.0.0.1:8787` → `https://www.dmxapi.cn/v1/chat/completions`；key 通过 `OPENSKY_CUSTOM_API_KEY` 环境变量注入（不落盘、不打印）。`preferences.json`：`provider:custom`、`models.custom:deepseek-v4.1-flash-1214`、`customBaseUrl:http://127.0.0.1:8787/v1`、`language:zh-Hans`、`reviewMode:never`（**为了测纯速度关掉确认；默认是 all**）、`onboarded:true`。
5. 代理默认 **stock**（自定义网关原样）；测到一半切 **nothink**（代理给请求加 `thinking:{"type":"disabled"}`，完全复刻 Opensky main 里原生 DeepSeek provider 的 `options()`）。nothink 是同端口热切换，app 不用重启。**注意：v0.7.0 安装包没有 DeepSeek 原生 provider；main 的 CustomGateway 默认不关 thinking。**
6. DeepSeek 1214 的 Chat Completions + image + tools 能力**直接探针确认**：发 64×64 图片 + `desktop` function，1.35s 返回合规 `tool_calls`（`click x=50,y=50`），无 schema 问题。

**没测的部分（如实说）**：官方 `api.deepseek.com` 的 `deepseek-flash` 直连（无官方 key）；本地 Whisper 语音/auto-listen（见 §5）；打包安装版的开机自启（源码模式不可用）；reviewMode=all 的审批流（为测速用了 never）；每任务只跑 1 次，不是统计显著性实验。

## 2. 兼容性：API 通了，但真实任务 0/6 完整成功

### 2.1 结果表（nothink，= 原生 DeepSeek 的关 thinking 行为；闲时）

| 任务 | 结果 | 耗时 | 请求 | prompt / completion | 花费 |
|---|---|---:|---:|---:|---:|
| 只回复 PONG（纯聊天） | ✅ `PONG` | 2.00s | 1 | 1724 / 2 | ¥0.00137 |
| 打开计算器，算 123+456 | ❌ `Unsupported shortcut` | 4.90s | 2 | 3568 / 183 | ¥0.00340 |
| 微信发「你好」（未开 app） | ❌ `Unsupported app`（第一次还误报 Paused） | 2.13s / 2.53s | 0 / 1 | 1606 / 50 | ¥0 / ¥0.00143 |
| 启动原神，停在标题界面 | ❌ `Unsupported shortcut` | 3.38s | 1 | 1599 / 61 | ¥0.00146 |
| 打开记事本并输入文本 | ❌ `Paused · The target changed` | 11.87s | 3 | 5065 / 167 | ¥0.00453 |
| 给微信「主号」发你好（微信已在前台） | ❌ `Paused · The target changed` | 10.87s | 3 | 5118 / 238 | ¥0.00479 |

- **nothink 合计：7 任务 / 11 请求 / 18,680 prompt + 701 completion = 19,381 tokens / ¥0.01698 / reasoning 0**（¥0.0015/请求、¥0.0024/次，含失败；≈$0.0024 总，按 7.1）。
- **stock 对照**（自定义网关不关 thinking）：3 任务 / 7 请求 / 13,764 tokens / ¥0.01303 / reasoning 593。
  - 只回 PONG：3.08s（比 nothink 慢 1.08s；stock 那一次 reasoning=0）。
  - 打开记事本：8.41s 成功（3 请求、5669 tokens、¥0.00511、reasoning 151）。
  - 在记事本输入：10.64s，3 请求、6470 tokens、¥0.00663、reasoning 442；**实际输入成了 `Opensky 1214 测试 测试`（多打了一次），模型却汇报「内容为 Opensky 1214 测试」**——thinking 下自我复核失败。
- 单请求模型时延：1.33–4.97s；每次带 1 张 **1440×810** 截图、1622–2189 prompt tokens。`open notepad` 这种词虽在本地 built-in 程序表里，中文「打开记事本」**没有**走本地短路，仍走了模型 3 轮。
- **默认 `reviewMode=all` 会更慢**：每个动作要人工点允许；上表是 `never` 的“无审批上限”。

### 2.2 失败不是 API 不兼容，是动作协议/Windows guard 不兼容

1. **`open` 白名单没有微信、原神**（`app/windows-apps.js` 只有 edge/word/excel/vscode/whatsapp/teams；`commands.js` 另有 notepad/calculator/chrome 等）。模型按 system prompt 调 `open 微信` → `Unsupported app`，**任务直接终止、不会把报错还给模型重试**。对应上游 [#103](https://github.com/saadkamal/opensky/issues/103)。
2. **`press` 只接受“修饰键 + 键”或特定键**（`app/commands.js` 的 `chordOnly` 正则）。DeepSeek 1214 用 `press: "1","2","3","+"...` 算计算器，被 `Unsupported shortcut` 拒绝；用 `press:"meta"` 开开始菜单也被拒（而 system prompt 把 `meta` 列在可用快捷键里）。**它不会自动改用 `type`，也不会重试**。
3. **`Paused · The target changed. Ask again.`**：打开新窗口/搜索后，Opensky 的安全门直接中止整个任务，需要人重新发指令。nothink 的记事本任务还连续 `open notepad` 两次（模型没等到新窗口出现了，重复打开）→ 再点击时 target changed。对应 [#79](https://github.com/saadkamal/opensky/issues/79) 的 Windows Paused 类问题。
4. **偶发 `已暂停 · 你已接管操作`**：第一次微信任务在 **0 个模型请求、2.1s** 时发生；当时我没有发送鼠标/键盘输入（下一次重试就正常到 Unsupported app）。这是 [#79](https://github.com/saadkamal/opensky/issues/79) 的误判。
5. **中文/视觉复核不稳**：stock 的记事本输入重复；微信前台任务里模型先点了搜索、输入「主号」，下一张截图却判断成「当前是公众号列表，不是主号聊天」，随后 escape/连点，target changed 中止。DeepSeek 1214 的 grounding/计划在 Opensky 的提示和动作空间下没有 GPT/Gemini 系那么顺。
6. **成功例子**：PONG；`desktop open notepad` 成功（stock）；记事本已聚焦时 `desktop type` 成功但多打一遍。**纯 API、识图、tool_calls 都通**——问题集中在 Windows 动作协议、应用白名单、状态确认/安全门、模型对这套协议的适配。

> 复现产物：`F:\AIWorkspace\Deepseek-workspace\opensky-tests\results\*.json`（每任务时间线、回答、事件）、`logs/proxy_{stock,nothink}.jsonl`（每次请求的 token/耗时/tool_calls，无图片/base64/key）、`summary.json`。**含个人桌面的截图只留在本机，未入库/未上传。**

## 3. 速度：单步很快，但没有“更快地完成我们的任务”

- 本地 PONG 端到端：**2.00s**（nothink；模型 1.33s） / 3.08s（stock；模型 2.25s）——这是目前最好看的数字，但没有动作。
- 一次完整动作要 2–4 个请求：打开记事本（stock）8.41s；输入文本（stock）10.64s（还打重了）；nothink 的真实任务在 2.1–11.9s 之间**失败退出**。
- **无法宣称比 dsh-speakdive 快**：我们的完整任务实测是 14–39s 且成功；Opensky 这边连微信/原神的正确 `open` 都到不了。理论上它的**单次请求**（1.3–4.9s）比我们一次 DSH 回合轻，但请求数、失败重试/人工救场把优势吃掉了。文章里的 30FPS/Skydive 速度本就不适用于 DeepSeek 路线。
- 上游 benchmark 说的「266ms scroll / Qwen3-VL 2B 1.14s 找按钮」是**单动作**、本地路径；本次没装本地视觉模型，用 DeepSeek 看屏时每次请求就是 1.3–4.9s；DeepSeek 没有 30fps 实时视频。

## 4. Token 与费用

- **待机 65s（bar 隐藏在托盘、autoListen 关）：0 token**；代理日志 11→11，无任何请求。Opensky 的 DeepSeek 路线是**按需截图 + Chat Completions**，不是常驻视频流；所以「后台挂着」本身不烧 token。
- **每次请求 ≈1.6–2.2k prompt tokens**（1 张 1440×810 截图 + 1k system prompt + 历史）；输出 2–262 tokens/次；**nothink 把 reasoning 从 stock 的 593 tokens 降到 0**。
- 实测花费（**闲时**，DMXAPI 返回的 `cost`）：纯聊天 **¥0.00137**；打开记事本（成功）**¥0.00511**；失败任务 **¥0–0.00479/次**。这比我们 DSH 的「¥0.06–0.28/成功任务（高峰价）」**便宜很多**（约一个数量级），原因是上下文小、步骤少；但**它没完成任务**——便宜不等于划算。
- 按 Opensky 自己的估算（30 条短语音命令/小时、单动作+1 跟进、每 3 条开新会话）：DeepSeek V4.1 Flash 闲时 **$0.02/小时**、高峰约 $0.04/小时；我们的实测（¥0.001–0.007/次）量级与之一致。**若以后修好任务成功率，成本会很有优势**。
- 注意：现在是 **20:41–21:00 北京，DeepSeek 闲时**；DSH BENCHMARK 是高峰价。表中费用是 DMXAPI `usage.cost`，不是 DeepSeek 官方账单。

## 5. 后台常驻、热键与资源

### 5.1 实测

- 隐藏 bar 之后 **5 个 Electron 进程仍在**；任务栏托盘驻留；`Ctrl+Space` 用真实键盘事件唤回 bar（window 540×93 出现）→ **后台常驻 + 全局热键可用**。
- 空闲 65 秒采样（hide 后、autoListen 关，21:01:55–21:03:00）：
  - **CPU：0.047 CPU 秒 / 65s = 0.08% 单核、0.003% 整机（24 核）**，约 0.8ms CPU/秒；
  - **WorkingSet 503.9 MB**（5 进程合计；max=avg=last 503.9），**Private 244.7 MB**；线程 190、句柄 3054；
  - **GPU：0%**（GPU Engine 计数器，按进程 PID 汇总）；**0 token / 0 请求**；
  - 系统 32 GB，空闲内存前后 16.4→16.7 GB（噪声范围，无可见增长）。
- 进程明细：main 139.5 MB；gpu-process 134.1 MB；renderer 69.4 + 106.5 MB；utility 54.5 MB（WorkingSet）。
- 结论：**CPU/GPU 几乎为零，但内存 0.5 GB 是实打实的 Electron 成本**。适合常驻，但内存不是“免费”。
- **开机自启**：源码模式 `startAtLoginAvailable:false`（`packaged:false`）→ 本次不能测；README 说签名安装版 `Settings → Preferences → Start Opensky at login`，启动时静默进托盘、不自动开麦。**要用开机自启请用打包安装版**。
- **自动监听（auto-listen）**：`autoListen:false`。`canSpeak()` 对 custom/DeepSeek 要求 **localSpeech=Whisper 就绪**；没装 Whisper 时开不了。装上本地 Whisper 后可开「Listen automatically on launch」：启动即开麦克风、Whisper 本地转写、需要时才发截图/文本给 DeepSeek。**本次没有安装 Whisper，未测 auto-listen 下的空闲 CPU/麦克风占用。** 登录自启模式按代码是静默的（不自动开麦）。
- 所以「后台常驻」的准确答案：**托盘 + 热键常驻=可以；无唤醒词；DeepSeek 路线默认不常驻监听；想“一直听”需要另装本地 Whisper，负载另算。**

## 6. 结论与建议

1. **不要现在用 Opensky main 替换 dsh-speakdive。** 它值得继续关注，但本次实测 6 个 nothink 真实任务全失败；微信/原神直接撞白名单，计算器/开始菜单撞快捷键白名单，记事本撞 target-changed；还会偶发 Paused 与重复输入。
2. **它确实更便宜**：单次请求 1.6–2.2k prompt tokens，闲时一次 1–7 分钱；待机 0 token。**等它把任务成功率修好，成本优势会很大。** 目前“便宜但没干成”。
3. **可借用的设计**：按需截图 + 少量上下文 + 本地短路；`reviewMode` 分级；一键 Stop；用户输入即停；目标状态确认（但当前实现过于严格，需要“重试/重新观察”而非直接结束）。
4. **如果还要继续试 Opensky**，优先做 5 件事（fork/等 0.8）：
   - 把微信/原神加进 `app/windows-apps.js` 白名单（读取真实安装路径 / 开始菜单快捷方式）；
   - system prompt 明确「`press` 只用于带修饰键的快捷键；文本/数字/符号一律 `type`；单独 `meta` 不可用」；或 guard 自动把单字符转 type；
   - 对 `Unsupported app/shortcut` 返回可纠正错误给模型，让它换方案重试，而不是直接结束；
   - 打开新窗口后等窗口稳定再截下一张图；「target changed」时自动重截重试而不是终止；
   - 修复 Windows 偶发 Paused（#79）；重新测 reviewMode=all 的审批流。
5. **我们自己的 dsh-speakdive 仍是最适合现在的**：有「你好小yi」常驻唤醒、本地 KWS/ASR、DeepSeek 原生 CUA、TTS，而且任务能完成。建议先把 §6.3 的按需截图/本地短路/停止机制移植过来，再等 Opensky 0.8 或我们修好动作协议后做第二轮 A/B。

## 7. 复现与证据

- 工作目录：`F:\AIWorkspace\Deepseek-workspace\opensky`（main `934ab9f`，已装 node_modules / Electron） + `F:\AIWorkspace\Deepseek-workspace\opensky-tests`（脚本、结果、日志）。**两者及全部试用资产已于 2026-12-16 晚卸载删除（见 §9）；以下是当时的复现口径。**
- 候选报告：[docs/ALTERNATIVES.md](ALTERNATIVES.md)（12-16 17:00 案头调研）。
- 每个任务：`results/<name>.json`（由 CDP 驱动的 `#state/#answer/#approval` 时间线）；`results/summary.json`（汇总）。
- 代理日志：`logs/proxy_stock.jsonl`、`logs/proxy_nothink.jsonl`（`usage`、`cost`、`duration_s`、`tool_calls`，不含 key/base64）；请求/响应内容可复核。
- 截图：`results/*_screen.png`（含个人桌面）曾只留本机，已随 §9 清理删除；报告不含图。
- **限制**：单次运行；无官方 DeepSeek key；自定义网关 + 本地代理（nothink 复刻原生 DeepSeek 的 thinking disabled）；`reviewMode=never` 测速；没测 Whisper / auto-listen / 打包自启；网络/API 延迟波动；上游 main 可能每小时变化。

## 8. 交接补丁（21:20 之后，用户点麦克风报错后的追加）

用户实际点蓝色麦克风时出现 `Start whisper-server on http://127.0.0.1:8178 first` —— 上一轮只测了打字，没有安装本地语音服务，这是交接漏项。随后又遇到 `Invalid capture constraints`。两条都已处理：

- **本地语音服务**：Opensky 的 DeepSeek 路线没有云端 STT，必须 `127.0.0.1:8178`。Whisper base 的 HF 下载实测只有 ~0.09 MB/s（145MB 要 25+ 分钟），放弃；改用本机已有的 **SenseVoiceSmall（`F:\AIWorkspace\workbuddy\音频分析` 的 FunASR + CUDA 环境，无新增下载）**。写了兼容服务 `opensky-tests/sensevoice_server.py`：`GET /health -> {"status":"ok"}`、`POST /inference`（multipart WAV + language）→ 清掉 `<|zh|>...` 标签的 `text`。实测模型加载 4.2s、单句 0.69s；TTS WAV「打开记事本，输入你好」→ 转写 `打开记事本，输入你好。`。
- **麦克风约束**：装好 8178 后，点麦克风报 `Invalid capture constraints`——Win 默认录音设备不接受 Opensky 写死的 `channelCount:1 + echoCancellation + noiseSuppression`。给 `opensky/app/bar.js` 加 fallback（原约束失败则 `getUserMedia({audio:true})`）。重启后点麦克风 → **绿色「正在聆听」**，再点一次停；没有模型请求。
- **启动脚本** `opensky-tests/start-opensky.ps1` 现在自动拉起：proxy 8787（nothink）→ SenseVoice 8178 → Opensky（`Ctrl+Space` 显示）；`-Stop` 一起停。`asr-work` 是指向「音频分析」的英文 junction（解决 Start-Process 中文路径启动失败）；`whisper-venv` 保留未用。
- **没测的**：实际对着麦克风说中文的端到端时延/识别准确率（只验证了 `/inference` 的 TTS WAV 与麦克风进入聆听态）；auto-listen 常驻开麦负载；之前 §2–§6 的 API/动作/资源结论不变。使用方式与报错解释见 `opensky-tests/使用说明.md`。

## 9. 卸载与清理（2026-12-16 晚）

用户要求「直接把 Opensky 卸载掉」之后执行；结论：**Opensky 的进程、自启项、配置、源码与试用资产已清空，旧语音会话与其它工程未受影响。**

**卸载前检查**

- 进程：无 Opensky / Electron 进程；8787（代理）、8178（本地 STT）、9222（CDP）均无监听。
- 自启 / 安装痕迹：HKCU/HKLM 的 `Run`/`RunOnce`、启动文件夹、开始菜单 / 桌面快捷方式、卸载注册表项均无 Opensky。
- 目录里唯一的 junction 是 `opensky-tests\asr-work → F:\AIWorkspace\workbuddy\音频分析`（另一个工程已有的 ASR 环境）。**先 `cmd /c rmdir` 只拆链接，确认目标仍在（12 项），再删目录。**

**已删除（约 1.16 GB）**

- `F:\AIWorkspace\Deepseek-workspace\opensky`（main `934ab9f` 源码 + node_modules + Electron，约 544 MB）
- `F:\AIWorkspace\Deepseek-workspace\opensky-tests`（试用脚本、结果、日志、whisper 半截环境/模型等，约 320 MB）
- `C:\Users\17288\AppData\Roaming\Opensky`（配置 / 缓存，约 14.6 MB）
- `C:\Users\17288\AppData\Local\electron`（当天为 Opensky 下载的 Electron 缓存，约 151 MB）
- `F:\AIWorkspace\Deepseek-workspace\dsh-speakdive宣传视频\work_v4\research_agents`（`src_opensky` / `src_freefall` 等克隆，约 132 MB）
- `%TEMP%\electron-download-ZmS8gs`、`%TEMP%\opensky_README.md`（下载残留）

**卸载后审计**

- 上述 5 个目录与 2 个临时文件全部不存在；进程 / 端口 / 自启 / 注册表 / 快捷方式无残留；工作区里只剩仓库内保留的研究文档（`docs/OPENSKY_TRIAL_2026-12-16.md`、`docs/ALTERNATIVES.md` 等）。
- `F:\AIWorkspace\workbuddy\音频分析` 完好（12 项），未删除。
- 测试产物：删除 3 个测试会话（`session-285cc070…`、`session-e7659abf…`、`session-8515a1ad…`，含其投影缓存）；删除 21:46:30–21:53:30 写入的 100 个截图附件（24.7 MB）和 6 张临时截图（`wx-diag*.png`、`wx-full-diagnostic.png`、`speed_notepad.png`）；`state.json` 的 `sessionId` / `sessionCreatedAt` 置空，删掉过期的 `session.json`。插件重载后日志为 `plugin activated; sessionId=(none)`，**下次语音指令会新建一个干净的 minimal 会话**。
- 保留：旧的真实语音会话 `session-1617cfb1…` / `session-580d64e3…`（未动）；`data/voice-bridge/state.before-fast.json`（改造前状态备份，指向旧会话 1617，可回滚）。改造与对照数字见 [SPEED_TEARDOWN.md](SPEED_TEARDOWN.md)。
- 保留在仓库的 Opensky 资料只是调研/实测文字（本文、`ALTERNATIVES.md`）；本机目录已删除，复测需重新克隆安装。
