# Opensky 复测记录（2026-12-22 晚）

## 1. 上游现状

- 仓库：https://github.com/saadkamal/opensky
- 上次测试：`934ab9f`（2026-12-16，package 0.7.0 + 少量后续修复；之后按要求卸载并删除本地目录）
- 本次克隆：`main` = `5c2ade734129fccf3c625f95fe31f2262b5455cc`，package version 0.9.9
- 最新 release：**v0.9.9**，published `2026-12-21T04:25:04Z`（北京 12:25）
- 距上次测试的提交：**377 commits，300 files**；releases 0.8.0、0.9.0–0.9.9
- GitHub API 查询时：7213 stars，19 open issues
- 之前报告里的两项 Windows bug 已 closed：
  - #79 `[BUG - WIN] Constant "Paused - You Took Control" ...`（2026-12-20 18:20Z closed）
  - #103 `[BUG - WIN] open still rejects common installed apps...`（2026-12-20 16:19Z closed）
- 相关修复发布：
  - 0.8.0：DeepSeek 进入 provider picker、签名/Windows 启动修复、简体中文 UI
  - 0.9.0：Mac/Windows 内置本地语音；新 UI
  - 0.9.1：自己的指针、取消移动鼠标就暂停
  - 0.9.2：修复大部分 Windows 误暂停（“你接管了/目标已改变”），称模拟测试 0 / 2504 误暂停
  - 0.9.3、0.9.5、0.9.6、0.9.8：继续修 Windows 暂停、点击/缩放、滚动与操作后检查
  - 0.9.9：动作后检查（没看到效果会停/问）、Look again、单窗口模式、双屏等待

## 2. 本次环境

- 目录：`F:\AIWorkspace\Deepseek-workspace\opensky`（新克隆、独立 `node_modules`）
- 测试支持目录：`F:\AIWorkspace\Deepseek-workspace\opensky-tests`
- `npm ci` 270 packages；npm 的 allow-scripts 拦截了 electron postinstall，手动执行
  `node node_modules/electron/install.js` 安装 Electron 45.7.0；koffi 原生模块加载正常
- 隔离 profile：`opensky-tests\profile-deepseek1214`（`--user-data-dir`）
- prefs：`provider=custom`、`models.custom=deepseek-v4.1-flash-1214`、`customBaseUrl=http://127.0.0.1:8787/v1`、
  `language=zh-Hans`、`onboarded=true`、`reviewMode=never`、`voice=false`、`autoListen=false`、`automaticUpdates=false`
- 本地 `dmx-proxy.js`：转发到 DMXAPI；按 Opensky 原生 DeepSeek provider 的 `options()` 加
  `thinking: {"type":"disabled"}`。key 从 DSH credentials 读取，仅 env 使用，不落日志/截图
- 机器有两个显示器（主 2560×1440；副 1152×2048）。未修改系统显示设置
- 本次只测**文字输入**（通过真实 OpenSky 输入框 + CUA 键入；也有早期用 CDP 填 input 的轮次）。
  没有测本地 Whisper 语音（source checkout 里未装 bundled whisper 环境，避免额外下载）

## 3. 复测结果

### 3.1 项目自身的测试

`npm test`（Node 24.12.0）：**1395 pass, 0 fail, 3 skipped, 1398 tests**。
说明它自己的离线/模拟回归维护得很好，但这不能证明我们这台机器的真桌面+DeepSeek 路径。

### 3.2 文字问屏（无动作）

通过 OpenSky 自己的 UI：`请用一句简短的话描述你当前看到的屏幕，不要操作电脑。`

- 请求 1 次，prompt 1969 / completion 28 tokens，HTTP 到模型返回 **1.35s**，无 reasoning token
- 回复：`当前屏幕是一个论文撰写对话界面，正在显示 Theorem 1 的修改分析、待执行的状态提示和底部的输入框。`
- 能正常看图、正常中文回答；这一步说明 API/视觉/文本链路通。

### 3.3 真实动作任务

| 任务 | 方式 | 结果 |
|---|---|---|
| 打开记事本并在里面输入 `Opensky 新版测试 2026` | 旧版同任务；新版本用 UI 提交 | **失败/暂停**：约 19s 后 `已暂停 · 目标已改变，请重新发出指令`；模型中间多次点击任务栏（x470,y980 等）找新窗口，最后才尝试点编辑器 |
| 点击记事本可见的“文件”菜单 | 首次 CDP 提交（Notepad 在前台） | 约 3s 时 `已暂停 · 点击要操作的窗口，然后选择“继续”`；模型已发 `click x28 y162`，随后即被安全门挡住 |
| 打开计算器并计算 123+456 | UI 提交，无预开窗口 | 模型发 `open calculator` 后立即 `已暂停 · 点击要操作的窗口...`，2 次尝试/继续都如此 |
| 点击记事本“文件”菜单 | **CUA 真实键入输入框**：先把 Notepad 放前台，再点击 bar 输入框、键入并 Enter | 它真的做了 **6 次模型调用 / 多次点击**，还用了 `zoom`；但点击坐标偏了（88,145 后模型自认“文件”约 x≈88,y≈145、上次点的是 x≈131）。最后显示“成功了吗？Opensky 无法确认结果……”，菜单实际没有打开 |
| 同上，点 0.9.9 新增的“再看一次” | 通过 CUA 点击“再看一次” | 模型承认：菜单未打开，可能坐标偏了；给出正确估计 x≈88,y≈145。没有假称成功 |
| 再试一次，用修正后的 x87,y145 点击 | 通过 CUA 在回复后继续输入 | 又立刻 `已暂停 · 点击要操作的窗口，然后选择“继续”`（这条是双屏/焦点路径的 needsFocus 安全门） |

### 3.4 两次 `已暂停` 的区别

- `目标已改变`：来自 guard 对动作的二次校验/桌面变化（旧版多次出现；0.9.2 声称已修复大多数）
- `点击要操作的窗口，然后选择继续`：是 0.9.x 的多显示器/焦点路径；我们机器有两个显示器，模型一出物理动作就常被它拦住
  （我们没动鼠标/键盘；可能是两屏 `screenForInput`/active-window 判定在我们环境仍不稳）
- 我们一次也没看到任务成功完成；也未见模型被误报的成功。它会自我纠正（“再看一次”后承认菜单没开），这点比旧版好。

### 3.5 CLI 路径

`node bin/opensky-cli.js ...` 在第一次屏幕捕获就报
`Windows security software blocked screen capture.`（PowerShell helper 被 Windows
AMSI 的 `ScriptContainedMaliciousContent` 拦截）；所以 CLI 不是本机的可用测试路径。
GUI 的 Electron 屏幕捕获不受这个错误影响（上面的模型都拿到了图）。

## 4. 为什么上次测试效果不好

1. **版本旧**：上次是 0.7.0 + 少量后续，之后 377 commits。旧版对 Windows 白名单/快捷键/
   target-changed/误暂停都有已知 bug；这些后来多次专门修复。#79/#103 等也随后关闭。
2. **模型不同**：README 的 shopping demo 是 **Linux + ChatGPT × GPT-6.3 Astra + Fast mode**；
   其它性能数据也是本地 Whisper/顶级 hosted 模型。我们只有 DMXAPI `deepseek-v4.1-flash-1214`；
   给 `custom` 网关加了与 OpenSky 原生 DeepSeek provider 相同的 `thinking: disabled`。
   模型本身对 OpenSky 的 tool schema / 中文 Windows 桌面的接地能力不如 demo 模型，
   会点偏（如“文件”点成 x131 而不是 x88）或反复找任务栏。
3. **我们关了 thinking、reviewMode=never**：为了对齐旧版测速、省时间；这可能让模型少了一步自检。
   `reviewMode=never` 也让安全门不弹审批，但这次卡住的是 target/focus 安全门不是审批。
4. **环境**：Windows 11、两台显示器；0.9.x 的多屏/焦点路径在我们这里仍明显做了错误的阻断。
5. **测试方法差异**：上次和本次前几轮通过 CDP 直接填 input，未充分模拟“在目标窗口上按快捷键唤起 bar”的
   焦点交接；所以只应把这些当作辅助证据。本次最后用 CUA 点击 bar 输入框并键入，才做出真实动作链
   （结果仍失败，但确实给模型图并点击了桌面）。另外本次没有真正测语音输入。

## 5. 结论

- **有更新，更新很大**；官方 v0.9.9 已发布，代码还持续在 main 修 Windows/多屏/语音。
- **它的工程质量看起来成熟**：1395 个自带测试全过；Look again 能诚实承认没点到。
- **但截至 2026-12-22 晚，用我们现有的 DeepSeek 1214 + 这台双屏 Windows，
  v0.9.9 仍无法稳定完成最简单的菜单点击/记事本输入任务**，不适合替换我们的语音助手。
- 如果要在它真实“best case”下验证口碑，需要用 demo 同级的模型（ChatGPT / Gemini）
  和 100% 缩放单屏环境；当前条件下不能把社区好评当成本机可复现结论。

## 6. 当前清理

测试结束已停 OpenSky Electron、CDP 9222、本地代理 8787，并关掉测试用空白 Notepad；
没有改系统显示设置，没动我们自己的 VoiceWake。测试脚本、profile、proxy.jsonl、截图仍在
`opensky-tests`，源码仍在 `opensky`，可供复查。
