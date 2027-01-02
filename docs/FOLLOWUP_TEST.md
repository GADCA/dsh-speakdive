# 自动续听（follow-up）测试方案与实测记录

## VoiceWake 1.15.0 长语音复测

以下是试说步骤，沿用语音桥 1.10.0。请在独立测试环境中进行，先核对[收音上限和停顿设置](SETUP.md#长语音与停顿)。`--selftest-followup` 和 `--selftest-ui` 可检查输入规则与设置，麦克风和实际回复仍需试说。

1. 在普通模式、边聊边办、连续对话下各复述一段 50 秒左右的故事，最后请助手概括。默认上限为 120 秒，经过 20 秒和 45 秒时应仍能继续说，结尾内容应保留。
2. 说「我有三个问题，第一，月亮为什么会发光」，停两秒，再说后两项。再试「让我想一下」，停五秒后补充。检查助手是否等到说完才回答。
3. 停顿后趁本机仍在识别时接着说。检测到新语音时应恢复本轮收音，合并前后内容，计时不清零。
4. 仅在「边聊边办」中，问「为什么会有四季」，在问题发出后 2.2 秒内、回答尚未开始时直接接「我的意思是，南北半球为什么相反」。应按合并后的问题回答。另起新问题或等待原回答开始后再说，不应合并。
5. 暂把上限调至 15 秒，连续讲故事直至超时。检查倒计时和「未发送」提示，点击查看已有转写，确认没有自动提问。恢复原上限后再重新发问。

## 历史记录

> **2026-12-17 行为更新**：默认已改为**每轮回复播完后都自动续听 5 秒**（VoiceWake `followUpAlways: true`；`[[FOLLOW_UP]]` 标记仍兼容剥离，但不再决定是否续听）。下文的「约定 / 实测」是 12-15 旧语义（仅带标记才续听）的历史记录；新的连续对话与工作态流光球验证见 [TESTING.md](TESTING.md) 第 11 节。

> 目标：验证「模型只在确实需要用户接着说时才续听」，隐藏标记不显示/不朗读，
> 续听不用唤醒词，5 秒无回应自动结束，停止词直接结束。

## 约定

- 隐藏标记：`[[FOLLOW_UP]]`（模型只在确实需要用户回答/补充时，放在回复最后另起一行）。
- 插件写 `data\voice-bridge\reply.json` 前会剥掉标记：`text` 不含标记，另写 `followUp: true|false`。
- **没带标记 = 不续听**：回复播完就结束，回到只等「你好小yi」的常态。
- 带标记：回复播完后 VoiceWake 自动开「继续聆听」窗（不响唤醒铃、不用唤醒词），最多等 5 秒：
  - 5 秒内没说话 → 结束（`FOLLOW-UP timeout`）
  - 说「不用了 / 算了 / 取消 / 停止 / 不用继续对话了，暂停吧。」等 → 结束且**不投模型**（`FOLLOW-UP stop word`）
  - 说了后续指令 → 照常识别 → 写入 inbox → 投给同一个「语音助手」会话
- 标记剥离过了两道：插件端（保证 `reply.text` 无标记 → 不显示/不朗读）+ VoiceWake 端 `FollowUp.StripMarker` 兜底。

## 1. 纯逻辑自检（不需要麦克风/模型）

```powershell
# 标记剥离 + 停止词的 78 个正反例；结果写 data\followup-selftest.txt
dist\VoiceWake\VoiceWake.exe --selftest-followup
Get-Content data\followup-selftest.txt
# 期望: PASS / cases: 78 passed, 0 failed

# 插件端解析器（18 个用例）
node dsh-voice-bridge\tests\followup.test.mjs
# 期望: followup parser: 18/18 passed
```

自检里覆盖的停止词包括：`不用了`、`不用继续对话了，暂停吧。`、`停止监听`、`取消续听`、
`不要再说了`、`把监听停了吧。` 等；反例包括 `好`、`可以`、`继续对话`、`不用打开微信了，打开浏览器`
（后者还带真正指令，**不能**当成停止词）。

## 2. 真实端到端测试场景（2026-12-15 23:51–23:53 实测）

测试驱动：`scripts\followup_e2e.py`。它把一条“模拟语音”指令写进 `data\inbox`（与 ASR 落盘同一路径），
等 VoiceWake 进入 `FOLLOW-UP #` 后从扬声器播放预先合成的用户音频，并收集两边日志。

先合成 3 段测试音频（Edge-TTS；任选音色，这里用云希模拟用户）：

```powershell
# 文件夹：data\followup-test\
# 文本文件（UTF-8 无 BOM）：cafe.txt=我想喝咖啡。  stop.txt=不用继续对话了，暂停吧。
python scripts\edge_tts_helper.py --voice zh-CN-YunxiNeural --rate +0% --text-file data\followup-test\cafe.txt --out data\followup-test\cafe.mp3
# 用 ffmpeg 转 wav / 16k 给 ASR 验证；或直接播放 mp3。建议把 Windows 输出音量调到 ~40%。

# 场景 1：模型问问题 → 自动续听 → 无需唤醒词回答（「我想喝咖啡。」）→ 模型接着答
python scripts\followup_e2e.py --prompt-file data\followup-test\q1.txt --audio data\followup-test\cafe.wav

# 场景 2：停止词（说「不用继续对话了，暂停吧。」）→ 应直接结束，不产生新 turn
python scripts\followup_e2e.py --prompt-file data\followup-test\q2.txt --audio data\followup-test\stop.wav

# 场景 3：5 秒无回应 → 自动结束
python scripts\followup_e2e.py --prompt-file data\followup-test\q3.txt --expect timeout
```

`q1.txt`（示例）：`测试自动续听：请先用一句话问我「你想喝点什么？」，然后等我回答；这一轮只问这一句，不要做其他操作。`
`q2.txt`（示例）：`再测一次：请先用一句话问我「还需要我做什么吗？」，然后等我回答；这一轮只问这一句。`
`q3.txt`（示例）：`最后一次测试：请只用一句话问我「还需要别的吗？」，然后等我回答；这一轮只问这一句。`

## 3. 本次实测结果（摘要）

| # | 测试 | 结果 |
|---|---|---|
| 1 | 模型问「你想喝点什么？」→ 带 `[[FOLLOW_UP]]` | `reply.json` `text="你想喝点什么？"`、`followUp=true`（标记未进 text）；VoiceWake 日志 `assistant reply: 你想喝点什么？ [FOLLOW_UP]`（方括号仅日志标签）→ 播完 → `FOLLOW-UP #1 listening started (no wake word; wait=5000ms)` |
| 2 | 续听窗里无需唤醒词拾音 | 从扬声器播「我想喝咖啡。」（首轮远场 ASR 误听成「好飞。」）→ `FINAL #1` → 写入 inbox → 同一会话 `session-1617cfb1-…`；模型回「…你是想喝咖啡吗？」并再次 `followUp=true` → 自动 `FOLLOW-UP #2` |
| 3 | 停止词 | 用户真实说「不用继续对话了，暂停吧。」：首次旧 regex 没命中被投进模型（turn 40，回复 `followUp=false` → 无续听）；扩词后从扬声器重测：`FOLLOW-UP stop word: "不用继续对话了，暂停吧。" -> end without delivering`，`bridge.log` 无新 turn、无 inbox 投递 |
| 4 | 5 秒无回应 | `FOLLOW-UP #2 listening started … wait=5000ms` → 5.086s 后 `FOLLOW-UP timeout: no speech in 5000ms -> end`；无新 inbox、无新 turn |
| 5 | 没带标记的回复 | reply.json `{"text":"好，那先不聊了，我在呢，有需要再叫我。","followUp":false}` → 日志无 `FOLLOW-UP`；正常结束、不续听 |

> 备注：扬声器→麦克风回环的远场 ASR 不如真人近讲；首轮「咖啡」听成「好飞」属于回环音量/距离问题
> （VoiceWake 仍正确完成了“续听→识别→投递同一会话→模型继续”的全链路）。真人近讲测试（第 3 项）识别准确。

## 4. 测试覆盖建议（后续）

- 正常连续多轮：模型连续 2–3 次带标记 → 每次都能续听，直到某次不带标记后停止。
- 停止词的更口语变体：`先这样吧` / `可以停止了` / `别继续了` / `不用再听了`。
- 停止词带真实指令的反例：`不用打开微信了，打开浏览器` → **不应**被当停止词，应照常投递。
- 说别的唤醒词（如直接说「你好小yi」）→ 仍走正常唤醒流程，不依赖续听。
- 播放 TTS 期间被打断 / 用户暂停 / 闪电说占用麦克风：默认完全共享，验证不抢麦、不暂停 KWS。
- 模型偶尔把标记写在全角括号/大小写变体：解析器支持 `[[follow_up]]`、`【【继续聆听】】` 等（见 Node 测试）。

## 5. 已知边界

- 标记判断靠模型遵守系统提示词（提示词已明确「没标记系统不会续听」）；若模型该带不带，会直接结束，不会误续听。
  若模型不该带却带了，VoiceWake 最多多等 5 秒（或用户说停止词结束），不会自动发任何输入。
- 续听窗的停止词由 `FollowUp.LooksLikeStopWord` + `settings.json.followUpStopWords` 决定；
  内置覆盖常见变体，极端口语可自行往 `followUpStopWords` 加词。
- 续听遇到 `_userPaused` / 闪避（旧的 yield 开关被显式打开）时会跳过自动续听（只记录日志、不强迫进入聆听）。
