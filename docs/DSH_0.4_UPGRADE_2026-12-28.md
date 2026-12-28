# 2026-12-28 DSH 0.4.0-rc.1 升级后语音助手无响应：修复记录

## 现象

- 20:58:38 VoiceWake 收到「把deept hardness给我点开。」，3 秒后：
  `bridge ack timeout ... 语音助手没有回应（超时）`。
- `data/voice-bridge/bridge.log` 最后一条是 14:07:37 的 `plugin activated`，20:58 重启后没有
  `plugin activated` / `voice-wake-bridge ready`，即 bridge 插件在重启后根本没加载。
- 当前 DSH：`cordis_inspect Runtime.getVersion` = **0.4.0-rc.1**（前一个可用版本是 0.3.0-rc.4）。

## 根因

`plugin_manager list_bundles` 对 `@local/voice-wake-bridge` 返回：

```
incompatible-version
runtimeVersion: 0.4.0-rc.1
requirements.engines.dsh: ^0.3.0-rc.2
```

DSH 在版本检查中直接跳过 bundle，所以 VoiceWake 发出去的 inbox 文件没人消费，
VoiceWake 等待 3 秒 ack 超时。

## 按升级指南做的迁移

阅读了 `docs/upgrade-guide/README.md` 与以下指南（0.3.0-rc.4 → 0.4.0-rc.1）：

- `v0.4.0-alpha.1/workspace-environment/guide.zh.md`（适用）：
  `Workspace.path` 已移除，工作区拥有 environment；目录从
  `ctx.workspaceRegistry.environments.mainDirectory(defaultEnvironmentId)` 读取，
  或直接用 `await ctx.workspaceRegistry.resolveByPath(path)`。
  已把 `createVoiceSession()` 里的 `w.path` 查找改为先 `await resolveByPath(path)`，
  再 fallback 到 environment 主目录（旧 0.3 的 `w.path` 仅作兼容兜底）。
  注意：0.4 的 `resolveByPath` 是 **async**，必须 await（第一版修改曾漏 await，已修）。
- `v0.4.0-alpha.1/workspace-identity-by-id/guide.zh.md`（已检查）：
  我们创建 Session 的请求本来就用 `workspaceId`，不用改。
- 其余指南（agent-loop create、timer、cua、forge、PTC、session search、compaction 等）
  经对照本插件对外 API 清单，不属于本插件使用的 surface，未改。

## 修改

- `dsh-voice-bridge/package.json`：`engines.dsh` 由 `^0.3.0-rc.2` → **`^0.4.0-rc.1`**。
- `dsh-voice-bridge/index.js`：`createVoiceSession()` 按 0.4 的 Workspace API 查找工作区。
- 20:58 那条失败的 inbox 指令已移到 `data/voice-bridge/skipped/`
  （`cmd-20261228-205838-153.json`），不补执行、不重复操作电脑。

## 验证

- 重新加载后 `bridge.log`：
  `plugin activated; sessionId=...`、`voice-wake-bridge ready`。
- 原会话 e655… 中发送不操作电脑的测试文本 → `turn 3 end ... reason=completed`，
  回复「在的，语音助手已经恢复，随时可以叫我。」，VoiceWake 播报完成。
- 用 control `new-session` 强制新建会话 → `creating voice assistant session...
  {"workspaceId":"72b6409c-...","agentPreset":"standard"}` 成功创建 session-a27b…，
  发送测试文本 → `classifier 405ms -> low`、`effort max -> low (router)`、`turn 1 end`，
  回复「在的，新会话测试一切正常，有什么想聊的尽管说。」，VoiceWake 已播报。
- `plugin_manager list_bundles`：`@local/voice-wake-bridge` 的 `rows` 有
  `include:voice-wake-bridge`、`error` 已消失；`list_plugins` 的 total 由 252 变 253。
- 本次没有改用户桌面 App 设置，没有启动 Antigravity。

## 注意

DSH 每次自动升级后，若本插件再用到被改名的 API，需要按同样步骤查升级指南；
建议以后更新前先看 `plugin_manager list_bundles` 的 `incompatible-version`。
