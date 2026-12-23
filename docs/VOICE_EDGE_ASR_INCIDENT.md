# 2026-12-23 20:03 «AG 浏览器» = Edge 误识/误执行复盘

用户说的 **AG 浏览器就是 Microsoft Edge**，不是 Antigravity。
本文件记录误执行原因和修复，避免再猜错。

## 日志还原（logs/voicewake.2026-12-23.log + data/voice-bridge/bridge.log）

| 时间 | ASR 实际收到的文本 | 实际结果 |
| --- | --- | --- |
| 20:03:07 | `你好，小易打开网页，打开哔哩哔哩。` | ASR 把「AG 浏览器」吞成了「网页」，模型只看到「打开网页」，于是开了 Chrome。 |
| 20:03:39 | `不要用这个浏览器，把这个浏览器给关掉，用A打开。` | ASR 又丢了 G，只留下「A」。模型猜 Arc / Antigravity，误开了 Antigravity IDE（不是 Edge）。 |
| 20:04:25 | `我是说让你用A浏览器打开哔哩哔哩。` | 仍然只有「A浏览器」；模型继续猜 Antigravity IDE，连续 8 步，用户取消时 errors=1、45s。 |
| 20:05:10 | `你别干了，你停吧。` | 用户叫停。 |

两次错误的 `fast-eye open` 尝试：`打开网页，打开哔哩哔哩` 和
`不要用这个浏览器，把这个浏览器给关掉，用A`（把整句当窗口名/视觉点击目标），
没匹配才 fallback 到 DSH。这是旧的速度快路掺和造成“东搞一下西搞一下”。

## 真正原因

1. **ASR 丢 G**：输入里没有 AG，命令可能是先变成“网页”，再变成“A”。模型确实无从知道这是 Edge。
2. Edge 的 `localApps.edge.aliases` 有 `a浏览器` 等，但本地快开只接“打开/启动某应用”的整句，
   不接“用A浏览器打开B站”；DSH 系统提示里也没有「A/AG浏览器=Edge」。
3. **思考模式被关**：`dsh-voice-bridge/cordis.patch.yml` 覆盖了代码默认值：
   `reasoningEffort: 'off'`、`effortRouter: false`。当次 log 每条都是 `effort stays off (router)`，
   `turn 95/96/97` 全是 `effort=off ... escalations=0`。出错多/步数多也不会升档。
4. **FastEye voice 仍开着**：`cordis.patch.yml` 的 `fastEyeVoice: true` 让旧单帧快路先对整句瞎试。

## 已改（只改本项目，不动 Antigravity 安装）

- `dsh-voice-bridge/cordis.patch.yml`（实际生效的 bundle 配置）：
  `reasoningEffort: 'low'`、`effortRouter: true`、`fastEyeVoice: false`。
  同时改 `index.js` 里的 DEFAULTS，避免两处默认不一致。
- 系统提示加入：**「AG浏览器」/「A浏览器」= Microsoft Edge（msedge.exe）**。
- Edge aliases 补上 `ag浏览器`（保留原有 a浏览器/age浏览器/艾吉浏览器/a级浏览器/浏览器 等）。
- 本地快开 regex 支持 `开一个/开个`（如「开一个AG浏览器」）。
- `appChildEnv()`：启动用户应用时剥掉 `ELECTRON_RUN_AS_NODE`，避免 Electron GUI
  被 DSH 工具环境污染后以 Node 模式立刻退出。
- 旧的 `reasoningEffort=off` 语音会话已归档；下一次语音新会话会按 router 选择 low/high/max
  （已用简单问题验证：`classifier -> low`，`effort max -> low (router)`）。

## 一次严重误操作（已恢复）

主助手在 20:07 看到“AG浏览器”误以为指本机目录 `...\Programs\antigravity\Antigravity.exe`，
曾把 Antigravity 当 AG 浏览器加进 aliases / prompt 并启动过它。用户 20:12 纠正“我说的是 Edge，
不要动我的 Antigravity”后，立即：

- 结束由本次操作启动的 Antigravity.exe 与 Antigravity IDE.exe 进程（剩余 0）。
- 删除 `antigravityBrowser` localApp、删掉错误 prompt、恢复 Edge aliases/prompt。
- 没改 Antigravity 的安装、配置或用户数据；没有改 Edge 以外任何应用的设置。

## 验证

- `node --check dsh-voice-bridge/index.js` 通过；既有 parse 17/17、marker 7/7、sanitize 13/13 通过。
- reload 后确认 active DSH 日志：新会话 `classifier 445ms -> low` / `effort max -> low (router)` / `turn start (effort=low)`。
- 已确认 `antigravityBrowser|Antigravity.exe` 不在 voice-bridge 文本中；Antigravity 进程 0。
- 本次没有再次发语音自动测试，避免继续打扰用户；下一次用户说「用AG浏览器打开B站」走新会话。
