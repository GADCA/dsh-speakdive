# 开源电脑操作 Agent 调研：Freefall / Opensky 与我们的选择

> 快照时间：**2026-12-16 17:00（Asia/Shanghai）**。两个项目都在 12/15 才出现、迭代以小时计；星数、issue、合并状态会迅速变化，数字请以链接里的实时页面为准。
> **12/16 晚已实机试跑 Opensky main + DeepSeek 1214**（安装、兼容性、速度、常驻/资源、token）：见 [OPENSKY_TRIAL_2026-12-16.md](OPENSKY_TRIAL_2026-12-16.md)。
> 调研方式：读源码、README、release notes、issue、第三方独立分析和 DeepSeek 官方文档；**没有安装/运行它们**（沿用“先不实测”的要求，避免动桌面）。所有“速度/成本”都标明是谁测的、什么口径。

## 0. 一句话结论

- **要“现在就换别人做的、且必须接 DeepSeek” → Opensky 是唯一值得试的，而且请用 main 源码构建（或等 0.8），不要用 v0.7.0 安装包来找 DeepSeek 预设——它没有。**
- **Freefall 不适合我们现在用**：它的主战场是 macOS 14+ Apple silicon；Windows 是 **终端 preview**（无菜单栏 App、无 Background/Drive、无无障碍树、无语音播报）。它的 11.6k★ 很亮眼，但与“Windows 语音助手”不匹配。适合抄架构。
- **现在不建议卸掉 dsh-speakdive**：它是三者里唯一自带 **「你好小yi」常驻唤醒 + 本地 KWS/ASR + DeepSeek 原生 CUA + TTS** 的 Windows 端到端成品；两个新项目都没有唤醒词（Opensky 是 `Ctrl+Space` 弹 bar，Freefall 是按住 `⌃Space` 说话）。
- 换成它们**不会自动得到**文章里 Skydive 的 30 FPS 连续视频体验：接 DeepSeek 时两者都是**按需截图 + Chat Completions**；文章里的 1 FPS、1 秒+延迟、Gemini Live $3.08/小时说的都是实时流线路，不是 DeepSeek。
- 最划算：**先做一次 Opensky（main + DeepSeek）与 dsh-speakdive 的同任务 A/B**；无论谁赢，先借它们的“快路径”（本地命令路由、按需截图、本地小视觉模型、用户一碰鼠标即停、逐行流式执行）。

## 1. 文章讲了什么

来源：[《OpenAI Skydive刚发就被逆向！GitHub光速6.3k星》](https://mp.weixin.qq.com/s/ds4ARRDxvmv2OqgsTOnaLg)（量子位 / QbitAI，henry，2026-12-16）。

- 12/14 OpenAI 发布 Skydive；12/15 开源平替出现：**Freefall**（Walid，30 分钟逆向，文章截图时 126.9 万浏览 / 6.3k★）和 **Opensky**（Saad，Codex 用 GPT-6.3 Astra，约 90 分钟做出）。
- Freefall：支持现有 ChatGPT 订阅、Ollama 本地模型（文章点名 DeepSeek）；默认后台无障碍模式；带 MCP Server；本机内置命令 1ms。
- Opensky：Mac/Windows/Linux 三端；先判断“这活要不要看图”——不要图就本地短路（实测 266ms 滚动网页）；要图时本地 Qwen3-VL 2B 1.14s 找按钮；接 Gemini Live 1.16–1.31s；鼠标移动 >6px 或敲键盘立即叫停、作废在途旧指令。
- 文章同时泼了冷水（重要）：开源版的**云端实时视频**上限只有 **1 FPS**，极限反应仍在 1 秒开外；Opensky 开满一小时 Gemini Live 共享要 **$3.08**；和 Skydive 真身（30 FPS、<500ms）有硬差距。

> 文章是“上线 1 天”的报道，数字是当时的；写这份报告时（约 30 小时后）Freefall 已经 **11.6k★**、Opensky **1.4k★**，两边都还在高速修 bug。

## 2. 当前快照（2026-12-16 17:00）

| | **Freefall** | **Opensky** | **dsh-speakdive（我们）** |
|---|---|---|---|
| 仓库 | [walidboulanouar/freefall](https://github.com/walidboulanouar/freefall) | [saadkamal/opensky](https://github.com/saadkamal/opensky) | [GADCA/dsh-speakdive](https://github.com/GADCA/dsh-speakdive) |
| 定位 | macOS 语音+屏幕 agent；Windows/Linux 预览 | macOS / Windows / Linux 桌面语音/文本 agent | Windows 11 常驻唤醒语音 CUA |
| 语言 / 许可 | Python + Swift + Rust / **MIT** | JavaScript (Electron) / **MIT** | C# + Python + 插件 / **MIT** |
| 首次出现 | 12/15 00:03 UTC | 12/15（发布 v0.7.0：12/15 17:27 UTC） | 12/15（v1.2.0） |
| 星 / fork / open issue（GitHub 计数，含 PR） | **11,590★** / 2,054 / **799** | **1,442★** / 260 / **44** | 自研项目 |
| 最新 release | **v0.2.0**（12/15 22:21 UTC） | **v0.7.0**（12/15 17:27 UTC） | v1.2.0 + v4 宣传片 |
| 平台完成度 | macOS 14+ Apple silicon 是主产品；**Windows/Linux 是 preview** | **三端签名安装包**（Windows 已签名；macOS 已签名并 notarize） | Windows 11 x64；本地装好即可用 |
| 最新推送 | 12/16 08:52 UTC | 12/16 07:53 UTC | 持续 |
| 模型支持 | OpenAI / Anthropic / Gemini / OpenRouter / **DeepSeek** / Ollama / OpenAI-compatible / ChatGPT 计划 | OpenAI / Anthropic / Gemini / OpenRouter / **DeepSeek**（**main**，非 0.7.0）/ Ollama / 本地 / OpenAI-compatible | **DeepSeek V4.1 Flash 1214 原生 CUA**（DSH） |
| 声音 | push-to-talk（`⌃Space`）；本地 STT；**Windows 端还不会朗读回复**（#161） | `Ctrl+Space` 弹 bar + 麦克风；本地 Whisper；74 语言文档 | **「你好小yi」常驻唤醒** + 本地 KWS/ASR + Edge-TTS |
| 外部独立评价 | 文章/Tokenstrom：项目最热；Windows/Linux 刚起步 | Tokenstrom：**唯一有三端签名安装包**的开源项目；但“离 Skydive 响应速度还远” | 已端到端实测（见 `BENCHMARK.md`） |

来源：[Freefall 仓库](https://github.com/walidboulanouar/freefall) · [Opensky 仓库](https://github.com/saadkamal/opensky) · [Tokenstrom 独立对比](https://tokenstrom.com/posts/skydive-for-free-the-open-source-clones-compared-and-where-local-hits/) · [Opensky 0.7.0 releases](https://github.com/saadkamal/opensky/releases/tag/v0.7.0) · [Freefall v0.2.0 releases](https://github.com/walidboulanouar/freefall/releases/tag/v0.2.0)

## 3. DeepSeek 兼容性：两个都能接，但路径不一样

### 3.1 官方前提

DeepSeek 官方《[自动电脑操作](https://api-docs.deepseek.com/zh-cn/guides/computer_use/)》明确：**DeepSeek-V4.1-Flash-1214 及后续版本支持 CUA**（旧的 1017 和 V4-Pro 不建议）；开放平台模型 ID 仍是 **`deepseek-flash`**；DSH 内置 CUA 支持 macOS 14+ / Windows 11 x64，**不支持 WSL**。所以“用别的开源壳 + deepseek-flash”方向成立，但只有 **V4.1-Flash-1214** 这一代才有规划能力。

### 3.2 Freefall：DeepSeek 是正式一等公民，但 Windows 壳不完整

Freefall README 明确支持：

- planner：`deepseek:deepseek-flash`（DeepSeek Chat Completions，**thinking off**，流式）；并注明 `deepseek-v4-pro` 不能读图。
- STT：`--stt deepseek:asr`；没配 OpenAI key 且模型是 DeepSeek 时，brain/app 自动用 `deepseek:asr`。
- v0.2.0 release notes 把 DeepSeek 列在 Models and providers 里——**说明安装包已带**。

但两个坑：

- [issue #759](https://github.com/walidboulanouar/freefall/issues/759)：macOS App 的 onboarding「Configure manually」里没有 DeepSeek 选项（Settings > Models 里可以）；对 Windows 来说不适用（Windows 是终端客户端），但说明它的 DeepSeek 路径没走完 onboarding。
- **Windows 客户端本身是 preview**（见 §4）。DeepSeek 通了，不等于 Windows 上有菜单栏/语音/后台模式。

### 3.3 Opensky：main 已接 DeepSeek，但 v0.7.0 安装包没有

- README 的 connection 表把 DeepSeek 标成 **“source build”**；我们检查了 tag：**`v0.7.0:app/deepseek.js` 不存在**。DeepSeek 接入的三个提交（`46acc07`、`2f44777`、`728c65e`）是 **12/16 09:59 北京时间**才进 main 的；而且 `v0.7.0..main` 已经 **183 个文件、+15,051 行**改动——**v0.7.0 远落后于 main**。
- main 的 `app/deepseek.js`：endpoint `https://api.deepseek.com/chat/completions`；只列 `input_modalities` 含 image 的模型；默认 `deepseek-flash`；**主动关 thinking**（`thinking: {type:"disabled"}`），并走本地 Whisper 语音。这与 DeepSeek 官方的 CUA 要求对齐。
- **想今天就用 v0.7.0 + DeepSeek 的替代方案**：用它的 **OpenAI-compatible API**（v0.7.0 已有）把 Base URL 指向 DeepSeek 的 OpenAI 兼容地址，模型填 `deepseek-flash`。但它只是 CustomGateway，**不会替你关 thinking**（我们看了 v0.7.0 的 `app/vercel.js`：CustomGateway 没有 `options()` 覆盖）→ 可能更慢、更贵；也不是官方测试过的路径。
- 社区佐证：Opensky [issue #102](https://github.com/saadkamal/opensky/issues/102) 里有人用自定义网关回放 DeepSeek-V4.1-Flash-1214，**工具调用 2/2 正常**（2.4–3.5s，注意是 DeepInfra 上的权重，不是 DeepSeek 官方 API）；同一测试里 Qwen3-VL-30B 把 tool call 发成了纯文本 → 所以“只换一个模型”不保证兼容，**模型必须原生支持 image + tools**。
- [Roadmap #144](https://github.com/saadkamal/opensky/issues/144)：作者确认 DeepSeek connection（#48）和 headless CLI（#52，ready for review）在 0.7.0 之后；**0.8 尚无时间表**。

**建议**：真要从源码跑 Opensky，用 `git clone`（main，不是 v0.7.0 tag）+ Node.js 24 + `npm ci` + `npm start`（`README → Build from source`）；要先用 `npm run check`/`npm run smoke`。源码构建**不是签名安装包**，会重新引入 Windows 权限/安全提示，公司电脑尤其要先确认。

## 4. Windows：这是“现在能不能用”的分水岭

### 4.1 Freefall（不建议现在给 Windows 用）

来自 [README](https://github.com/walidboulanouar/freefall/blob/main/README.md)、[v0.2.0 notes](https://github.com/walidboulanouar/freefall/blob/main/docs/release-notes/v0.2.0.md)、[issue #42](https://github.com/walidboulanouar/freefall/issues/42)：

- Windows 是 **terminal-first preview**：**没有** Swift 菜单栏 App、**没有** Background/Drive 模式、**没有**无障碍树（UIA）作为读取/操作通道、**没有** `--exclude-app` 捕获过滤、**没有** `bench live`；主要靠 Win32 + `mss` 截屏 + SendInput。
- 语音播报：Windows/Linux 客户端只把 `say` 内容打印出来，**不朗读**（[#161](https://github.com/walidboulanouar/freefall/issues/161) 仍然 open）。
- MSI 未签名（SmartScreen 会警告）；[#920 “Windows Installer Not Working”](https://github.com/walidboulanouar/freefall/issues/920) 仍 open；[#63](https://github.com/walidboulanouar/freefall/issues/63) 还在征集 Windows/Linux 帮手。
- 结论：它的创新点（边听边动、逐行流式命令、fast decision、private mode、安全门、MCP）都很好，但 **Windows preview 不适合作为「你好小yi」的完整替代**。

### 4.2 Opensky（唯一可试，但也要等修）

正面：
- Windows x64 安装包**已签名**（[v0.7.0](https://github.com/saadkamal/opensky/releases/tag/v0.7.0)，Setup 120.7 MB / ZIP 151.8 MB）；[Tokenstrom](https://tokenstrom.com/posts/skydive-for-free-the-open-source-clones-compared-and-where-local-hits/) 也确认它是唯一三端都有签名成品。
- 本地命令路由（滚动/开计算器等不调模型）、本地 Whisper、本地 Qwen3-VL 2B、按需截图、`Ctrl+Space` 唤出、中文文档/74 语言；作者当天回 issue、当天修（很多修复已在 main）。
- 没有“唤醒词”：是 **热键/点 bar**；也**没有**“我在旁边一直听着”的本地常驻 KWS。
- 不能操作 elevated（管理员）窗口。

风险（截至 17:00，仍 open）：
- [#79 “Paused — You Took Control / Unsupported App”](https://github.com/saadkamal/opensky/issues/79)：多位 Windows 用户报告 0.7.0 “几乎不能用”；作者说已定位为几个独立原因，部分在 main 修（#112、#127），**0.7.0 未包含**；显示缩放/批准后焦点等仍 open。
- [#106 Notepad 输入塌缩成最后一个字](https://github.com/saadkamal/opensky/issues/106)：Windows + 中文 Pinyin IME 下复现；修 #118 在 main，**0.7.0 未包含**。
- [#103 常用应用被拒（WhatsApp / Edge / Office）](https://github.com/saadkamal/opensky/issues/103)：open 列表只有 14 项，没有系统搜索回退；#110 Windows 11 Smart App Control 拦下 `koffi.node` 等**未签名**组件（即使 exe 已签名）；#141 有中文用户报“win11 什么都无法完成”（无评论，不能确认范围）。
- 以上说明：**v0.7.0 的 Windows 还不稳；main 修了很多但没发 0.8**。如果你愿意自己从 main 构建，等于在使用未发布的代码。

### 4.3 我们（dsh-speakdive）当前的位置

- 本地唤醒「你好小yi」（0 token）→ 本地 SenseVoice → DSH 的 CUA（DeepSeek V4.1 Flash）→ Edge-TTS。Windows 11 x64；本地安装包装好即用。
- 实测：微信常见任务 14–28s、启动原神 39.1s 模型执行段；端到端语音 23–52s；成本常见任务约 ¥0.15/任务（中位 ¥0.06、均值 ¥0.10、区间 ¥0.06–0.28；19 个多步任务）；48 turn 总成本 ¥2.326。见 `BENCHMARK.md`。
- 我们缺的：没有本地命令短路（每次都要进模型）；没有“边说边动”的流式命令；没有“用户一碰鼠标/键盘就取消在途动作”的硬机制（DSH 有自己的停止逻辑，需另测）；没有针对按钮的本地小视觉模型。
- **结论**：在“Windows + 一直喊「你好小yi」+ 说一句就干完一件事”这个场景，我们仍然更完整；在“单步找按钮/滚动要快、带安全门/试运行、跨三端”这个方向，它们的设计更先进。

## 5. 速度与成本：别把“一个动作 1 秒”当成“任务 14 秒→2 秒”

### 5.1 速度数字的真实口径

| 数字 | 来源 | 测的到底是什么 |
|---|---|---|
| 本地命令滚动 ~266 ms | [Opensky 架构文](https://saadkamal.github.io/opensky/inside-opensky/)（M3 Max） | 说完“向下滚动”后，**不调模型**的本地路径 |
| 本地 Qwen3-VL 2B **1.14s**，7 个按钮 7 中 | 同上 | 只需找一次坐标；非完整任务 |
| Gemini Live 1.16–1.31s | 文章/Opensky | 说完到第一个动作；**1 FPS**，云端 |
| Freefall “边说边动 + fast decider + 逐行流式” | README（自述；`freefall bench live` 可复现） | 没有第三方完整任务成绩 |
| dsh-speakdive 微信 14–28s / 原神 39.1s；端到端语音 23–52s | 我们的 48-turn 实测 | **完整、多步任务**（含等待/确认/TTS） |

**不能直接对比**：一个是微动作延迟，一个是端到端任务；benchmark 和工作负载都不同。第三方 Tokenstrom 也强调：所有平替离 Skydive 响应速度还有明显差距。

### 5.2 成本（必须区分线路）

**Opensky 自己的估算**（[docs/costs.md](https://github.com/saadkamal/opensky/blob/main/docs/costs.md)，2026-12-15 价格，假设 30 条 6 秒语音命令/小时、每条 1 个动作+1 次跟进、每 3 条开新会话）：

| 连接（常规 30 条/小时） | 1 小时 | 8 小时 |
|---|---:|---:|
| **DeepSeek V4.1 Flash · 非高峰** | **$0.02** | $0.20 |
| DeepSeek V4.1 Flash · 高峰（双倍） | ~$0.04 | ~$0.40 |
| Gemini Live · 共享 10 分钟 | $0.63 | $5.04 |
| Gemini Live · 共享 60 分钟 | $3.08 | $24.63 |
| OpenAI Realtime（GPT-Realtime-2.1） | $1.33 | $10.61 |

- DeepSeek 的高峰时段（Opensky 引用）：工作日 UTC 01:00–04:00、06:00–10:00（北京时间 09:00–12:00、14:00–18:00）双倍；**现在 17 点就是高峰**。
- 我们实测的 ¥0.15/复杂任务 ≈ $0.021；看似和 Opensky 的“$0.02/小时”接近，但**口径不同**：他们假定每次只有极短上下文 + 1 个动作 + 1 次跟进；我们的是 DSH 多步任务（系统提示、工具定义、多轮截图）。**所以不能简单说“换 Opensky 便宜 30 倍”**；只有拿同两个任务跑一遍才能回答。可以确认的是：**DeepSeek 这条线本身非常便宜**，贵的永远是 Gemini Live / OpenAI Realtime 的连续视频流（$0.63–3.08/小时）。
- **30 FPS 连续视频 ≠ DeepSeek**：DeepSeek 目前没有原生实时视频流；Opensky / Freefall 接 DeepSeek 时都是**按需截图 + Chat Completions**（所以也不会把 $3.08/h 的实时流成本带进来）。想要“30fps 贾维斯”，目前开源侧也接不回真身 Skydive 的私有实时流；文章自己也说了 1FPS 上限。

## 6. 推荐：先不换主引擎，做一场 A/B；把快的部分抄过来

### 方案 A（我建议，先验证）：拿 Opensky main + DeepSeek 做一次同任务 A/B

1. 独立目录 clone Opensky main（**不是 v0.7.0**），Node 24 → `npm ci` → `npm start`；DeepSeek API key 只填在它自己的设置里。先 `npm run check` + `npm run smoke`。
2. 同一台 Windows、同一个 DeepSeek key，跑同样两个任务：
   - 微信：说「你好小yi，给微信上的主号发你好」→ 是否找对主号、输入「你好」、发送、正确语音汇报；
   - 原神：说「你好小yi，启动原神」→ 找启动器、点击开始、等加载、停在标题界面。
3. 记 4 个数：**成功率 / 用户说完到结束时间 / tokens & 费用 / 是否需要手动救场**；每个任务重复 3 次。再和我们的 14–39s、¥0.15 比。
4. 只有它在**同一个任务**上赢过我们（且稳定），再考虑“换”；否则保留我们，移植下面的快路径。

> 按你之前“先不实测”的提醒，这轮我没有装/跑它。你说可以破例，我就在独立目录做，不动现有 dsh-speakdive。

### 方案 B（不换引擎，收益最大）：把它们的“快路径”移植到 dsh-speakdive

按性价比排序：

1. **本地命令短路**（Opensky）：常见动作 `滚动/打开应用/截图/切换标签` 不进模型，语音转文字后直接执行。这是它们“266ms”的来源；对我们的高频“打开原神/微信”也适用（打开应用本身可以短路，后续步骤仍走模型）。
2. **按需截图**：能靠 UIA/文本判断就不截屏；只把当前窗口、降分辨率送到模型；减少 token/延迟（我们已有部分 CUA 能力，可进一步收紧）。
3. **本地小模型 grounding**（Opensky）：`Qwen3-VL 2B` 在 7 个按钮上 1.14s 全中——适合“点某某按钮”的中文短指令；只在需要找坐标时调用，规划仍交给 DeepSeek。
4. **用户一碰鼠标/键盘就立即作废在途动作**（Opensky 6px 阈值；Freefall 也有 interrupt）：安全感和体验都明显好；我们的 CUA 也应该有硬取消。
5. **逐行流式执行/边说边动**（Freefall）：模型一边写行式命令一边执行；不用等整段计划完成。对复杂任务可能缩时，但实现成本最高，放最后。
6. **试运行 + 危险动作确认 + 密码框不读**（Freefall）：把 safety gate 做在产品层，而不是只靠模型自觉。
7. **DeepSeek thinking off**（两者都做了）：Opensky main 明确对 DeepSeek 关思考；确认我们用 `deepseek-flash` 时也没有多余 thinking 延迟（我们在 v4 文档里用的是 1214；需要看 DSH 配置）。

### 方案 C：直接“用别人做的”？

- 只考虑 **Opensky main + DeepSeek**；**不要 Freefall**（Windows 是终端 preview、无朗读、无菜单栏）。
- 但要做好心理准备：**没有唤醒词**（只能 `Ctrl+Space` 弹 bar）、Windows 0.7.0 的 bug 在 main 修但未发版、main 一天改 183 个文件；你得接受天天更新/自己构建。
- 若要保留「你好小yi」：把我们的 KWS 当作 Opensky 的“热键触发器”（技术可行，但要改他们的 Electron 应用或注入全局热键；比直接抄快路径更绕）。**先 A/B，再决定要不要这个工程**。

## 7. 证据链接

- 文章：[量子位《OpenAI Skydive刚发就被逆向！GitHub光速6.3k星》](https://mp.weixin.qq.com/s/ds4ARRDxvmv2OqgsTOnaLg)
- Freefall：[README](https://github.com/walidboulanouar/freefall) · [v0.2.0 release notes](https://github.com/walidboulanouar/freefall/releases/tag/v0.2.0) · [DeepSeek 选不了 #759](https://github.com/walidboulanouar/freefall/issues/759) · [Windows installer #920](https://github.com/walidboulanouar/freefall/issues/920) · [Windows terminal-first #42](https://github.com/walidboulanouar/freefall/issues/42) · [Windows 无语音播报 #161](https://github.com/walidboulanouar/freefall/issues/161)
- Opensky：[README](https://github.com/saadkamal/opensky) · [v0.7.0](https://github.com/saadkamal/opensky/releases/tag/v0.7.0) · [工程文 inside-opensky](https://saadkamal.github.io/opensky/inside-opensky/) · [成本 docs/costs.md](https://github.com/saadkamal/opensky/blob/main/docs/costs.md) · [Windows #79](https://github.com/saadkamal/opensky/issues/79) · [输入 #106](https://github.com/saadkamal/opensky/issues/106) · [应用白名单 #103](https://github.com/saadkamal/opensky/issues/103) · [Smart App Control #110](https://github.com/saadkamal/opensky/issues/110) · [自定义网关/DeepSeek #102](https://github.com/saadkamal/opensky/issues/102) · [roadmap #144](https://github.com/saadkamal/opensky/issues/144)
- 第三方：[Tokenstrom 对比（12/15，未安装，仅文档/benchmark 分析）](https://tokenstrom.com/posts/skydive-for-free-the-open-source-clones-compared-and-where-local-hits/)
- DeepSeek 官方：[自动电脑操作（V4.1-Flash-1214、`deepseek-flash`、Windows 11 x64 支持）](https://api-docs.deepseek.com/zh-cn/guides/computer_use/) · [V4.1-Flash-1214 发布](https://api-docs.deepseek.com/news/news261214/)
- 我们自己的实测：[BENCHMARK.md](BENCHMARK.md) · [TESTING.md](TESTING.md) · v4 宣传片核对记录

---

*数据快照 2026-12-16 17:00 Asia/Shanghai；不是法律意见，也不构成对第三方项目的安全/合规背书。两个项目都要求屏幕/麦克风权限且无沙箱，正式长期使用前请自行审阅其安全文档与代码。*
