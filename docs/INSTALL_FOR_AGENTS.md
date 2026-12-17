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
- VoiceWake shares the microphone with other apps (e.g. 闪电说, screen recorders) in WASAPI
  shared mode: never stop or reconfigure the user's mic apps for it. If replies are silent while
  闪电说 is recording, that app may have muted the Windows output device; check/unmute it.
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
dotnet --list-runtimes
Get-Process | Where-Object { $_.ProcessName -match 'DeepSeek|dsh' } | Select-Object Id,ProcessName,MainWindowTitle
```

Required:

| Requirement | If missing |
|---|---|
| Windows 11 x64 | Stop and tell the user this repo supports Windows only. |
| Python 3.9–3.14 | `winget install Python.Python.3.13` (ask first), or https://www.python.org/downloads/ |
| DeepSeek Harness (DSH) Desktop, running, logged in | User must install/open https://deepseek-harness.github.io/deepseek-harness/ and sign in. |
| A vision-capable model in DSH | User selects/authorizes a model that accepts images (tested: `deepseek-v4.1-flash-1214`, DeepSeek V4.1 Flash 1214). Required for computer use. |
| Microphone + speaker | User's own hardware. |

**Default install needs NO .NET SDK and NO NuGet restore.** `scripts\setup.ps1` downloads a
prebuilt VoiceWake zip from GitHub Releases. If the machine has the .NET 8 Desktop Runtime it
downloads the 9 MB framework-dependent build; otherwise the 74 MB self-contained build (no .NET
needed at all). This removes the two slowest steps seen on a clean test machine (installing the
.NET 8 SDK, and NuGet restore).

Only if the user explicitly wants a source build (or the prebuilt download fails): use
`setup.ps1 -FromSource`. That needs the .NET 8 SDK. If `dotnet --list-sdks` is empty, install it
from the **Visual Studio official CDN** (Microsoft's direct download can be very slow) or
`winget install Microsoft.DotNet.SDK.8`; `publish.ps1` also looks in `%USERPROFILE%\.dotnet8`.
Source-build NuGet restore may download ~330 MB because the upstream `org.k2fsa.sherpa.onnx`
meta package lists runtime packs for every platform — this is expected; prefer the prebuilt path.

## 1. Download models, install TTS dependency, build

If an older `VoiceWake.exe` is running and you need to replace it:

```powershell
Get-Process VoiceWake -ErrorAction SilentlyContinue | Stop-Process -Force
```

Then run the one-command setup (models ~260MB + pip edge-tts + prebuilt VoiceWake ~9–74MB;
allow several minutes, mostly model download):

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
3. downloads the **prebuilt VoiceWake** release zip into `dist\VoiceWake\` (no .NET SDK, no
   NuGet restore, no build):
   - .NET 8 Desktop Runtime present → `VoiceWake-win-x64.zip` (~9 MB)
   - not present → `VoiceWake-selfcontained-win-x64.zip` (~74 MB, runtime included)
   - only if the prebuilt download fails does it fall back to `scripts\publish.ps1` (source build).

To force a source build instead: `powershell -ExecutionPolicy Bypass -File "$Root\scripts\setup.ps1" -FromSource`.
If Hugging Face is slow: rerun with
`-HfBase 'https://hf-mirror.com/csukuangfj/sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17/resolve/main'`;
interrupted model downloads resume when you rerun the script.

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

**Then ask the user** to say into the microphone: 「你好小yi，打开记事本」. Confirm the overlay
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
- [ ] Optional: follow-up test (docs/FOLLOWUP_TEST.md) — model's `[[FOLLOW_UP]]` reply auto-opens a 5 s listening window; stop word / timeout end it without a new wake word

Report what you changed, the concrete evidence (log lines), and anything the user must do manually.

## Security reminder (tell the user)

- The 「语音助手」 session runs with `danger-full-access` and auto-approves CUA app access, so it
  can operate this computer much like the user can. **Pause/exit VoiceWake when you are away from
  the computer**, or change `permissionPreset` / `autoApproveCuaAccess` in
  `dsh-voice-bridge\cordis.patch.yml` to something stricter.
- VoiceWake does not steal or interrupt the microphone, but it does listen for its wake word
  continuously while running. It uses the shared-mode microphone only; wake-word and ASR audio
  stay local. Transcripts/screenshots go only to the configured model provider, and reply text
  goes to Microsoft's Edge Read Aloud service when TTS is on.
- It is a community prototype, not a DeepSeek official project.

## Troubleshooting

| Symptom | Check / fix |
|---|---|
| `setup.ps1` falls back to a source build and says "No dotnet SDK found" | The prebuilt download failed. First check GitHub release reachability and rerun; or install .NET 8 SDK from the **Visual Studio official CDN** zip / `winget install Microsoft.DotNet.SDK.8`, unzip to `%USERPROFILE%\.dotnet8`, then rerun or call `publish.ps1 -Dotnet <path>` |
| .NET 8 SDK download is very slow | The default prebuilt path needs **no SDK**. If you really need source builds, avoid Microsoft direct downloads: use the VS official CDN zip (or `winget`), extract to `%USERPROFILE%\.dotnet8`; `publish.ps1` auto-detects it |
| NuGet restore is slow / downloads hundreds of MB | Expected for source builds: upstream `org.k2fsa.sherpa.onnx` lists all-platform runtime packs (~330 MB). Use the default prebuilt VoiceWake to skip SDK + NuGet entirely |
| Model download fails / is slow | Re-run `scripts\download-models.ps1` (curl resumes partial files). For Hugging Face use `-HfBase 'https://hf-mirror.com/csukuangfj/sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17/resolve/main'`; KWS supports `-KwsUrl` |
| `edge-tts` 403 | Reinstall from `scripts\requirements-tts.txt` (pinned v2-token commit); don't install PyPI 7.4.2 |
| `bridge.log` never appears | DSH not running / plugin not enabled / wrong DSH profile. Recheck step 2. |
| `bridge.log` shows a different inbox | Set `inboxDir`/`stateDir`/`workspacePath` in `cordis.patch.yml` and reload |
| VoiceWake does not wake while 闪电说 / a recorder uses the mic | Default is fully shared (WASAPI shared mode; no yield, KWS stays on). Check the recorder is not using **exclusive** mic mode. Old `yield:` logs should not appear; if they do, set `yieldToOtherMicApps: false` / `yieldOnlyProcesses: []` and restart VoiceWake |
| System seems silent while 闪电说 is dictating | 闪电说 itself may mute the default output device (`mute=True`). Also VoiceWake intentionally mutes all active render endpoints while waiting for / recognizing a command (`speaker mute: listening ...`), restoring them on leaving Woken/Recognizing (`speaker mute: restored N/N`). Unmute Windows volume; set `muteOtherSpeakersWhileListening:false` to disable this. VoiceWake still shares the mic and does not take it over |
| Reply text appears but no sound | Check `voicewake.*.log` for `tts speak failed`; test helper: `python scripts\edge_tts_helper.py --voice zh-CN-XiaoxiaoNeural --rate +0% --text-file <utf8.txt> --out <out.mp3>`; check Windows output device not muted and `ttsPython` points to the right Python |
| TTS reply takes 5–20 s | Runtime Edge-TTS network latency, not an install hang (observed 7 s / 6 s / 19 s; a long turn took ~31 s to finish speaking). Keep replies short; repeated sentences are cached; set `ttsEnabled: false` to skip speech |
| DSH asks for permissions | The plugin auto-approves only the 「语音助手」 session's CUA app card. If you changed `permissionPreset`/`autoApproveCuaAccess`, restore defaults or approve in DSH. |
| User hears no beep/overlay | Check tray icon, microphone not muted, `kws.threshold`; see docs/SETUP.md troubleshooting |

Full manual instructions and all settings: [docs/SETUP.md](SETUP.md).
