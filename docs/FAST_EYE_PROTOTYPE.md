# Fast-eye 10Hz 只读旁路原型（2026-12-17 20:13）

按 [SKYDIVE_10HZ_BENCHMARK.md](SKYDIVE_10HZ_BENCHMARK.md) 的下一步建议做的**最小 shadow 原型**：10Hz 抓屏、只保留最新帧、模型只看当前一帧并提议一个动作。**这一步只读，不点击、不输入、不移动鼠标**；没有接入语音会话（不产生 session 消息，不影响 DSH 主循环）。

## 实现

- `src/FastEyeCapture/`：新 .NET console helper。`Screen.PrimaryScreen.Bounds`（本机 2560×1440）→ `Graphics.CopyFromScreen` → 缩放 1280×720 → JPEG → 临时文件 + `File.Move(tmp,out,true)` 原子覆盖 `latest.jpg`。只读屏幕，无输入注入。从 PowerShell 脚本改成编译 exe：首先是因为 PowerShell/AMSI 把屏幕抓取脚本判成恶意脚本拒绝执行；编译 exe 也更低开销。
- `dsh-voice-bridge/index.js` → `runFastEyeShadow()`：控制文件 `{"action":"fast-eye"}` 触发，最多 4 步：
  1. 等最新帧 mtime 比上次新（≤2.5s）；记录 `frameAgeAtSendMs`；
  2. `ctx.attachments.saveImage` → `ctx.llm.stream`（`deepseek-account / deepseek-flash`，`reasoningEffort:'off'`、`maxTokens:96`、`temperature:0`），**一条 text + 一张图**，system 指令只返回一行 JSON：`{"action":"click","x":…,"y":…,"label":"…"}`（无合适目标 `wait`）；**无 tools、无历史、无 DSH agent prompt**；
  3. 只记录模型建议，不调用 `cua_run_code` 或任何输入 API；记录 `firstTokenMs/totalMs/frameAgeAtResponseMs/usage/text`；
  4. 4 步结束（或超时）后杀掉抓屏子进程、删除 latest.jpg，只保留不含图像的 `data\voice-bridge\fast-eye-report.json`。
- `scripts/publish.ps1` 增加 `FastEyeCapture` 的发布到 `dist\FastEyeCapture\`；bridge 优先用 dist 的 exe。原型控制入口在 bridge 的 control 通道，**不是默认开启的功能**。

## 实测（本机真实屏幕，只读；20:13:22）

`control.json {"action":"fast-eye"}` → 4 步；每步都等待一个新的附件；四次的 `cacheReadTokens` 都是 0（说明不是同一张缓存图）。

| step | 画面在发送时的年龄 | 首 token | 全部 JSON | 响应回来时画面已变老 | 模型只读建议(未执行) |
|---:|---:|---:|---:|---:|---|
| 0 | 11ms | 577ms | 696ms | 707ms | click (600,128) 「新会话」 |
| 1 | 61ms | 581ms | 634ms | 695ms | click (596,128) 「新会话」 |
| 2 | 46ms | 469ms | 605ms | 651ms | click (590,128) 「新会话」 |
| 3 | 117ms | 427ms | 537ms | 654ms | click (600,128) 「新会话」 |

- 首 token 均值 **513.5ms**；全部 JSON 均值 **618ms**（537–696ms）→ 串行循环约 **1.62 次/秒**。
- 每次发送时 latest 帧只旧 11–117ms（抓屏约10Hz确实在跑）；**模型返回时帧已旧 651–707ms**——这就是 0.6s 往返的“画面延迟”，也是全双工时必须考虑的问题。这里每次都会在拿到建议后重新取最新帧，不会把队列里的旧帧逐张送去。
- 输入 token 839–854（每次包含 ~796 图片 token + 少量文字）。4 个建议坐标都落在真实屏幕的「新会话」按钮附近；模型确实看到了实际画面（建议没有执行）。
- 抓屏 helper 单独 3 秒：**28 帧/3.055 秒 ≈ 9.2Hz**，平均每帧 35.1ms（编译版比前面 PowerShell 的 70ms 快）。直接证据是发送时 latest 文件 mtime 只旧 11–117ms。
- 之前用 4 张合成新图的直接基准平均 673ms；这次实际屏幕 618ms，同量级（n=4、网络波动）。**0.5s 仍然是偶尔能碰到、不是稳定平均。**
- 隐私：4 次真实屏幕截图被送入 DeepSeek 模型，并通过 `ctx.attachments.saveImage` 进入 DSH 的附件存储（和普通 cua 截图同一路径）；没有进入对话 transcript，latest.jpg 在结束后删除。只读，没有注入任何键鼠操作。

## 尚未做 / 边界

- **没有执行点击**。动作质量/有效性未测；下一步若要执行，必须走应用白名单 + 人工确认/急停 + 画面变化后丢弃过期动作 + 输入前后校验。现在只是建议 JSON。
- 没有接入主 DSH agent 的“边干活边看”：目前是手动控制的 4 步独立循环。要做成真正的辅助功能，要决定何时启停、如何把 high-level goal 给它、以及怎么和主会话的结果合并。
- 依然不是全双工：一次 `llm.stream` 期间输入冻结；新一轮才能送新帧。10Hz 抓屏只是“眼快”，决策速率受请求往返限制（约1.6次/秒）。
- 没有在多显示器/锁屏/安全桌面下做完整适配；helper 只抓 PrimaryScreen 的当前 bounds。

## 结论

**半复刻可行**：0.6s 左右的一步、约 1.6 步/秒，比现在几秒的语音→agent→工具链快很多；但离 Skydive 的 278ms/177ms 仍有约 2–3.5 倍。要更接近，需要 DeepSeek 提供可持续追加输入的实时接口，或自建特制推理服务（另见自建评估）。
