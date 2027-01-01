# Contributing to dsh-speakdive

欢迎改进语音识别、打断与重试、多屏显示、无障碍、模型适配和 Windows 部署。请让每个 PR 解决一个清楚的问题，并说明复现步骤、验证环境及仍未确认的行为。

## 开发环境

- Windows 11 x64、.NET 8 SDK、Node.js。Python 3.9+ 用于 Edge-TTS 备用语音。
- 实机联调使用 [DeepSeek Harness Desktop](https://deepseek-harness.github.io/deepseek-harness/)。[插件清单](dsh-voice-bridge/package.json) 声明 `engines.dsh: ^0.4.0-rc.1`。
- **VoiceWake 和语音桥须同时支持文件协议 v2。** [旧自定义索引](docs/market/index.json) 指向适配 DSH 0.3 的固定提交。开发时安装此仓库的本地 `dsh-voice-bridge`。发布包可能落后于源码，v1 客户端或插件无法完成 v2 验收。

普通用户安装见[安装与配置](docs/SETUP.md)。开发时先通过托盘退出待更新的 VoiceWake，再从仓库根目录构建。

```powershell
# 首次准备模型、备用语音依赖并编译
powershell -ExecutionPolicy Bypass -File scripts\setup.ps1 -FromSource

# 以后只需重新发布程序
powershell -ExecutionPolicy Bypass -File scripts\publish.ps1
```

若只修改插件，使用 DSH 的 `plugin_manager set_plugin` 对 `include:voice-wake-bridge` 重新启用以触发重载。检查加载的是当前工作目录的本地插件。

## 代码位置

| 模块 | 主要文件 |
|---|---|
| 语音输入 | `src/VoiceWake/VoiceEngine.cs`、`UtterancePolicy.cs`、`FollowUp.cs` |
| 任务和播报 | `TrayContext.cs`、`BridgeClient.cs`、`ReplySpeaker.cs`、`scripts/edge_tts_helper.py` |
| 桌面交互 | `TrayMenu.cs`、`OverlayForm.cs`、`CapsuleRenderer.cs`、`ReplyForm.cs` |
| 偏好设置 | `SettingsForm.cs`、`SettingsUi.cs`、`SettingsSearch.cs`、`SettingsChoices.cs`、`SettingNumber.cs`、`AppConfig.cs` |
| 版本更新 | `TrayContext.Updates.cs`、`UpdatePage.cs`、`UpdateUiSelfTest.cs`、`UpdateService.cs`、`UpdateInstaller.cs`、`UpdateSelfTest.cs` |
| 语音桥 | `dsh-voice-bridge/index.js`，使用 DSH 的 `sessionController`、`agents`、`workspaceRegistry` 等宿主 API |
| 参数 | `config/settings.json` 和 `dsh-voice-bridge/cordis.patch.yml`。偏好覆盖保存在 `data/settings.local.json`。 |

## 先跑离线测试

以下测试无需麦克风和真实 DSH。示例检查 1.3.0 及以上稳定版和协议标记，避免旧程序忽略新参数而进入常驻监听。开发分支若使用预发布版本号，请先确认本次构建的 `Program.cs` 支持相应参数。

```powershell
node --check dsh-voice-bridge/index.js
node dsh-voice-bridge/tests/followup.test.mjs
node dsh-voice-bridge/tests/bridge.test.mjs
node scripts/reply-marker-regression.mjs
node scripts/speech-sanitize-regression.mjs
node scripts/fast-eye-parse-regression.mjs

$exe = Join-Path (Get-Location) 'dist\VoiceWake\VoiceWake.exe'
$marker = Get-Content .\dist\VoiceWake\voicewake.protocol.json -Raw -Encoding UTF8 -ErrorAction Stop | ConvertFrom-Json
if ($marker.protocol -ne 2) { throw '需要文件协议 v2 客户端' }
$build = ((Get-Item -LiteralPath $exe).VersionInfo.ProductVersion -split '\+')[0]
if ($build -notmatch '^\d+\.\d+\.\d+$' -or [version]$build -lt [version]'1.3.0') { throw '请核对构建版本和自检参数' }
foreach ($flag in '--selftest-followup', '--selftest-client', '--selftest-update') {
    $test = Start-Process -FilePath $exe -ArgumentList $flag -WindowStyle Hidden -Wait -PassThru
    if ($test.ExitCode -ne 0) { throw "$flag failed" }
}
Get-Content .\data\followup-selftest.txt -Encoding UTF8 -TotalCount 2
```

从 1.3.3 起，另用隐藏启动模式运行 `--selftest-ui`，验证托盘更新入口能显示真实窗口。

预期进程退出码为 0，输入自检显示 `PASS` 和 `0 failed`。`--selftest-followup` 检查标记、实体和短指令、等待时间、长静默、取消和迟到回调。`--selftest-client` 检查文件协议、状态处理和渲染。`--selftest-update` 使用模拟下载和临时目录检查增量选择、校验、替换与失败回退。桥接测试使用模拟宿主。

需要预览 UI 时，使用当前构建的 `--preview`，或用 `--render-preview <输出目录>` 导出独立预览图。实际语音和桌面操作请在用户知情的测试环境中验证。

## 联调和故障定位

1. 确认 `dist/VoiceWake/voicewake.protocol.json` 中 `protocol` 为 `2`。语音桥启动后核对 `data/voice-bridge/heartbeat.json` 中 `version` 为 `2`，`at` 时间戳大约每 5 秒更新。
2. 查看 `bridge.log` 里 `voice-wake-bridge ready` 的实际 inbox 路径。托盘应显示「语音桥已连接」。历史日志或遗留文件不足以证明当前在线。
3. 用唯一指令文件名关联 `last-delivery.json`、`progress.json` 和 `reply.json`，按 `id` 去重。`delivered` 仅说明投递成功。真实回复还应匹配 `file` 和 `requestId`。语音桥快速完成时，轮询可能跳过中间状态。
4. 取消针对单条指令。客户端创建 `data/voice-bridge/cancel/<原指令文件名>`，不会撤销已经执行的动作。验证迟到回复不会结束下一条任务。手动控制与会话归档见[文件协议](dsh-voice-bridge/README.md#文件协议-v2)。
5. 先用「现在几点了」检查本地路径，再用无桌面操作的问答验证模型链路。不要向正在使用的语音会话注入 inbox 或回放模拟音频，自动续听可能录入现场谈话。安装验收的受控检查见[安装手册](docs/INSTALL_FOR_AGENTS.md)。

## 正式版打包与发布

准备发布时递增 [VoiceWake.csproj](src/VoiceWake/VoiceWake.csproj) 的 `<Version>`，使用 `X.Y.Z` 正式版本号。推送这项变更到 `main` 会自动触发 [release.yml](.github/workflows/release.yml)。工作流跳过未改变的版本和预发布版本。发布前请确认新版本高于现有稳定版，已公开的同名 Release 不会被覆盖。

本地打包使用 PowerShell 7.2+ 和 .NET 8 SDK，运行 `pwsh -File scripts/build-release.ps1`。默认输出到 `dist/releases/v<版本号>/`。目录非空时可用 `-OutputDir` 指向另一个空目录。此脚本不上传文件。

| 发布文件 | 用途 |
|---|---|
| `VoiceWake-win-x64.zip` / `VoiceWake-selfcontained-win-x64.zip` | 首次安装的完整客户端，分别依赖本机 .NET 8 Desktop Runtime 和自带运行时 |
| `speakdive-update.json` | `schema: 1`、`protocol: 2` 的稳定版清单，列出 `fd` 和 `sc` 两种安装方式对应的文件、包名、大小和 SHA-256 |
| `part-*.zip` | 按变化下载的更新包，SC 版 .NET 运行时合在 `part-runtime-*.zip` 中。两种版本共用相同的语音桥文件和 `scripts/edge_tts_helper.py`，保留 `cordis.patch.yml` 和个人设置。 |

工作流对两份完整安装包中的程序分别运行三项离线自检，并在公开 Release 前核对草稿附件与本地文件的大小和 SHA-256。发布后可用 `& $exe --check-update | Out-String` 联网检查 [GADCA/dsh-speakdive 的最新稳定版](https://github.com/GADCA/dsh-speakdive/releases/latest)清单与版本号。此命令不启动主界面，不下载 ZIP。实际升级、备份和插件重载见[更新说明](docs/SETUP.md#版本检查与更新)。

## 提交与隐私

- 保持默认设置、文档与自动化测试一致。界面改动附截图，语音变化注明测试使用模拟输入、回放还是真实麦克风。不要把历史测试数据当作当前版本的验证。
- 严禁提交 `data/`、`logs/`、`models/`、`dist/`、`.dotnet_home/`、凭证或个人记忆。公开日志和截图前清除用户路径、文本、应用内容和敏感标识。
- 默认语音会话使用 `danger-full-access` 并自动同意电脑操作授权。涉及权限、数据保留或工具调用的更改，请说明用户影响。安全问题优先私下报告，避免公开利用细节。
- 本仓库按 [MIT](LICENSE) 接受贡献。引入新组件、模型或素材时，请核对许可并更新[第三方声明](THIRD_PARTY_NOTICES.md)。
