# INSTALL_FOR_AGENTS.md — install dsh-speakdive with an AI agent

This document is for an **AI agent with PowerShell access on a Windows 11 machine** that has been
asked to install [dsh-speakdive](https://github.com/GADCA/dsh-speakdive). Follow the steps in order and
run the acceptance checks. Ask the user only where noted (login, microphone test, installing
prerequisites). Do not report success until the acceptance section passes or you state exactly
what failed.

## Ground rules

- Use Windows PowerShell (`powershell.exe`). Commands below are PowerShell 5.1-compatible.
- Do not modify unrelated projects. Do not print, log, or commit secrets or tokens.
- Do not uninstall/reinstall the user's apps without asking. If a prerequisite is missing,
  tell the user what to install and why (links / `winget` IDs below).
- Read log tails before retrying; report the real error instead of guessing.
- The user may be running other microphone apps (e.g. 闪电说). If VoiceWake logs
  `yield: another app is capturing the mic`, wait for it to stop; if a recorder is stuck, ask
  the user before ending its process.
- You will likely be running **inside DeepSeek Harness (DSH)**. If you have the `plugin_manager`
  tool, use it for step 3. If you are another agent, see the fallback in step 3.

## 0. Preconditions

Set the repo root and verify you are in the right directory:

```powershell
$Root = (Get-Location).Path
Test-Path "$Root\README.md"
Test-Path "$Root\src\VoiceWake\VoiceWake.csproj"
Test-Path "$Root\dsh-voice-bridge\package.json"
```

If not in the repo and `git` exists:

```powershell
git clone https://github.com/GADCA/dsh-speakdive.git
Set-Location dsh-speakdive
$Root = (Get-Location).Path
```

Check the required tools (record the versions in your report):

```powershell
git --version
python --version
dotnet --list-sdks
Get-Process | Where-Object { $_.ProcessName -match 'DeepSeek|dsh' } | Select-Object Id,ProcessName,MainWindowTitle
```

Required:

| Requirement | If missing |
|---|---|
| Windows 11 x64 | Stop and tell the user this repo supports Windows only. |
| .NET 8 SDK | `winget install Microsoft.DotNet.SDK.8` (ask the user first), or download https://dotnet.microsoft.com/download/dotnet/8.0 |
| Python 3.9–3.14 | `winget install Python.Python.3.13` (ask first), or https://www.python.org/downloads/ |
| DeepSeek Harness (DSH) Desktop, running, logged in | User must install/open https://deepseek-harness.github.io/deepseek-harness/ and sign in. |
| A vision-capable model in DSH | User selects/authorizes a model that accepts images (tested: `deepseek-v4.1-flash-1214`, DeepSeek V4.1 Flash 1214). Required for computer use. |
| Microphone + speaker | User's own hardware. |

Notes for checking .NET: a `dotnet.exe` on PATH may be a runtime-only install. `dotnet --list-sdks`
must print at least one SDK line. `scripts\publish.ps1` searches common locations and picks one
with an SDK.

## 1. Download models, install TTS dependency, build

If an older `VoiceWake.exe` is running and you need to replace it:

```powershell
Get-Process VoiceWake -ErrorAction SilentlyContinue | Stop-Process -Force
```

Then run the one-command setup (models ~260MB + pip install + build; allow several minutes):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "$Root\scripts\setup.ps1"
```

It runs, in order:

1. `scripts\download-models.ps1` — downloads to `models\`:
   - KWS: `sherpa-onnx-kws-zipformer-zh-en-3M-2025-12-20` (31MB, GitHub release
     `k2-fsa/sherpa-onnx/releases/tag/kws-models`)
   - ASR: `models\sensevoice-official\model.int8.onnx` (228MB) + `tokens.txt`
     (Hugging Face `csukuangfj/sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17`)
2. `python -m pip install -r scripts\requirements-tts.txt` — installs `edge-tts` from the pinned
   commit that contains the Sec-MS-GEC v2 fix (PyPI 7.4.2 gives intermittent HTTP 403).
3. `scripts\publish.ps1` — `dotnet publish` → `dist\VoiceWake\VoiceWake.exe`.

Verify after setup:

```powershell
Test-Path "$Root\dist\VoiceWake\VoiceWake.exe"
(Get-Item "$Root\models\sensevoice-official\model.int8.onnx").Length -gt 200MB
Test-Path "$Root\models\sherpa-onnx-kws-zipformer-zh-en-3M-2025-12-20\encoder-epoch-13-avg-2-chunk-16-left-64.int8.onnx"
python -c "import edge_tts; print('edge_tts ok')"
```

If `python` is not the interpreter where `edge-tts` was installed, pass `-Python <path>` to
`setup.ps1`, or set `ttsPython` in `config\settings.json` to that `python.exe`.

## 2. Install and enable the DSH plugin

The bridge is `dsh-voice-bridge\` (bundle `@local/voice-wake-bridge`, row id
`include:voice-wake-bridge`). It must be installed in the **desktop** profile.

**If you are a DeepSeek Harness agent and have the `plugin_manager` tool:**

1. call `plugin_manager` with `install_bundle` and `target` = the absolute path
   `<Root>\dsh-voice-bridge`;
2. call `plugin_manager` with `set_plugin`, `target: "include:voice-wake-bridge"`,
   `enabled: true`. (Calling `set_plugin` with `enabled: true` also triggers a reload when the
   linked directory changed.)
3. Wait for `application: applied` (or `restart-required`; if restart is required, ask the user
   to restart DSH and then re-check).

**Fallback (not running inside DSH):**

- If the `dsh` CLI is on PATH: `dsh plugin --profile desktop add "$Root\dsh-voice-bridge"`.
- Otherwise ask the user to open DSH → 插件 page, install the local bundle folder
  `dsh-voice-bridge`, and enable **语音唤醒桥**. Or have the user ask DSH's own assistant:
  「用 plugin_manager 安装并启用本地 bundle `<Root>\dsh-voice-bridge`」.

Then verify the plugin is alive and its paths point at this checkout:

```powershell
Get-Content "$Root\data\voice-bridge\bridge.log" -Tail 20
```

You should see a line like
`voice-wake-bridge ready (inbox=C:\...\dsh-speakdive\data\inbox)`.
The default paths are derived from the plugin file location, so they follow the repo root.

If `inbox=` points to a wrong directory (e.g. DSH copied the plugin instead of linking it), edit
`dsh-voice-bridge\cordis.patch.yml` → `config` and uncomment/set absolute paths:

```yaml
inboxDir: 'D:/dsh-speakdive/data/inbox'
stateDir: 'D:/dsh-speakdive/data/voice-bridge'
workspacePath: 'D:/dsh-speakdive'
```

Then reload the plugin (`plugin_manager set_plugin` on `include:voice-wake-bridge`, `enabled: true`)
and re-check the log.

## 3. Start VoiceWake

```powershell
Start-Process -FilePath "$Root\dist\VoiceWake\VoiceWake.exe"
Start-Sleep -Seconds 3
Get-Process VoiceWake
Get-Content "$Root\logs\voicewake.*.log" -Tail 10
```

Expected log lines: `VoiceWake starting`, `TrayContext started`, `KWS ready: ...`,
`ASR loaded in ...` (ASR load may be deferred until first wake / warmup).

The tray icon should appear. No console window is shown.

## 4. End-to-end verification

Do this without the user's microphone first (scripted), then ask the user to do a real spoken test.

**Scripted test** — write one simulated voice command into the inbox:

```powershell
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss-fff'
$cmd = @{ ts = (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'); text = '这是安装自检，只回复：安装自检通过。' } | ConvertTo-Json
[IO.File]::WriteAllText("$Root\data\inbox\cmd-$stamp.json", $cmd, (New-Object System.Text.UTF8Encoding($false)))
```

Wait up to ~120 s for DSH to create the「语音助手」session and complete the turn. Evidence:

```powershell
Get-Content "$Root\data\voice-bridge\bridge.log" -Tail 30
Get-Content "$Root\data\voice-bridge\reply.json" -ErrorAction SilentlyContinue
Get-Content "$Root\logs\voicewake.*.log" -Tail 15
```

Success indicators:

- `bridge.log`: `delivered cmd-...` → `turn ... end ... reason=completed` → `reply -> "..."`
- `reply.json` contains the expected text (`安装自检通过`).
- VoiceWake log: `assistant reply: 安装自检通过。` and `assistant reply spoken`
  (or `assistant reply shown (no audio)` if TTS failed — report it).

**Then ask the user** to say into the microphone: 「你好小艺，打开记事本」. Confirm the overlay
appears, the session runs, and the reply is spoken. Do not silently skip this human check; if the
user cannot test right now, mark it as pending.

## 5. Optional: auto-start at login

Ask the user first, then either enable the tray menu item **开机自启**, or:

```powershell
$exe = "$Root\dist\VoiceWake\VoiceWake.exe"
New-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'VoiceWake' `
  -Value ('"' + $exe + '" --autostart') -PropertyType String -Force
```

## Acceptance checklist

- [ ] `dist\VoiceWake\VoiceWake.exe` exists
- [ ] `models\sensevoice-official\model.int8.onnx` > 200MB, KWS model files present
- [ ] `python -c "import edge_tts"` succeeds
- [ ] DSH plugin installed + enabled; `bridge.log` has `voice-wake-bridge ready (inbox=<this repo>...)`
- [ ] VoiceWake is running; `voicewake.*.log` shows KWS ready
- [ ] Scripted inbox test: delivered → completed → reply.json → reply spoken (or report TTS error)
- [ ] User's real spoken test passed (or marked pending with reason)

Report what you changed, the concrete evidence (log lines), and anything the user must do manually.

## Troubleshooting

| Symptom | Check / fix |
|---|---|
| `setup.ps1` fails at `dotnet` / "No .NET SDKs were found" | `dotnet --list-sdks`; install .NET 8 SDK; or pass `-Dotnet C:\path\dotnet.exe` to `publish.ps1` after running the other steps |
| Model download fails | Retry `scripts\download-models.ps1`; check GitHub/Hugging Face reachability; targets are listed in README |
| `edge-tts` 403 | Reinstall from `scripts\requirements-tts.txt` (pinned v2-token commit); don't install PyPI 7.4.2 |
| `bridge.log` never appears | DSH not running / plugin not enabled / wrong DSH profile. Recheck step 2. |
| `bridge.log` shows a different inbox | Set `inboxDir`/`stateDir`/`workspacePath` in `cordis.patch.yml` and reload |
| VoiceWake log repeats `yield: another app is capturing the mic` | Another app is recording (e.g. 闪电说). Close/stop it; it may also mute system audio while recording. |
| VoiceWake says `yield` / 让路中 during screen recording | Default yield only applies to processes in `settings.json` → `yieldOnlyProcesses` (repo default: `["shandianshuo"]`). If the recorder is in that list, remove it; or enable the tray item 「录屏时也监听（关闭自动让路）」 / set `yieldToOtherMicApps: false`. The `[name (pid=…)]` in the yield log tells you which app holds the mic. The recorder must capture in shared mode, not exclusive. |
| Reply text appears but no sound | Check `voicewake.*.log` for `tts speak failed`; test helper: `python scripts\edge_tts_helper.py --voice zh-CN-XiaoxiaoNeural --rate +0% --text-file <utf8.txt> --out <out.mp3>`; check Windows output device not muted and `ttsPython` points to the right Python |
| DSH asks for permissions | The plugin auto-approves only the 「语音助手」 session's CUA app card. If you changed `permissionPreset`/`autoApproveCuaAccess`, restore defaults or approve in DSH. |
| User hears no beep/overlay | Check tray icon, microphone not muted, `kws.threshold`; see docs/SETUP.md troubleshooting |

Full manual instructions and all settings: [docs/SETUP.md](SETUP.md).
