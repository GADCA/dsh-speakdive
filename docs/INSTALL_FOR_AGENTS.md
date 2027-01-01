# Install and verify dsh-speakdive on Windows

Follow this guide in order when asked to install [dsh-speakdive](https://github.com/GADCA/dsh-speakdive). Use Windows PowerShell 5.1 or newer. Report success only after completing the acceptance checklist. For any pending check, name the missing evidence and the reason.

> **The 1.3.0 stable release requires file protocol v2 on both sides.** Check the client marker in `dist\VoiceWake\voicewake.protocol.json` and a fresh bridge heartbeat in `data\voice-bridge\heartbeat.json`. The [custom index](market/index.json) pins commit `3ba917d` for DSH `^0.3.0-rc.2`. Do not use that plugin with this checkout. A successful download, a running process, or the bundle version alone cannot establish compatibility.

## 0. Check prerequisites and existing work

- Preserve existing settings, user data, other applications, microphone settings and system volume. Exit an existing client gracefully from its tray before a **scripted** replacement. Avoid interrupting a task in progress.
- Keep transcripts, tokens, screenshots, private paths, memory files and logs out of public reports. Report small, redacted status summaries.
- The default voice session has `danger-full-access` and automatically grants CUA app access. Explain this before enabling it. Shared-mode recording can pick up other speakers during follow-up. Do not run tests that activate the microphone or play audio without the user's knowledge.
- Use the existing checkout if available. Otherwise clone it into the intended workspace.

```powershell
git clone https://github.com/GADCA/dsh-speakdive.git
Set-Location dsh-speakdive
```

Run the rest of the guide from the checkout root.

```powershell
$Root = (Get-Location).Path
$Exe = Join-Path $Root 'dist\VoiceWake\VoiceWake.exe'
$State = Join-Path $Root 'data\voice-bridge'
Test-Path "$Root\src\VoiceWake\VoiceWake.csproj"
Test-Path "$Root\dsh-voice-bridge\package.json"
(Get-Content -Raw -Encoding UTF8 "$Root\dsh-voice-bridge\package.json" | ConvertFrom-Json).engines.dsh
Get-Process -Name VoiceWake -ErrorAction SilentlyContinue | Select-Object Id, ProcessName
Get-Command python.exe, py.exe, dotnet.exe -ErrorAction SilentlyContinue | Select-Object Name,Version
```

| Requirement | What to check |
|---|---|
| Windows 11 x64 | Shared-mode microphone and a working playback device |
| [DeepSeek Harness Desktop](https://deepseek-harness.github.io/deepseek-harness/) | Signed in, compatible with `^0.4.0-rc.1`, with plugin management, the `standard` preset and a model supporting images and tools. Sign-in belongs to the user. |
| [Python 3.9+](https://www.python.org/downloads/) | Used for the Edge-TTS fallback and local app/time replies. Specify the interpreter via `-Python` if needed. |
| [.NET 8](https://dotnet.microsoft.com/download/dotnet/8.0) | A compatible prebuilt zip requires no SDK. Source builds need the SDK. Check `dotnet --list-sdks` and `%USERPROFILE%\.dotnet8` before installing anything. |

## 1. Prepare the client and verify its protocol

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "$Root\scripts\setup.ps1"
if ($LASTEXITCODE -ne 0) { throw 'VoiceWake setup failed' }
```

The default path downloads the two local models (~260 MB), installs the pinned Edge-TTS package and obtains a prebuilt client. It selects `VoiceWake-win-x64.zip` with .NET 8 Desktop Runtime or `VoiceWake-selfcontained-win-x64.zip` otherwise. A failed download or validation may trigger a source build.

- A normal repeat install may keep the existing client. Use `-Update` to replace it with a compatible release after exiting the old instance.
- A GitHub Release can lag this branch. If the v2 package is unavailable, use the current checkout and `powershell -NoProfile -ExecutionPolicy Bypass -File "$Root\scripts\setup.ps1" -FromSource` with an available .NET 8 SDK. This also rebuilds an existing installation. To rebuild only the binaries, use `scripts\publish.ps1`. Never create the marker manually.
- If neither a compatible release nor a source build is available, report the client as pending. Verify the remaining independent prerequisites.

```powershell
$Marker = Join-Path $Root 'dist\VoiceWake\voicewake.protocol.json'
if (!(Test-Path -LiteralPath $Exe -PathType Leaf) -or !(Test-Path -LiteralPath $Marker -PathType Leaf)) {
    throw 'Missing v2 executable or marker'
}
if ((Get-Content -LiteralPath $Marker -Raw -Encoding UTF8 | ConvertFrom-Json).protocol -ne 2) {
    throw 'Incompatible VoiceWake client'
}
$Kws = Join-Path $Root 'models\sherpa-onnx-kws-zipformer-zh-en-3M-2025-12-20'
foreach ($name in 'encoder-epoch-13-avg-2-chunk-16-left-64.int8.onnx',
                   'decoder-epoch-13-avg-2-chunk-16-left-64.onnx',
                   'joiner-epoch-13-avg-2-chunk-16-left-64.int8.onnx','tokens.txt') {
    if (!(Test-Path -LiteralPath (Join-Path $Kws $name) -PathType Leaf)) { throw "Missing $name" }
}
if ((Get-Item "$Root\models\sensevoice-official\model.int8.onnx" -ErrorAction Stop).Length -le 200MB) {
    throw 'Incomplete SenseVoice model'
}
Test-Path "$Root\models\sensevoice-official\tokens.txt" -PathType Leaf
python -c "import edge_tts; print('edge_tts ok')"
```

Use the configured interpreter for the Python check. A missing Edge fallback may leave some replies text-only. Record this separately from DeepSeek TTS availability.

Verify the executable version as well as the v2 marker before using these flags. Early v2 builds may ignore an unknown flag and start listening. The three offline checks exercise input handling, the client and the updater without using the microphone, audio output or a live DSH session. The updater test uses simulated downloads and a temporary directory.

```powershell
$build = ((Get-Item -LiteralPath $Exe).VersionInfo.ProductVersion -split '\+')[0]
if ($build -notmatch '^\d+\.\d+\.\d+$' -or [version]$build -lt [version]'1.3.0') {
    throw 'Install stable 1.3.0 or newer before using the new flags'
}
foreach ($flag in '--selftest-followup', '--selftest-client', '--selftest-update') {
    $test = Start-Process -FilePath $Exe -ArgumentList $flag -WindowStyle Hidden -Wait -PassThru
    if ($test.ExitCode -ne 0) { throw "$flag failed" }
}
Get-Content -LiteralPath "$Root\data\followup-selftest.txt" -Encoding UTF8 -TotalCount 2
```

Expect `PASS` and `0 failed`. If `VOICEWAKE_ROOT` already points elsewhere, resolve that mismatch before testing. Do not overwrite another installation's data.

### Updating an existing 1.3.0 or newer installation

Use 「设置 → 软件更新」 or the tray item 「检查更新」 on 1.3.3 and later. On 1.3.0 through 1.3.2, if hidden startup suppresses the first window, exit from the tray and launch the installed executable normally before checking again. By default the client checks about 20 seconds after startup and every 12 hours thereafter. It never installs automatically. The checkbox in this window turns off scheduled checks. The optional online command `& $Exe --check-update | Out-String` only fetches `speakdive-update.json` from the [latest stable GADCA/dsh-speakdive release](https://github.com/GADCA/dsh-speakdive/releases/latest) and compares versions. It skips the main UI and downloads no packages.

When an update is requested, save local code changes first. End active tasks and continuous conversation. Save pending settings. Close the separate settings dialog on versions before 1.3.3. The tray updater compares local SHA-256 hashes with the release inventory. Clicking 「更新并重启」 downloads only ZIPs containing missing or changed files. Self-contained .NET runtime files are grouped. The updater checks archives and files, runs the staged client self-test, then replaces and restarts VoiceWake.

The update can replace local bridge code and `scripts/edge_tts_helper.py`. It preserves `cordis.patch.yml`, local preferences, models and user data. The tray updater stores the old client in `dist\VoiceWake-previous-<id>\VoiceWake` and replaced auxiliary files at their relative paths under the same backup. Scripted replacements use a different layout. See [recovery instructions](SETUP.md#版本检查与更新).

## 2. Install the matching local bridge in DSH Desktop

Use the DSH desktop profile. In DSH, call `plugin_manager` with `install_bundle` and the absolute target `<Root>\dsh-voice-bridge`. Then call `set_plugin` for `include:voice-wake-bridge` with `enabled: true`. If an updated linked bundle did not reload automatically, use this same `set_plugin` action or restart DSH when it is safe to do so. Verify the new heartbeat has a different `instanceId` from before the reload, then check it remains live.

Outside DSH, use the desktop plugin page to install and enable the local bundle, or ask the DSH assistant to do it. Do not assume a separate CLI instance can manage the Electron desktop profile. Check `list_bundles` for `incompatible-version` and compare the installed plugin path against the checkout.

The default data paths are relative to the bridge location. If DSH copied the bundle, inspect the `voice-wake-bridge ready` line locally, then set these entries under `config` in the active [cordis.patch.yml](../dsh-voice-bridge/cordis.patch.yml) using the actual absolute paths. Reload the plugin.

```yaml
inboxDir: 'D:/dsh-speakdive/data/inbox'
stateDir: 'D:/dsh-speakdive/data/voice-bridge'
workspacePath: 'D:/dsh-speakdive'
```

Verify a **live** protocol-v2 heartbeat. The file can survive a host shutdown.

```powershell
$Heartbeat = Join-Path $State 'heartbeat.json'
$first = Get-Content -LiteralPath $Heartbeat -Raw -Encoding UTF8 -ErrorAction Stop | ConvertFrom-Json
Start-Sleep -Seconds 7
$second = Get-Content -LiteralPath $Heartbeat -Raw -Encoding UTF8 -ErrorAction Stop | ConvertFrom-Json
$age = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - [long]$second.at
if ($second.version -ne 2 -or $second.at -le $first.at -or $age -lt -5000 -or $age -ge 18000 -or
    [string]::IsNullOrWhiteSpace($second.instanceId) -or $second.instanceId -ne $first.instanceId) {
    throw 'Missing, stale, or incompatible bridge heartbeat'
}
```

## 3. Verify delivery and completion

Run the scripted test **before starting VoiceWake**, while the target DSH voice session is idle. This uses the configured model once and creates a test turn in its history. It skips voice synthesis. If the existing session is in use or a live model call is outside scope, leave this check pending. Never inject a test into an active personal conversation, replay archived requests or use synthetic loudspeaker audio around a live client.

```powershell
if (Get-Process -Name VoiceWake -ErrorAction SilentlyContinue) { throw 'Live VoiceWake instance detected' }
$Inbox = Join-Path $Root 'data\inbox'
if (Get-ChildItem -LiteralPath $Inbox -Filter 'cmd-*.json' -ErrorAction Stop) { throw 'Pending voice commands' }
$file = 'cmd-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff') + '-' + [guid]::NewGuid().ToString('N') + '.json'
$path = Join-Path $Inbox $file
$record = @{
    text = '这是安装自检。不要操作电脑，不调用工具，只回复：安装自检通过。'
    ts = Get-Date -Format 'yyyy-MM-dd HH:mm:ss'
    tFinal = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    ttsEnabled = $false
    instanceId = $second.instanceId
}
[IO.File]::WriteAllText("$path.tmp", ($record | ConvertTo-Json), (New-Object System.Text.UTF8Encoding($false)))
[IO.File]::Move("$path.tmp", $path)
$deadline = (Get-Date).AddSeconds(120)
$passed = $false
do {
    Start-Sleep -Milliseconds 300
    $ack = Get-Content "$State\last-delivery.json" -Raw -Encoding UTF8 -ErrorAction SilentlyContinue | ConvertFrom-Json
    $progress = Get-Content "$State\progress.json" -Raw -Encoding UTF8 -ErrorAction SilentlyContinue | ConvertFrom-Json
    $reply = Get-Content "$State\reply.json" -Raw -Encoding UTF8 -ErrorAction SilentlyContinue | ConvertFrom-Json
    if (($ack.file -eq $file -and $ack.status -in 'error','cancelled') -or
        ($progress.file -eq $file -and $progress.state -in 'error','cancelled')) {
        throw 'Bridge reported a failure for the test command'
    }
    $passed = $ack.file -eq $file -and $ack.status -eq 'delivered' -and
        $reply.file -eq $file -and $reply.requestId -eq "voice-wake:$file" -and
        $reply.id -and $reply.text -match '安装自检通过' -and !$reply.audioPath
} until ($passed -or (Get-Date) -ge $deadline)
if (!$passed) { throw 'No matching completed test reply. Inspect locally before any retry.' }
```

A transient `accepted` receipt can be replaced by `delivered` before the next poll. A receipt alone proves neither completion nor playback. The reply must belong to the newly generated filename. If a timeout leaves the command pending, target only that filename for cancellation using [the bridge protocol](../dsh-voice-bridge/README.md#文件协议-v2).

## 4. Start VoiceWake and verify real speech

Keep DSH running. Launch the verified client if it is not already running, and verify the process path locally.

```powershell
Start-Process -FilePath $Exe -WindowStyle Hidden
Start-Sleep -Seconds 3
Get-Process -Name VoiceWake | Select-Object Id, ProcessName
```

Check for a fresh `KWS ready` entry in `logs\voicewake.*.log` and the tray status 「语音桥已连接」. Old log lines do not prove this launch worked.

Ask the user to say 「你好小yi，请用一句话介绍月球」. Confirm the overlay shows a live input level, the transcript reaches DSH, the matching reply appears and playback is audible if enabled. 「现在几点了」 and 「打开记事本」 can take local paths, so they alone cannot verify the model session. Check the ordinary follow-up window by waiting silently for the configured duration, normally five seconds. In continuous conversation, say 「好的，停止吧」 to return to wake-only mode.

If the user cannot speak now, mark the microphone and audible playback checks pending. A text-only configuration is valid when requested. Record that audio playback was intentionally disabled.

## 5. Optional login startup

Only enable login startup when requested. Use the tray item 「更多 → 开机自启」 or `powershell -NoProfile -ExecutionPolicy Bypass -File "$Root\scripts\set-autostart.ps1"`. This sets up the launcher for DSH and VoiceWake. See [AUTOSTART.md](AUTOSTART.md).

## Acceptance checklist

- [ ] The selected stable executable (1.3.0 or newer) and its `protocol: 2` marker belong to the same build.
- [ ] KWS and SenseVoice assets are present. The configured Edge-TTS fallback imports successfully or its absence is reported.
- [ ] All three client self-tests exit successfully, with `PASS` and no failures in the input test.
- [ ] The desktop profile loads the matching local plugin. The inbox and state paths are correct. A fresh `version: 2` heartbeat advances.
- [ ] A controlled model-backed command has a matching delivered receipt and completed text reply. A skipped live test is explicitly marked pending.
- [ ] VoiceWake is running from the intended checkout. The current launch reports KWS ready and the tray shows the bridge online.
- [ ] A real spoken command, visible reply and audible playback have been verified, or pending or intentionally disabled parts are clearly named.

Report the versions, outcome of each check, changed settings and pending items. Explain that the default voice session can operate the computer. Advise pausing or exiting when away. The audio input is processed locally, but transcripts, screenshots and tool results can reach the model provider. DeepSeek or Edge speech services can receive reply text. VoiceWake can temporarily mute all active playback devices while collecting a command. See [manual setup and troubleshooting](SETUP.md) for preferences, permissions and recovery.
