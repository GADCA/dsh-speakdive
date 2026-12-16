# 成本、速度与 OpenAI 对比（2026-12-16 实测）

> 所有数字都来自本机真实语音会话，不是估算的 demo 数据。  
> 测试环境：Windows 11 x64，DeepSeek Harness 0.3.0-rc.2，模型 **DeepSeek V4.1 Flash 1214**（`deepseek-flash`），Edge-TTS 晓晓。  
> 原始记录：`work`（未提交）里的 DSH 会话日志、`VoiceWake` 日志；下文给出可复核的统计口径与公式。
>
> **2026-12-16 晚补记**：本文是**速度改造前**的基准。之后语音会话改为 `minimal` preset（35→4 工具、首步 input 15,875→2,654–2,890 tokens）、固定 `reasoningEffort: off`、去掉判档 LLM，并落地本地开 app 快路径和 CUA 速查；拆解与前后对照见 [SPEED_TEARDOWN.md](SPEED_TEARDOWN.md)。

## 一句话结论

| 指标 | 实测 / 说明 |
|---|---|
| 后台待机 | **¥0 / 0 token**：本地 KWS 持续监听，不调用模型；空闲 5 分钟后自动卸载 ASR |
| 单任务成本 | **约 ¥0.15 对外口径**；19 个多步任务实测 **中位 ¥0.06、均值 ¥0.10**，区间 ¥0.06–0.28 |
| 模型执行速度 | 19 个多步任务 **平均 33.7 秒**；常见微信发送 14–28 秒、启动原神约 39 秒 |
| 语音端到端 | 用户说完 → 助手语音播报结束：微信 **23–37 秒**、原神 **47–52 秒**（含 TTS） |
| 成本价目 | DeepSeek V4.1 Flash **高峰**：输入 ¥2、输出 ¥8、缓存命中 ¥0.04 / 百万 token（闲时约半价） |

**口径说明**：¥0.15 是用于传播的保守整数；按实测账本，多数任务更便宜（中位 ¥0.06）。  
「待机免费」指不产生模型 / API 费用，不含电费与硬件折旧。  
速度是**常见桌面任务**的实测，不是 OSWorld 这类统一基准，不能与 Skydive 的 OSWorld 成绩直接换算成“百分之多少”。

## 1. 单任务成本：怎么算的

DeepSeek 官方价目（2026-12-16 查询，单位：人民币 / 百万 token）：

| 时段 | 输入（缓存未命中） | 输入（缓存命中） | 输出 |
|---|---:|---:|---:|
| 高峰（工作日 09:00–12:00、14:00–18:00） | ¥2.00 | ¥0.04 | ¥8.00 |
| 闲时 | ¥1.00 | ¥0.02 | ¥4.00 |

来源：[DeepSeek V4.1 Flash 发布页](https://www.deepseek.com/news/deepseek-v4-1-flash/)、[DeepSeek API 定价](https://api-docs.deepseek.com/zh-cn/quick_start/pricing/)。

计算公式（逐 turn 汇总 `assistant/message` 里的 `usage`）：

```
成本(元) = inputTokens × 2.00 / 1e6
         + outputTokens × 8.00 / 1e6
         + cacheReadTokens × 0.04 / 1e6
```

测试时段为高峰，故未使用闲时折扣。**统计样本**：2026-12-15 至 12-16 的语音会话中 **48 个 `completed` turn**，总成本 **¥2.326**，平均 **¥0.048**，中位 **¥0.014**。  
**19 个多步桌面任务**（`tool/call ≥ 3`，即真正看屏点击/发消息/开游戏）：平均 **¥0.103**，中位 **¥0.060**，均值耗时 **33.7 秒**。

代表性 turn：

| turn | 任务 | 步数 | 模型耗时 | 成本 |
|---:|---|---:|---:|---:|
| 49 | 微信约主号吃饭（发送） | 4 | 14.0 s | ¥0.049 |
| 46 | 给文件传输助手发消息 | 4 | 21.4 s | ¥0.058 |
| 48 | 微信约主号吃饭（发送） | 6 | 28.3 s | ¥0.077 |
| 34 | 给微信主号发「你好」（视频里那次） | 6 | 21.6 s | ¥0.057 |
| 35 | 启动原神到标题界面（视频里那次） | 6 | 39.1 s | ¥0.057 |
| 44 | 让 Codex 续跑任务（复杂 16 步） | 16 | 80.7 s | ¥0.279 |
| 41 / 42 | 纯追问（无工具） | 1 | 0.9 s | ¥0.007–0.009 |

所以对外说 **「单任务约 ¥0.15」是保守口径**：常见轻任务只要几分钱；16 步复杂任务约 ¥0.28。  
如果按闲时价，成本还会再降约一半。

## 2. 速度：实测两个口径

### 2.1 模型执行段（`turn/start` → `turn/end`）

- 19 个多步任务：平均 **33.7 秒**，实测区间 **14.0–80.7 秒**；常见微信发送 **14–28 秒**、启动原神 **39.1 秒**。
- 48 个 completed turn（含闲聊、追问、失败重试的前置探索）：中位 3.9 秒、均值 14.8 秒。

### 2.2 用户说完 → 助手语音播报结束（`FINAL #n` → `assistant reply spoken`）

VoiceWake 日志实测：

- 微信发送：**22.7–36.7 秒**（含模型执行与 TTS 播放）
- 启动原神：**47.1–51.5 秒**

其中 TTS 播放时长通常 5–8 秒，Edge-TTS 的排队与网络延迟会波动。

### 2.3 为什么不写“达到 OpenAI 的 80%”

OpenAI 的 Skydive 公开成绩是 **OSWorld 2.1 平均约 2 分钟/任务**；我们的 14–39 秒是**常见轻量桌面任务**（发一条微信、启动一个游戏）。  
任务难度、基准、计费、是否含 TTS 都不同，**不能直接相除**得出“80% 速度”。本片只展示可复核实测值，并注明“不同 benchmark，非严格对比”。

## 3. OpenAI 最新发布的到底是什么（2026-12-16 查证）

### 3.1 最新模型：GPT-6.3 Astra（2026-12-12）

- OpenAI 官方：**迄今速度最快的前沿模型**；API 的 Standard / Fast 模式服务速度提升 **25%**。
- 第三方 [Artificial Analysis](https://artificialanalysis.ai/models/gpt-6-3-astra)：输出约 **64 tok/s**、首个答案 token 延迟约 **103 秒**（该指标随推理档位/请求差异很大）；[OrcaRouter 观测](https://www.orcarouter.ai/zh-CN/blog/gpt-6-3-astra-review) 过去 7 天中位 TTFT 5.7 秒、输出约 100 tok/s。
- 结论：它的“快”是**模型 token 吞吐/首答速度**层面的快；和“语音→操作电脑→语音汇报”的整任务延迟不是同一个指标。

### 3.2 同赛道新品：Skydive（2026-12-14）

OpenAI 把“电脑操作”单独做成了产品；对标意义比模型跑分更直接：

| 项目 | OpenAI Skydive（官方 / 2026-12-14） |
|---|---|
| 定位 | 语音/打字操控 Mac 桌面；官方称速度 10×+ |
| 速度 | OSWorld 2.1 每任务约 **2 分钟**（此前约 11 分钟，5×+） |
| 平台 | **仅 macOS 26+ 的 ChatGPT 桌面 App**；官方明确说 Windows 升级 Pro 也用不了 |
| 价格 | Pro 100 **$100/月**、Pro 200 **$200/月**、Pro 500 **$500/月**（另有 Business Premium） |
| 每周额度（全部额度用于 Skydive 的官方估算） | **5h / 10h / 25h**；Pro 500 最快档仅 **2.7h/周**；Business Premium 5h |
| 监听计费 | **后台监听也扣额度**，即使不说话 |
| 超额 | 按秒计 credits：默认 50 credits/分钟、最快 500 credits/分钟 |
| 折合小时成本 | Pro 200：$200 ÷ (10h/周 × 52/12) ≈ **$4.62/小时 ≈ ¥33/小时**（按 7.1 汇率约算） |

来源：[OpenAI《Meet Skydive》](https://openai.com/zh-Hans-CN/index/meet-skydive/)、[Help Center《Using Skydive on your Mac》](https://help.openai.com/en/articles/20001745-using-skydive-on-your-mac)、[OpenAI ChatGPT Pro tiers](https://help.openai.com/en/articles/9793128-about-chatgpt-pro-tiers)。

> 网上有“Pro 每周 80 小时”的说法；我们在 OpenAI 官方页面**没有找到这个数字**。官方对 Skydive 的口径是 **5/10/25 小时/周**（最快档 2.7h），所以片子和本文都采用官方数字。

### 3.3 我们相对它站在哪

| | OpenAI Skydive | dsh-speakdive（本项目） |
|---|---|---|
| 平台 | 仅 macOS 26+ | **Windows 11 x64** |
| 待机监听 | 后台监听也扣每周额度 | **本地唤醒，0 token，不花钱** |
| 花钱方式 | $100/月起订阅 + 周额度 + 超额 credits | 自带 DeepSeek API Key，**按量付费** |
| 典型成本 | 折算约 $4.62/小时 | **约 ¥0.15/任务**（中位 ¥0.06） |
| 常见任务耗时 | OSWorld 2.1 ≈ 2 min/任务 | 实测 14–39 s（**不同 benchmark，不可直接换算**） |
| 开源 | 闭源商业订阅 | **MIT，社区项目** |

## 4. 同类社区项目

同一方向已经有一批开源 / 社区项目：

- **UI-TARS Desktop**（字节跳动，Apache-2.0）：本地 GUI Agent，跨 Windows/macOS/Browser。
- **ai-os-desktop**：本地 sherpa-onnx 唤醒 + DeepSeek ASR + 桌面操作 + 语音汇报。
- **Dodaios**：本地 agent OS，语音/聊天驱动，支持自带模型。
- **Omnipilot / AnovaX / Legato / Project JARVIS** 等：各有侧重（MCP、多 Agent、浏览器、跨平台）。
- **Freefall**（Walid Boulanouar，MIT，2026-12-15）：Skydive 的开源平替，支持 DeepSeek (`deepseek:deepseek-flash`，关 thinking) / Ollama / 任意模型；有安全门、dry-run、private mode、MCP。**Windows/Linux 是终端 preview**（无菜单栏 App、无语音播报、无无障碍树），主产品是 macOS 14+ Apple silicon。
- **Opensky**（Saad Kamal，MIT，2026-12-15）：**唯一提供三端签名安装包**的平替；本地命令短路（滚动 ~266ms）、按需截图、本地 Qwen3-VL 2B（7/7 按钮、1.14s）、`Ctrl+Space` bar、本地 Whisper。**DeepSeek 原生接入只在 main（v0.7.0 安装包没有）**，需源码构建或用 OpenAI-compatible 网关；0.7.0 的 Windows 还有若干 main 已修、未发版的 bug。

> 2026-12-16 17:00 的详细对比、DeepSeek 兼容性、成本/速度口径、Windows issue 与 A/B 试跑方案：[docs/ALTERNATIVES.md](ALTERNATIVES.md)。

dsh-speakdive 的差异点不是“又一个通用 Agent 框架”，而是把 **Windows 常驻语音链路** 串成一个完整原型：
本地 KWS（离线、0 token）→ 本地 SenseVoice → DeepSeek Harness 的 CUA → Edge-TTS 晓晓语音汇报 → 插件 / 一条命令安装；并公开实测成本与速度。

## 5. 唤醒词与品牌风险

华为持有其智能语音助手名称相关的多个类别商标（第 9、35、38、39、42、43 类等）；公开判例中，他人使用与华为智能助手同音的名称称呼自家助手、并暗示与华为有关联，被认定构成商标侵权及不正当竞争（浙江衢州中院，2025，判赔 110 万元）。

为避免直接使用该商标文字，本项目统一把**显示与文本唤醒词**改为 **「你好小yi」**：

- 口语读音保持 xiǎo yì 不变；KWS 的拼音 token 不变；
- 内部 ASR 容错仍接受同音转写（含旧写法），不影响识别；
- README 明确：独立社区项目，与华为及其他厂商无关，不暗示认可或授权。

**这不构成法律意见**。文字改为“小yi”降低了直接使用商标的风险，但读音仍相同；如果未来商业化或投放，建议改名读音或咨询专业律师。

## 6. 复现方法

1. 在 DSH 会话日志（`~/.dsh/sessions/.../session.v4.jsonl.zstd`）里，对每个 turn 汇总 `assistant/message` 的 `usage`，套上面的公式。
2. 由 `turn/start`、`turn/end` 的 `time` 字段（毫秒）算模型段耗时。
3. 由 `logs/voicewake.YYYY-MM-DD.log` 的 `FINAL #n` 到 `assistant reply spoken` 算语音端到端。
4. 原始 `bridge.log` 的 `turn N end ... dur=...ms` 可交叉核对。
