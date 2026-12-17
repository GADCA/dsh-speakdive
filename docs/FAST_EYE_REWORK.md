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

## Round 2（2026-12-17 21:30）ASR 错词 → 本地 app / 窗口动作

- `normalizeFastTarget` 新增剥离开头的「下面的/上面的/左边的/右边的/中间(的)」等指示词（之前只剥「我下面的」开头，所以「点击下面的A浏览器」目标仍是“下面的A浏览器”）。
- `DEFAULTS.localApps.edge.aliases` 增补 ASR 误听别名：`a浏览器`、`age浏览器`、`艾吉浏览器`、`a级浏览器`（原已有 edge/edge浏览器/微软edge/微软浏览器/浏览器）。
- 新 `fastAppIdForTarget(target)`：完全匹配本地 app 别名时把 `click` 改为 `open`（点击 Edge/微信等应用名优先做窗口激活，而不是在截图里找一个可能叫不出名字的图标）。`handleFastEyeVoiceClick` 的 open 分支用 appId 作为窗口查询词（edge 可匹配 msedge 进程），窗口未找到时直接用 `config.localApps[id]` 的 path/args 本地 `spawn`（还是 0 token，不是 DSH）。
- 新解析 support：「把微信给我点出来」「我微信都不见了呀，把微信给我点出来」里的“把 X 给我点出来”，以及 点出来/弄出来/调出来/切出来 → open；只要句子里含该片段就能抓到，不要求整句以“把”开头。
- 解析回归（node 直接跑抽取的 normalize/parse 函数，含 edge 误听别名；结果）：点击下面的A浏览器 → open A浏览器；点击下面的age浏览器 → open age浏览器；我微信都不见了呀，把微信给我点出来 → open 微信；点击微信里面的公众号 → click 公众号；点击爸爸 → click 爸爸；点击阅读 → click 阅读。production 的 fastAppIdForTarget 还会把 A浏览器→edge、微信→wechat（config 没 localApps 时用 DEFAULTS），本测试脚本只注入了 edge。
- 已 reload voice-wake-bridge（no build 需要）。Fast 菜单仍禁用。剩余：OCR/UIA、高清/多屏、真实 CUA harness、真实语音回归。

## Round 3（2026-12-17 21:25）多显示器 + 高清截图

- `FastEyeCapture` 新参数 `--all-screens`：用 `Screen.AllScreens` 取 union bounds；本机主屏2560×1440(0,0)+竖屏1152×2048(-1152,-153) → 虚拟屏 **3712×2048，原点(-1152,-153)**。`Graphics.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size)` 一次抓全；.meta 新增 `screenX/screenY`，原有 screenWidth/Height=union。
- VoiceWake `StartFastEyeWatcher` 与 bridge one-shot capture 都改传 `--all-screens --width 1920 --height 1060`（比旧1280×720略高，仍保留两个屏；按3712:2048比例，避免旧1920×1140的纵向拉伸）。实测输出文件1920×1060，.meta `screenX=-1152,screenY=-153,screenWidth=3712,screenHeight=2048`；10Hz抓屏约73.6ms/帧（以前主屏1280约35ms）→ 10Hz下占CPU上升但可到。没有读取/发送任何测试截图内容到模型；临时真实截图已删除。
- bridge三处坐标换算现在加屏幕原点：`sx = screenX + x*screenWidth/frameWidth`; `sy = screenY + y*screenHeight/frameHeight`。旧 `.meta` 无 screenX/Y 时回落0；旧主屏帧不受影响。`--window-action` 窗口枚举不受多屏影响（已拿全屏 union）。
- 部署：build 0 errors，publish 后重启 VoiceWake **PID35336 (21:23:59)**、bridge reload。Fast 菜单仍禁用。**尚未在第二屏真实目标上端到端点击验证**；它是下一轮回归测试的一部分。

## Round 4（2026-12-17 21:34）可重复的解析回归套件

- 新增 `scripts/fast-eye-parse-regression.mjs`：抽取 **真实** `normalizeFastUtterance/normalizeFastTarget/parseFastVoiceIntent` 函数跑 15 条用例，不调用模型/不抓屏/不发音。覆盖上一轮全部真实失败句（A浏览器/age浏览器、把微信给我点出来、DBC harnessness、paperthink、deept等）、成功点击句、窗口最小化/退一下、以及“把音量调小”仍不误伤。
- 本轮运行：**15/15 passed**（命令 `node scripts/fast-eye-parse-regression.mjs`）。测试用的 edge/wechat 别名与生产 DEFAULTS 一致（testConfig 里这两组名模拟当前配置）。
- 这只是语法/路由层的回归，不是任务成功率。Fast 菜单仍禁用；点击验收阈值与多屏偏移的端到端测试、真实 CUA 成功率回归还没完成，不能宣称正式可用。

## Round 5（2026-12-17 21:40）确认 DSH 1214 CUA 的接入面（为下一步轻量 CUA loop）

- 通过 `cordis_inspect` 只读确认了我们可用的接口（未执行任何工具/未改状态）：
  - `ctx.tools.execute(input: ToolBatchInput): Promise<ToolBatchResult>`。
  - `ToolBatchInput = { calls: ToolCallBlock[]; signal: AbortSignal; maxParallelToolCalls?; agent?: Agent; toolStep?: ToolStep; log?: {turn, step} }`；`ToolCallBlock = { type:'tool-call'; id: ToolCallId; name: 'cua_run_code'; arguments: string(JSON) }`。返回 `results`（含 content/isError）、`additionalContexts`、`concluded`。
  - `cua_run_code` 的入参为 `{ code: string, description: string, timeoutMs?: number, ... }`（TypeScript 程序，`cua` 全局已就绪，可能需要 screenshot/read/cua.* 等）。完整 schema 已保存在本 session spill。
  - `ctx.tools.get('cua_run_code', scopeKey)` 可拿 ToolDefinition；`ToolStep.capture(tools.getAll, agent)` 可以固定声明，保证 model step 的 tools 齐全。
  - 还有 `ctx.computerUse` provider registry（不是注册表声明工具；不能直接调用业务方法）。
- 因此下一步的“轻量 CUA harness”不必再自己造鼠标/截图：可直接用 DSH 的 **cua_run_code**，由 deepseek-flash-1214 产出 tool-call，然后 `ctx.tools.execute` 回传结果。待实现，需要先写一个仅给 `cua_run_code` 的小 loop（无 35 工具）并验证与 DSH 的权限/审批/session 日志兼容。
- 本轮仅完成 API 验证与设计；**没有新增启用功能**，Fast 菜单仍禁用。下一步：实现最小 `runFastCuaLoop`（最多1-2步），先在安全目标（Notepad/阅读）上测，达标后再开放。

## Round 6（2026-12-17 21:27）重新开放 Fast：快眼优先 + 1214 CUA 兜底

- 重做决定：放弃“Fast 绝不走 DSH”的纯单帧路线（真实成功率不合格，已复盘）。**Fast 现在是“快眼优先、必须验收、失败自动回退 DSH 1214 CUA”**；这是正式可用的 1214 回路（之前 DSH 多步 CUA 跑通过）。
- 菜单重新可用，文字 **「Fast 模式（快眼优先 · 1214 CUA 兜底）」**；ToolTip 说明验收+回退。`TrayContext` 重启为 **PID31568 (21:27:12)**，bridge reload。
- `handleFile` 路由：`if (fastEyeMode === 'fast' || (fastEyeMode !== 'daily' && config.fastEyeVoice !== false))` 尝试快眼；**daily 模式不再尝试单帧快路，直接 DSH**。Fast 模式先 `handleFastEyeVoiceClick`（自然点击/窗口快操作；live watcher 帧点击后有2.5%图差验收）；若返回 false（没把握/验收失败/窗口没匹配）日志 `fast path did not verify; fallback to DSH 1214 CUA`，随后继续原 DSH session-controller 正式回路。`handleFastModeVoice` 单帧 planner 不再调用（保留死代码但无路由——后续清理）。成功快路返回 true（有验收才会写“好，点好了。”）；DSH 回退不会假报成功。
- 结合前面：多屏高清 capture/meta offset、ASR别名、窗口/app快操作、parser15/15回归、image-diff离线验收都仍在。**真正“1214 CUA harness轻量 loop”尚未写；现在只是恢复了 DSH 原生的完整 CUA 回路作为 Fast 的兜底**，所以速度不会始终0.6s，但可完成率不再靠单帧吹。
- **尚未进行**：重新开放后的真实语音端到端回归（成功数/速度）、点击验收阈值实测调参（2.5%）、Fast窗口/第二屏真实点击。**本轮不把 objective 标为 complete**。下一次应先无干扰地测一轮（测试时停 VoiceWake，防续听误收现场话）。

## Round 7（2026-12-17 21:29）第一次无干扰端到端回归：Fast 快路失败，但 DSH 1214 CUA 兜底成功

- 测试方法（避免自动续听误收现场语音）：停 VoiceWake；手动启动 `FastEyeCapture --all-screens --width1920 --height1060` watcher 并写 `fast-eye-mode.json={"mode":"fast","active":true}`；启动一行文字的 Notepad；用 inbox 发文本 **「点击文件」**。全程不通过麦克风、不播放 TTS；测完清洁状态并重启 VoiceWake **PID36468 (21:30:04)**，无旧 reply 重播。
- 快路日志：`fast-eye voice: verb=点击 target="文件" first=954ms total=1004ms frame=live usage={inputTokens:1267,outputTokens:5,...} text={"action":"wait"}`
  → `fast-eye voice: no confident location, fallback to DSH` → `fast mode: fast path did not verify; fallback to DSH 1214 CUA (no fake success)`。**Fast 快路这次没有发出点击**（视觉模型在1920×1060双屏图里对可见的 Notepad「文件」菜单返回 wait）。
- 回退日志：DSH turn42，**8 steps / 22.548s / firstText22.462s**，通过 `cua_run_code` 终于点开「文件」菜单并回「记事本的“文件”菜单已经点开了。」。→ 1214 CUA 兜底确实工作（成功），但**不是快**：22.5s；且 Fast 模式仍靠 DSH 才能做成。
- 结论：端到端回归 1个案例：**快路失败(0/1)，CUA兜底成功(1/1)但耗时22.5s**；不满足“Fast 感”。多屏1920宽可能让模型看得更差（此前1280主屏能点「阅读」）。下一步应对比 1280主屏 / 1920主屏 / all-screens 对同一 Notepad「文件」的 grounding，并考虑截图缩回1280或先 active-screen；必要时增加 retry/模型判验收后的重试；Fast 菜单虽已开放但必须向用户说明当前体验未达标。

## Round 8（2026-12-17 21:32）更正 Round7 并完成干净对照

- **更正 Round7**：回看日志 DSH 曾写「唤起最小化的记事本」；Round8 还发现上轮遗留的 Notepad 窗口（`Start-Process notepad.exe` 返回的是启动器 PID，实际窗口进程不同，之前只杀了启动器）。因此 Round7 的“视觉模型连可见的『文件』都 wait、1920并屏所以更差”的结论**作废**——目标未确实可见。Round7 只保留可证实部分：快路 wait 后确实回退 DSH CUA，并在22.5s内完成。
- 清理所有遗留 Notepad（21:20后启动的全部 Stop-Process）。**干净对照（VoiceWake停止/无 TTS/无自动续听）**：先经 `FastEyeCapture --window-action activate --query notepad` 把它提到前台（minimizedBefore=false），再 inbox「点击文件」：
  - **1280×720 主屏 watcher** → `fast-eye voice: ... first=589ms total=756ms ... {"action":"click","x":55,"y":73,"label":"文件"}` → `VERIFY after click diff={"changedPct":25.1,...} afterMs=201` → `CLICKED screen=(110,146) total=888ms` → 写 reply「好，点好了。」（e2e=2514ms，包含TTS生成）。**第一次干净的 Fast 快路验收成功**。
  - **1920×1060 all-screens watcher** 同一个可见 Notepad、同一句 → `first=883ms total=1012ms ... {"action":"wait"}` → 自动回退 DSH turn44，2 steps / 6.85s，回「文件菜单已经展开了。」→ **并屏快眼视觉变差是真实的；回退正常**。
- **决定**：生产 watcher 和 bridge one-shot capture **回退主屏1280×720**（只去掉 `--all-screens` 调用和1920尺寸；`FastEyeCapture --all-screens` 能力保留、screenX/Y偏移保持）。多屏目标在 Fast 由 DSH CUA 处理，不靠并屏快眼。重启 VoiceWake **PID16124 (21:32:05)**、bridge reload；状态文件/live/Notepad/watcher 全部清理（最终 notepad_left=0, watcher=0）。
- 当前实测小结（仍未完整）：干净可控案例 2个：1280主屏可见 Notepad「文件」快路成功（click 888ms，验后25.1%）；同案例并屏1920→wait→CUA 6.85s。尚未做真实麦克风多句成功率回归；没有达到正式门槛，**不标 complete**。下一轮该做完整回归表 + 用真实语音确认。

## Round 9（2026-12-17 21:35–21:38）用户授权后：真实麦克风语音路径通过「唤醒→VAD→ASR→FastEye点击→验收→TTS」全链

- 用户说“现在不动电脑，授权给你，测吧”。先把临时 settings `muteOtherSpeakersWhileListening=false`（否则 Woken 会把合成语音静音），用 Windows `System.Speech` Huihui 中文声合成 **「你好小易。」** + 单独的 **「点击文件。」** 两个 WAV，从扬声器播放给麦克风。测试完恢复 `true` 并重启 VoiceWake。
- 第一次直接合「你好小艺，点击文件」被 ASR 写「你好，小丽点击文件」→ WakePrefix 未剥掉小丽 → DSH 兜底。后来改为先只播「你好小易。」：日志 `ASR raw="你好，小易。" => command=""` → `wake phrase only -> keep listening for the actual command`，**VAD留在Woken等下一句**；随后播「点击文件。」→ `ASR raw="点击文件。" => command="点击文件。"` → FINAL #4。证明真实语音的“唤醒后停顿再说指令”路径也通。
- 第一次 real-voice Fast 尝试：模型找到文件并点击，但新加的验收等待太短（afterMs195）→ changedPct 0 → 错判失败回退 DSH（turn46 2步6.7s，DSH看到菜单已经开了）。说明不是 cua 动作失败，而是验收采样时机假阴性。
- **修复**：验收前至少等220ms；若 changedPct<2.0 则额外等500ms再用最新帧重算一次；并把阈值 **2.5→2.0**（上一轮成功25.1%、并屏失败0；DeepSeek `B站` 假成功1.13%，2.0可隔开；实际第二次real-voice菜单成功测得2.42%，2.5会误杀）。改后 reload bridge。
- **最终成功链路**（21:37:47–21:37:55）：合成为「你好小易。」→ WAKE #4 → ASR/wake-only → 立刻播「点击文件。」→ `ASR raw="点击文件。" => command="点击文件。"` → FastEye live 帧（1280×720主屏）→ `fast-eye voice: first=390ms total=478ms usage={inputTokens:201,outputTokens:17,cacheReadTokens:640,...} text={action:click,x:55,y:73,label:文件}` → `VERIFY after click diff=changedPct 6.77, afterMs=437` → `CLICKED screen=(110,146) total=633ms` → `reply -> 好，点好了。` → VoiceWake `assistant reply spoken` 21:37:55.594。**没有 turn start/DSH**。这是真实音频到点击全链路成功 1 次。
- 另发现：voice→“最小化记事本”窗口查询之前用中文 target 对英文进程/标题会失配；已把 `fastAppIdForTarget` 的 appId（如 notepad）也用于 minimize/maximize/activate 的窗口查询词（不仅 open）。未单独实测该中文句。
- 清理：所有测试 wav/Notepad/watcher/state 删除；`muteOtherSpeakersWhileListening` 还原 true；VoiceWake 重启 PID36552 (21:38:11)，无 watcher。还有：FollowUp 普通5s窗在测试间隙偶尔录到一点环境/TTS尾音（ASR raw "。" or "你好小姨"）——无影响，后续可再处理。假成功风险仍靠阈值+DSH兜底；门槛/多句成功率还没正式定义与达成，goal 保持 active。

### Round 9 续（21:43）真实语音「把记事本最小化」→ alias修复 reload 后成功

- 用 Huihui 播「你好小易」→「把记事本最小化」。真实语音识别正确(ASR raw同文)，但当时 bridge 还在 appAlias window-query 修复之前的进程里，log `fast-eye window: minimize "记事本" no confident match ... query:"记事本"` → fallback DSH turn48 2 steps6.6s 成功“记事本已经最小化了”。**提醒：改完 JS 必须 reload 才会生效。**
- reload bridge 后，把已最小化的 Notepad 用 `--window-action activate --query notepad` 激活；然后用 inbox（VoiceWake 仍停着，避免续听）依次发：
  - 「把记事本最小化。」→ `fast-eye window: minimize "记事本" elapsed=89ms result={ok:true,query:"notepad",title:"无标题 - Notepad",score:1,minimizedBefore:false,minimizedAfter:true}`（0模型）。
  - 「点开记事本。」→ `fast-eye window: activate "记事本" elapsed=109ms result={ok:true,query:"notepad",minimizedBefore:true,minimizedAfter:false}`（0模型）。
  证明 appAlias 也用于窗口查询生效。
- 清理并恢复：删除 watcher/live/state/Notepad/wav；`muteOtherSpeakersWhileListening=true`；VoiceWake 重启 PID12352 (21:43:42)，watcher=0,notepad=0,state=False。最新 commit `5fbc111` 含上述 alias fix；仍需等待网络恢复后 push（当时 GitHub TLS 失败）。

## Round 10（2026-12-17 21:44）真实语音窗口快操作

- 再把 Windows Huihui 语音从扬声器播给麦克风（临时 mute false 后还原）：
  - 真声两步「你好小易。」→ waitFor `wake phrase only` →「把记事本最小化。」→ ASR 正确 → FINAL。
  - 日志：`fast-eye window: minimize "记事本" elapsed=112ms result={ok:true,query:"notepad",title:"无标题 - Notepad",score:1,minimizedBefore:false,minimizedAfter:true}`；
  - reply「好，最小化了。」`reply tts wait=1034ms`，e2e=1269ms；**没有 DSH turn**。
- 随后真声「点开记事本」：fast-window activate 89ms/handle3279418，但 `minimizedBefore=false`（本轮机器上有两个无标题 Notepad handle，之前 minimize 的12845688不是这个）→ 只是前置了已可见的窗口，没验证从最小化恢复。较早前的 inbox 测试 `minimize "记事本" 89ms` + `activate "记事本" 109ms (minimizedBefore=true→false)` 已证明 appAlias 窗口查询正常。真声版 restore 待用新单窗口无重复状态再测。
- 清场：删除 wav/Notepad/watcher/state，settings.mute 恢复 true；VoiceWake 21:45:00 重启 PID2092，watcher0 notepad0 state False。
- 真实语音用例目前（不完全统计）：点击文件成功（fast click 633ms）；把记事本最小化成功（112ms fast-window）；另有多次失败回退 DSH（6.7/12.7/22.5s）。仍未定义并达成成功门槛，继续 active。

## Round 11（2026-12-17 21:46）点击验收失败后的**一次重试**

- 既有流程：验证如果 `<2.0%`，会先等220ms、再等500ms重算。仍不足时直接回退 DSH。
- 本轮新增：**若等待后仍没变化，再用同样的已校验坐标点击恰好一次**（常见情形：第一次点击只是把窗口激活），再等350ms取新帧、用同一 `--image-diff` 验；若仍然不足才回退 DSH。不会无限重试，不会在未确认时喊“好，点好了。”。
- node --check OK；bridge 已 reload。**本轮没有实际再一次跑通话测试**（避免长时间占用用户机器；用户上轮授权仍有效但此次只做代码改动）。重试分支真实触发尚待回归。
- 仍 pending：更多真实语音样本/成功率门槛、轻量1214 CUA harness、多屏目标（目前 fast watcher 主屏1280）。Fast menu 仍启用为“快眼优先 · CUA兜底”。goal 保持 active。

## Round 12（2026-12-17 21:49）追加真实语音“打开计算器”失败/中止，不算产品回归

- 再次临时 mute false、生成「你好小易。」「打开计算器。」Huihui WAV、重启 VoiceWake 后第一次播 wake-only 返回没有日志（可能开头过早），第二次播 WAKE 命中，ASR `你好，小艺` → `wake phrase only`，随后环境声 rms0.04–0.06 被反复识别成「。」并走 `wake phrase only -> keep listening`，未得到「打开计算器」FINAL。我们主动停止 VoiceWake、删 wav、还原 mute=true、重启 PID3164 (21:49:48)，clean（watcher0/stateFalse）。
- 这是合成 TTS 回灌/环境声的测试台噪声问题，不是功能改坏的证据；但也未获得新成功样本。**不能算成功，也没有代码改动。**
- 本轮结论：真实语音回归不能靠临时播 TTS 一直跑，应该录制固定测试音频从虚拟音源或耳麦输入，或至少在安静/已知音频链路上测。当前已成功的真声案例仍是：点击文件633ms（verify 6.77%）、最小化记事本112ms；失败慢例与回退也有记录。继续 active。

## Round 12 后直接用户指示：最后真声重试又失败 → 按“不好就算了”停止并再次禁用 Fast

- 用户说明听到多次唤醒“小艺”，并说“再试几次如果还是效果不好就算了”。
- 最后 1 次真实 TTS 语音重试（重新生成 wake-only/command-only，VoiceWake 临时 mute=false，1280主屏 watcher + Fast state，visual Notepad）：
  - ASR：`点击文件。` FINAL #1（语音识别正确）。
  - 但 FastEye 模型这次返回非 click / no confident（`fast-eye voice: no confident location, fallback to DSH`）→ `fast mode: fast path did not verify` → DSH turn49 **5 steps / 10.054s** 才完成（期间又显示/恢复被最小化的 Notepad）。
  - 同句昨天(21:37)真声成功633ms，今天失败回退10s——**稳定性仍未达门槛**。按用户“算了”，停止继续测试。
- 处理：恢复 `muteOtherSpeakersWhileListening=true`；删除 wav/watcher/state/Notepad；**重新禁用 Fast 菜单**（`Enabled=false`, 文本“Fast 模式（测试未达标 · 暂不可用）”）避免误点；build/publish，VoiceWake 重启 **PID13712 (21:51:11)**，watcher0 stateFalse。
- 结论：不宣称 Fast 正式可用；日常模式（DSH 1214 CUA 直接回路）仍在。当前成功与失败案例、已修内容、未完成清单均留档，回滚点沿 `pre-fast-mode-reenable-v2-20261217` 等 tag/commit 历史。Goal 不标 complete。
