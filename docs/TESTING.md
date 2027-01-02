# VoiceWake 版本说明与验证记录

## 1.15.0 · 长语音、停顿和接着说

**输入测试。** 在 Windows 上把合成的普通话以 48 kHz 单声道、20 毫秒一块、每 100 毫秒检查一次收音状态的方式，按实际语速输入离线引擎。启用边聊边办，手动启动收音，使用本机 SenseVoice int8 模型。每个样本观察一次。下表的时间从音频开始算起，文字差异为去标点和空白后的编辑距离。样本、模型、音频和过程日志不进入发布包。

| 样本 | 观察结果 |
|---|---|
| 相同的 36.92 秒普通话 | 1.14.0 在约 15.2 秒结束收音。1.15.0 候选版在 37.5 秒结束收音，37.9 秒输出一次完整转写，保留最后一句，127 字有 1 处差异。 |
| 110.30 秒连续表达 | 110.9 秒结束收音，111.3 秒输出一次转写，402 字有 6 处差异。转写保留最后一句。待识别音频列表峰值约 17.6 秒。 |
| 说「等我想一下」后停 6 秒 | 两段合为一次转写，27 字与样本文字一致。 |
| 开始最终识别后接着说 | 约 16.7 秒转入识别，16.9 秒恢复本轮收音，23.1 秒只输出一次最终结果。 |
| 126.20 秒超过默认上限 | 约 120.5 秒生成一份未发送转写，继续输入余下音频和 7 秒静音，无指令发出。 |
| 缩短上限至 17.5 秒再测试 | 超限后的尾音未触发新请求。静音约 2 秒再说新句，仅新句生成最终结果。 |

**其他检查。** 客户端、续听、更新和界面自检覆盖旧配置迁移、自定义值、部分转写失效、长句分段与重叠、持续说话时的音量判断、超限保护、补充问题和独立命令。输入中的分段只在本机识别。普通聊天问题若已发出，在符合续说条件时会尝试取消旧请求并发送合并后的问题，不能撤回服务端已经收到的内容。

本轮音频回放未打开真实麦克风，没有向 DSH 发送用户命令，也没有外放回答。实际语速、噪声、口音与回声可能影响自动判停和识别。见[真人试说步骤](FOLLOWUP_TEST.md#voicewake-1150-长语音复测)和[设置说明](SETUP.md#长语音与停顿)。

## 1.14.0 · 并行查询、结果朗读与最近活动

配套语音桥 1.10.0。此版本继续使用 v2 协议。验证时先检查运行中心跳的 `bridgeVersion`、`duplex: 1`、`lookups: 2` 和 `speech: 1`。主动关闭 `deepseekTts` 时，`speech` 应为 0。天气由 VoiceWake 直接查询，单次天气成功不能证明文字模型或语音合成可用。

**界面验证。** 在独立测试程序中以模拟数据检查「最近活动」的空白状态、两地查询、带来源的多条结果、待确认操作及窄窗口，100% 和 150% 缩放均通过。验证了关闭窗口不取消查询、核对内容变化后旧确认失效、复制保留天气出处、朗读不附网址。见[界面示例](images/recent-activity.png)。此项不涉及真实天气、麦克风或扬声器。

**实测与模拟的边界。** Windows 发布构建的客户端自检、连续对话、增量更新和界面自检均通过。语音桥 103 项模拟测试通过。用模拟语音输入重放「好好的，你先去给我查一下今天的天气怎么样吧」，检查城市追问、两地请求、插问时间、等待收音结束、依次呈现、取消已返回但还没播的结果，以及查询和电脑操作互不覆盖。没有通过麦克风录音或播放扬声器。

另用公开城市名并行实查北京、上海两地的天气，一次观测分别约 0.83 秒和 1.13 秒。该时间仅涵盖天气服务，网络、地点和缓存会影响结果。

**可复测场景**

| 场景 | 预期结果 |
|---|---|
| 问「查一下今天的天气」，再答「杭州」，接着问「那明天呢」 | 直接追问城市，补全后查询，保留短期地点上下文。无须点击确认。 |
| 问「北京和上海明天天气怎么样」，等待时插问「十五乘以二」 | 两项查询可同时进行，回答算式不会取消查询。结果在空闲时依次呈现，开启朗读时自动播报。 |
| 说「查一下光合作用是什么」 | 走独立文字问答，无工具、个人记忆或普通会话历史。语音桥不可用时提示检查连接。 |
| 在「边聊边办」中说「打开记事本」，随后改口、取消或等待超过 20 秒 | 原操作不得执行，查天气或查询常识也不能替用户确认。 |
| 点击「朗读最新结果」、说「停止播报」 | 只操作播放，不重新查询或执行电脑动作。 |
| 唤醒提示音无法播放 | 跳过该提示，不回退到 Windows Asterisk 系统音。 |
| 对比默认音色、优先本机播报、关闭朗读 | 普通回答默认优先使用 DeepSeek，再尝试 Edge 和 Windows。优先本机时先使用 Windows。关闭朗读后仍可查看文字结果。 |

实际联网、模型与语音服务可用性、外放回声和插话体验需分别验证。复测时请使用隔离配置和示例问题，不向个人会话注入测试指令。[操作范围与隐私](SETUP.md#天气和常识查询)

## 1.13.0 · 本机窗口操作与任务改口

配套语音桥 1.9.0。窗口动作、语句匹配和语音交互分开验证。

- 在 Windows 上创建独立的透明 WinForms 测试窗口，按子进程和窗口句柄限定作用范围。32 次窗口枚举的中位数为 0.14 毫秒，P95 为 0.43 毫秒。7 次状态改变用时 0.9 至 33.4 毫秒，其中从最小化切回前台用时 30.7 毫秒。另有 5 次检查或重复操作，均返回已满足。样本只代表本机测试窗，不能推算其他应用耗时。
- 与 1.8.0 比较语音桥应用启动匹配器，11,250 组输入结果一致。配置 100 个虚构应用，每组热测 1,000 次。普通非启动语句读取配置文件的次数从 1,000 次降到 0 次。可能启动应用的语句仍逐次读取，匹配中位数从 0.412 降至 0.090 毫秒。没有启动这些应用。
- 客户端自检覆盖 20 个目标选项与 4 种动作的整句匹配、重复操作、焦点改变、窗口身份失效、验证超时和取消。离线托盘测试使用模拟窗口，检查普通唤醒、连续指代、改口、重新确认、状态查询、过期口令、重播、待确认时显示数量，以及任务窗接收焦点后的确认。设置页以示例数据验证 100% 和 150% 缩放。
- 未使用真实麦克风、个人会话、聊天窗口或在线模型测试整段语音交互。实际响应还包括停顿检测、识别、应用自身响应和语音播放。

## 1.12.0 · 语音桥响应与运行版本

配套语音桥 1.8.0。以下测试均在隔离目录进行，使用模拟宿主和虚构问题。对照版本为 1.11.0 与语音桥 1.7.0。各阶段独立测量，不能相加作为端到端延迟。

| 本机测试 | 旧版中位数 / P95 | 新版中位数 / P95 |
| --- | ---: | ---: |
| 客户端收到回复文件并校验，普通和前台各 50 条 | 45.86 / 91.59 ms | 4.97 / 8.30 ms |
| 插件普通指令，从写入到发布本地时间回复，60 条 | 64.7 / 127.9 ms | 25.2 / 31.4 ms |
| 插件前台问答，同批 60 条 | 51.8 / 113.8 ms | 11.1 / 14.7 ms |
| 插件收藏问答，同批模拟资料模型 60 条 | 70.2 / 132.9 ms | 29.5 / 39.4 ms |

- 五条单动作窗口和搜索指令，模拟判档 450 毫秒、会话 40 毫秒、语音合成 1100 毫秒。旧版共调用 10 次辅助模型，新版 0 次，均保留 5 次任务提交。模拟会话未实际操作桌面。此实验验证调用次数和调度顺序，不能预测真实工具耗时。
- 覆盖通知合并、取消、轮询恢复、重载后停止旧监听、工具结果不预览、本机分句保序、复杂指令保留正常推理、偏好保存和心跳过期。用模拟心跳检查设置页「待重载」「已连接」「未连接」及两个缩放比例的布局。
- 真实 DSH 多步任务、语音输入、输出音质及端到端延迟需结合实际运行环境验证。

## 1.11.0 · 字幕翻页、语音恢复、快速问答

配套语音桥 1.7.0。测试使用隔离目录、虚构提问、模拟模型及播放设备。

- 客户端检查本机问候、算式与混合指令，中文、英文、标点、表情和长句分页，按播放位置跟随、滚轮回看与切换音频。用 96、144、192 DPI 的合成画面检查字幕和页码。界面自测覆盖静音提示、停止重播、旧回调、续听和输入竞争。
- 使用正常、损坏、截断、全静音等音频检查回退和分句播放。验证播放设备启动失败、中途断开、取消与私密回复不走联网备用语音。语音桥测试覆盖跳过判档、短时追问、深度切换、实时和复合任务分流、语音超时、失效结果与取消。
- 在一台 Windows 开发机上，交替输入「你好呀」和「你能干什么」，从已识别文字经本机匹配，到 Windows 中文离线首句音频就绪，在播放设备入口截停。两轮各 9 次，首次分别为 171 和 151 毫秒，后续 22 至 43 毫秒。这组数据不含收音、识别、联网或扬声器启动时间。
- 实机仍需验证麦克风到出声的端到端时延、真实 DSH 模型与语音服务、蓝牙耳机切换及外放时的打断。

## 1.10.0 · 会议笔记、行动项和会前准备

配套语音桥仍为 1.6.0。除单独说明的模型试验外，自动测试只用临时笔记、虚构文本和模拟输入。

- 客户端覆盖会议口令、否定与引用、带负责人和相对日期的任务、重复内容、批准前的原文变化、批量选择校验、原句定位及删除来源后的待办保留。会前准备检查标题、项目标签、周期提醒、15 分钟边界、重启去重与到点独立提醒。
- 语音路径用合成 PCM 和模拟识别检查分段、暂停、最后一句、队列过载、缺少模型、设备断开以及命令与转写的隔离。界面自测覆盖同意前取消、启动失败重试、结束后保存、框选原文不自动变成待办、默认选择、修改、去重和失败重试。
- 另在开发机将 Windows 中文离线语音直接送入本机 SenseVoice 模型。三句模拟讨论得到一条结论和两项待办，正确识别小林负责的次日 15 点事项。暂停时输入的第四句未写入，无语音指令触发。未采集真实会议或桌面内容，未评估多人混音、远场识别率和长时会议稳定性。
- 使用虚构笔记检查 96 和 144 DPI 下的会前准备、笔记、授权、转写状态、整理以及提醒弹窗。

## 1.9.0 · 今日安排与循环提醒

配套语音桥仍为 1.6.0。测试使用临时目录和虚构条目，语音用例从识别后的文本开始。

- 客户端及界面自测覆盖到期顺序、今天和明天、补充时间、否定语句、完成确认、排序发生变化、过期或并发修改、撤销和多项推迟。
- 循环用例覆盖工作日跨周末、每周、大小月与闰年、短月恢复 31 日、提前和延后完成、错过多期、重启读取，以及旧版单次提醒与无效规则隔离。额外用 6000 组日期逐日计算比对本地投影。
- 已查看 96、144 DPI 下常规与紧凑时间轴及重复设置界面。语音桥、续听、界面与升级按仓库流程回归。未使用真实收音、在线模型或个人日程，未以整月实等验证定时行为。

## 1.8.0 · 框选收藏、问答与记忆有效期

配套语音桥 1.6.0。用虚构笔记、隔离目录、合成画面与模拟模型验证。

- 本机发布构建通过客户端、续听、更新与界面自检。覆盖语音框选入口、跨屏坐标裁剪、取消、主动建议、拒绝与过期、偏好反转、编辑保留有效期和冲突保护。
- 语音桥回归覆盖本地日期跨闰日、到期日仍有效、过期后前台与后台均跳过、敏感正文过滤和两个开关文件的保护。上海、洛杉矶和 UTC 三个时区各 61 项通过。
- 两档缩放检查随手记、编辑、提醒、问答、设置。问答检查移除、重排、权限变化、重新检索、实际发送片段和答案引用。独立的 C# 与 JS 联调在默认和自定义记忆目录各通过 85 项检查。
- 检索样例包含差旅票据、组会、地点、日期和编号。结果只反映合成回归样本。Windows OCR 在合成中文图上验证，未读取真实桌面，实机多屏拖动、真实麦克风和在线模型效果仍需实际使用验证。

## 1.7.0 · 随手记与资料问答

配套语音桥 1.5.0。全部使用虚构资料，操作与限制见[随手记说明](SETUP.md#随手记)。

- Windows x64 发布构建通过。客户端 508 项、对话传输 71 项、续听与音频 250 项、更新器 47 项及安装器回滚检查通过。覆盖语音收藏、确认词隔离、过期、停车查询、中文日期、相对提醒、去重、并发更改、提醒延后与重启。
- 界面自检通过。用 96 和 144 DPI 检查了随手记、待办、编辑器、原文片段、设置和提醒。核对了资料编辑后旧片段不能发送、关闭模型参考、旧桥降级、取消和仅发送已预览正文。未读取真实剪贴板。
- 本机导入测试覆盖文本、链接、DOCX、PPTX。另用合成位图、PNG、JPEG、BMP、单页和双页 PDF 调用 Windows OCR，检查识别和中途取消。超限图片、超过 24 页的 PDF、过大的文件及过度膨胀的文档 XML 被拒绝。没有测真实扫描论文的识别率。
- 语音桥模拟宿主 58 项，续听解析 18 项、结束标记 7 项、朗读清理 13 项和屏幕指令解析 17 项通过。复用同一文件名也能区分桌面任务、日常对话、资料问答。错误引用、过期实例、取消后迟到的回答和已关闭模型参考均有回归测试。
- 另在临时目录用独立进程运行 C# 文件客户端及 JS 语音桥，模拟 DSH、模型及语音服务。默认与自定义中文记忆目录各通过 85 项检查，涵盖知识问答、引文核对、历史隔离、取消及后续请求。1,000 条各约 2,000 字的合成数据测得同实例重复读取约 2 毫秒，首次读取约 0.3 至 0.5 秒。用 16 个实例争用写入，并在持续轮询下编辑 2,000 次。该结果仅反映本机临时测试条件。

**实机待验。** 真实麦克风说话、离线语音播放、休眠唤醒时的提醒、DSH 插件重载及真实模型的引文和回答质量仍需在实际使用环境中验证。

## 1.6.0 · 记忆库

VoiceWake 1.6.0 与语音桥 1.4.0 共享已有 Markdown 笔记。测试仅用虚构资料。操作和数据范围见[记忆库说明](SETUP.md#记忆库)。

- `--selftest-client` 418 项通过，含记忆库读写、冲突保护、中文查询、新旧偏好核对、语音确认、超时、歧义和删除。对话传输自检 71 项。另用临时笔记做 200 次随机增删改和 40 轮并发写入，每轮 12 个请求共享同一初始版本，均只有一个成功。
- `--selftest-ui` 通过，覆盖离屏记忆页、搜索、分类控件、草稿、开关立即生效、日常语音与后台任务确认分离、模型参考条数显示。核对了 96 与 144 DPI 的窗口，另用本机中文语音合成虚构句子到内存，未播放音频。
- `node dsh-voice-bridge/tests/bridge.test.mjs` 55 项通过。续听解析 18 项、结束标记 7 项、朗读清理 13 项、屏幕指令解析 17 项通过。客户端续听与音频 250 项、更新器 47 项和安装器回滚自检通过。
- 独立进程运行真实 C# 文件客户端、记忆库和 JS 语音桥，模拟 DSH 宿主、模型和语音服务。默认目录与自定义中文目录各运行 7 轮、通过 70 项检查。新偏好保存前不写文件，修改后只提供新内容，删除后匹配数归零，普通提问未传入相关笔记或之前的个性化回答。

**实机待验。** 分别试用唤醒和边聊边办，核对麦克风转写、中文语音播放、确认超时、实际 DSH 热重载和个性化回答。语音确认不验证身份。请使用可公开的示例，不要上传个人笔记。

## 1.5.0 · 边生成边播报

VoiceWake 1.5.0 与语音桥 1.3.0 支持前台分句合成、同步字幕、暂停和按句续播。说到一半的停顿与简短问句采用不同的收音时长。「减少误打断」可选，初始关闭。详见[设置和语音示例](SETUP.md#边聊边办)。

![当前播报的句子和后台进度](images/capsule-speaking.png)

**本地验证。** 运行 `scripts\publish.ps1` 后，客户端 304 项、对话传输 71 项、续听与音频 250 项、更新器 47 项通过。安装器通过替换、回滚与用户数据保留检查。离屏窗口自测覆盖首句提前播放、迟到字幕、插话、后文到达前后恢复、重听、后台任务优先级和设置保存。语音桥 44 项、续听解析 18 项、结束标记 7 项、朗读清理 13 项、屏幕指令解析 17 项通过。

**离线时延复测。** 在有 Node.js 与 .NET 8 SDK 的环境运行 `powershell -NoProfile -ExecutionPolicy Bypass -File scripts\voice-latency\run.ps1`。脚本使用项目的 JS 语音桥和 C# 客户端，模拟模型在两句之间停 1000 毫秒，每次合成等待 80 毫秒后返回静音 PCM。每组预热 1 次，再交替测试各 5 次。测量从提交问题到完整读取并校验首个 WAV 的时间。各批次的原始样本和摘要写入 `dist/voice-latency/`。

| 本地批次 | 关闭分句的中位数 | 开启分句的中位数 | 模型结束前读到音频（关闭 / 开启） |
|---|---:|---:|---:|
| 1 | 1205.4 ms | 171.1 ms | 0/5　·　5/5 |
| 2 | 1205.8 ms | 247.5 ms | 0/5　·　5/5 |
| 3 | 1209.5 ms | 170.0 ms | 0/5　·　5/5 |

该实验只验证合成能与模型生成重叠。真实首音还取决于收音断句、转写、网络、模型、语音服务和播放设备。请分别用耳机和外放检查插话首字、说到一半的停顿、背景人声、暂停续播以及 DSH 重载。当前没有声纹验证。日志中的 `queuedMs` 记录播放排队至调用播放器的时间，`sinceSpeechMs` 使用最近一次语音结束时间，重播和后台通知也可能引用旧时间，均无法代表声音到达人耳的时间。

## 1.4.0 · 边聊边办

VoiceWake 1.4.0 与语音桥 1.2.0 分开处理聊天与后台工作。免唤醒会话默认需要主动开启。重新唤醒或插话只中断回答，语音取消后台工作需要明确说「取消后台任务」。退出聊天会作废未提交的输入、确认和排队项。正在执行的任务仍可返回结果，完成后不会自行恢复免唤醒。

![同时显示的后台进度和语音转写](images/capsule-duplex.png)

在 Windows x64 上使用 .NET 8 和 Node 进行以下离线验证。设置页在 100% 和 150% 缩放下分别渲染，使用示例数据。[查看设置截图](images/settings-duplex.png)

| 检查 | 范围 |
|---|---|
| `--selftest-followup` | 194 项。合成 PCM、模拟播放参考、混音插话、短时噪声、无参考降级、播放准备期插话、中文停顿与退出后的识别失效。 |
| `--selftest-client` | 282 项，另含 29 项前台通信检查。包括本机设置、任务确认与过期、队列上限、迟到回复、两个通道互不取消、四档 DPI 和三档大小的点击区域。 |
| `--selftest-ui` | 通过临时目录模拟语音桥，检查前后台同时返回、改口、重播、结束、取消、空闲退出、设置导航和更新窗口。 |
| `--selftest-update` | 47 项更新检查及安装器回滚、启动确认和用户数据保护。 |
| Node | 32 项模拟语音桥测试及 55 项解析、回复与语音清理回归。 |

另在隔离目录中用两个进程运行客户端对话逻辑与语音桥实际轮询。模拟 DSH 挂起任务时，前台完成问答、结合上下文追问、打断流式回答并返回算术结果。退出聊天后再让模拟任务返回，前台仍能收到结果。宿主收到一次任务提交，未收到任务取消。

**实机验收仍待完成。** 上述结果不代表真实模型和音响的时延、回声或误唤醒表现。建议分别戴耳机和用外放，按[试一次边聊边办](SETUP.md#试一次边聊边办)验证插话首字、短停顿、旁人说话、麦克风失联恢复与 DSH 热重载。当前方案没有声纹身份校验。

## 1.3.5 · 搜索与编辑设置

隐藏启动自测 `--selftest-ui` 使用临时配置、模拟发布清单和实际 WinForms 控件。覆盖五页导航、输入关键词时不请求更新、选择搜索结果、数值越界与停顿冲突、跨页草稿、恢复原值、连续保存、关闭朗读后禁用音色，以及缩短窗口后保存按钮仍可访问。更新页已有可用版本时，搜索结果不会把焦点交给安装按钮。

以下为 150% 系统缩放下的设置窗口内容。悬浮窗示例使用模拟音量，不读取麦克风。软件更新截图使用离线示例数据。

![唤醒与识别设置](images/settings-recognition.png)

![悬浮窗和大小预览](images/settings-overlay.png)

## 1.3.4 · 安装结果与开关绘制

更新并重启后会回到「软件更新」，显示运行中的版本和安装结果。切换设置页时重新绘制开关背景，避免残留上一页的文字或色块。

## 1.3.3 · 托盘与软件更新

在「设置 → 悬浮窗」切换 82%、90%、100% 三档大小，保存后即时生效。使用「更多 → 预览悬浮窗」检查收音、执行和回复状态。

旧版在 Windows 隐藏启动下首次显示更新窗时，WinForms 的 `Visible` 为真，原生窗口却不可见。新版共用一个设置窗口，并显式还原。CI 使用 `Start-Process -WindowStyle Hidden` 运行 `--selftest-ui`，通过 Windows 的 `IsWindowVisible` 核对窗口。测试覆盖从设置进入更新页、最小化还原、重复点击不触发安装、离线重试和清除过期版本提示。使用本地模拟清单，无需麦克风或网络。

更新自检还检查增量下载字节数和安装器进程确认。托盘显示的当前版本来自正在运行的程序，检查更新时发现的版本另行显示。安装结果记录在 `logs/updates.log`。

## 1.3.2 · 轻量胶囊

右键托盘图标，选择「预览悬浮窗」。蓝白反光沿玻璃内侧移动，外围只留柔和的光晕和阴影。观察示例波形起伏时，边缘应平滑亮起、缓慢淡下。开启「减少动效」后，边缘和小球静止，音量条仍会变化。

客户端自检在 100%、125%、150%、200% 四档缩放下检查内侧反光、外侧透明度、远处阴影稳定性和文字可读区域，并验证不同帧率下的亮度响应。预览采用模拟音量。

![当前小巧尺寸在深色背景下的收音状态](images/capsule-listen-dark.png)

## 1.3.1 · 随音量变化的蓝白流光

右键托盘图标，选择「预览悬浮窗」。观察光带绕过圆角、随示例音量起伏，执行时加速，回复时放缓。点击示例回复可结束预览。开启「减少动效」后，外圈应保持静止，音量条仍会变化。

客户端自检在 100%、125%、150%、200% 四档缩放下比较相同文字、不同时间与音量的像素，检查外圈流动、小球运动、文字稳定和画布边缘透明。预览使用模拟音量，不验证麦克风或宿主连接。

## 1.3.0 · GitHub 增量更新

新版本在托盘提供「检查更新…」。自动检查不替换程序，确认下载时显示需要更新的文件数及网络下载量。更新器会复用相同文件，验证压缩包、解压后每个文件的 SHA-256、版本与协议，并在现有程序仍运行时执行新版客户端自检。新进程启动失败时尝试恢复旧程序。更新来源信任 GitHub 上本仓库的正式发布，未使用独立的代码签名。

本地已完成两种 win-x64 程序包的构建、解压测试及清单解析。更新测试覆盖版本比较、模拟网络与重定向、压缩包异常、文件复用、取消、安装阶段的校验与回退，以及保留个人数据。以下命令适用于 1.3.0 及更高版本，执行前请先[核对程序版本](SETUP.md#版本检查与更新)。

```powershell
$exe = (Resolve-Path '.\dist\VoiceWake\VoiceWake.exe').ProviderPath
$p = Start-Process -FilePath $exe -ArgumentList '--selftest-update' -WindowStyle Hidden -Wait -PassThru
if ($p.ExitCode -ne 0) { throw 'Update self-test failed' }
# 下列命令只读取 GitHub 正式版清单，需联网和 .NET 8 Desktop Runtime
dotnet .\dist\VoiceWake\VoiceWake.dll --check-update
```

真实语音和宿主联调仍需按[验收清单](INSTALL_FOR_AGENTS.md#acceptance-checklist)单独核实。下面的记录属于早期版本。

## 1.3.0-preview.1 · 本地预览

配套语音桥为 1.1.0，文件协议为 v2。此处记录本地工作区构建，尚未公开发布。现有安装需要[配套更新客户端和本地插件](SETUP.md#版本检查与更新)，旧市场索引不能提供这一版。

### 界面与操作

- 蓝白胶囊在收音时显示转写和电平，执行时显示步骤和动作，回复时点正文可查看全文。托盘双击直接收音，右键进入设置。默认不覆盖剪贴板。
- 状态提示参考 [Windows Voice Access](https://support.microsoft.com/en-us/accessibility/windows/voice-access/get-started-with-voice-access)，动效参考 [Fluent 时间与缓动](https://learn.microsoft.com/en-us/windows/apps/design/motion/timing-and-easing)。关闭动画时仍保留文字、音量反馈和操作按钮。
- 连续对话不自动打开持续截屏。普通续听默认等待 5 秒，可在设置中调整。说唤醒词改口、点停止或暂停监听都会中断当前交互。停止不能撤销已发生的动作。
- 每条指令独立确认和取消。未提交的指令默认 30 秒过期，投递尝试最多 3 次。已经开始的正常长任务不受该过期时间限制。宿主重载后，携带旧实例 ID 的请求会被拒绝。
- 本地启动应用只报告系统是否接受启动请求。如果下一条话在 90 秒内提到「它」「在里面」等，语音桥会把应用名和窗口尚未核实的状态一起带给模型。
- 工具调用前的过程文字不能充当最终回复。最后一个含工具结果的步骤出现明确错误时，胶囊与语音提示待核实，点开仍可看原回复。后续步骤有正常工具结果时恢复常规播报。该规则只使用宿主的报错信号，无法证明每项桌面操作都已生效。

### 本地验证范围

使用 Windows x64 和 .NET SDK 8.0.428，发布依赖 .NET 8 Desktop Runtime 的 VoiceWake 和独立的 FastEyeCapture。编译 0 警告、0 错误。通过下列 255 项离线检查。

| 检查 | 数量 | 覆盖内容 |
|---|---:|---|
| `--selftest-followup` | 149 | 唤醒前缀、短句、连续对话、停止词、超时、旧识别结果、播报抢占、麦克风状态 |
| `--selftest-client` | 29 | 设置持久化和错误恢复、心跳与指令匹配、取消、过期、旧回复、全文入口、100% / 125% / 150% / 200% 离屏渲染及球体变化 |
| 语音桥模拟集成 | 22 | 模拟文件系统、进程启动、DSH 事件和 TTS，覆盖重载、失败重试、上下文、打断、迟到结果及报错保护 |
| 其余 Node 回归 | 55 | 续听解析 18、回复标记 7、朗读清理 13、FastEye 意图 17 |

另以 `--preview` 运行发布版原生分层窗口，约 8.8 秒后正常退出，未报告分层绘制失败。发布版导出的三张 PNG 与 README 所用图片逐一匹配。预览使用示例文本和模拟电平。暂存升级检查覆盖无效协议拒绝、旧目录保留和新旧运行时隔离。

### 复现方式

先按[贡献指南](../CONTRIBUTING.md)构建，并确认 `dist\VoiceWake\voicewake.protocol.json` 声明协议 2。旧程序可能忽略自检参数而开启真实监听。以下命令在仓库根目录执行。额外的 `--frames` 参数可让渲染器一并导出 144 张动画帧。从 1.3.1 起，静态预览会同时导出浅色和深色背景。使用 `--frames --dark` 可在深色背景上导出动画帧。

```powershell
$exe = (Resolve-Path '.\dist\VoiceWake\VoiceWake.exe').ProviderPath
$scratch = Join-Path $env:TEMP ('VoiceWake-check-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $scratch | Out-Null
$previous = $env:VOICEWAKE_ROOT
try {
    $env:VOICEWAKE_ROOT = $scratch
    foreach ($arg in '--selftest-followup','--selftest-client',('--render-preview "' + $scratch + '"')) {
        $p = Start-Process -FilePath $exe -ArgumentList $arg -WindowStyle Hidden -PassThru -Wait
        if ($p.ExitCode -ne 0) { throw "$arg failed" }
    }
    Get-Content -LiteralPath "$scratch\data\followup-selftest.txt" -Tail 3
} finally { $env:VOICEWAKE_ROOT = $previous }
node --check dsh-voice-bridge/index.js
node dsh-voice-bridge/tests/followup.test.mjs
node dsh-voice-bridge/tests/bridge.test.mjs
node scripts/reply-marker-regression.mjs
node scripts/speech-sanitize-regression.mjs
node scripts/fast-eye-parse-regression.mjs
```

**尚待实机验收。** 本轮没有启用真实麦克风、联网合成语音、操作现用 DSH 会话、改变开机启动或发布到插件市场。需按[启动与验证](SETUP.md#4-启动与验证)复测真人短句、外放打断、设备断开恢复、跨屏交互、真实宿主的取消与重载。以下记录属于更早版本。

---

## 历史验证记录（2026-12-15）

环境：Windows 11 x64，屏幕 3840×2160 @150%，USB 麦克风，
桌面扬声器，已安装 .NET 8 Desktop Runtime，使用 .NET 8 SDK 8.0.428 构建。
唤醒词：**你好小yi**（拼音 token：`n ǐ h ǎo x iǎo y ì`）。

---

## 1. 唤醒词识别（KWS）—— 离线、纯音频、不依赖 ASR 文字

用 Windows 中文 TTS（Microsoft Huihui）合成 15 条测试音频（7 条正样本 + 8 条负样本），
分别用两个 sherpa-onnx zipformer KWS 模型跑（`spike/KwsSpike file`）：

| 模型 | 正样本命中 | 负样本误报 |
|---|---|---|
| `sherpa-onnx-kws-zipformer-wenetspeech-3.3M-2024-01-01` | **7 / 7** | **0 / 8** |
| `sherpa-onnx-kws-zipformer-zh-en-3M-2025-12-20`（采用） | **7 / 7** | **0 / 8** |

阈值参数：`keywords_threshold=0.25`、`keywords_score=1.0`（模型默认值）。
负样本设计：只闻「你好」/「小yi」/「小yi小yi」/「今天天气真不错…」/「我想问一下小yi到底是什么」/
「你好笑一笑」/「你好像一个小yi人」/ 一段长句（不含唤醒词），均未误触发。

正样本覆盖：单独说「你好小yi」、带指令「你好小yi，帮我打开浏览器」、
带逗号停顿「你好，小yi，今天天气怎么样？」、前面带「嗯」、慢速/快速语速。

> 说明：这是 TTS 干净音频的基线测试，用于证明模型/关键词/解码配置正确；
> 真人口音、远场、噪声下的命中率与误唤醒率需要后续实测调参（阈值可调）。

**为什么不是"先语音转文字再匹配"**：sherpa-onnx 的 KWS 是流式 zipformer transducer 声学模型
（按拼音 token 建模），解码时只保留预定义关键词的路径。业界（小yi/小爱/Siri 等）也普遍采用
"常驻小模型声学 KWS + 二次校验/云端复核"的两段式方案；这样不依赖 ASR 的字面结果，也没有标点差异问题。

## 2. 麦克风回环测试（真实音频链路）

让 `spike/KwsSpike mic` 用 WASAPI 共享模式打开默认麦克风，同时用扬声器
（音量 16%）播放合成的「你好小yi，帮我打开浏览器」：

```
[mic] device=32 bit IEEFloat: 48000Hz 2 channels
[out] 默认输出设备 mute=False vol=0.16
[in ] 默认输入设备
[14:51:06.854] HIT #1 keyword=你好小yi at t=6.56s
[mic] done, hits=1
```

- 48 kHz 立体声 float 采集 → 内部重采样 16 kHz → KWS 命中。
- 证明：共享模式采集可用、真实麦克风链路可用、命中后时间戳正确。

## 3. 完整应用（VoiceWake）端到端测试

### 3.1 唤醒 → 收音 → VAD 判停（真实麦克风，TTS 回放）

`dist/VoiceWake/VoiceWake.exe` 运行时，从扬声器播放「你好小yi，帮我打开浏览器」：

```
15:10:56.530 [INFO] WAKE #1 keyword matched (noiseFloor=0.0001)
15:10:56.946 [INFO] speech start (rms=0.0284, thr=0.0080)
15:10:58.448 [INFO] end of utterance: silence=900ms dur=1919ms
15:10:58.448 [INFO] recognizing 2.9s of audio
```

- 唤醒后自动进入收音；能量 VAD 在停顿 800 ms 后自动结束；录音时长/判停符合预期。

### 3.2 悬浮窗 v3（按用户给的 GPT 效果图重做）

- 尺寸：逻辑 352×64（胶囊 336×48），@150% = 528×96 —— 高度约为 v2（156）的 60% / v1（225）的 43%。
- 布局照参考图：左侧发光圆球（内含白色麦克风图标）→ 竖分隔线 → 标题「正在聆听」+ 副标题
  → 右侧 7 根渐变声波条 → ✦ 星芒 → 「⋯」圆钮。
- 状态：`正在聆听`（标题）/ 副标题显示实时转写；`识别中 · 思考中`；`已识别`（标题换成转写正文）。
- 流光：**监听/说话时是静态渐变描边（不流动）**，只保留声波条随音量摆动；
  进入「识别中 · 思考中」及已识别（后续接入处理）时才开启流光描边 + 顶部彗星高光。
- 截图：`data/v3-listening-crop.png`、`data/v3-thinking-crop.png`、`data/v3-final-crop.png`。

### 3.2b 悬浮窗 v6（v3 的"去黑边 + 真流光 + 重画图标"修正）

用户反馈 v3：外圈有一圈大黑边（窗口底色不透明）、聆听和思考的流光区别不大、左侧麦克风图标不好看。
v6 改动：

- **去掉黑边**：改用 `UpdateLayeredWindow` + 32bpp ARGB 画布做 per-pixel alpha 的 layered window
  （WS_EX_LAYERED + ULW_ALPHA，SourceConstantAlpha 做淡入淡出），不再用不透明 `Opacity`。
  窗口背景全透明，胶囊外只剩柔和的彩色光晕；验证：原黑条位置像素 (1920,2060) 由 0,0,0 变为背景色 250,250,250。
- **真流光**：聆听 = 固定调色板（青→紫→粉→薄荷）的静态渐变描边 + 声波条摆动；
  「识别中 · 思考中」/ 已识别（处理中）= 同一调色板沿胶囊周长**平移滑动**（相位 0.16/帧）+ 顶部彗星高光。
  验证：思考状态相隔 0.5s 的两帧在画面区域有 3812 个采样像素变化。
- **重画 orb**：径向渐变玻璃球（白蓝中心→紫）、彩色渐变外环、外发光晕、左上高光、白色麦克风图标。
- 为了容纳光晕，逻辑尺寸 360×72（胶囊仍 336×48），@150% = 540×108。
- 截图：`data/v6-listening-crop.png`、`data/v6-thinking-crop.png`、`data/v6-orb-zoom.png`。

### 3.2c 悬浮窗 v7–v9（按用户参考图做 1:1 风格复刻）

用户给了 GPT 效果图（`data/reference-gpt.png`），并指出：边缘像素感重、流光不像波浪、配色发灰发土、orb 内图标不够好看。
v7–v9 重写绘制：

- **2× 超采样**：所有矢量绘制先在 1080×240 画布上画，再 `HighQualityBicubic` 缩到 540×120，
  边缘平滑（`data/v8-orb-zoom.png` 可放大看）。
- **波浪流光**：描边不再等宽——沿胶囊周长的线宽按 `sin(2π·3u − 2.6·phase)` 起伏（最细 1.9 → 最粗 3.7 逻辑像素），
  亮度也在波峰处混白（hot spot），同时色相沿周长做 `0.085·sin(2π·2u+1.6·phase)` 的摆动 + 整体平移
  → 光像波浪一样绕胶囊"跑"。思考/处理时 phase 每帧 +0.14，聆听时冻结。
- **内部极光波**：胶囊内 4 层正弦波带（紫/蓝/青/薄荷粉），clipped 在胶囊内，思考时随相位横向流动。
- **配色**：从参考图取样后改用高饱和调色板：`#40E2FF → #4680FF → #9450FF → #E456FF → #FF60C2 → #4FFFC6`，
  底色改为深靛蓝 `#211D4C → #0F1026`（之前偏灰绿）。
- **orb**：径向玻璃球 + 内部粉/青两股正弦波带（会随 phase 流动）+ 渐变亮边 + 左上高光 + 白色麦克风。
- **布局按参考图**：orb 半径 20 逻辑像素、分隔线、标题 17.5px→自适应缩小、8 根渐变色声波条、✦ 星芒、⋯ 圆钮。
- 验证：思考态相隔 0.35s 的两帧，采样区有 ~6955 个像素显著变化（vs 聆听态主要由声波条摆动产生 ~9120 个变化，含一次状态切换）。
- 截图：`data/v9-listening-crop.png`、`data/v9-thinking-crop.png`、`data/v9-final-crop.png`。
- 备注：偶发在截图里看到过一条一闪而过的黑色小条（DWM 阴影），重跑已不可复现（v9 复检像素 2060 为背景色），非绘制内容。

### 3.2d 悬浮窗 v10（波浪改为**沿轮廓环绕**）

用户反馈：v9 的海浪只是胶囊内部的上下两条横波，不是"绕着椭圆走"；orb 里的波也该绕圈转；右侧声波条太高、比例不协调。

- **描边波**：改用 `DrawAuroraRing` —— 沿胶囊周长取参数 u，点沿**外法线**偏移 `d = A·sin(2π·k·u − 2.4·phase)`（两条 strand：k=4 / k=3，A=3.4 / 2.5 逻辑像素），
  波峰处线更粗更白、波谷更细，phase 推进时波峰沿胶囊轮廓绕行（聆听时 phase 冻结 → 静态波形）。
- **orb 里的波**：改用 `DrawOrbWavyRings` —— 两条半径按 `sin(kθ − ω·phase)` 起伏的波浪圆环（0.80R / 0.55R），绕 orb 圆心转。
- 去掉 v9 的横向波带（DrawInteriorWaves 已不再调用）和一块有硬边的内部紫色 wash。
- **声波条**：10 根，条宽 2.5 逻辑像素、间距 3.8，最大高度 23 逻辑像素（原来 54）→ 更矮更狭长；整组宽约 59 逻辑像素。
- 截图：`data/v10c-listening-crop.png`、`data/v10c-thinking-crop.png`；orb 放大 `data/v10-orb-zoom.png`。

### 3.2e 悬浮窗 v11（宽窄随浪起伏的极光带 + 状态互换）

用户反馈 v10：灯带太细、没有层次（像几条破带子）；应有宽有窄像海浪自由变化；
并且**聆听时外圈不要霓虹流光**，**思考时外圈才淡入流光**；**麦克风的灯带反过来——说话时有，思考时没有**。

- `DrawAuroraWave`：沿胶囊轮廓逐段画"宽窄随浪"的带子，宽度 =
  `0.55 + 6.2·q² + 1.35·r1 + 0.8·r2`（q=慢涌 sin(2π·2u−1.15t)，r1=细浪 sin(2π·5u+1.9t)，r2=sin(2π·3u−1.5t)），
  4 层叠加：haze(22α) → glow(62α) → body(238α) → 白色 core；波峰更白更粗。
- `_neon`（外圈）与 `_orbRing`（mic 外那圈）两个 0..1 的渐变量，Tick 里 `+= (target−cur)*0.16` 做淡入淡出：
  - 聆听：`_neon→0`（只剩 1.2px 静态细边）、`_orbRing→1`（mic 周围宽窄起伏的彩带在转）；
  - 思考/已识别：`_neon→1`（外圈极光带淡入）、`_orbRing→0`（mic 灯带淡出，只剩光球+麦克风）。
- 绘制时所有 alpha/线宽都乘上对应的渐变量。
- 截图：`data/v11-listening-crop.png`、`data/v11-thinking-crop.png`。

### 3.2f 悬浮窗 v12（6 层填充式浪带 / 去掉虚线点 / 修四角裁切）

用户反馈 v11：外圈带上能看到白色虚线点；层次太少（只有 1–2 条带）；四角处被看不见的框裁掉；
希望更精致、更像参考图那样 4–5 层光带交织。

- **虚线点根因**：逐段 `DrawLine` + Round cap 在段端叠加出亮点；`DrawThinRim` 改成
  一条连续的 `GraphicsPath` 描边（无分段 cap）。
- **改成填充式浪带**：`DrawAuroraWave2` 不再用"描边线"，而是沿轮廓构造**变宽多边形条带**
  （outer/inner 沿法线 ±h，`h = ½·baseW·f(u)`，`f` 是包络到 0 的幂次），逐段 `FillPolygon`；
  没有 round-cap，因此没有点状接缝。
- **6 层**（各有自己的 k / 速度 / 颜色偏移 / 透明度）：
  1. 外层 haze：宽 12、k=2、α44
  2. 紫：宽 6.5、k=3、α96
  3. 品红：宽 5.5、k=4、α115（向外偏移 1）
  4. 青：宽 3.6、k=5、α198（中间）
  5. 白热 core：宽 1.5、k=5、α240
  6. 细闪 sparkle：宽 1.0、k=7、α160
  波谷宽度收到 0（`max(0,q−0.2)/0.8` 再取幂），所以是"宽窄自由变化、带子互相穿插"。
- **修裁切**：画布从 360×80 扩到 384×104，胶囊在 (24,20)，四周留 20–24 逻辑像素给光晕 → 不再被窗口边界切。
- 截图：`data/v12-listening-crop.png`、`data/v12-thinking-crop.png`、`data/v12-thinking-zoom.png`。

### 3.2g 悬浮窗 v13（Bloom 辉光通道：从"彩带"变成"发光"）

用户反馈 v12 仍像"几条灯带在转"，没有参考图那种"发光"的感觉。
诊断 + 调研（多重 box-shadow 光晕、blur+screen 混合的 aurora、bloom 后处理、inset 高光）后加了一层 **bloom**：

- `DrawScene` 画清晰层（字形、边框、orb、声波条、星芒）。
- `DrawBloom` 另画一张"光源层"：4 条超宽浪带（宽 26/15/10/6 逻辑像素，α≈120–170）+ 3 块内部大波光晕 +
  orb 径向光晕，全部是"热"颜色。
- `BlurInto`：把光源层先**降采样 6 倍再双三次放大**回来（等效大半径高斯模糊），再 `SourceOver` 叠到主画面上。
- 效果：边框/极光带/球体外出现柔和的彩色光晕（bloom），不再是硬边彩带；球体周围有径向光雾。
- 截图：`data/v13-listening-crop.png`、`data/v13-thinking-crop.png`、`data/v13-thinking-zoom.png`。
- 说明：仍是 GDI+ 软件渲染；按参考图那种"亮白芯 + 大范围雾化"的方向已经加上 bloom，若还要更接近需继续调 bloom 强度/层数。

### 3.3 与「闪电说」的麦克风让路 / 恢复（真实使用场景，非模拟）

> **2026-12-15 23:50 更新**：该让路行为已默认关闭；现在 VoiceWake 与闪电说等应用**完全共享麦克风**，
> 不抢麦、不打断对方、不暂停 KWS。见第 10 节。下面是旧版日志，保留作历史记录。

应用运行期间你正好在使用闪电说语音输入，日志显示：

```
15:08:15.176 [INFO] yield: another app is capturing the mic -> pausing KWS
15:08:33.668 [INFO] yield: mic is free again -> resuming KWS
15:09:57.347 [INFO] yield: another app is capturing the mic -> pausing KWS
15:10:45.842 [INFO] yield: mic is free again -> resuming KWS
```

与闪电说日志对照：其 15:06:44–15:08:33、15:09:55–15:10:45 两次录音期间我们自动暂停；
它一松手，我们立刻恢复。期间它照常完成转写并粘贴，说明**未抢占**它的麦克风。
检测机制：CoreAudio 会话枚举（`AudioSessionControl.State == Active` 且 PID != 自己）。

### 3.4 内存 / CPU

- VoiceWake 常驻空闲：WorkingSet ≈ 110–120 MB（KWS 常驻）；空闲 CPU 采样期间 < 1%。
- 首次唤醒后 ASR 懒加载（模型 239 MB int8）：加载后常驻内存上升（详见后文实测）。

## 4. 语音识别（SenseVoice）验证

- 模型：sherpa-onnx 官方转换的 SenseVoice-small int8（`models/sensevoice-official/model.int8.onnx`，239 MB）+ `tokens.txt`。
  （尝试过直接复用闪电说本地 `sensevoice-small/model.onnx`，但该 onnx 缺少 sherpa-onnx 需要的
  `vocab_size` 元数据 → 不可用，改用同款模型的 sherpa-onnx 转换版。）
- 离线用 `spike/KwsSpike asr --model official` 跑 7 条 TTS 测试音频（单条 83–178 ms）：

| 音频 | 识别结果 |
|---|---|
| pos_01_hello | 你好，小易。 |
| pos_02_open_browser | 你好，小易，帮我打开浏览器。 |
| pos_03_weather | 你好，小易，今天天气怎么样？ |
| pos_04_um | 嗯，你好，小易搜一下今天的新闻。 |
| pos_05_slow | 你好，小易，打开微信。 |
| pos_06_fast | 你好，小易把音量调大一点。 |
| pos_07_plain | 你好，小易。 |

> 注意：SenseVoice 把「小yi」常写成同音字「小易」——所以唤醒后的文字后处理里唤醒词剥离
> 兼容了 小yi/小易/小意/小义/小忆/小奕 等同音变体（`VoiceEngine.StripWakeWord`）。
> 这也解释了为什么唤醒判定**不能**依赖 ASR 文字，必须用声学 KWS。

- 真机识别：15:22:37 你现场说的一段长句被完整识别（例：
  「以及在MD文件里面，就是我到时候跟老师去交流的时候，你这个地方你给我稍微写一下，为什么我们的预测模型里面会同时包含两个不同固定下来的针对于C塔的参数值呢？」）。

## 5. 完整端到端实测（唤醒 → 悬浮窗 → 转文字 → 落盘）

15:19:42（TTS 回放「你好小yi，帮我打开浏览器」）日志：

```
15:19:42.478 WAKE #1 keyword matched (noiseFloor=0.0011)
15:19:42.597 speech start (rms=0.1857, thr=0.0080)
15:19:44.195 end of utterance: silence=806ms dur=1718ms
15:19:44.196 recognizing 2.7s of audio
15:19:44.294 ASR raw="小易帮我打开浏览器。" => command="帮我打开浏览器。"
15:19:44.311 FINAL #1: 帮我打开浏览器。
```

结果：悬浮窗显示「已识别 + 帮我打开浏览器。」；剪贴板 = 「帮我打开浏览器。」；
`data/history.jsonl`、`data/last-command.txt`、`data/inbox/cmd-20261215-151944-308.json` 均已写入。
悬浮窗截图：`data/final-2-recognizing.png`（「你好小yi · 我在听…」+ 实时转写）。

15:21:17 与 15:22:21 两次 TTS 回放也再次成功唤醒（`WAKE #1`）。
15:22 那次因为现场同时有人在说话，VAD 把后续语音也算进同一条指令
（`dur=15376ms`，识别出的是那段长句）——属于"唤醒后持续说话"的预期行为。

## 6. 已发现 / 已修的问题

| 问题 | 处理 |
|---|---|
| 唤醒后 ASR 无结果 | 当时 SenseVoice 模型还在下载（缺 `model.int8.onnx`）；下载完并校验后已正常 |
| ASR 把「小yi」转成「小易」 | 唤醒词剥离用同音字正则；唤醒本身用声学 KWS，不受影响 |
| 唤醒后录音把「你好小yi」掐头（pre-roll 1s 不够） | pre-roll 提到 2.5s；并放宽剥离正则（允许缺「你」/句首「好小易」这类形态） |
| 悬浮窗文字溢出被截断 | 原因：窗口按 150% DPI 放大后画字用了旧宽度；已修（`ApplySize` 在显示时按 DeviceDpi 重算 840×225） |
| 截图看不到悬浮窗 | 是截图方法问题（GDI CopyFromScreen 不含 WS_EX_LAYERED 窗口）；改用 DPI-aware BitBlt+CAPTUREBLT 后可见 |
| 系统静音导致 TTS 回放没声音 | 闪电说录音时会静音系统音频（`SystemMute`），是它的正常行为；等它停止自动恢复 |

## 7. 尚未完成（下一步）

> 2026-12-15 19:16 更新：下面第 1 条（DSH 语音桥）和第 3 条（ASR 空闲卸载）已接通并实测，见 §8 / [DESIGN-NOTES.md](DESIGN-NOTES.md)。

- **把识别文本投递到 DSH 的「语音助手」会话**：目前只做到「显示 + 剪贴板 + 写 `data/inbox/*.json`」。
  DSH 的 Web GUI 端口要求鉴权（401），`dsh headless` 只能起一次性会话；
  下一步做 DSH 插件（本地 IPC/HTTP 桥）或复用其内部会话 API，把每条指令作为 user message 送进固定会话，
  由我用 computer use 执行。这是用户最后要求的"后续工作"，本轮尚未接通。
- 真实口音/远场/噪声下的 KWS 命中率与误唤醒率调参（目前只有 TTS 基线）。
- ASR 常驻内存优化（预热后约 450–500 MB，可改成空闲 N 分钟卸载）。

## 8. 2026-12-15 19:16 语音桥 + 收尾功能接入（实测）

- **DSH Host 插件 `@local/voice-wake-bridge`**（源码 `dsh-voice-bridge/`）已用 `plugin_manager install_bundle`
  装进 desktop profile（`application: applied`）。inbox 出现新 `cmd-*.json` → 自动创建固定的
  「语音助手」会话（`session-580d64e3-7a5f-4535-b16f-fcff204ddacd`）→ `permission/preset=danger-full-access`、
  `approval/policy=never` → system/message 含 `[VoiceWake 语音助手模式]` → user/message 的
  `rpcId=voice-wake:<文件名>` → assistant 回复「语音助手已就绪。」→ turn completed。
- **端到端 computer use**：指令「用 computer use 查看记事本窗口」→ `cua.getApp(记事本)` →
  授权卡被本插件自动放行（`auto-approved cua-app-access for voice session: … 记事本?`）→
  `listWindows` + `screenshot` → assistant「已看到记事本窗口。」→ turn completed；
  `cua_permissions_*.json` 里该会话对记事本 `decision: allow`。
  踩坑：最初监听没 `prepend`，web 端 answerer 排在前面挂起等真人 → `cua.getApp` 120s 超时；
  改 `ctx.on('user-questions/request', …, { prepend: true })` 后生效。
- inbox 里 3 条旧指令被归档到 `data\voice-bridge\skipped\` 未重放；成功投递归档 `delivered\`；
  `last-delivery.json` 回执驱动 VoiceWake 托盘「✓ 已交给语音助手」。
- 唤醒音：`data/wake-chime.wav`（`--chime` 自检：0.85s / 44.1k / 16bit mono；winmm PlaySound）。
- ASR 空闲卸载：`asrIdleMinutes`（默认 5min）实测 Working set 396→129 MB，日志 `ASR unloaded after 0.2 min idle`。
- `AppConfig.JsonOpts` 加 `PropertyNameCaseInsensitive=true`：修掉 settings.json（camelCase）此前从未被读入的问题。

机制、状态文件、安全边界与手动控制见 [DESIGN-NOTES.md](DESIGN-NOTES.md)。

## 9. 录屏共存（2026-12-15 22:18）

- 旧行为：`CheckYield` 对任何其它 `AudioSessionStateActive` 的 capture session 都让路；录屏软件一用麦克风，
  VoiceWake 就进入「让路中」并暂停 KWS。
- 新行为：`settings.json` → `yieldOnlyProcesses`（`["shandianshuo"]`）只对「闪电说」让路；其它程序
  （录屏、会议）占用麦克风时继续监听（WASAPI 共享模式）。托盘菜单新增「录屏时也监听（关闭自动让路）」
  可一键关闭全部自动让路（`yieldToOtherMicApps=false`）；让路日志会带占麦进程名 `[name (pid=…)]`。
- 验证（22:18）：用 `spike/KwsSpike mic --seconds 12` 作第二个共享采集进程：
  - 改前：KwsSpike 一开麦 → `yield: another app is capturing the mic -> pausing KWS` → 结束才恢复；
- 改后：KwsSpike 占麦 12s 期间**没有 yield**；同时用系统 TTS 播「你好小yi」→ `WAKE #1 keyword matched`
    → ASR 正确转写「你好，小yi。」（command 为空，正常取消）。

## 10. 麦克风完全共享 + 自动续听（2026-12-15 23:50–23:54）

### 10.1 麦克风完全共享（替代旧「让路」）

- 用户要求：不抢麦、不中断闪电说；VoiceWake 只听唤醒词，听到后正常运行。
- 变更：`yieldToOtherMicApps` 默认 `false`、`yieldOnlyProcesses` 默认 `[]`；`CheckYield()` 默认为 no-op。
  WASAPI 保持共享模式；不再因闪电说/录屏/会议占麦而暂停 KWS。托盘开关改为「与其他应用共享麦克风（不让路）」。
- 回归：重启后 23:50:57 起持续监听；23:51–23:53 的续听测试期间日志无 `yield:`；`闪电说` 进程仍在运行。
  旧版会暂停 KWS 的日志不再出现。
- 注意：闪电说录音时仍可能自行把 Windows **输出设备静音**（不是麦克风共享问题）；此时 TTS 会没声音，需解除系统静音。

### 10.2 自动续听（follow-up / 隐藏标记 `[[FOLLOW_UP]]`）

约定：**不是每轮都续听**。只有模型自己判断确实需要用户再回答/补充下一步时，才在回复最后另起一行输出
`[[FOLLOW_UP]]`。插件在写 `reply.json` 前剥离标记（不进 `text`，所以不会显示/朗读），并写 `followUp:true`；
没带标记 → `followUp:false` → 回复播完直接结束，不续听。

链路：

```
turn/end (completed) → assistant text 含 [[FOLLOW_UP]]
  → 插件 stripFollowUpMarker() → reply.json { text: 无标记文本, followUp: true }
  → VoiceWake 播完 TTS → BeginFollowUp()（不响铃、不用唤醒词）→ 5s 续听窗
  → 5s 内无声 → FOLLOW-UP timeout → 结束
  → 说「不用了 / 算了 / 取消 / 不用继续对话了，暂停吧。」等 → 停词短路，不投模型
  → 说到后续指令 → 正常 ASR → inbox → 同一语音会话；下一轮模型自行决定是否再带标记
```

实测证据（VoiceWake 日志；精确到毫秒；同一会话 `session-1617cfb1-…`）：

| 场景 | 关键日志 |
|---|---|
| 模型问「你想喝点什么？」带标记 → 自动续听 | `reply -> "你想喝点什么？" (turn 37, followUp=true, 2024ms)` → `assistant reply: 你想喝点什么？ [FOLLOW_UP]` → `assistant reply spoken` → `FOLLOW-UP #1 listening started (no wake word; wait=5000ms)` |
| 无需唤醒词，续听窗直接拾音并投同一会话 | `23:51:20.659 FOLLOW-UP #1` → `23:51:21.657 speech start` → `23:51:22.649 FINAL #1: 好飞。`（远场 ASR 把「咖啡」听成「好飞」）→ `delivered … -> 语音助手`；模型再答「…你是想喝咖啡吗？」并再次带 `followUp=true` → `FOLLOW-UP #2` |
| 真实用户语音说「不用继续对话了，暂停吧。」 | 首次（旧停止词表）未命中 → 投进模型（turn 40，回复 `followUp=false`，无续听）；**修复后**重测：`ASR raw="不用继续对话了，暂停吧。"` → `FOLLOW-UP stop word: "..." -> end without delivering`；bridge 无新 turn |
| 5 秒内无回应 | `23:53:32.216 FOLLOW-UP #2 listening started … wait=5000ms` → `23:53:37.302 FOLLOW-UP timeout: no speech in 5000ms -> end`（没有新 inbox、没有投模型） |
| 无标记回复 | `reply.json {"text":"好，那先不聊了，我在呢，有需要再叫我。","followUp":false}` → 未出现 `FOLLOW-UP` 日志，正常结束 |

纯逻辑自检：`VoiceWake.exe --selftest-followup` → `data\followup-selftest.txt`：**78 passed, 0 failed**
（标记剥离 10 项、停止词正例 40+、反例 20+；`dsh-voice-bridge/tests/followup.test.mjs` 另有 18 项 Node 测试全过）。

可复现测试驱动：`scripts\followup_e2e.py`（写 inbox 模拟指令 → 等 `FOLLOW-UP #` → 放用户音频 → 打印日志证据）；
完整测试案例与步骤见 [FOLLOWUP_TEST.md](FOLLOWUP_TEST.md)。

## 11. 连续对话 + Working 球（2026-12-17，v18）

> **v19 更新（2026-12-17 10:00 后）**：下面 11.1 / 11.2 是 v18 初版（单段 SDF 收束、悬停展开时左侧没有球）。已按用户反馈重做为 v19，见 §11.3：展开态左边是思考球（替代麦克风）、胶囊先收束进左侧球再滑到中央、Working 态不再用外圈流光（旧特效代码保留，见 [overlay-aurora-archive.md](overlay-aurora-archive.md)）。

### 11.1 改动

- **每轮回复后自动续听**：默认 `followUpAlways: true`。回复的 TTS 播完后总是 `BeginFollowUp(5000)`（不响铃、不用唤醒词）；5 秒没声音直接回到常态监听（不再弹提示语、胶囊淡出）。说「不用了 / 算了 / 取消…」等停止词仍结束续听；`followUpAlways: false` 可切回旧的只有 `[[FOLLOW_UP]]` 标记才续听。
- **Working 进度文件 `data\voice-bridge\progress.json`**：插件在 turn/start、step/start、assistant/message、tool/result、turn/end 写最新一步的 `state` / `step` / `stage` / `detail` / `startedAt`。`detail` 只从工具名 + 参数里的 `description` / `command` 等提炼（不采集模型思考）；例如 `cua_run_code · 确认更新后的 PaperThink 版本和更新结果`、`pwsh · [Console]::OutputEncoding…`。
- **Working 球**：`OverlayForm.Mode.Working` 把胶囊 SDF 平滑收束为球（`_workMorph` 0→1）；球内有 3 条绕转的极光带 + 漂移亮点，外圈发光。鼠标悬停时展开回胶囊显示 `第 N 步 · 正在做什么…` 与最新一步具体指令；移开又收回。`VoiceEngine.SetAssistantWorking(true)` 在干活期间保持 Showing（不回到 KWS 聆听），收到 reply 再回到正常的 TTS / 续听流程。

### 11.2 实机验证（2026-12-17 上午）

- `dotnet build` 0 errors；`scripts\publish.ps1` 发布成功；`VoiceWake.exe --selftest-followup` → **78 passed, 0 failed**（`data\followup-selftest.txt`）。
- `--preview` 新序列（v19）产出 [overlay-working.png](images/overlay-working.png) 与 [overlay-working-hover.png](images/overlay-working-hover.png)；另抓了收束中间帧确认是连续变形，不是硬切。
- 真实链路（开发参数 `--simulate` 走内部 FinalText → inbox → bridge，跳过 KWS/ASR）：
  - `09:50:42.566 FINAL #1` → `assistant working: on` → `09:50:42.737 overlay: working step=1 正在思考… 正在理解你的指令…` → `09:50:43.574 overlay: working step=1 正在执行命令… pwsh · [Console]::OutputEncoding=…` → `09:50:43.980 overlay: working step=2 正在思考…` → `09:50:44.782 assistant reply: 极光球进度测试`（working off）。
  - TTS 后 `09:50:50.121 FOLLOW-UP #1 listening started (no wake word; wait=5000ms)` → `09:50:55.208 FOLLOW-UP timeout: no speech in 5000ms -> end`。另一次 `reply -> "4"`（turn 10）也在 09:49:19.946 自动续听、09:49:25.012 超时关闭。
  - 真机截图（`data\v20-live-working.png` / `v20-live-working-hover.png`）：自动收束成球；用真实鼠标移到球上后展开显示 `第 2 步 · 正在思考…`，移开后收回。
- 边界：`--simulate` 走的是 FinalText 入口，没经过真实麦克风 KWS/ASR；带着新行为的口述连续对话仍需真实说一句确认。`--simulate` 是开发/测试参数，正常启动不受影响。

### 11.3 v19：展开态左侧球 + 两段式收束 + 简化胶囊（2026-12-17 10:00 后）

- **新视觉**：Working 模式改走独立的 `RenderWorkField()`（不再调用带外圈极光的 `RenderField()`）：
  展开时是「简洁深色胶囊 + 左侧的思考球」（球和听写时的麦克风球同一位置 OrbX=81、半径 22.5）；
  收束分两段：`a=Smooth(p/0.55)` 胶囊向这个左侧球收拢，`b=Smooth((p-0.55)/0.45)` 球从左侧滑到正中 CCX=208 并从半径 22.5 长到 29.5；悬停走反向路径。
  工作态胶囊只保留静态渐变边线 + 细 glow，不再有外圈流光带／流动高光。旧实现完整保留在 `RenderField()` 的 `working` 分支和 commit `361e8a6`（说明见 [overlay-aurora-archive.md](overlay-aurora-archive.md)）。
- **动画参数**：`_workMorph` 线性步进（收束 0.040/tick，展开 0.055/tick）；hover 命中测试跟随正在移动的球心/半径，展开时胶囊矩形维持 hover。副标题用 `FitFont` 自动缩小（最低 8.2px）以完整显示步骤详情。
- **验证**：`--preview` v22 → `data\v22-working.png` / `v22-working-hover.png`（已更新 [overlay-working.png](images/overlay-working.png) / [overlay-working-hover.png](images/overlay-working-hover.png)）；抓了 9 帧收束中间态确认是「胶囊 → 左侧球 → 中央球」的连续变形。`--simulate` 真机链路 `10:05:32.236 FINAL` → `10:05:32.834 overlay: working step=1 正在思考…` → `10:05:33.605 …step=1 正在执行命令… pwsh · …` → `10:05:34.013 step=2 正在思考…` → `10:05:34.426 assistant reply`。
- 10:06:42–10:07:31 的一次 23 步记事本模拟：progress 一路更新到 `step=23`（`cua_run_code · 定位已打开的记事本窗口`、`pwsh · Start-Process notepad.exe; …` 等）并且 `assistant working` 一直保持；实际把鼠标移到已收束的球上后，展开显示 `第 1 步 · 正在执行命令… / pwsh · Start-Process notepad.exe; …`（`data\v23-live-hover.png`；球在中央时为 `v23-live-ball.png`）。TTS 后 `FOLLOW-UP #1` 5 秒超时正常关闭。
- **顺手修的噪声 bug**：10:05:37 的测试里，自动续听窗把环境噪声识别成 `ASR raw="。" => command="。"`，曾错误投给模型。已在 `VoiceEngine.FinishUtterance` 里加「必须含至少一个字母/数字（`\p{L}\p{N}`）」过滤，纯标点/噪声不会成为指令。
- 边界同前：真人口述 KWS/ASR 链路的连续对话仍待实测。

### 11.4 v20：极光球重绘、缩小、悬停气泡、回复态修正、60fps+（2026-12-17 10:12 后）

- **所有胶囊状态的左侧都换成极光思考球**：`RenderField()` 的旧麦克风玻璃球整块由 `AddAuroraBall()` 代替；`DrawMic()` 不再调用。回复态 `ShowReply` 的 `_subtitle` 清空并在 `DrawTexts` 里垂直居中，不再显示「语音助手」。
- **整体缩小 15%**：`UiScale=0.85`，窗口 @150% 从 624×213 变成 530×181；球（OrbR/working BallR）与胶囊同步缩小。
- **新球内部去掉极坐标原点**：`AddAuroraBall` 的流动带全部改用 Cartesian 域扭曲的正弦场 `wx/wy→q1/q2`（`E(sin(q)*k)` 的细亮丝 + 柔和带）；没有任何 `atan2` 半径向心汇聚的图案。球体底色改成亮色液体极光渐变（青→蓝紫→品红），不再是深 navy。旧的极坐标球代码留在 git `5f127f2`。
- **光晕**：`HotSig 0.45`、`SkinOutAmp 0.05`；外晕加宽为 σ=2.6/6.5/13/26（原来的 2.2/4.5/9/14），`CullDist 36/FadeBand 13`；bloom 宽度沿周长用 `wmod = 0.78+0.32 sin(2θ+…) +0.12 sin(5θ+…)` 调制（0.48–1.35），并稍微缩窄亮线——大光晕里只有细线是高亮，宽度随位置缓慢变化。
- **悬停不再展开**：`UpdateWorkHover` 只检测“鼠标是否在（移动后的）球上”，`_workMorph` 只沿固定的 0→1 自动收束（约 0.8s，时间基准 `1.25/s`），和 hover 无关。hover 只把 `_workHover` 置真 → `DrawWorkTip()` 在球上方画一块深色圆角小气泡：标题「第 N 步 · 正在做什么…」+ 副标题（最新指令摘要），不改球/胶囊几何。
- **帧率**：`Stopwatch` 实测旧 `System.Windows.Forms.Timer`（33ms）只有 21fps，Interval=16 也只有 ~40fps（render 仅 4–5ms）；改成 `System.Threading.Timer(period 8ms)` 把 `QueueTick` 投到 UI 线程，并 `timeBeginPeriod(1)`，实测 **~125fps、avg render 1.4–5ms**（`data\v27-*`、`v28-*` 预览；perf 日志在 `logs\voicewake.2026-12-17.log` 10:19–10:20）。`_phase`/`_neon`/`_orbRing`/`_workMorph`/opacity 都改成了按 `dt` 缩放，与帧率解耦。
- **预览/截图**：v28 产出 `v28-{listening,thinking,final,working,working-hover}.png`（已更新 docs/images 的五张 overlay-*.png）；v28-working-hover 的球在中央且上方是进度气泡。`--simulate` 实机 10:21:02–10:21:07：working → step1/2 → reply；真实鼠标移到球心后 `v29-live-hover.png` 出气泡（球未变形），`v29-live-reply.png` 显示极光球左侧 + 仅回复正文，无「语音助手」。
- 边界同前：以上是 preview + `--simulate`（FinalText 入口）验证；真实麦克风口述链路仍待用户确认。

### 11.5 v21：厚光幕极光球、扩大画布、回复大字滚动、思考→回复倒放（2026-12-17 10:35 后）

- **球内部重画成「厚光幕」**：去掉 v20 的细亮丝 `E(sin²·k)`。新球体是亮色液态渐变底 + 两条域扭曲的宽 `sin` 光/暗幕 (`band1/band2`, `0.38+0.62·(0.6band1+0.4band2)` 做厚薄明暗层) + 两块缓慢漂移的柔光色池 (`pool1/pool2`，网格渐变感) + 两条宽高斯高光 (`h1/h2`)。完全不用极角/圆心；半径缩放用 `rn`。颜色为青→蓝紫→品红、过曝用 tone map。看起来像体积光而不是几根白线。
- **收束球的边界**：球的热边从 `HotAmp=0.90` 乘 `0.52` 且改用 `_palR/_palG/_palB` 调色（不再白线），外晕整体 `×1.45`，`Bl4S 26→30`；`CullDist 36→42`、`FadeBand 13→14`。暗底 zoom 看是"发光球+大柔光"而不是"白圈套球"。
- **画布范围加大**：`LogicalW/H 416×142 → 456×192`；`PillX/Y 40/40 → 60/64`，`CCX/CCY 208/72 → 228/96`（胶囊中心不变）；@150% 窗口 530×181 → **581×244**。胶囊四周 margin 60/60/64/64 logical，远大于 `CullDist=42`，光晕不再被窗口边裁出直线。`DrawWorkTip` 也改为贴胶囊上方 10 logical（`boxY=PillY-boxH-10`）。
- **回复文字**：`ShowReply` 后 `DrawTexts` 走 `DrawReplyText`：19.5 logical px 粗体（旧 15.5）、垂直居中；放不下时不再缩字号而是裁切慢滚。`_replyScrollTime` 按 dt 累计：0.7s 停顿，之后 `dur=clamp(len*0.20s, 2, 18)` 线性 `offset=maxOff*u`，到尾部后停住。`v31-reply-early/mid/late` 三张可看到文字内容依次向右后方移动。
- **思考→回复倒放动画**：`ShowReply` 若来自 Working 球（`_workMorph>0.02`）则 `_replyRevealActive=true`；Tick 里以 `1.25/s` 把 `_workMorph` 1→0（约 0.8s），`Render()` 在 `_replyRevealActive` 时继续用 `RenderWorkField()`：球滑回左槽→胶囊展开；`RenderVectorLayer` 给展开的回复文字用 `1-Smooth(p/.5)` alpha 淡入，divider 也按 alpha 出现。另把工作胶囊的左端点改成 `capLeft=Lerp(PX0,OrbX,a)`（a=0 时与正式胶囊完全同宽，避免展开末尾 9px 跳动）。`v34-reply-reveal-1/2/3` (+ `v32-realreveal-*` 真实 simulate 捕获) 是中心球→左移→展开→回复大字的三帧证据；`--simulate` 10:42:25.298→10:42:30.758→reply 日志也走这里。
- **预览**：preview 在 18.0s 直接 ShowReply（去掉了之前先 FadeOut 的假过渡），`shoot.py` 增加 reply-reveal 三帧与 reply-early/mid/late；不再只在 16.5 结束。
- **帧率复测**：临时 perf 打点在 v33（大画布 581×244）：Working avg 124.6fps / render 3.5ms，Reply avg 123.9 / 4.2ms，Listening 124.9 / 4.4ms；min 118.1fps。打点已删除。计时仍是 8ms Threading.Timer 驱动 + 时间基 dt。
- 边界同前：本轮验证均为 preview + `--simulate`，真人口述 KWS/ASR 运行链路仍待实测；并未在真实 TTS 播放时做逐字对齐测量，滚动时长按字数估算（约 5 字/秒）。

### 11.6 v22：浅色 / 偏白的毛玻璃主题（2026-12-17 11:00 左右）

- 用户反馈：「不喜欢现在这一种黑色的背景……整体保留科技感，前面什么都不要改。但是背景什么的改成浅色或者偏白色的底」。布局、缩小后的尺寸、极光球、悬停气泡、回复大字滚动、收束 / 倒放动画全部保持原样，只换表面与前景配色。
- **胶囊底色**：`RenderField` 的上下 body 从 `(60,63,87)/(52,56,80)` 换成 `(229,238,255)/(244,235,255)`（冰蓝→淡紫、经 `Srgb2LinB`）；`RenderWorkField` 的简单工作胶囊从 `(60)/(52)` 换为 `(229,238,255)/(244,235,255)` 的同款浅底。`bdk` 内部明暗、云团、内层极光条、外圈 bloom 的代码都未改，但在浅底上会成为柔和的淡色层。
- **避免球被浅底洗白**：之前 `AddAuroraBall` 始终把自身颜色 add 到 `lr/lg/lb`，深色底时正常；换浅底后实拍球变成白盘。`AddAuroraBall` 末尾改为 `if (d<0) { lr=br; lg=bg; lb=bb; } else { lr+=… }`——球盘内用球自己的完整颜色替换胶囊底，盘外光晕仍追加。`v35-listening` 白盘 → `v36-listening` 恢复青紫极光球的对比截图。
- **文字改深色**：主要标题 / 回复标题 `(26,34,58)`，副标题 `(70,85,120)`（alpha 随状态）；divider 为 alpha80 的 `(79,100,163)`；工作悬停小气泡改成近白 `(248,250,255)`、浅紫描边、深色两行文字。
- **右侧控件**：波形改成更深的青→蓝→紫→品红（30,177,233 → 74,108,238 → 158,87,234 → 236,87,196）；星芒换成蓝紫描边+白心；菜单圆/三点的底、边、点均改成蓝紫深色半透明，避免白底上看不见。
- **不变项**：`LogicalW/H 456×192`、`UiScale .85`、`CullDist 42`、20ms 以内渲染的 8ms Threading.Timer 驱动、滚动时间/动画阶段、`_replyRevealActive` 均未改。`v36-{listening,thinking,final,working,working-hover,reply-…}` 与 `data\_dump\*-white.png` 为浅色 preview 证据；docs/images 的六张 overlay 图已换成 `dump_view.py` 的纯白背景渲染（避开截图里偶发出现的「闪电说」Recording 悬浮条，与本项目无关）。

### 11.7 v23：回复→续听淡入淡出、删除装饰星芒/三点菜单（2026-12-17 11:00 后）

- 用户反馈：回复结束后变成「继续聆听」完全没有动画，太生硬；聆听胶囊右侧的四芒星和三点菜单只是装饰、要求删除。
- **回复→续听过渡**：`ShowFollowUp()` 若来自 `Mode.Reply`：先把当前 `_vec`（回复文字/分隔线的矢量层）快照到 `_vecPrev`，`_listenFadeActive=true`、`_listenFade=0`；设 `Mode.Listening`（标题「继续聆听」、副标题「直接说 · 不用唤醒」），**不再重置 `_phase`**（否则背景会跳）。Tick 以 `ListenFadeSec=0.55s` 线性推进 `_listenFade`。
- `RenderVectorLayer()` 正常画完新 listening 矢量层并 `g.Dispose()` 后，`ApplyListenFade()`：0–42% 旧回复层 `1−Smooth(t/.42)` 淡出（新层 alpha0）；42–100% 新聆听标题+波形 `Smooth((t−.42)/.58)` 淡入。用 `MultiplyVectorAlpha`（LockBits 把所有 BGRA 乘 alpha）缩放新层，再用 `ColorMatrix`（四个对角 = oldA）把 `_vecPrev` 叠回去。**不是两个标题重叠鬼影**；整个胶囊和光场一直可见，`_neon`/`_orbRing` 按原平滑自然从 reply 过渡到 listening。`EndListenFade()` 在结束后释放快照。simulate 实测 `v38-followup-fade-*`、sheet：旧回复淡出→新「继续聆听」+波形出现。
- **删除右侧装饰**：`DrawRightWidgets()` 里的 sparkle（`DrawSparkle` 两枚四芒星 + 径向光斑）和 menu（圆形底色、描边、三个点）整段删除，`DrawSparkle()` 方法一并删。保留 waveform（随语音跳动，唯一有动态信息的右侧元素），中心从 `PillX+249` 移到 `PillX+263`，让 12 条波形在剩余右栏里左右对称居中（文字仍在 `PillX+206` 前结束）。
- 验证：`dotnet build` 成功；`v37/v38-listening.png` 确认只剩波形、星芒和三点已消失；真实 `--simulate` 11:04:03→11:04:10（`assistant reply` → spoken → `overlay: follow-up listening`）触发过渡，截图看到旧回复→淡出→续听（后续「没听清…」是模拟未口述 5s 超时的正常 notice，不是 bug）。

### 11.8 v24：回复排版与文字色、滚动渐隐、续听去副标题、收紧外晕（2026-12-17 11:15 左右）

- 用户反馈：滚动黑字太丑；滚动左右要有渐变遮罩；长回复分两行更好、分两行就别滚；续听只显示「继续聆听」；外圈流光太宽要压缩（球外也一样）。
- **回复文字颜色**：原来是近黑 `(26,34,58)`（对浅底 234,238,255 对比度 13.8:1，过硬）。按浅色玻璃面的常见做法换成深蓝灰：主文字 `(55,70,102)` = `#374666`（约 8.15:1，仍过 WCAG AAA 大字 / AA 正文），副文字 `(84,100,130)`（约 5.16:1，过 AA）；普通标题、悬停气泡文字同步用同一组色，整体更协调。对比度用相对亮度公式手算验证。
- **回复排版**：`DrawReplyText` 先量 19.5px 单行；放得下→原样一行。放不下→用带自动换行的 GDI+ `MeasureString` 依次试 19.5 / 17.5 / 16px，选第一个「行数 ≤ 2」的字号静态画两行（`LineAlignment=Center`，按 `Font.GetHeight` 的两行块垂直居中），**两行后不再滚动**。连 16px 两行都放不下才回退单行 19.5px 滚动。preview 的 22 字「我帮你查了一下，今天天气不错，适合出去走走。」→19.5px 两行静态（`v40-reply-two-line`、`reply-two-line-white.png`）；57 字长句→16px 仍 5 行→单行滚动。
- **滚动两端渐隐**：只有滚动分支用带 alpha 的 `LinearGradientBrush` + `ColorBlend`：两端各 0 alpha，中间 `ink`（两端 fade 宽 = min(26×s, avail×20%)，四个 stop 0 / fade/avail / 1−fade/avail / 1）；`offset<=0.5` 仍用纯色，所以停顿在开头的前 0.7s 不会把首字淡掉。裁剪矩形改成精确的 textLeft/avail，边界处 alpha=0，不再是硬切一条线。`v39 reply-early/mid-white` 与 `reply-mask-zoom.png` 可看到左右都柔和淡出。
- **续听只显示标题**：`ShowFollowUp` 的 `_subtitle` 从「直接说 · 不用唤醒」清空，`hasSub=false`→标题按已有逻辑垂直居中；`v40-followup-title.png` 为 simulate 续听截图，只剩「继续聆听」+ 波形。
- **收紧流光范围**：`Bl1S 2.6→2.5`、`Bl2S 6.5→5.8`、`Bl3S 13→11.5`、`Bl4S 30→22`；`Bl2A .032→.030`、`Bl3A .026→.022`、`Bl4A .014→.011`；`CullDist 42→32`、`FadeBand 14→12`；`AddAuroraBall` 外晕倍率 `1.45→1.25`。`LogicalW/H 456×192` 透明留白、`UiScale .85` 不变（画布仍够用，不会重新出现硬边）。`v39/40 listening-white` 与 `working-hover-white` 可见外晕明显收窄。
- 预览：preview 在 31s fade 后 32s 再 ShowReply 22 字两行样例（`[preview] reply two-line`），33.5s Dump `reply-two-line`；`shoot.py` 加 `reply-two-line` 截图。docs/images 更新：`overlay-reply.png` 为两行样例，新增 `overlay-reply-scroll.png` 为渐隐滚动样例。
- 边界：仍为 preview + `--simulate` 验证；未测真实 TTS 逐字同步，两行阈值是固定字号档位。

### 11.9 v25：桌面快捷方式改名 + 透明极光球图标（2026-12-17 11:20 后）

- 用户反馈：桌面快捷方式图标在黑底上看起来是一团黑，要求「把流光的图标搞成透明背景」，快捷方式名称改成软件名。
- **图标源**：临时给 `OverlayForm.Dump()` 增加 2× 场缓冲导出（`working-field.bgra`，1163×490，premultiplied BGRA；之后已撤销该临时代码），从中心 `(w/2,h/2)` 裁 300×300 square，保留极光球 + 渐隐外晕；以 premultiplied 方式 LANCZOS 缩到 256 后 un-premultiply 回 straight alpha。裁切四边 alpha 均为 0（脚本里断言，避免有透明方底）；无任何深色底板 / 圆角矩形 / 星芒。
- **产出**：`assets/dsh-speakdive.png` / `assets/dsh-speakdive.ico`（256/128/64/48/32/24/16 多尺寸）；同步覆盖旧的 `assets/voice-assistant.*` 作为同内容 legacy alias。`scripts/make-voice-assistant-icon.py` 已重写为透明背景版本，源改为 `data/_dump/working-field.bgra`。
- **快捷方式**：`C:\Users\17288\OneDrive\桌面\启动语音助手.lnk` → **`dsh-speakdive.lnk`**；Target/Args/WorkingDirectory 保留（PowerShell hidden → `scripts\start-voice-assistant.ps1`），`IconLocation` → `assets\dsh-speakdive.ico,0`，Description 同步成 `dsh-speakdive — 启动 DeepSeek Harness + VoiceWake 托盘`。桌面仅此一个 `.lnk`。`scripts/start-voice-assistant.ps1` 注释也更新为新名字。
- **docs**：docs/images/voice-assistant-icon.png / .ico 换成新透明图标；README 功能 bullet 末尾注明 shortcut 更名和 transparent icon。

### 11.10 v26：快捷方式图标改用 GitHub 原版品牌 logo（2026-12-17 11:28 后）

- 用户反馈：透明极光球图标「还是有点丑」；要求用「原来发表到 github 上面的那一个图标」。
- 源改为仓库发布的 `docs/images/favicon.png`（GitHub Pages favicon，512 px square，蓝色 D 形 logo；与 README 的 `logo.png` 同一标志）。裁掉透明留白并留 8% 呼吸空间，裁成方形 506 px，LANCZOS 缩到 256；四边 alpha 均为 0。没有改动 logo 图形本身。
- `scripts/make-voice-assistant-icon.py` 重写：不再用 working-field 极光球 dump，直接从 favicon 生成。输出 `assets/dsh-speakdive-logo.png/.ico`（新路径用于绕过 Explorer 的旧图标缓存）；同时把 `assets/dsh-speakdive.*`、`assets/voice-assistant.*` 的旧极光球图标覆盖为 logo，不再留旧图。
- `dsh-speakdive.lnk` 的 `IconLocation` 改为 `assets\dsh-speakdive-logo.ico,0`（名字、Target/Args/WorkingDirectory 不变）；`SHChangeNotify(0x08000000)` 通知 Explorer 刷新。docs/images/voice-assistant-icon.png / .ico 也换回 logo 版；README 的 icon 说明改为 GitHub 原版 logo。
- 边界：仅 shortcut icon 指定文件与图片改动，VoiceWake 程序、界面动效没有改，进程仍在运行。

### 11.11 v27：语音会话联网直查，不再用电脑查资料（2026-12-17 15:20 后）

- 用户反馈：问 Automatica / TAC 摘要字数限制这种查资料题，语音助手却用 `pwsh` 开 Bing、用 `cua_run_code` 看浏览器屏幕，花了 118.7 秒（turn 43，21 步）；「不需要进行电脑操作就不要操作」「该查资料去网上查完赶紧回来回答」「保留全部能力」。
- **根因**：语音会话原来用的 `minimal` preset 只有 4 个工具（cua_run_code / pwsh / read_image / load_workspace_dependencies），没有 web_search，模型只能靠电脑屏幕搜网页。
- **新 `voice-fast` preset**：在 `dsh-voice-bridge/cordis.patch.yml` 里 insert `preset-voice-fast`（id `voice-fast`，order 5）：copy minimal 的 plugins（persona + time-context + tool-fs(readImage) + compaction + persistent-shell），再加 `tool-web`（search+fetch），时间上下文用 `timeZone: Asia/Shanghai`。DEFAULTS.agentPreset 和 patch config 都改为 `voice-fast`；不动别的 preset。装好后实际 session `request/header.tools` = `cua_run_code, load_workspace_dependencies, pwsh, read_image, web_fetch, web_search`，并见 `source.name=time-context` 的当前时间消息；CUA/pwsh 原能力保留，只是提示词与工具集让模型按需选。
- **先分派，再动手**：`VOICE_SYSTEM_PROMPT` 新段 `[先分派任务 · 别把每个问题都当成操作电脑]`：不用工具能答的直接用大模型知识；查最新/天气/期刊规定用 web_search（同一次 queries 合并1~3条）→必要时 web_fetch 一页；只有确实要操作电脑才 `cua_run_code`/pwsh；**不要用 CUA 打开浏览器/看屏幕或 pwsh 抓网页来查资料**。速度段加「查资料通常一次 web_search 就够，最多再 web_fetch 一页」。
- **联网工具硬预算**：`webToolCallBudget: 4`（DEFAULTS + patch；试过2→3→4，最后放宽到4以便拿到两个期刊的答案）。`tools/pre-execute` 里 activeTurn 计数 `webCalls`，超过就 `deny` 并提示「立刻用已有信息回答」；`activeTurn` 每次 turn/start 归零。`summarizeToolArguments`/`stageForTool` 加 web_search→「正在查资料…」、web_fetch→「正在看网页…」，气泡 detail 显示 queries/URL。
- **切换会话**：preset 的 tools 在会话创建时固定（agent-preset-registry 文档：started session locked），所以写 `control.json {"action":"new-session"}` 归档旧会话并让下一条语音创建新会话；旧 `session-bc7196b3…` 已归档。长期记忆（7条）照旧按需召回。测试经历：第一次新会话 15:25:23 的 Automatica 问题已全程 web_search（不再 CUA），6 steps / 5次搜索 / 28.7s；收紧提示后 15:26:32 再测 Automatica：5 steps / 3 search +1 fetch / 29.6s（其中一次 fetch 错），仍偏多——于是加硬预算。预算2：15:31:54 fresh session 回答 Automatica 用了 8.5s / 3 steps（1次 web_search + 一次并行 web_fetch 占满2次，第二个 web_search 被拦），只答了TAC；预算3：15:32:28 fresh session 25.4s / 5 steps，2search+1fetch后第4次fetch被拦，没答出Automatica；最终 budget4 + 「摘要片段够用就别fetch」+ 官网优先：15:33:20 fresh session **17.6s / 4 steps / 3次 web_search / 0 CUA**，两个期刊都答了。注意最后 Automatica 它用了 Overleaf 模板说 200 词，而我们自己的 web_search 拿到 ScienceDirect Guide for Authors 摘要写「not exceed 250 words」——来源冲突仍未解决，它也被要求优先官网，这一题的最终准确性还要再确认。另 15:27:52 上海天气（budget2 时）1次web_search 4.1s；15:28:44「17乘23」**1 step / 0 tool / 0.79s**。日志 `data\voice-bridge\bridge.log`，预设见 `dsh-voice-bridge/cordis.patch.yml`，当前会话 `session-b84f6996…`。
- 边界：最终 budget4 的 Automatica 测试只用 3 次、没有触发 deny；budget2/budget3 的中间测试已实测能拦截第3/第4次调用。新 preset 已实际加载（Config.listConfigs 出现 `include:preset-voice-fast`，request/header 6 个工具 + time-context）；最后一次改 prompt（官网优先）后已重载。验证方式是把 cmd JSON 写进 data\inbox（走同一语音桥链路），不是真人对着麦克风说；并且 Automatica 最终采用 200（Overleaf模板）与官网摘录 250 冲突，答案准确性未干净收口。

### 11.12 v28：35 工具全开放、TTS 严格单播、唤醒词打断工作并改口（2026-12-17 15:45 后）

- 用户要求三件事：能用的趁手工具都开放、让模型自己判清该用啥；两条回复相隔很近时绝不能同时播放；播报/工作时要能识别“这是用户说的”并打断、取消当前进程后接着指挥。前两项已做，第三项采用**唤醒词 KWS barge-in**（不是声纹识别，见边界）。
- **全工具**：`DEFAULTS.agentPreset` 与 `cordis.patch.yml` 从 `voice-fast` 改为 shipped **`standard`**，并删掉 `preset-voice-fast` insert（旧实验 preset 不再加载）。用 `control new-session` 新建 `session-905ab623…`，读 `request/header.tools` 实测 **35 个工具**：apply_patch, ask_user_question, cordis_inspect, create_goal, cua_run_code, edit, get_goal, glob, grep, job_*、list_agents、load_workspace_dependencies、plugin_manager、present、pwsh、read、read_image、schedule_*、send_message、skill、subagent、subagent_fork、todo_write、update_goal、wait_agent、web_fetch、web_search、workflow、write。`standard` 自带 time-context + skills + 全部工具；`VOICE_SYSTEM_PROMPT` 的分派规则与 `webToolCallBudget:4` 继续生效。标准 preset 下「17乘23」仍 719ms / 1 step（无工具调用）。
- **TTS 串行取消**（`TrayContext`）：新增 `_replyEpoch` / `_replyCts` / `_replyTask`。`OnAssistantReply` 先 `CancelReplySpeech()`（`_replyEpoch++`、旧 CTS.Cancel() → ReplySpeaker `ct.Register` 调用 WaveOut.Stop() 并 `tcs.TrySetCanceled()`、`_engine.SetTtsSpeaking(false)`），再建新 CTS，并 `SpeakReplyAfterAsync(previous, epoch, cts)` **await 上一条播放任务结束后**才播新回复。`ReplySpeaker` 增加 `ct.ThrowIfCancellationRequested()`，Edge-TTS synth 的取消不再误报成超时；旧 continuation 的 `FinishReply` / follow-up 计时器都带 epoch 检查，不会把新回复状态改错。日志验证：15:51:32 连写两条 inbox（极光300字 + 17×23）→ 33.881 第一段 TTS 开始，34.291 第二回复到达记录 `tts: cancel previous reply`，只留第二条 37.842 `assistant reply spoken`，随后 follow-up；第一段没有 `spoken`，没有两段重叠。
- **播报/工作时 KWS 仍监听**（`VoiceEngine`）：去掉 `_ttsSpeaking` 的早退；`Process` 在 `Listening` 或 `Showing && (_assistantWorking||_ttsSpeaking)` 时继续 `FeedKws`，只在正常 Listening 时积累 `_ring`。`BeginWake` 用 bargeIn=tts||working 并清旧 ring，避免把助手 TTS 当用户指令。日志会写 `BARGE-IN WAKE #n`；TrayContext 在 `OnStateChanged(Woken)` 且 `_assistantWorking||_replySpeaking` 时走 `HandleVoiceBargeIn()`：
  - 工作态：`_suppressRepliesUntilNextCommand=true`，写 `data\voice-bridge\control.json {"action":"cancel"}`（临时文件原子 Move），`EndWorkingState()`；bridge 的 scan（prompt 已返回后 busy=false）会 `sessionController.cancel`。`PollReply` 在 suppression 期间丢弃迟到的旧 reply；`OnFinalText` 清 suppression。
  - 播报态：`CancelReplySpeech()` 立即停 WaveOut 并让旧 continuation 失配。随后正常 `ShowListening`（不响 chime、日志 `overlay: barge-in listening`），用户接着说出的新话经原 KWS→ASR→OnFinalText 链路送进同一个会话。bridge 侧 `control: cancel requested` → `turn end reason=aborted`，`progress` 写 error 但 TrayContext 已 EndWorking 不显示。
- **实机验证（真实 KWS+TTS 链路）**：停止常态实例后用 `--simulate "用 pwsh 执行 Start-Sleep -Seconds 10，然后告诉我完成了。"`，15:53:57 FINAL → working，15:54:01.612 用中文 SAPI wav 播「你好小易」→ 日志 `BARGE-IN WAKE #1` / `voice barge-in: working=True speaking=False` / wrote control.cancel → bridge `control: cancel requested` / turn6 end **reason=aborted** / progress error「这一轮被取消了」。紧接着 0.4s 后播放 SAPI「十七乘二十三等于多少」→ ASR「17乘23等于多少？」→ FINAL #2 → 同一 session turn7 → reply「17 乘 23 等于 391。」dur 455ms。**打断→取消→改口→新回复整链成功**。
  之前一次 `--simulate` 参数被空格截成「用」的意外测试验证了播报中打断：15:53:43 `BARGE-IN WAKE #1` / `voice barge-in: working=False speaking=True` / `tts: cancel previous reply` / `overlay: barge-in listening`。
- **边界（重要）**：只用了唤醒词 KWS（“你好小yi / 小易…”）作为「是用户在说话、要打断」的判据；**没有做声纹识别 / 说话人分离**，普通说话（不喊唤醒词）不会直接打断，其他声音也不会被当成指令。唤醒词以外的环境语音仍只按原来的 ASR 流程。播报时能判「是我说的」靠的是唤醒词热词命中，不是生物特征；如要无唤醒词随时打断，需要声纹/回声消除模型，留给后续。
- 另：15:50 发布时发现之前名为 `dsh-speakdive.lnk` 的桌面快捷方式在桌面上消失了（`C:\Users\17288\OneDrive\桌面` 只剩 desktop.ini）。已按原 Target/Arguments/WorkingDirectory 和 GitHub logo 图标重建 `dsh-speakdive.lnk` 并用它重新启动；桌面目前仍只有这一个 `.lnk`。

### 11.13 v29：把可抄的时延优化落地（2026-12-17 16:35–16:45；早收尾数值已被 §11.16 调宽）

依据上一轮对 OpenAI Skydive 的调研，只做**当前 DeepSeek API 能支持的部分**（没有音视频连续 token 的实时接口，所以不做“全双工视觉”）。本轮没有换模型、没有减工具（仍是 `standard` 的 35 个工具）。

- **DeepSeek 流式 TTS 替代最慢的 Edge-TTS**：启用官方 `dsh-read-aloud-bundle`（`plugin_manager set_bundle @deepseek-ai/dsh-read-aloud-bundle enabled=true`），`ctx.get('textToSpeech').synthesize({text}, signal)` 拿到 24kHz s16le PCM 流。bridge 合成整句（或预取句）→ 补 44 字节 WAV 头 → 写 `data\voice-bridge\tts\turn-…wav` → `reply.json.audioPath` → VoiceWake `ReplySpeaker.PlayAudioFileAsync`（NAudio AudioFileReader 播 WAV，`CancelReplySpeech` 的 CTS 照样能停）。`deepseekTts:false` 或服务不可用/失败时自动回退原来的 Edge-TTS 逐句合成（`audioPath` 不传）。**语音会从 Edge 晓晓变成 DeepSeek 的 stella（可配置）**，按 DeepSeek 文本/字符计费（官方说明见 read-aloud bundle README）。控制探针实测同一句：DeepSeek TTS 首包 **1105ms / 全出 1189ms**（第二次 1170/1455）；Edge `Communicate.stream()` **首包 2692ms / 全出 3065ms**（外加上下进程启动）。旧 `tts-cache\` 缓存、Edge 路径仍保留。
- **模型还在流式时，就预取 TTS（多句并行）**：监听 `ctx.on('agent/assistant-stream', ...)` 的 `text-delta`；只统计 firstText。把 `cleanSpokenText(streamText)` 中已经以 `。！？!?…` 结束的**每一句**都立刻发起 `synthesizeSpeechPcm`，`turn.prefetches[]` 保存（若该 attempt 出现 `tool-call-delta` 就不预取）。`turn/end` 后用最终 `assistant/message` 的文字逐句 `startsWith` 对齐预取 PCM，拼起来再补未完成部分；旧/错位则整段重新合成。实测两句话「你好呀，我在呢。有什么想让我做的吗？」：未并行前 first prefetched 完成后还要等第二句 **2304ms**；改成按句并行后两句分别在 1095/1280ms 完成，`reply tts wait=1199ms prefetched=2`（**−1.10s**）。单句问候的首句在 stream 中（539ms）就触发，预取 1138ms，`turn/end→reply` 只等约 1.13s。
- **更快收尾（端点检测）**：`VadSettings.EarlySilenceMs=350`（settings 新增；`silenceMs` 仍为 800 保证不会草率截断）。`TryPartial` 现在记录 capturedAt（仅 capturedAt≥lastSpeechAt 的 partial 才可用于早切）；`OnTick` 在静音>130ms 时会补发一次 fresh partial；partial 末尾是句末标点（且不是唤醒词残留）时，静音阈值降到 350ms。实测「17乘23是多少？」`end of utterance: silence=399ms … endpoint=350ms`（旧路径要等 800ms；≈−400ms）。**保护**：唤醒词刚说完就停顿（测试时 SAPI 常被识别成“你好小姨/小明”）不会被当指令送模型——`LooksLikeWakeOnlyText` 排除“你好+小…”残留，并在 ASR 确认只有唤醒词时把状态拉回 Woken 继续等 command（不再要求重新唤醒）；常见的“小毕/小米/小蜜…”加入 WakePrefix 容错。**这是启发式，不保证所有同音字。**
- **减轮询空转**：bridge `pollMs` 250→100ms（`DEFAULTS`+`cordis.patch.yml`）；VoiceWake `_bridgePoll`、`_replyPoll` 400→100ms。实测 bridge 从 FINAL 到 turn/start 由 248ms 降到 155ms（约 −90ms）；VoiceWake 收到 reply 到 `tts playing` 也更快。仍是文件轮询，没有改成 WebSocket（DSH 是同进程插件，指令只通过文件交接）。
- **更多零模型本地快路径**：`localApps` 新增 Edge浏览器（`msedge.exe`）、设置（`explorer.exe ms-settings:`）、任务管理器（`taskmgr.exe`）、终端（`wt.exe`）；保留原 5 个 app。只匹配整句“打开/启动 X/把 X 打开”。（未在本轮逐个实测；路径按本机实际存在。）
- **端到端分段计时**：VoiceWake `CommandRecord` 加 `tFinal`/`speechEndAt`/`utteranceDoneAt`（VoiceEngine `LastSpeechEndUtcMs`/`LastUtteranceFinishedUtcMs`）。Bridge 在 `turn/start`→`agent/assistant-stream` first text→`turn/end` 记录 `latency turn N: final->turnStart=…ms turnStart->firstText=…ms turnStart->end=…ms`；`reply.json` 加 `audioPath`、`modelMs`、`endToEndMs`、`tts{provider,waitMs,totalMs,firstMs,prefetched}`；VoiceWake 日志 `tts: playing pre-synthesized audio …`、`assistant reply spoken`。可看 `data\voice-bridge\bridge.log`。
- **同题前后（近似 A/B，真实 voice 路径；不是严格基准）**：「17乘23=391」：15:54 旧版从说话结束（end-of-utterance−silence）→`assistant reply spoken` 约 **7.60s**；16:40 新版约 **5.24s**（−2.36s，约 **−31%**）。其中播报阶段 `assistant reply→spoken`：旧 Edge **5.86s** → 新 DeepSeek WAV **2.89s**（−51%）；静音收尾 800→399ms；模型 turn 455→586ms（网络波动，不是优化方向）。从 `end-of-utterance`（已扣静音）到 spoken：6.80→4.84s（−29%）。**以上是单次语音测试（SAPI 合成音）结果，等用户真人复测后补充**。
- **没做的/边界**：仍没有实时音频/视频 token 输入（模型 API 能力限制）；没有把 35 个 tools 的 38.6k 字符 schema 裁掉（用户要求全开放；`deferLoading` 在 DSH 中存在但我们没验证 DeepSeek 路由的 activation，所以不动）。系统提示在 15:45 那轮已经用 complete section 覆盖为约 2.9k 字符（无 coding persona、无 skills 4.3k 列表）。若未来有实时接口，再把 KWS→VAD→ASR→prompt 的串行链接成持续流。**真人语音复测尚未收到：以上“真路径”是 SAPI wav 经扬声器→麦克风测的，误听唤醒词同音字只能证明 guards 生效。**

### 11.14 v30：修掉「每轮全量记忆召回」，改成按需 `voice_memory` 工具（2026-12-17 16:50）

- 用户发现每个 user message 开头都有 `[长期记忆 · 按需召回]` 且 `bridge.log` 每次都 `local memory recall (7)`、`recalled 7 …`。**根因确认**：默认 `effortRouter:false` 分支把“省掉判档 LLM”和“记忆也顺手塞进去”写在一起——`memIdx = readMemoryEntries().slice(0,8).map(...)`，下一段无条件把 0–7 号条目全 prepend 到 prompt。所谓“按需”只在可选的 classifier 路径里；默认路径根本没有相关性选择。旧代码的 `recalled` 字段和提示里“按需召回”是名不副实。记忆增长后确实会白占上下文（每轮 + 8 条上限，而记忆文件不受此限，旧实现只取前 8 条）。
- **修复（不再自动注入）**：删除 `recalledBodies`/`memIdx` 自动召回与 `[长期记忆 · 按需召回]` 前缀；`handleFile` 现在把原始 `text` 直接交给 prompt（`promptText = text`）。`classifyEffort` 也移除了 memory 选择参数/返回字段。`last-delivery.json` 的 `recalled` 固定 `[]`（历史字段兼容）。
- **按需工具**：新增 `searchVoiceMemory(query)` + `installVoiceMemoryTool(agent)`，在 `agent.ctx.get('tools').register(...)` 注册**只属于这个语音 agent** 的 `voice_memory` 工具（全局工具仍 35 个；该 session 实际 **36** 个）。工具说明明确「只有当前请求确实可能用到用户个人事实（称呼、关系、生日、偏好等）才调；闲聊/通用知识/查资料/操作电脑不要调用」。参数 `query: string`：1~3 个关键词；本地按去停用词后的 2-gram 匹配 `MEMORY.md` 条目，按命中数排序，**只返回最高分的条目（≤6）**；`query:"*"` 才列全部（≤30，仅用户明确问“你记得我什么”）；没命中就给明确的“没有找到”，不编造。重载安全：agent 上用 `Symbol.for('dsh.voiceBridge.memoryToolDisposer')` 保存 disposer，重载先 dispose 旧 tool 再注册。
- **提示词**：`memoryPromptSuffix` 删了旧的“用户消息开头会出现 [长期记忆·按需召回]”说明，改成“长期记忆不会自动塞进上下文；相关个人事实需要时才调用 `voice_memory`；闲聊/通用知识/操作电脑不要调用；问‘你记得我什么’才 `query:"*"`；查不到照实说”。写入规则和 `tools/pre-execute` 硬闸（没“记”字拒绝写 MEMORY.md）不变。
- **实测（新 session-5e94f50e…，16:51）**：新会话的 `request/header.tools` = **36 个**，包含 `voice_memory`；user message 为 `[时间上下文的 system-reminder]` + `你记得我女朋友的生日吗？`，**没有自动记忆块**。该问 → step1 `voice_memory({"query":"女朋友 生日"})` → 工具返回**仅** `[人物] 女朋友的生日：12 月 3 日`（旧实现会 7 条全回；首次 16:50 未加 top-score 过滤时返回 5 条女朋友相关，加过滤后只 1 条）→ step2 回答「记得，你女朋友的生日是 12 月 3 日。」（turn 1，2 steps，1300ms，无错误）。普通题「17乘23等于多少？」（16:50 turn17，自动召回刚移除后）→ **1 step、无 `voice_memory` 调用**、结果正确。测试后旧 session-905ab623… 因我们注入探针造成污染已归档；当前 voice session = `session-5e94f50e…`。
- **顺带修复（测试暴露）**：向正在自动续听（EngineState.Woken）的 VoiceWake 写 inbox 会触发回声循环：新回复开始 TTS 时引擎仍在 Woken，录下了自己的 TTS → 当成用户指令 → 重复 17×23。`VoiceEngine.SetTtsSpeaking(true)` 现在若状态是 Woken，会切回 Showing、清 `_followUp`，不再录自己的 TTS；重载正常对话不受影响（正常回复到达时状态是 Showing）。
- **边界**：`voice_memory` 是简单关键词/2-gram 检索（无 embedding，不调 LLM）；需要记忆多样性更大时才考虑索引/嵌入。**历史旧消息仍可能带有当时自动注入的记忆文本**，本轮无法改写已存在的 transcript；但新轮次不再新增注入。读取只调用本地文件，不额外发模型请求。

### 11.15 v31：监听时自动静音其他播放端点（2026-12-17 19:20）

- **用户要求**：「让它在监听声音的时候，自动把其他的扬声器给静音。」实现为 **只在主动等/识别用户命令时静音**（EngineState.Woken / Recognizing，含自动续听 5s 窗），不把常驻 KWS 的 Listening 当成“正在听命令”——否则系统会一直静音。
- **新增 `src/VoiceWake/SpeakerMute.cs`**：用 NAudio CoreAudio `MMDeviceEnumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)` 枚举**所有活动播放端点**（不只默认设备），保存每个端点的 `AudioEndpointVolume.Mute` 原值，把未静音的设为 `Mute=true`；恢复时按设备 ID 只还原之前保存的那些端点（原本就静音的设备不会被反向打开）。日志 `speaker mute: listening -> X of N active render endpoint(s) newly muted` / `speaker mute: restored N/N render endpoint(s)`。只读本地音量状态，无模型调用、无网络。
- **状态接线（`TrayContext.OnStateChanged` → `ApplyListeningMute`）**：进入 Woken/Recognizing 就静音；转 Showing / Listening / Paused / Yielding / Error / Starting 就恢复。`_listenMuteEpoch` 使延迟任务在状态已变时失效。**正常唤醒有 0.85s 提示音**，`WakeChime.Play` 是异步 winmm；因此带提示音的唤醒在 900ms 后才执行静音（不吞提示音），若这期间已转 Recognizing 则由该次 OnStateChanged 立刻静音。自动续听和 barge-in 的 Woken 无提示音，立即静音。`ExitApp` 前强制 `RestoreAfterListening()`（若进程被强杀/崩溃仍可能留着静音，可音量图标解，或关配置）。**配置**：`config/settings.json` 新增 `muteOtherSpeakersWhileListening:true`；`false` 立即恢复并禁用。
- **验证**：① 隔离自检 `VoiceWake.exe --selftest-speaker-mute`（19:22:36）→ `speaker mute: listening -> 5 of 5 active render endpoint(s) newly muted`，`IsActive=True`，500ms 后 `restored 5/5` / `IsActive=False`；说明本机 5 个活动播放端点都被静音并能恢复。② 语音路径（SAPI 经扬声器→麦克风，19:23 的一次测试）：`WAKE #1` → 提示音 → `speaker mute: listening -> 5 of 5 ... newly muted`（19:23:24.112）→ 识别结束转 Showing 时 `speaker mute: restored 5/5`（19:23:26.515）→ 回复 TTS 有声音。后续 FOLLOW-UP #1 进 Woken 时再次 mute（19:23:38.833）→ 识别结束/取消时 restored（19:23:44.415）。**该次测试意外把「是。」当成命令导致一句无关回复（模型查了 Greeting）；已在此说明，之后不再用合成音打 inbox/语音避免污染当前会话。**
- **边界**：静音的是 Windows 活动**播放设备**（扬声器/耳机）整机，不是“只静音别的 app、保留自己的声音”；任何正在播放内容都会被静音直到 VoiceWake 离开监听态。它可能也静音系统通知。提示音后的 900ms 窗口内（正常唤醒）其他声音还会响一小段。不做 device 选择/按 session 排除；`muteOtherSpeakersWhileListening:false` 可彻底关闭。

### 11.17 v33：FastEye「点击 X」语音快车道正式启用（2026-12-17 20:20）

- **先打回滚点**：在 `2131446`（FastEye 10Hz 只读 shadow 原型）打 tag **`pre-fast-eye-live-20261217`** 并 push；之后所有启用改动都可整版回退。
- **开关**：`DEFAULTS.fastEyeVoice=true`，`cordis.patch.yml` 显式 `fastEyeVoice:true`。不是手动 control 了——正常语音 inbox 文件会走它。
- **入口**：`handleFile` 在本地开 app 快路径之后、DSH 投递之前调用 `handleFastEyeVoiceClick(text, rec)`；`parseFastClickVoice` 只接明确点击命令：`点击/点一下/点开/点/按一下/按下/选中/选择/click + 目标`（可选“屏幕上的”），剥离“帮我/快速模式”等前缀；目标1–80字。
- **动作**：`FastEyeCapture.exe`（已直接支持 `--click x y` 与 `.meta` 的 screenWidth/Height）取最新 1280×720 一帧 → `ctx.llm.stream(deepseek-account/deepseek-flash, reasoning off, maxTokens96, temperature0, 无tools, 无历史)` 以目标为 prompt 要求一行 `{"action":"click","x","y","label"}` 或 wait → 验证坐标范围+label 与目标至少文字重叠 → 用 `.meta` 屏幕 2560×1440 换算真实坐标 → 新进程 `FastEyeCapture.exe --click sx sy`（SetCursorPos + mouse_event）→ `writeReply`（DeepSeek TTS「好，点好了。」）→ VoiceWake 播。只做**一次**点击，不验证点击后的目标状态，不包含删除/输入。
- **回退**：wait/无把握/坐标越界/label不符/无模型/无图/任何异常→return false，原 `handleFile` 继续走 DSH（不会点）。日志 `fast-eye voice: ... fallback to DSH`。
- **实测 1（回退也是好设计）**：设了个目标按钮窗口，但它在截图里其实没显示（进程窗口不可见，另查明）；发「点击目标按钮」→ 模型返回 wait → 日志 `no confident location, fallback to DSH` → DSH 原流程约 **12.75s / 7步**、错误1，通过 cua 自己找到并点到了按钮。证明失败时安全回到旧路。
- **实测 2（启用快车道）**：当前 DSH 窗口中可见「阅读」。inbox 文本「点击阅读」→ **364ms首token / 423ms模型合计** 返回 `{"action":"click","x":392,"y":38,"label":"阅读"}` → 换算 `(784,76)` → `fast-eye voice: CLICKED ... total=555ms` → reply「好，点好了。」→ VoiceWake 20:20:15.718 收到、20:20:17.418 spoken。按 `tFinal`（1797510013382 = 20:20:13.382）算：**从 FINAL 到实际点击 911ms；到播完 4.04s**（其中模型首token364ms、点击合计555ms、之后TTS合成/播放约3.1s）。此前 DSH 同类点击要 >12s/多步；现在点击动作 <1s（不含等用户语音尾静音）。后续没有常驻抓屏/点击循环。
- **注意**：正常使用需要说「点击阅读」「点一下某某按钮」等明确表达；其他任务（打开app等已有本地快路径；复杂任务）仍走 DSH。它不提供视觉连续反馈/多步闭环；只是**单次点击快车道**。用户若要求额外安全（例如禁止点击删除/发送）可再加词表；目前沿用语音会话 danger-full-access。两个点击源共用 `fastEyeRunning` 互斥，正常运行不会并行抓屏。

### 11.16 v32：把判停放宽，避免话说一半被截断（2026-12-17 19:55）

- **用户反馈**：「我说话的时候，他有时候判断得太快了……我话还没说完，可能我中间稍微停了一下，他就立马截断了。」真实对话日志里也能看到：多数句子的 `endpoint=350ms`，包括一些末尾像是还没说完的转写（如19:16「不是你只能看到这么点屏幕吗？因为我的屏幕。」）。**这是 v29 的 350ms 早收尾太激进导致的，承认并修正。**
- **原因**：`VadSettings.EarlySilenceMs=350` 时，只要 fresh partial 以 `。！？!?…` 结尾、静音≥350ms 就 FinishUtterance。自然中文长句里 300–500ms 的换气/思考停顿很常见；ASR partial 又常提前补句号，于是被误判“说完了”。旧的普通阈值 800ms 也不是很宽裕。
- **修改**：`config/settings.json` 的 `vad.silenceMs` **800→1100ms**、`vad.earlySilenceMs` **350→700ms**；`AppConfig.cs` 类默认值同步为 1100 / 700（没设置这两个字段的旧配置也会按新默认走）。判断逻辑不变（fresh partial capturedAt≥lastSpeechAt；`LooksLikeCompleteSentence` 仍要求句末标点、排除唤醒词残留；静音>130ms 仍会补发一次 partial）；**只把等待时间放宽**。用户可继续按这两个值微调（例如想更快可降回 500–600，想更稳可再加 200）。改动只编译/发布，不再用合成音打当前会话做验证；需要用户在真实长句中确认（看 `end of utterance: ... endpoint=700ms` 或 `1100ms`、回复是否完整）。预期端到端会比 v29 慢约 0.3–0.35s，这是自然的“留给你停顿”的成本。

### 11.18 v34：托盘 Fast eye 模式 —— 首次唤醒后持续看屏 + 无超时连续续听 + 停止语退出（2026-12-17 20:36）

- **回滚点**：先打 **tag `pre-fast-eye-mode-20261217` = commit `97e6609`** 并 push（语音点击快车道版本）。上上版只读原型 tag `pre-fast-eye-live-20261217` = `2131446`。
- **入口**：VoiceWake 托盘右键菜单新增可勾选项 **「Fast eye 模式（持续看屏 · 连续指令）」**（`_fastEyeItem`, CheckOnClick）。勾选只是 armed；**第一次 Woken（第一次唤醒）** 时 `TrayContext.OnStateChanged` → `EnsureFastEyeActiveFromWake()`：置 `_fastEyeActive`、`_engine.SetFastEyeMode(true)`、启动 watcher。
- **常驻 watcher**：`StartFastEyeWatcher()` 用 `dist\FastEyeCapture\FastEyeCapture.exe --out data\voice-bridge\fast-eye\live.jpg --interval 100 --duration 3600000 --width 1280 --height 720`（只读，约10Hz）。bridge `handleFastEyeVoiceClick` 优先复用 mtime<1500ms 的 `live.jpg` + `.meta` 并记 `frame=live`；无/过期时回退一次抓屏（`frame=oneshot`）。停止时 kill watcher、删 live.jpg/.meta、取消菜单勾选、`SetFastEyeMode(false)`。
- **更宽松的语音判定（仅 ACTIVE）**：`VadSettings` 新增并写进 `config/settings.json`：`fastEyeSilenceMs=1800`（普通1100）、`fastEyeEarlySilenceMs=1300`（普通700）、`fastEyeNoSpeechTimeoutMs=15000`（普通5000）、`fastEyeMaxUtteranceMs=45000`（普通20000）。`OnTick` 按 `_fastEyeMode` 选值。**followUp + fastEye 时跳过 no-speech 超时**，所以回复后一直保持 Woken 续听不中断；普通模式仍5秒超时。
- **如何退出**：`FinishUtterance` 在 `(wasFollowUp || fastEye)` 时用原有 `FollowUp.LooksLikeStopWord` 识别「好的，停止吧」「不用了」「算了」等 → fastEye 时清标志、`CancelUtterance("好，Fast eye 模式停止了。")`、触发 `FastEyeStopped` → TrayContext `StopFastEyeMode("stop phrase")`，杀 watcher 取消勾选。菜单取消勾选 / 暂停监听 / ExitApp 也会调用 Stop。空白 ASR（杂音/回显转成「。」）在 fastEye 续听时保留 Woken（不结束连续模式）。`FollowUpSelfTest` 增补「好的，停止吧」等4条，**82 passed / 0 failed**。
- **已验证**：`dotnet build VoiceWake` OK；`--selftest-followup` 82 pass；20:36:33 重启 VoiceWake PID31256，TrayContext started，bridge plugin reloaded。手动启动同参数 `FastEyeCapture` 写 live.jpg/meta（2560×1440 meta，图1280×720，约140KB），然后 inbox 发「点击阅读」→日志 `fast-eye voice: target="阅读" first=691ms total=797ms frame=live` → `CLICKED ... screen=(784,78) total=924ms` → reply「好，点好了。」→ VoiceWake spoke。用模拟 watcher 验证了“live frame reuse”路径；结束后杀掉临时 watcher、清理 live 文件，没有残留 FastEyeCapture。**未用真实麦克风/托盘鼠标自动化走完“勾选→唤醒→多轮→停止语”整条链**（CUA systemInput=false且通知区不是普通窗口）；需要用户手动确认这个体验。
- **费用**：Fast eye ACTIVE 时10Hz watcher 只本地抓屏/JPEG，0 token、0 API费用；只有一条成功识别的指令来时才发一帧给 `deepseek-flash`（普通 voice fast click 大概 ~850 input/18 output token，空闲约0.00092元/次、高峰约0.00184元/次，另TTS几厘）。即“始终看屏”本身不按秒扣钱；没有语音就没有模型调用。若真的10Hz每帧都送模型，则约0.0085–0.017元/s（30–60元/h），本模式**没有**这样做。详见 `docs/FAST_EYE_MODE.md`。

### 11.19 v35：Fast eye 模式内的自然表达快路 + 窗口级快操作（2026-12-17 20:50）

- **用户反馈**：Fast eye 模式开着，但说「把我的DBC harnessney最小化」「点开我的paperthink」等仍然看到 `cua_run_code`（computer use），不是之前测试的直接接管鼠标。
- **查日志结论**：模式确实成功工作了——20:40:28 ARMED、20:40:34 fast-eye mode ON、watcher pid11216、5次 persistent follow-up、20:42:04 用户手动取消。问题在**旧 click parser 只接受句首“点击/点一下/点开/…”**：6条真实语音只有「点开我下面的微信」命中了旧 parser，但它把目标保留成「我下面的微信」，模型 679ms 返回 wait → 回退 DSH；其余5条（带“把/现在/很好/也”、最小化、退一下）根本没解析中，直接走 DSH（每轮3.4–4.9s）。所以不是模式没开，是快路覆盖太窄；原说法“只接管鼠标”仅适用于明确单击。
- **修改**（`dsh-voice-bridge/index.js` + `src/FastEyeCapture/Program.cs`，已 publish + reload bridge；VoiceWake仍是PID29824没重启）：
  - `normalizeFastUtterance` 去口癖前缀（好的/很好/你/现在/在/再/帮我…）；`parseFastVoiceIntent` 支持点击/点一下/点开/打开/最小化/最大化/恢复/激活/切到/显示/唤起 + 对象，支持「把 X V」「X 也 V」「V 一下」等；target 清理“我的/我下面的/屏幕上的”；`退一下吧` → `minimize_foreground`。
  - 新 `FastEyeCapture --window-action minimize|maximize|activate --query Q`（另 `find` 只读）：EnumWindows 取可见顶层窗口 title+process，归一化+最长公共子串模糊匹配、阈值0.45；不调用模型/不截图。`find` 实测：`DBC harnessney→Greeting — DeepSeek Harness 0.638`、`deept→DeepSeek Harness 0.73`、`paperthink→PaperThink 1`、`微信→微信 1(minimized)`。
  - 「点开/打开」先尝试窗口 activate（恢复+前置），失败再走单帧视觉点击；最小化/最大化/激活失败就回退 DSH；`退一下` 直接最小化当前前台窗口（`GetForegroundWindow`+ShowWindow(6)）。`parse` 回归：六条真实用户句现在分别解析为 open微信 / minimize DBC harnessney / minimize paperthink / open paperthink / open deept / minimize_foreground；“把音量调小”仍 null→DSH。
  - 端到端 inbox + 我们启动的临时 Notepad（20:50:48/20:53）：`fast-eye window: minimize "notepad" elapsed=86ms ... minimizedAfter=true` →「好，最小化了。」e2e=1394ms（含TTS）；`activate ... 110ms ... minimizedBefore=true minimizedAfter=false` →「好，打开了。」e2e=1289ms。证明窗口动作无模型也准确，快于此前 DSH 3.4–4.9s。
- **覆盖边界**：非“单击/窗口操作”的复杂任务（菜单、输入、跨窗口多步）仍走 DSH；中英别名没做（“记事本”vs标题“Notepad”仍不匹配）；“退一下”只最小化当前前台，不是撤销。别把“FastEye mode enabled”说成全部操作走直接鼠标。
- **测试事故**：用 inbox 驱动普通语音快路后，VoiceWake 的回复自动续听5s窗把用户在旁边的说话（「没事，没跟你说话，你退下吧。」「拜拜。」等）当成指令送进 DSH（turn37–39）；用户说“拜拜”命中 stop word 后结束。已停止inbox测试，关闭测试Notepad；VoiceWake回到普通监听。**以后不要向正在使用的当前会话投 inbox 测试消息**（它无法区分测试与会话正常续听）；在用户在场时只用不产生自动续听/发声的离线selftest。

### 11.20 v36：新增「Fast 模式」（全程快眼、不走 DSH）；原模式改名「日常模式」（2026-12-17 21:00）

- **用户要求**：再开一个叫 **Fast** 的模式，点开之后全部语音指令走 FastEye + 直接鼠标（他一般就是看到就让“直接点”，没有复杂操作）；当前那个模式变成更日常的“日常模式”。
- **托盘**：`_fastEyeItem` 文字改为 **「日常模式（Fast eye 看屏 · 连续指令）」**，新 `_fastModeItem` = **「Fast 模式（全程快眼 · 直接鼠标）」**；CheckOnClick 互斥。`_fastEyeModeKind`=`daily`/`fast`，`ArmFastEyeMode(kind)` 先 Stop 旧 mode 再 armed，第一次 Woken 一律 `EnsureFastEyeActiveFromWake()`（10Hz watcher + VAD1800/1300 + 无超时 follow-up）。Stop（停止语/菜单/暂停/退出）清两个勾选。
- **模式状态文件**：active 时 VoiceWake 写 `data\voice-bridge\fast-eye-mode.json`（`mode,active,at`），inactive/switch/exit 删除，TrayContext 启动也删旧；bridge `readFastEyeModeState()` 只在 `fast` 时进入 Fast 路由。
- **Fast 法**：`handleFile` 先走 localFastOpen（本地开 app，0 token、不走DSH）和 `handleFastEyeVoiceClick`（自然点击/窗口快操作）；若 `fast` 且仍没接住 → `handleFastModeVoice`：live.jpg(≤1500ms) + `deepseek-flash`(off,maxTokens160,temp0) 一行 JSON `click|reply|wait`；click→坐标验证/缩放→`FastEyeCapture --click`；reply→原话；wait/坏输出/异常→固定「没看清」reply。**Fast 分支无论成功失败都 return，绝不落到 DSH**。窗口最小化/最大化/激活/退一下等已在 `handleFastEyeVoiceClick` 无模型直做（86–110ms）。planner 是一步，不是多步多工具 agent 循环；复杂任务在 Fast 会回“没看清”而不自动回退 DSH。
- **测试方式**：为避免再次被自动续听录到现场说话，**测试期间让 VoiceWake 保持停止**。手动启动同参 `FastEyeCapture` watcher，写状态文件 `{"mode":"fast","active":true}`，发一条不命中语法的 inbox「现在看一下我的屏幕，告诉我是什么软件」→ bridge 日志 `fast-mode voice: ... first=807ms total=1096ms usage={inputTokens:904,outputTokens:38,...} reply={"action":"reply","text":"当前屏幕显示的是 PaperThink（…）…"}`；同一时间线**没有 `turn N start`/DSH**，证明是单帧快 planner。然后杀 watcher/删状态文件、启动 VoiceWake PID6228 (20:59:42)；启动后读 reply id 抑制旧 reply，没有重播也没有自动续听。没有新的 unintended voice turn。
- **未验证**：托盘菜单手工点 Fast → 第一次唤醒 → 状态文件写入这条 UI 链（systemInput=false），需用户实际试；Fast planner 的 click 分支没真实执行（只测了 unmatched→reply），但使用与既有已验证的 `FastEyeCapture --click` 同样的验证+换算。用户首次用 Fast 建议从「点击阅读」这类安全目标开始。
- **回滚**：当前上一个已推送版本为 `901cef8`（窗口快操作修复），之前 `d628ea4`（Fast eye 日常模式 v34）。本次新的 tag 待提交后补。

### 11.21 v37：Fast 模式被禁用并开始重做——Round 1：点击验收（2026-12-17 21:20–21:28）

- **止损**：21:20 起 `_fastModeItem` 文本“Fast 模式（重做中 · 暂不可用）”、`Enabled=false`，VoiceWake 重启 PID23784；日常模式仍可勾选。提交 `500c5ea`。原因：21:01–21:04 的 Fast 真实使用成功率极低，ASR 屡错、模型多次 wait、4次发出点击但未验收，B站点击后截图仍新建标签页却回“好，点好了”。
- **官方资料**：DeepSeek V4.1-Flash-1214 (2026-12-14) 大幅提高长程 CUA；OSWorld V2.1 83.3*。官方指南强调需要 Agent 框架：读屏→模型决策→客户端执行→结果回传→下一步，DSH/Codex/Claude Code/OpenCode 等支持；它并非单帧猜坐标 prompt。旧 Fast 绕开 DSH CUA，故 1214 的 CUA 提升基本没用上；日常模式的 `cua_run_code` 才是正式回路。
- **新验收**：`FastEyeCapture.exe --image-diff before.jpg after.jpg`（每4px采样 RGB差>45 → changedPct）。对上一轮真实失败图：B站点击前→后只有 **1.13%**（地址栏 placeholder 变，仍新建标签页）→低于2.5%阈值，判失败；不同页面33.46%。`handleFastEyeVoiceClick` 在 `usingLiveFrame` 时点击前存 `verify-before-*.jpg`，等最多1.2s拿新帧存 after 并比较；`changedPct < 2.5`/无新帧/不ok → **不写“好，点好了。”**，日志 `VERIFY FAILED ... fallback to DSH instead of claiming success`，finally 删除两临时图。
- **回退改动**：`handleFile` 的 Fast 模式分支不再调用单帧 planner 后说没看清；fast 路失败/没把握/验收失败 → log `fast path did not verify; fallback to DSH 1214 CUA (no fake success)` → 继续走原 DSH session-controller 正式 CUA 回路。Fast 菜单目前仍禁用，需后续 OCR/UIA、多屏、高清、ASR纠错与真实回归达标后才重新开放。
- **本轮验证**：node --check OK；dotnet build FastEyeCapture 0 errors；`dist\FastEyeCapture.exe --image-diff` 对上述真实图输出 1.13 / 33.46；publish 后 bridge plugin reload。未向正在运行的语音会话发 inbox（避免再次误收现场语音）。新的“点击成功判定”未在真实语音上端到端演练；详情与未完成清单见 `docs/FAST_EYE_REWORK.md`。
