# TTS 朗读清理（不要把 URL / 代码念出来）

## 现象

2026-12-22 14:35 左右，用户问天气。模型答：

> 深圳今天多云，[12℃到17℃](https://www.nmc.cn/publish/forecast/AGD/shenzuo.html)，东北风3到4级。……

原来的 `cleanSpokenText()` 只去掉了 `**` / `` ` `` / 标题符号，Markdown 链接整段被交给 DeepSeek TTS，
于是朗读里把 `https://...www.nmc.cn/...` 也念了出来。

## 修复

`dsh-voice-bridge/index.js`

- 新增顶层导出 `cleanSpokenText(raw)`，专门生成“朗读版”文本：
  - Markdown 链接只保留人读的标签（`[12℃到17℃](url)` → `12℃到17℃`）；
  - 删除裸 `http(s)://`、`www.`、`ftp`、`mailto`、邮箱、HTML 标签、Markdown 图片；
  - 删除围栏代码、流式未闭合代码围栏、inline code、数字引用 `[1]` / `[^1]`；
  - 清理 Markdown 标题/列表/强调/表格符号、压缩空格和重复标点；
  - 若最后没有可读内容（纯代码/纯链接），返回空，让 `writeReply` 改说
    “这部分内容已经显示在屏幕上，请查看屏幕。”
- `writeReply` 现在把 `speechText` 和原始 `text` 一起写进 `reply.json`。`speechText` 只给 TTS
  与 TTS 预取用，`text` 仍保持原回复内容，不丢信息。
- 流式预取 `maybePrefetchReply` 也走同一个 `cleanSpokenText`，因此预取音频的也是清理后的
  句子；若流式部分与最终文本对不上，会回退到重新合成剩余部分。
- 系统提示新增一条明确要求：不要在语音回复里附带网址、Markdown 链接、引用编号、代码块、
  命令行或 JSON；需要来源时说“根据气象台的消息”之类的人话。

`src/VoiceWake/TrayContext.cs`

- `PollReply` 读取 `reply.json.speechText`；`OnAssistantReply` / `SpeakReplyAfterAsync`
  的朗读文本优先使用它，显示和 Tray 状态继续用 `text`。
- 若旧记录没 `speechText`，或 DeepSeek TTS 失败要走 Edge-TTS，也先用加固后的 `CleanReply`
  做兜底清理（链接留标签、去 URL、去代码围栏）。

## 回归

- `node scripts/speech-sanitize-regression.mjs`：**13/13 passed**（含这次天气原文的精确用例，
  裸 URL、www、代码块、inline code、流式半截链接、数字引用、HTML 等）。
- `node scripts/fast-eye-parse-regression.mjs`：**15/15 passed**。
- `dotnet build src/VoiceWake/VoiceWake.csproj -c Release`：0 errors。
- 14:38 重新发布并 reload `voice-wake-bridge`（bridge.log 14:38:16Z 显示 `plugin activated` 和
  `voice-wake-bridge ready`）；VoiceWake 通过开机 launcher 重启为 PID 18892。
- 注意：修复后的验证是清洗逻辑单元测试 + 重载日志；未再次让用户说天气来播一段真声音频。
