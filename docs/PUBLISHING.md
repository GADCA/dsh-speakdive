# 发布到 DSH 插件索引（及“官方插件商城”现状）

> 查证时间：2026-12-15。依据：本机 DeepSeek Harness Desktop **0.3.0-rc.2** 自带的官方文档
> （`docs/user/guide/plugin-market.zh.md`、`@deepseek-ai/dsh-plugin-recommendations` 的 README）、
> 官方文档站 <https://deepseek-harness.github.io/deepseek-harness/en/guide/plugin-market>，
> 以及 IT之家 2026-11-05 的[官方公告报道](https://www.ithome.com/0/102/3011.htm)。

## 当前状态（2026-12-15 已上线）

- 仓库：<https://github.com/GADCA/dsh-speakdive>
- GitHub Pages：<https://gadca.github.io/dsh-speakdive/>
- **插件索引 URL**：<https://gadca.github.io/dsh-speakdive/market/index.json>
  （已启用 Pages：`main` / `/docs`；索引 `source.commit = 1afeb582429865bf5a43e9028c94bbc63f38939b`；更名后已重新生成）
- 仓库已设置 topics：`dsh-plugin`、`deepseek-harness`、`voice-assistant`、`computer-use`、`windows`。
- 用户安装：DSH → 插件 → 打开实验性的「自定义插件索引」→ 发现 → 添加索引源（上面的 URL）→
  搜索 **dsh-speakdive voice bridge** → 安装。

## 结论

1. **目前没有能让第三方插件投稿的「官方插件商城」。**
   - DSH 文档明确写着：**「DSH 不内置任何索引源」**。插件市场是一个「索引 JSON + URL」的机制，
     **用户自己添加索引源**，不是官方中央商店。
   - 「官方插件推荐」卡片只推荐**随安装提供、可选的官方插件**和 7 个官方连接器；
     文档明说「第三方注册源不在范围内」。
   - 官方 2026-11-05 才宣布「将建设官方插件市场…让插件作者更方便地上传插件」——
     目前还没有公开的上架入口/规则。等正式开放后，再把本仓库按它的流程提交即可。
2. **现在能实现「用户点一下安装」的路径：**
   - **自定义插件索引（Discover）**：我们把本插件做成一个 `format: 1` 的索引 JSON，放到 GitHub Pages；
     用户打开 DSH 的「自定义插件索引」开关 → 插件 → 发现 → 添加索引源 → 搜到 → 点击安装。
   - 第三方社区市场（如 1024 Store / dsh-market）会抓取带 `dsh-plugin` topic 的 GitHub 仓库；
     收录后能展示、并给出安装入口。**收录 ≠ 官方审核/背书**，规则以其仓库 CONTRIBUTING 为准。
   - `npm publish` 可让这些社区站显示「一条命令安装」，但不是必须的（走 git 源索引也能装）。

> 现实提醒：**DSH 的「点击安装」只会装语音桥插件**。完整使用还需要
> `scripts\setup.ps1` 下载模型、构建 `VoiceWake.exe`、安装 edge-tts。
> 想做到「真正一键」，之后再做一个 Release 包 / 安装器。

## 本仓库已经准备好的东西

- `docs/market/index.json`：标准 DSH 插件索引（`format: 1`），`source` 指向本仓库的 git commit，
  `path: dsh-voice-bridge`。
- `docs/market/icon.svg`：索引卡片图标。
- `scripts/make_market_index.py`：给出 GitHub 仓库 URL + commit 后，自动生成上面的索引
  （读取 `dsh-voice-bridge/package.json` 的版本与 `engines.dsh`）。
- `dsh-voice-bridge/package.json`：已加 `engines.dsh: "^0.3.0-rc.2"`、`license: MIT`、`private: false`。
- `dsh-voice-bridge/locale/{en,zh}.json`：`meta.title` / `meta.description`（插件页展示）。
- 根目录 `LICENSE`、`README.md`、`THIRD_PARTY_NOTICES.md`。

## 上架步骤（需要你有 GitHub 账号）

1. 在 GitHub 建一个**公开**仓库（例如 `dsh-speakdive`），push 本目录的 `main` 分支。
2. 仓库 **Settings → Pages**：Source 选 `Deploy from a branch` → 分支 `main` / 目录 `/docs`。
   索引 URL 将是：
   `https://<user>.github.io/<repo>/market/index.json`
   （图标 `icon.svg` 与索引同目录，使用相对路径）。
3. 在仓库本地根目录运行：

   ```powershell
   python scripts\make_market_index.py `
     --repo-url https://github.com/<user>/<repo> --commit <40位 commit SHA>
   git add docs/market && git commit -m "docs: update plugin market index" && git push
   ```

4. GitHub 仓库 **Topics** 加：`dsh-plugin`、`deepseek-harness`、`voice-assistant`、`computer-use`、`windows`。
   加了 `dsh-plugin` 后，第三方社区市场（1024 Store、dsh-market 等，2026-11 的规则）会自动抓取。
5. 用户侧安装：
   1. DSH → 插件 → 打开实验性的 **自定义插件索引**（Custom plugin indexes）；
   2. 插件 → **发现** → **添加索引源** → 粘贴上面的 Pages URL；
   3. 找到 **dsh-speakdive voice bridge** → 安装。
6. 安装后按 [SETUP.md](SETUP.md) 用 `scripts\setup.ps1` 准备 VoiceWake + 模型。

## 索引格式要点（`format: 1`）

- 顶层：`format: 1`、`title`（LocalizedText，必须含 `en`）、`plugins[]`。
- 每个插件：`name`（npm 包名，索引内唯一）、`title`、`description`、`icon`、`author`、`homepage`、
  `repository { url, directory }`、`versions[]`。
- 每个版本：`version`、`publishTimestamp`（Unix 秒）、
  `source: { type: "git", url: "https://...", commit: "<40 hex>", path: "dsh-voice-bridge" }`、
  `engines: { dsh: "^0.3.0-rc.2" }`。
- 校验失败时，DSH 在「管理索引源…」里显示违规字段的 JSON 路径。
- 完整规范：<https://deepseek-harness.github.io/deepseek-harness/en/guide/plugin-market>。

## 注意

- **版本更新**：每次发新 commit/新版本，都要更新 `index.json` 里的 `commit`、`publishTimestamp`
  （跑一遍生成脚本即可）。
- **npm 名称**：当前包名是 `@local/voice-wake-bridge`（本地 link 用）。要 `npm publish` 时需改成
  你自己拥有的唯一名字（如 `dsh-speakdive-voice-bridge`），并同步改 `cordis.patch.yml` 的 `name`，
  然后重新跑一遍生成脚本。仅走 git 源索引的话不必。
- 本仓库不会替你执行任何外部写操作（创建 GitHub 仓库、加 topic、GitHub Pages、npm 发布）；
  这些需要你亲自做或明确授权。
- 若官方插件市场开放，优先按官方投稿流程走（目前只有「将建设」的公告，没有入口）。
