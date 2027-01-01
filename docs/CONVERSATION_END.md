# 接话、打断与结束对话

## 当前行为（VoiceWake 1.4.0）

**再说一次唤醒词会打断回答，正在执行的后台任务继续。** 想停止正在执行的工作，请说「取消后台任务」或在托盘选择同名操作。这会一并清除排队，已经完成的操作无法撤回。

| 模式 | 什么时候继续听 | 什么时候结束 |
|---|---|---|
| 普通模式 | 默认每次回答后等 5 秒。关闭「自动续听」后仅在收到追问标记时续听。 | 任务模型输出 `[[END_CONVERSATION]]` 或独立语义判断认为用户明确告别，客户端照常展示、播报这一轮，随后回到待唤醒状态。 |
| 更多 → 连续对话 | 唤醒后每轮回复结束都可以直接接话，静默时继续等。 | 按本地停止词或从托盘关闭。开启此模式本身不会启动持续截屏。 |
| 边聊边办 | 在等待回答和播报期间也可开口。回声干扰时可以点胶囊小球或再说唤醒词。 | 说「结束聊天」、托盘点「结束边聊边办」、空闲超时或前台模型明确告别时退出。会清除待确认和排队任务，正在执行的任务继续。 |

边聊边办期间，**「停止播报」只停回答**，用户可继续说话。有待确认的任务时，「取消」只放弃这条建议。要清除队列可说「清空队列」。建议使用完整口令区分这些操作。

前台对话从 `dialogue/out/<文件名>` 读取自己的 `endConversation`。后台任务仍使用 `reply.json`。如果后台回复要求追问、标为结果待核实、发生错误或要求结束对话，客户端会清除等待中的任务，保留正在进行的前台聊天。完整设置和示例见[边聊边办](SETUP.md#边聊边办)。

## 历史设计与验证记录

以下记录保留 2026 年 12 月当时的实现、日志和测试结果。文中的 Fast eye、窗口快捷操作与旧版函数名仅供追溯，当前模式以本页上方说明为准。

### 普通续听的初始需求

正常语音对话每轮回答后继续监听，让用户可以直接说下一句。但用户明确结束对话
（如「没事了，退下吧」「好的，你不用再说了」「先这样，谢谢」「拜拜」）时，
助手应先正常回答，然后**不再自动续听**。是否结束由 AI 根据语境判断，不是简单匹配某个词。

### 模型输出隐藏中止符

`dsh-voice-bridge/index.js`

- 系统提示的「自动续听」段改为由模型判断：
  - 默认每轮回复后自动续听；
  - 明确要结束对话时，回复自然收尾句，并在整段回复最后单独一行输出
    `[[END_CONVERSATION]]`；
  - 普通回答、完成操作、只说「好的/嗯/知道了」不输出；
  - 不向用户提这个标记，也不要把标记念出来。
- `stripFollowUpMarker()` 现在同时解析 `[[FOLLOW_UP]]` 与 `[[END_CONVERSATION]]`（含中文括号、
  大小写和常见变体），返回 `{text, followUp, endConversation}`。两者同时出现时以结束为准。
  标记在进入 `reply.json.text` / `speechText` / TTS 之前就会删掉。
- `cleanSpokenText` 也额外清除 `[[...]]` / `【【...】】` 控制标记（含流式未闭合的半截标记），
  `maybePrefetchReply` 先剥离标记再预取 TTS，避免误读 `END_CONVERSATION`。
- `writeReply` 写入 `reply.json.endConversation` 布尔字段，并记录到 bridge 日志
  `endConversation=true/false`。若模型只输出中止符而没写正文，会兜底显示/朗读
  「好，有需要再叫我。」。

### VoiceWake 按信号决定是否续听

`src/VoiceWake/TrayContext.cs`

- `PollReply` 读取 `reply.json.endConversation`。
- `OnAssistantReply` / `FinishReply`：正常模式下若 `endConversation=true`，仍旧显示并朗读回答，
  但 `shouldFollowUp=false`，所以播放完不会调用 `BeginFollowUp`；日志会写
  `[END_CONVERSATION]` 和 `conversation ended by model marker -> no follow-up listening`。
- 其他回复继续按原有 `followUpAlways=true` 默认续听。
- 当时的 Fast eye 连续模式不受普通对话中止符影响，由它的停止词或菜单逻辑退出。

`src/VoiceWake/VoiceEngine.cs`

- 普通续听时不再用本地停止词短路（之前「不用了/算了」等根本没发给模型）。现在这些明确结束语
  也会正常交给模型，由模型结合上下文回答并决定是否加中止符。
- 当时只有 Fast eye 连续模式使用本地停止词，退出时还要停止屏幕监视。

### 验证（2026-12-22 15:44）

通过向 `data/inbox` 写一条与语音同格式的指令做受控端到端测试（不动麦克风）：

1. **「没事了，退下吧。」** → 模型回复「好，有需要再叫我。」，bridge 日志：
   `reply -> "好，有需要再叫我。" (turn 75, followUp=false, endConversation=true, ...)`
   VoiceWake：`assistant reply: 好，有需要再叫我。 [END_CONVERSATION]` → TTS 播放 →
   `assistant reply spoken` → `conversation ended by model marker -> no follow-up listening`。
   **没有出现 FOLLOW-UP 行**。
2. **「一加一等于几？简短回答。」** → 模型回复「等于二。」，bridge：
   `followUp=false, endConversation=false`；VoiceWake 正常 `FOLLOW-UP listening started`，
   5 秒无后续语音后 timeout 回到唤醒词监听。**普通对话仍会继续听。**

回归：`scripts/reply-marker-regression.mjs` 7/7，`speech-sanitize-regression.mjs` 13/13，
`fast-eye-parse-regression.mjs` 15/15；`dotnet build` 0 errors；
`VoiceWake.exe --selftest-followup` 82 passed, 0 failed；bridge 已在 15:43:48 重载并 ready。

### 2026-12-22 20:30 增加独立语义判断

15:44 的方案依赖主模型自觉在回复尾写 `[[END_CONVERSATION]]`。20:27 的真实语音里，
用户说「好的，没事了，你退下吧。」，助手正常回复「好，有需要再叫我。」，
**但主模型没有输出中止符**：bridge 日志 `endConversation=false`，VoiceWake 又开了
FOLLOW-UP #4。用户指出这不应该是关键词/字符匹配，需要真正让大模型按语义判断。

现在在 `dsh-voice-bridge/index.js` 增加独立的 **LLM 语义收尾判断**：

- `END_DECIDER_SYSTEM_PROMPT` 让模型阅读「最近几轮对话 + 用户刚说的一句话」，
  判断助手回答完后是否该结束整段对话、不再自动听；明确要求按语义和上下文，不按字眼。
- `classifyConversationEnd(userText, history)` 用当前同一个 provider/model
  （`reasoningEffort:'off'`、≤32 tokens、超时 6s）调用 `ctx.llm.stream`，只要求输出
  `{"end":true}` / `{"end":false}`；失败或解析不了默认 false（继续听）。
- 在 `turn/start` 就发起该判断（与主 agent 并行，通常 300–600ms 完成，不拖慢回复）。
  `writeReply` 等它的结果：**主模型中止符 true 或语义判官 true** → `endConversation=true`；
  否则继续默认续听。不再对用户原话做普通续听的停止词/关键词匹配。
- `dialogueTail` 保存同 session 的最后几轮 user/助手文本，只作为判官的上下文，不参与硬编码判断。

#### 本次实测（通过 inbox 输入，等价于语音最终文本）

- `好的，没事了，你退下吧。` → `end-decision 516ms -> true :: {"end":true}`；
  主模型回复仍只有「好，有需要再叫我。」（没有中止符），但 bridge：
  `reply ... endConversation=true`；VoiceWake：`assistant reply ... [END_CONVERSATION]`
  → 播完 → `conversation ended by model marker -> no follow-up listening`，无 FOLLOW-UP。
- `一加一等于几？简短回答。` → `end-decision 263ms -> false` → `endConversation=false`
  → VoiceWake 正常开 FOLLOW-UP。
- **非关键词反例**：`不用了，我们聊点别的吧。`（含「不用了」但明显还想继续聊）→
  `end-decision 471ms -> false` → 模型回复「行，聊点什么？」→ 正常 FOLLOW-UP #6。
  证明不是用「不用了/退下/停止」等字符表来判断。

### 2026-12-23 15:07 修复「你退一下吧」被误判为最小化前台窗口

#### 现场日志（15:05）

用户在长回答之后连续说：

1. `好的，你退一下吧。` → bridge 日志：
   `fast-eye window: minimize_foreground "foreground" ... result={"ok":true,"action":"minimize-foreground","title":"语音助手 — DeepSeek Harness",...,"minimizedAfter":true}`
   → 回 `好，收起来了。` → `FOLLOW-UP #3 listening started`。
2. `你退一下吧。` → 又走同一条快路，这次最小化了 Edge：
   `title":"TAC V18 理论拆解 - Google Gemini - 个人 - Microsoft​ Edge"`
   → 回 `好，收起来了。` → `FOLLOW-UP #4 listening started`。
3. 直到 `好的，不用跟我说话了。` 才进入 DSH，语义判官 509ms 判 `true`，
   回复 `好，不打扰你了。 [END_CONVERSATION]`，才不再续听。

**根因不是语义判官判错**：旧 `parseFastVoiceIntent` 有一条快速通道，把单独的
「退一下/退下/退回去吧」等口语映射成 `minimize_foreground`（最小化当前前台窗口）。
它在 DSH turn 开始之前就命中了，所以主模型和语义判官都没看到这句输入；你听到的
“收起来了”是窗口被最小化，随后 `endConversation=false` 又触发了自动续听。

#### 修复

- 从 `parseFastVoiceIntent` 删掉这条口语→窗口快捷操作映射。`你退一下吧 / 你退下吧 /
  回去吧` 现在返回 null，交给 DSH 主模型与语义判官处理，由模型回复收尾并停止续听。
- 只有明确的窗口动词才触发窗口快操作，如「最小化记事本」「把微信最小化」；
  这些仍保留。
- `scripts/fast-eye-parse-regression.mjs` 的旧用例 `好的，你退一下吧。 → minimize_foreground`
  改为必须为 `null`，并新增 `你退下吧。/回去吧。` 也必须为 null；现 17/17 passed。

#### 修复后复测（15:07）

- 重载 bridge（15:07:19Z plugin activated）。
- inbox 输入 `好的，你退一下吧。`：
  - **没有**再出现 `minimize_foreground` 快路
  - 进入 DSH turn 87：`end-decision 481ms -> true :: {"end":true}`
  - 主模型回复「好，有需要再叫我。」（未带中止符）
  - bridge：`reply ... endConversation=true`（语义判官生效）
  - VoiceWake：`assistant reply ... [END_CONVERSATION]` → 播完 →
    `conversation ended by model marker -> no follow-up listening`
  - 没有 FOLLOW-UP，也没有任何窗口被最小化。
