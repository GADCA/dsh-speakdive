# Contributing to dsh-speakdive

dsh-speakdive 是一个很小的、单机跑通的原型。欢迎任何让「说一句 → 电脑自己干活 → 开口汇报」更可靠、更便宜、更开放的工作。

## 可以帮什么忙

- **唤醒词/ASR 调优**：不同麦克风、口音、噪声下的 KWS 阈值、误唤醒；唤醒词想换成别的（改 `config/keywords.txt` + `wakeWord`）。
- **更多模型**：让 bridge/classifier 适配别的 DeepSeek 模型或其它支持 computer use 的模型。
- **可靠性**：多显示器、UAC 安全桌面、受保护窗口、弹窗/等待状态、执行中打断。
- **平台移植**：Linux / macOS 的常驻唤醒 + overlay + 宿主集成。
- **产品化**：安装器、配置 UI、自动更新、打包 release、CI。
- **文档**：英文翻译、截图、案例、troubleshooting。

## 开发环境

1. Windows 11 + .NET 8 SDK + Python 3.9+ + DeepSeek Harness 桌面版。
2. 按 [docs/SETUP.md](docs/SETUP.md) 跑通本地版本。
3. 核心代码：
   - `src/VoiceWake/` — C# WinForms，主入口 `Program.cs`、状态机 `TrayContext.cs`、唤醒/ASR `VoiceEngine.cs`、悬浮窗 `OverlayForm.cs`、TTS `ReplySpeaker.cs`。
   - `dsh-voice-bridge/index.js` — 纯 Node ESM，无依赖；注意它依赖 DSH 的 Host API（`sessionController` / `agents` / `workspaceRegistry` 等）。
   - `scripts/edge_tts_helper.py` — 只做一件事：一句文本 → 一个 mp3。

## 调试提示

- 日志：`logs\voicewake.*.log`（VoiceWake）与 `data\voice-bridge\bridge.log`（插件）。
- 改完插件后，用 `plugin_manager` 对 `include:voice-wake-bridge` 重新 `set_plugin` 触发 HMR reload；
  可以在 DSH 里直接对助手说「重载 voice-wake-bridge 插件」。
- 改完 C# 后 `powershell -File scripts\publish.ps1` 重新发布；先退出正在运行的 `VoiceWake.exe`。
- 复活/重建语音会话：删掉 `data\voice-bridge\state.json` 里的 `sessionId`，或写 `data\voice-bridge\control.json` `{"action":"new-session"}`。
- 取消卡住的 turn：写 `data\voice-bridge\control.json` `{"action":"cancel"}`。
- Edge-TTS 403：确认装的是 `scripts\requirements-tts.txt` 里那个 commit（v2 token），不是 PyPI 7.4.2。

## PR 要求

- 一个 PR 一件事；说明改了什么、怎么验证的（贴日志/截图）。
- 不要提交：`data/`、`logs/`、`models/`、`dist/`、`.dotnet_home/`、任何凭证/个人记忆。
- 保持 `config\settings.json` 与文档一致。
- 界面/语音相关改动请附实际截图或测试记录。
- 默认使用 MIT 许可提交（与仓库一致）。

## 安全与边界

- 默认配置给语音会话 `danger-full-access` + 自动同意 CUA 访问。改这里要特别小心，写清风险。
- 不要在日志里打印密钥、完整用户路径或私密内容。
- 发现安全问题请先开一个最小化的私有报告，不要直接贴利用细节。
