# FastEye / Fast 模式重做记录（2026-12-17 21:20 起）

## 状态

- **Fast 模式菜单已禁用**（`Fast 模式（重做中 · 暂不可用）`, Enabled=false），VoiceWake PID23784 (21:20 启动)。别在达标前重新开放。
- 真实使用失败复盘见 `FAST_EYE_MODE.md` 和 `TESTING.md` §11.19/11.20：15条指令只有2次明确成功的窗口操作；4次发出点击；B站点击后的截图仍为新建标签页；ASR 把 Edge/DeepSeek 等听错；只抓主屏漏了第二块1152×2048屏；我们的“CLICKED”日志只是发点击，没做验收。
- 1214 CUA 官方能力（OSWorld V2.1 83.3*）依赖 Agent 框架的“读屏→工具→结果回传→下一步”回路，我们的单帧猜坐标没有用上。重新设计必须保留 DSH CUA 回路作为可靠路径。

## Round 1（2026-12-17 21:25）已完成

- `FastEyeCapture.exe --image-diff before.jpg after.jpg`：System.Drawing 采样每4px，RGB差>45计数，返回 `{ok, changedPct, sampled}`。用前一轮真实失败图验证：
  - B站点击前 `e372…` → 点击后 `7646…`：**changedPct=1.13%**（仅地址栏 placeholder 变了，页面仍新建标签页）→ 低于2.5%阈值，判失败。
  - 不同页面 `24ef…` → `e372…`：**33.46%** → 判有实际变化。
- `handleFastEyeVoiceClick`：只有 `usingLiveFrame` 的点击（FastEye 模式活动中的实时 watcher 帧）才验收：click 前存 `verify-before-*.jpg`；点击后最多等1.2s拿新帧写 `verify-after-*.jpg`，跑 `--image-diff`；`changedPct < 2.5` /没有新帧 → 不写“好，点好了。”，返回 false（日志 `VERIFY FAILED ... fallback to DSH instead of claiming success`）。两个临时图在 finally 清理。无 watcher 的一次性快路径暂不验收。
- `handleFile` 的 Fast 模式分支：**不再调用单帧 planner 后直接回“没看清”**。快路失败/没把握/验收失败后写日志 `fast path did not verify; fallback to DSH 1214 CUA (no fake success)`，继续走原 DSH session-controller 投递（正式 CUA，多步、反馈；日常模式同一套）。Fast 菜单此时仍禁用，所以这条新回退还没在真实语音中使用；之后达标才会重新开放菜单。

## 尚未完成（必须继续）

1. 点击验收需要更可靠的语义判断（阈值只能筛掉 B站那种小变化；卡仍可能误判）。考虑给模型同时看前后图判“是否达到目标”，以及点击重试。
2. UI Automation/OCR 文本匹配 + ASR 热词/同音纠错（Edge/A浏览器/age浏览器；DeepSeek/DeepSeek Harness 等）。
3. 高分辨率/裁剪截图，多显示器（Screen.AllScreens）；当前 watcher 只抓 PrimaryScreen 1280×720。
4. 用一个**轻量但真实的 1214 CUA harness**替代单帧 planner（保留读屏→动作→回传→下一步）。至少先把 DSH CUA 作为 Fast 快路失败后的可靠兜底实装并验证。
5. 真实语音指令回归集（至少包含上一轮15条失败句、成功句和空白/停止语），定量通过门槛；未达标 Fast 菜单继续禁用。
6. 更新 docs/菜单提示/rollback tag。
