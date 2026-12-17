# 10Hz 视觉循环最小基准（2026-12-17 20:08）

问题：Skydive 的 30fps 连续视觉做不到；如果降到 **10Hz 截图**，用 DeepSeek 的视觉模型复刻一个「看见屏幕→返回一个动作」的循环，能不能行？用户要求先做最小测试，且不要影响电脑正常使用。

**边界**：这次**没有读取/上传用户桌面，也没有移动鼠标键盘**。图片是本地用 System.Drawing 画的 4 张 1280×720 合成界面（设置页 + 一个「保存」按钮，4 个不同位置，避免图片缓存导致偏快）；另做了一轮同样画面的 640×360 版本。只测「看到图→模型给出一个坐标 JSON」的模型往返；**没有执行点击 / 没有 DSH agent / 没有工具 schema / 没有历史消息 / 没有系统截图开销**。

## 方法

- 直接调用 DSH Host `ctx.llm.stream`，实际选中的 provider/model 为 **deepseek-account / deepseek-flash**，`reasoningEffort:'off'`，`maxTokens:64`；
- system 只有一句「桌面视觉定位器，只返回一行 JSON 坐标」；user 是「点击『保存』按钮，只返回坐标 JSON」+ **1 张图片 attachment**；
- `ctx.attachments.saveImage` 保存合成 JPEG；4 张图分别不同位置，保证 **cacheReadTokens=0**（每张都按新图处理）；
- 每次调用串行：从发起 `llm.stream` 到第一个 text-delta、到 `finish` 全量结束，均用 `Date.now()` 计时；结果写 `data/voice-bridge/vision-bench.json`（本测试文档同轮数据也贴在下面）。
- 截图可行性另测：`Screen.PrimaryScreen.Bounds=2560×1440`，用 PowerShell/System.Drawing `CopyFromScreen` → 缩到 1280×720 → JPEG 到内存，8 次，**只测耗时、不保存也不上传内容**。

### 1280×720 新图结果（主结果，n=4）

| 第几次 | 首 token | 全部结束 | 返回动作 | usage |
|---:|---:|---:|---|---|
| 0 | 609ms | 753ms | `{"x":989,"y":613}` | input 807 / cache 0 / output 9 |
| 1 | 510ms | 626ms | `{"x":389,"y":610}` | input 799 / cache 0 / output 9 |
| 2 | 422ms | 560ms | `{"x":989,"y":230}` | input 815 / cache 0 / output 9 |
| 3 | 675ms | 752ms | `{"x":385,"y":330}` | input 812 / cache 0 / output 9 |

- 首 token：均值 **554ms**（422–675ms）
- 全部结束：均值 **673ms**（560–753ms）→ 串行循环约 **1.49 次/秒**
- 每张图约 26.7KB、~800 input tokens（含文字）。4 个坐标都与合成界面里「保存」的大致位置对上。

### 640×360 新图结果（检验小图能否稳定进 0.5s）

4 张不同位置的小图，`reasoningEffort:'off'` 同上；inputTokens ~417–422，cacheRead=0。

| 第几次 | 首 token | 全部结束 | usage input |
|---:|---:|---:|---:|
| 0 | 660ms | 732ms | 419 |
| 1 | 507ms | 543ms | 416 |
| 2 | 648ms | 681ms | 422 |
| 3 | 431ms | 537ms | 417 |

首 token 均值约 562ms；全部结束均值约 **623ms**（537–732ms），约 **1.61 次/秒**。分辨率降到 1/4、图片 token 从 ~800 降到 ~420，总时间只少约 50ms（n=4、网络有波动）；**瓶颈不是图片大小，主要是每次来回的模型/网络延迟。**

### 图片不变的缓存对照

同一张 1280×720 图连续 4 次：`totalMs` 依次 327 / 508 / 435 / 623ms，第一次 cacheRead=0，后三次 cacheRead=640（inputTokens 156），说明重复图会被前缀缓存。因此上面的 4 张**不同**图片结果才是「屏幕一直在变」的公平基线。

### 本地 10Hz 抓屏可行性

- 2560×1440 → 缩放 1280×720 → JPEG：8 次耗时 **98/61/70/69/68/67/64/63ms，均 70ms**。
- 这是未优化的 PowerShell + GDI `CopyFromScreen` 路径；C# 复用 Bitmap / DXGI / GPU 编码还能更好，但 10Hz（每帧100ms预算）已经比较紧；要产品化应做固定缓冲区并后台抓取，不能每帧新建全屏 Bitmap。
- 这轮只测抓屏本身，未把真实桌面帧送模型；抓屏过程中把 Bitmap 释放了，没有留存用户画面。

## 结论

1. **单次「新截图→一个动作 JSON」在 deepseek-flash 上大约 0.55–0.75s 完成（均值约 0.67s）**。最快的一次总分 0.56s，**0.5s 是偶尔能碰到的下界，不是能稳定承诺的平均值**；即使缩小到 640×360 也没稳定到 0.5s。
2. 再叠加约 70ms 的本地抓屏（若用优化实现可降低）、JSON 解析与本地执行，一个**独立旁路循环**现实值大概 **0.7–1.0s 一步**，约 **1–1.5 次/秒**；和 Skydive 官方 avg reaction 278ms（默认）/177ms（最快）还有约 2–4 倍差距。
3. **10Hz 采集能做，但不会变成 10Hz 决策**：截图可以 10Hz 采，模型调用是同步的一次往返（约 0.6s），期间只能保留最新帧；否则帧会排队变旧。10Hz 仍是合理的目标（比 1fps 好很多），但需要「只取最新帧、旧帧丢弃、不同时调用、画面变化才发」的调度，不是把 10Hz 帧都送出去。
4. **限制仍是输入形式，而不是多模态不够**：DeepSeek 官方图片 API 是一次完整请求的图片输入（每张最多约1024 token），请求期间不能追加新帧；DeepSeek 的 computer use 也是截图→工具→下一轮。若要做真正的全双工/持续帧，需要厂商的实时输入 API 或自建特制 inference 服务，不是插件层能凭空补齐的。
5. **值得做的「半复刻」**：把感知拆成独立快循环（10Hz 本地抓屏 + 最新帧槽 + 仅发送当前帧给 deepseek-flash + 小 JSON 指令 + 本地执行 / 丢弃过期动作），并把高频确定性动作留在本地。目标可以设 **第一动作 0.7s 左右**，不是幻想0.28s。它还能躲开 DSH 35 个工具 schema/agent 循环的额外开销（本次基准已经是这个旁路形态的模型部分）。

## 相关来源

- [OpenAI《Meet Skydive》](https://openai.com/index/meet-skydive/)：实时桌面视频、音频 token、动作执行期间持续看屏；17×/26× 是 action speed 而非整任务。
- [gaocegege：Codex 里的 Skydive 是如何实现桌面端 Computer Use 的](https://gaocegege.com/Blog/genai/codex-skydive)：第三方对 macOS 客户端的静态逆向（WebRTC、30fps H.264、增量 commands/input.nack 等；非 OpenAI 官方）。
- [DeepSeek API 图像理解](https://api-docs.deepseek.com/zh-cn/guides/vision/)：图片通过 `image_url` 单请求输入，每图约≤1024 token；无实时视频/音频会话。
- [DeepSeek API 自动电脑操作](https://api-docs.deepseek.com/zh-cn/guides/computer_use/)：客户端执行结果返回模型，再决定下一步的循环。

复现入口：测的是临时加到 `dsh-voice-bridge` 控制通道里的 `runVisionLatencyBench`，测完已还原 index.js（不留在生产 bridge，避免被误触发）；合成图与结果在 `data\_bench\` / `data\voice-bridge\vision-bench*.json`（data 已 gitignore）。
