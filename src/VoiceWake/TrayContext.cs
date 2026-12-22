using System.Drawing.Drawing2D;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace VoiceWake;

internal sealed class TrayContext : ApplicationContext
{
    private readonly AppSettings _settings;
    private readonly VoiceEngine _engine;
    private readonly OverlayForm _overlay;
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _menu;
    private readonly Control _ui;
    private readonly ToolStripMenuItem _pauseItem;
    private readonly ToolStripMenuItem _coexistItem;
    private readonly ToolStripMenuItem _autostartItem;
    private readonly ToolStripMenuItem _fastEyeItem;
    private readonly ToolStripMenuItem _fastModeItem;
    private readonly ToolStripMenuItem _statusItem;
    private readonly System.Windows.Forms.Timer _resetStatus = new() { Interval = 1500 };
    private readonly System.Windows.Forms.Timer _bridgePoll = new() { Interval = 100 };
    private readonly System.Windows.Forms.Timer _replyPoll = new() { Interval = 100 };
    private string? _lastInboxFile;
    private int _bridgePolls;
    private string _lastReplyId = "";
    private bool _replySpeaking;
    private bool _replyFollowUp;
    private bool _replyEndConversation;
    private ReplySpeaker? _speaker;
    private CancellationTokenSource? _replyCts;
    private Task? _replyTask;
    private int _replyEpoch;
    private bool _suppressRepliesUntilNextCommand;
    private EngineState _state = EngineState.Starting;
    private System.Drawing.Icon? _icon;
    private int _finalCount;
    private bool _assistantWorking;
    private bool _workShown;
    private int _workGeneration;
    private string _workProgressSig = "";
    private bool _followUpPending;
    private int _listenMuteEpoch;
    private bool _fastEyeModeArmed;
    private bool _fastEyeActive;
    private string _fastEyeModeKind = "";
    private System.Diagnostics.Process? _fastEyeCapture;
    private string _fastEyeLivePath = "";
    private string _fastEyeMetaPath = "";

    public TrayContext()
    {
        _settings = AppSettings.Load();
        _settings.Validate();
        AppPaths.FindRoot();

        _ui = new Control();
        _ = _ui.Handle; // force handle creation on the UI thread

        _overlay = new OverlayForm();

        _menu = new ContextMenuStrip();
        _statusItem = new ToolStripMenuItem("启动中…") { Enabled = false };
        _pauseItem = new ToolStripMenuItem("暂停监听");
        _pauseItem.Click += (_, _) => TogglePause();
        _coexistItem = new ToolStripMenuItem("与其他应用共享麦克风（不让路）") { CheckOnClick = true };
        _coexistItem.Checked = !_settings.YieldToOtherMicApps;
        _coexistItem.Click += (_, _) =>
        {
            _engine.SetYieldToOtherMicApps(!_coexistItem.Checked);
            Log.Info("tray coexist toggle -> " + (_coexistItem.Checked ? "ON" : "OFF"));
            UpdateStatusText();
        };
        _coexistItem.ToolTipText = "默认开启：WASAPI 共享模式，不抢麦、不暂停；闪电说/录屏/会议占用麦克风时 KWS 照常只听唤醒词。取消勾选 = 旧版让路（不推荐）。";
        _fastEyeItem = new ToolStripMenuItem("日常模式（Fast eye 看屏 · 连续指令）") { CheckOnClick = true };
        _fastEyeItem.ToolTipText = "日常：第一次唤醒起持续以10Hz看主屏并连续续听；点击/窗口类走快路，其他复杂任务仍交给 DSH computer use。说「好的，停止吧」结束。";
        _fastEyeItem.Click += (_, _) => OnFastEyeMenuClick();
        // 21:51 用户说“再试几次不好就算了”：最后真声重试又 wait→DSH 10s，停止试验；Fast 入口再次禁用，避免误点。
        _fastModeItem = new ToolStripMenuItem("Fast 模式（测试未达标 · 暂不可用）") { CheckOnClick = true, Enabled = false };
        _fastModeItem.ToolTipText = "Fast 模式真声回归仍不稳定，已暂停。当前可用的是日常模式（DSH 1214 CUA 正式回路）。";
        _fastModeItem.Click += (_, _) => OnFastModeMenuClick();
        _autostartItem = new ToolStripMenuItem("开机自启") { CheckOnClick = true };
        _autostartItem.Checked = Autostart.IsEnabled();
        _autostartItem.Click += (_, _) => SetAutostart(_autostartItem.Checked);
        var testItem = new ToolStripMenuItem("预览悬浮窗");
        testItem.Click += (_, _) =>
        {
            _overlay.ShowListening(_settings.WakeWord);
            _overlay.ShowPartial("帮我打开浏览器，搜一下今天的天气");
            Task.Delay(1800).ContinueWith(_ => Ui(() => _overlay.ShowFinal("帮我打开浏览器，搜一下今天的天气")));
            Task.Delay(5500).ContinueWith(_ => Ui(() => _overlay.FadeOut()));
        };
        var openData = new ToolStripMenuItem("打开数据目录");
        openData.Click += (_, _) => OpenFolder(AppPaths.DataDir);
        var openLog = new ToolStripMenuItem("查看日志");
        openLog.Click += (_, _) => OpenFolder(AppPaths.LogDir);
        var exit = new ToolStripMenuItem("退出");
        exit.Click += (_, _) => ExitApp();

        _menu.Items.Add(_statusItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_pauseItem);
        _menu.Items.Add(_fastEyeItem);
        _menu.Items.Add(_fastModeItem);
        _menu.Items.Add(_coexistItem);
        _menu.Items.Add(testItem);
        _menu.Items.Add(_autostartItem);
        _menu.Items.Add(openData);
        _menu.Items.Add(openLog);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(exit);

        _icon = BuildIcon(Color.FromArgb(110, 168, 254));
        _tray = new NotifyIcon
        {
            Icon = _icon,
            Text = "VoiceWake",
            Visible = true,
            ContextMenuStrip = _menu
        };
        _tray.DoubleClick += (_, _) =>
        {
            _overlay.ShowListening(_settings.WakeWord);
            Task.Delay(1200).ContinueWith(_ => Ui(() => _overlay.FadeOut()));
        };

        _resetStatus.Tick += (_, _) => { _resetStatus.Stop(); UpdateStatusText(); };
        _bridgePoll.Tick += (_, _) => PollBridgeDelivery();
        _replyPoll.Tick += (_, _) => { PollReply(); PollWorkingProgress(); };

        Directory.CreateDirectory(AppPaths.DataDir);
        Directory.CreateDirectory(AppPaths.LogDir);
        try { File.Delete(FastEyeModeStatePath); } catch { }

        if (_settings.TtsEnabled)
        {
            string python = ReplySpeaker.FindPython(_settings.TtsPython);
            if (python.Length > 0)
            {
                _speaker = new ReplySpeaker(_settings.TtsVoice, _settings.TtsRate,
                    Path.Combine(AppPaths.Root, "scripts", "edge_tts_helper.py"),
                    Path.Combine(AppPaths.DataDir, "voice-bridge", "tts-cache"), python);
                Log.Info($"tts: voice={_settings.TtsVoice} python={python}");
            }
            else Log.Warn("tts: no python with edge_tts found — reply audio disabled");
        }
        _lastReplyId = ReadReplyId();
        _replyPoll.Start();

        _engine = new VoiceEngine(_settings);
        _engine.StateChanged += (st, detail) => Ui(() => OnStateChanged(st, detail));
        _engine.PartialText += text => Ui(() => { if (_state == EngineState.Woken) _overlay.ShowPartial(text); });
        _engine.FinalText += text => Ui(() => OnFinalText(text));
        _engine.Notice += text => Ui(() => { _overlay.ShowNotice(text); _resetStatus.Stop(); _resetStatus.Start(); });
        _engine.FastEyeStopped += () => Ui(() => StopFastEyeMode("stop phrase"));
        _engine.Start();

        if (Program.Preview)
        {
            Task.Delay(1500).ContinueWith(_ => Ui(() =>
            {
                _overlay.ShowListening(_settings.WakeWord);
                _overlay.ShowPartial("帮我打开浏览器，搜一下今天的天气");
                Log.Info("[preview] overlay shown: listening");
                Task.Delay(1200).ContinueWith(_ => Ui(() => _overlay.Dump("listening")));
            }));
            Task.Delay(5000).ContinueWith(_ => Ui(() => { _overlay.ShowThinking(); Log.Info("[preview] thinking"); Task.Delay(1300).ContinueWith(_ => Ui(() => _overlay.Dump("thinking"))); }));
            Task.Delay(8000).ContinueWith(_ => Ui(() => { _overlay.ShowFinal("帮我打开浏览器，搜一下今天的天气"); Log.Info("[preview] final"); Task.Delay(1300).ContinueWith(_ => Ui(() => _overlay.Dump("final"))); }));
            Task.Delay(10300).ContinueWith(_ => Ui(() => { _overlay.ShowWorking(0, "正在思考…", "已收到指令，正在理解…"); Log.Info("[preview] working"); }));
            Task.Delay(11300).ContinueWith(_ => Ui(() => { _overlay.ShowWorking(3, "正在操作电脑…", "cua_run_code · 确认更新后的 PaperThink 版本和更新结果"); Log.Info("[preview] working step 3"); }));
            Task.Delay(12900).ContinueWith(_ => Ui(() => _overlay.Dump("working")));
            Task.Delay(14300).ContinueWith(_ => Ui(() => { _overlay.SetWorkingHoverPreview(true); Log.Info("[preview] working hover"); }));
            Task.Delay(15900).ContinueWith(_ => Ui(() => _overlay.Dump("working-hover")));
            Task.Delay(18000).ContinueWith(_ => Ui(() =>
            {
                // straight from the collapsed working ball: shows the reverse reveal animation
                _overlay.ShowReply("你好，我已经帮你把记事本打开，并且输入了「极光球测试成功」这几个字。现在你有没有其他需要我帮忙的事情？直接说就行。");
                Log.Info("[preview] reply long");
            }));
            Task.Delay(20500).ContinueWith(_ => Ui(() => _overlay.Dump("reply-early")));
            Task.Delay(24000).ContinueWith(_ => Ui(() => _overlay.Dump("reply-mid")));
            Task.Delay(29000).ContinueWith(_ => Ui(() => _overlay.Dump("reply-late")));
            Task.Delay(31000).ContinueWith(_ => Ui(() => { _overlay.FadeOut(); Log.Info("[preview] reply fadeout"); }));
            Task.Delay(32000).ContinueWith(_ => Ui(() =>
            {
                _overlay.ShowReply("我帮你查了一下，今天天气不错，适合出去走走。");
                Log.Info("[preview] reply two-line");
            }));
            Task.Delay(33500).ContinueWith(_ => Ui(() => _overlay.Dump("reply-two-line")));
            Task.Delay(35000).ContinueWith(_ => Ui(() => { _overlay.FadeOut(); Log.Info("[preview] reply two-line fadeout"); }));
        }

        Log.Info($"TrayContext started. root={AppPaths.Root} wake={_settings.WakeWord}");

        if (!string.IsNullOrEmpty(Program.SimulateText))
        {
            Log.Info("[simulate] text: " + Program.SimulateText);
            Task.Delay(1800).ContinueWith(_ => Ui(() => OnFinalText(Program.SimulateText!)));
        }
    }

    private void Ui(Action a)
    {
        try
        {
            if (_ui.IsHandleCreated && !_ui.IsDisposed) _ui.BeginInvoke(a);
            else a();
        }
        catch (Exception ex) { Log.Error("ui dispatch failed: " + ex); }
    }

    private void OnStateChanged(EngineState st, string detail)
    {
        if (Program.Preview) return;
        _state = st;
        if (st == EngineState.Woken) EnsureFastEyeActiveFromWake();
        bool delayListeningMute = false;
        switch (st)
        {
            case EngineState.Woken:
                if (_engine.FollowUpActive)
                {
                    // 回复播完后自动开续听窗（默认每轮都有；旧的 FOLLOW_UP 标记也可触发）：
                    // 不响唤醒铃、不要求唤醒词，用户直接说就行。
                    _overlay.ShowFollowUp();
                    Log.Info("overlay: follow-up listening");
                }
                else
                {
                    // A wake phrase heard while TTS is playing / the assistant is working is a
                    // user barge-in: stop the speech, cancel the active DSH turn, then listen to
                    // the new instruction in the same session.
                    bool bargeIn = _assistantWorking || _replySpeaking;
                    if (bargeIn) HandleVoiceBargeIn();
                    if (!bargeIn && _settings.PlayCueSound)
                    {
                        try { WakeChime.Play(Path.Combine(AppPaths.DataDir, "wake-chime.wav")); }
                        catch (Exception ex) { Log.Warn("cue chime failed: " + ex.Message); try { System.Media.SystemSounds.Asterisk.Play(); } catch { } }
                        delayListeningMute = true; // let the short wake chime finish before muting the device
                    }
                    _overlay.ShowListening(_settings.WakeWord);
                    if (bargeIn) Log.Info("overlay: barge-in listening");
                }
                break;
            case EngineState.Recognizing:
                _overlay.ShowThinking();
                break;
            case EngineState.Listening:
            case EngineState.Paused:
            case EngineState.Yielding:
            case EngineState.Error:
            case EngineState.Starting:
                if (!_replySpeaking && !_assistantWorking && !_followUpPending) _overlay.FadeOut();
                break;
        }
        ApplyListeningMute(st, delayListeningMute);
        UpdateStatusText(detail);
    }

    /// <summary>
    /// While waiting for / recognizing the user's speech mute all render endpoints so music,
    /// videos or notification sounds don't fight the local ASR. Restore as soon as we stop listening.
    /// </summary>
    private void ApplyListeningMute(EngineState st, bool delayForChime)
    {
        int epoch = ++_listenMuteEpoch;
        if (!_settings.MuteOtherSpeakersWhileListening)
        {
            SpeakerMute.RestoreAfterListening();
            return;
        }
        if (st != EngineState.Woken && st != EngineState.Recognizing)
        {
            SpeakerMute.RestoreAfterListening();
            return;
        }
        if (delayForChime)
        {
            // WakeChime.Play is an asynchronous winmm PlaySound (~0.85s). Do not swallow it by
            // muting immediately; arm the mute for just after the chime if still listening.
            Task.Delay(900).ContinueWith(_ => Ui(() =>
            {
                if (epoch != _listenMuteEpoch) return;
                if (_state == EngineState.Woken || _state == EngineState.Recognizing)
                    SpeakerMute.MuteForListening();
            }));
            return;
        }
        SpeakerMute.MuteForListening();
    }

    /// <summary>
    /// The VoiceEngine only raises this path via the wake-word KWS while busy (say “你好小yi…”).
    /// It is a deliberate user interruption, not ambient speech: cancel the active task / TTS,
    /// then let the normal Woken listening flow take the new instruction.
    /// </summary>
    private void HandleVoiceBargeIn()
    {
        Log.Info($"voice barge-in: working={_assistantWorking} speaking={_replySpeaking}");
        if (_assistantWorking)
        {
            _suppressRepliesUntilNextCommand = true;
            RequestCancelActiveWork();
            EndWorkingState();
        }
        if (_replySpeaking) CancelReplySpeech();
        _followUpPending = false;
    }

    private void RequestCancelActiveWork()
    {
        try
        {
            string dir = Path.Combine(AppPaths.DataDir, "voice-bridge");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "control.json");
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, "{\"action\":\"cancel\"}", new UTF8Encoding(false));
            File.Move(tmp, path, true);
            Log.Info("voice barge-in: wrote control.cancel for the active DSH turn");
        }
        catch (Exception ex) { Log.Warn("voice barge-in: writing cancel control failed: " + ex.Message); }
    }

    private void OnFinalText(string text)
    {
        _suppressRepliesUntilNextCommand = false;
        _finalCount++;
        _overlay.ShowFinal(text);
        try { Clipboard.SetText(text); } catch (Exception ex) { Log.Warn("clipboard failed: " + ex.Message); }
        SaveCommand(text);
        Log.Info($"FINAL #{_finalCount}: {text}");
        _resetStatus.Stop();
        _resetStatus.Interval = 1500;
        _resetStatus.Start();

        // Command is on its way to the voice session: from here until the reply arrives the
        // assistant is "working". The overlay collapses from the capsule into a glowing ball.
        _assistantWorking = true;
        _workShown = false;
        _workProgressSig = "";
        int generation = ++_workGeneration;
        _engine.SetAssistantWorking(true);
        Task.Delay(450).ContinueWith(_ => Ui(() =>
        {
            if (generation != _workGeneration || !_assistantWorking || _replySpeaking || _workShown) return;
            _workShown = true;
            _overlay.ShowWorking(0, "正在思考…", "已收到指令，正在准备…");
            Log.Info("overlay: working ball (waiting for first progress)");
        }));
    }

    private void SaveCommand(string text)
    {
        try
        {
            var now = DateTime.Now;
            var rec = new CommandRecord
            {
                ts = now.ToString("yyyy-MM-dd HH:mm:ss"),
                text = text,
                tFinal = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                speechEndAt = _engine.LastSpeechEndUtcMs,
                utteranceDoneAt = _engine.LastUtteranceFinishedUtcMs,
            };
            var jsonOpts = new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
            var line = JsonSerializer.Serialize(rec, jsonOpts) + "\n";
            File.AppendAllText(Path.Combine(AppPaths.DataDir, "history.jsonl"), line, new UTF8Encoding(false));

            var inbox = Path.Combine(AppPaths.DataDir, "inbox");
            Directory.CreateDirectory(inbox);
            var inboxName = $"cmd-{now:yyyyMMdd-HHmmss-fff}.json";
            File.WriteAllText(Path.Combine(inbox, inboxName),
                JsonSerializer.Serialize(rec, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(AppPaths.DataDir, "last-command.txt"), text, new UTF8Encoding(false));

            // 等 DSH「voice-wake-bridge」插件回执（data\voice-bridge\last-delivery.json），在托盘提示已交给语音助手。
            _lastInboxFile = inboxName;
            _bridgePolls = 0;
            _bridgePoll.Stop();
            _bridgePoll.Start();
        }
        catch (Exception ex) { Log.Warn("save command failed: " + ex.Message); }
    }

    /// <summary>Polls the DSH voice-bridge's last-delivery.json for an ack of the inbox command we just wrote.</summary>
    private void PollBridgeDelivery()
    {
        if (_lastInboxFile == null) { _bridgePoll.Stop(); return; }
        if (++_bridgePolls > 30)
        {
            _bridgePoll.Stop();
            Log.Warn("bridge ack timeout for " + _lastInboxFile);
            OnAssistantWorkingFailed("语音助手没有回应（超时）");
            return;
        }
        try
        {
            var p = Path.Combine(AppPaths.DataDir, "voice-bridge", "last-delivery.json");
            if (!File.Exists(p)) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(p));
            var root = doc.RootElement;
            string? file = root.TryGetProperty("file", out var f) ? f.GetString() : null;
            if (!string.Equals(file, _lastInboxFile, StringComparison.Ordinal)) return;
            string? status = root.TryGetProperty("status", out var s) ? s.GetString() : null;
            _bridgePoll.Stop();
            if (status == "delivered")
            {
                Log.Info("bridge ack: delivered " + file + " -> 语音助手");
                _resetStatus.Stop();
                _resetStatus.Interval = 4000;
                _resetStatus.Start();
                _statusItem.Text = "✓ 已交给语音助手 — 去 DSH「语音助手」看它执行";
                _tray.Text = Shorten("已交给语音助手", 60);
                SetIconColor(Color.FromArgb(150, 126, 255));
            }
            else
            {
                string err = root.TryGetProperty("error", out var e) ? (e.GetString() ?? "") : "";
                Log.Warn($"bridge ack: delivery error for {file}: {err}");
                _statusItem.Text = "语音助手投递失败，见 data\\voice-bridge\\bridge.log";
                OnAssistantWorkingFailed("语音助手投递失败：" + err);
            }
        }
        catch (Exception ex) { Log.Warn("bridge ack poll: " + ex.Message); }
    }

    private void OnAssistantWorkingFailed(string message)
    {
        if (!_assistantWorking) return;
        message = Shorten(message, 80);
        Log.Warn("assistant working failed: " + message);
        EndWorkingState();
        _overlay.ShowNotice(message);
        _resetStatus.Stop();
        _resetStatus.Interval = 1500;
        _resetStatus.Start();
        _statusItem.Text = "语音助手出错了 — " + Shorten(message, 30);
    }

    private void EndWorkingState()
    {
        if (!_assistantWorking) return;
        _assistantWorking = false;
        _workGeneration++;
        _workShown = false;
        _workProgressSig = "";
        _engine.SetAssistantWorking(false);
    }

    /// <summary>Polls data\voice-bridge\progress.json: latest step / instruction while the assistant is working.</summary>
    private void PollWorkingProgress()
    {
        if (!_assistantWorking) return;
        try
        {
            var p = Path.Combine(AppPaths.DataDir, "voice-bridge", "progress.json");
            if (!File.Exists(p)) return;
            string raw;
            using (var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var sr = new StreamReader(fs, Encoding.UTF8))
                raw = sr.ReadToEnd();
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            string file = root.TryGetProperty("file", out var f) ? (f.GetString() ?? "") : "";
            if (string.IsNullOrEmpty(_lastInboxFile) || !string.Equals(file, _lastInboxFile, StringComparison.Ordinal)) return;
            string state = root.TryGetProperty("state", out var st) ? (st.GetString() ?? "") : "";
            string stage = root.TryGetProperty("stage", out var sg) ? (sg.GetString() ?? "") : "";
            string detail = root.TryGetProperty("detail", out var dt) ? (dt.GetString() ?? "") : "";
            if (state == "error")
            {
                string err = root.TryGetProperty("error", out var ee) ? (ee.GetString() ?? "") : "";
                OnAssistantWorkingFailed("这一轮出错了：" + (err.Length > 0 ? err : stage));
                return;
            }
            if (state != "working") return;
            int step = 0;
            if (root.TryGetProperty("step", out var se) && se.ValueKind == JsonValueKind.Number) step = Math.Max(0, se.GetInt32());
            if (stage.Length == 0) stage = "正在思考…";
            if (detail.Length == 0) detail = "正在处理…";
            string sig = step + "|" + stage + "|" + detail;
            if (_workShown && sig == _workProgressSig) return;
            _workProgressSig = sig;
            _workShown = true;
            _overlay.ShowWorking(step, stage, detail);
            Log.Info($"overlay: working step={step} {stage} {detail}");
        }
        catch (JsonException) { /* file could be mid-write */ }
        catch (IOException) { /* transient */ }
        catch (Exception ex) { Log.Warn("progress poll: " + ex.Message); }
    }

    // ------------------------------------------------------------------ 语音助手回复 → 胶囊再现 + TTS 朗读

    private static string ReplyPath => Path.Combine(AppPaths.DataDir, "voice-bridge", "reply.json");

    private static string ReadReplyId()
    {
        try
        {
            if (!File.Exists(ReplyPath)) return "";
            using var doc = JsonDocument.Parse(File.ReadAllText(ReplyPath));
            return doc.RootElement.TryGetProperty("id", out var id) ? (id.GetString() ?? "") : "";
        }
        catch { return ""; }
    }

    private void PollReply()
    {
        try
        {
            if (!File.Exists(ReplyPath)) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(ReplyPath));
            var root = doc.RootElement;
            string id = root.TryGetProperty("id", out var idEl) ? (idEl.GetString() ?? "") : "";
            if (id.Length == 0 || string.Equals(id, _lastReplyId, StringComparison.Ordinal)) return;
            _lastReplyId = id;
            if (_suppressRepliesUntilNextCommand)
            {
                Log.Info("reply poll: ignored late reply from interrupted turn " + id);
                return;
            }
            string text = root.TryGetProperty("text", out var txEl) ? (txEl.GetString() ?? "") : "";
            if (text.Trim().Length == 0) return;
            bool followUp = root.TryGetProperty("followUp", out var fuEl) && fuEl.ValueKind == JsonValueKind.True;
            bool endConversation = root.TryGetProperty("endConversation", out var ecEl) && ecEl.ValueKind == JsonValueKind.True;
            string audioPath = root.TryGetProperty("audioPath", out var apEl) ? (apEl.GetString() ?? "") : "";
            string? spokenText = null;
            if (root.TryGetProperty("speechText", out var spEl) && spEl.ValueKind == JsonValueKind.String)
                spokenText = spEl.GetString() ?? "";
            OnAssistantReply(text, followUp, endConversation, audioPath, spokenText);
        }
        catch (JsonException) { /* file could be mid-write */ }
        catch (IOException) { /* transient */ }
        catch (Exception ex) { Log.Warn("reply poll: " + ex.Message); }
    }

    private void OnAssistantReply(string rawText, bool followUpFlag = false, bool endConversationFlag = false, string audioPath = "", string? spokenText = null)
    {
        var parsed = FollowUp.StripMarker(rawText);
        var text = CleanReply(parsed.Text);
        if (text.Length == 0) return;
        // DSH bridge supplies a TTS-only version with links/code removed. Never fall back to
        // speaking the raw Markdown reply when that field is present.
        var speakText = spokenText == null ? text : spokenText.Trim();
        if (speakText.Length == 0) speakText = "这部分内容已经显示在屏幕上，请查看屏幕。";
        if (_assistantWorking) EndWorkingState();
        bool followUp = (followUpFlag || parsed.Flagged) && !endConversationFlag;
        CancelReplySpeech();          // a new reply always supersedes / stops the previous TTS
        _replyFollowUp = followUp;
        _replyEndConversation = endConversationFlag;
        Log.Info("assistant reply: " + text + (endConversationFlag ? " [END_CONVERSATION]" : (followUp ? " [FOLLOW_UP]" : "")));
        _overlay.ShowReply(text);
        _replySpeaking = true;
        _engine.SetTtsSpeaking(true);
        _resetStatus.Stop();
        _statusItem.Text = "语音助手：" + Shorten(text, 40);
        _tray.Text = Shorten("语音助手：" + text, 60);
        SetIconColor(Color.FromArgb(150, 126, 255));

        if (!_settings.TtsEnabled || _speaker == null)
        {
            FinishReply(false);
            return;
        }
        int epoch = _replyEpoch;
        var cts = new CancellationTokenSource();
        _replyCts = cts;
        var previous = _replyTask ?? Task.CompletedTask;
        _replyTask = SpeakReplyAfterAsync(previous, speakText, epoch, cts, audioPath);
    }

    /// <summary>
    /// Serialize reply audio: wait for the canceled predecessor, then play the newest reply.
    /// CancelReplySpeech() stops WaveOut/Edge-TTS immediately, so two replies never overlap.
    /// </summary>
    private async Task SpeakReplyAfterAsync(Task previous, string text, int epoch, CancellationTokenSource cts, string audioPath = "")
    {
        try { await previous.ConfigureAwait(false); } catch { /* superseded */ }
        bool ok = false;
        Exception? error = null;
        try
        {
            if (cts.IsCancellationRequested) { cts.Dispose(); return; }
            if (!string.IsNullOrWhiteSpace(audioPath) && File.Exists(audioPath))
            {
                Log.Info("tts: playing pre-synthesized audio " + Path.GetFileName(audioPath));
                await _speaker!.PlayAudioFileAsync(audioPath, cts.Token).ConfigureAwait(false);
            }
            else
            {
                await _speaker!.SpeakAsync(text, cts.Token).ConfigureAwait(false);
            }
            ok = true;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            cts.Dispose();
            return;
        }
        catch (Exception ex) { error = ex; }

        Ui(() =>
        {
            if (epoch != _replyEpoch) { cts.Dispose(); return; }
            if (ReferenceEquals(_replyCts, cts)) _replyCts = null;
            if (error != null) Log.Warn("tts speak failed: " + (error.GetBaseException().Message ?? error.ToString()));
            cts.Dispose();
            FinishReply(ok);
        });
    }

    /// <summary>Stop the current reply audio and invalidate its continuation (new reply / barge-in).</summary>
    private void CancelReplySpeech()
    {
        _replyEpoch++;
        var old = _replyCts;
        _replyCts = null;
        if (old != null || _replySpeaking) Log.Info("tts: cancel previous reply (superseded / barge-in)");
        if (old != null) { try { old.Cancel(); } catch { /* already finished */ } }
        if (_replySpeaking)
        {
            _replySpeaking = false;
            _replyFollowUp = false;
            _replyEndConversation = false;
            _followUpPending = false;
            _engine.SetTtsSpeaking(false);
        }
    }

    private void FinishReply(bool spoke)
    {
        if (!_replySpeaking) return;
        int epoch = _replyEpoch;
        Log.Info(spoke ? "assistant reply spoken" : "assistant reply shown (no audio)");
        _replySpeaking = false;
        _engine.SetTtsSpeaking(false);
        UpdateStatusText();
        bool followUp = _replyFollowUp;
        _replyFollowUp = false;
        bool endConversation = _replyEndConversation;
        _replyEndConversation = false;
        // Fast eye mode keeps the mic armed after every reply until the stop phrase (or menu off).
        // In normal mode the model's hidden END_CONVERSATION marker overrides the default
        // always-follow-up setting: reply is still spoken, then auto-listening is not restarted.
        bool shouldFollowUp = _fastEyeActive || (!endConversation && (_settings.FollowUpAlways || followUp));
        _followUpPending = shouldFollowUp;
        Task.Delay(spoke ? 700 : 3500).ContinueWith(_ => Ui(() =>
        {
            if (epoch != _replyEpoch) return;      // superseded by newer reply or barge-in
            if (_replySpeaking) { _followUpPending = false; return; }
            _followUpPending = false;
            if (shouldFollowUp && _engine.BeginFollowUp(_settings.FollowUpWaitMs))
            {
                if (_fastEyeActive) Log.Info("fast-eye: persistent follow-up -> listening (no timeout)");
                Log.Info(shouldFollowUp && _settings.FollowUpAlways
                    ? "auto follow-up -> listening (no wake word)"
                    : "follow-up requested by model -> auto listening");
                return;
            }
            if (shouldFollowUp) Log.Warn("follow-up requested but engine could not start listening");
            else if (endConversation) Log.Info("conversation ended by model marker -> no follow-up listening");
            // The user may have already woken the mic during the short delay: do not hide that.
            if (_engine.State == EngineState.Woken || _engine.State == EngineState.Recognizing) return;
            _overlay.FadeOut();
        }));
    }

    private static string CleanReply(string raw)
    {
        // Defensive display/fallback cleanup for the overlay and Edge-TTS fallback. The bridge's
        // speechText is preferred for audio; this also keeps raw links/code out when it is absent.
        var s = (raw ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        s = Regex.Replace(s, @"```[\s\S]*?(?:```|$)", " ");
        s = Regex.Replace(s, @"`[^`\n]*`", " ");
        s = Regex.Replace(s, @"!\[[^\]\n]*\]\([^)\n]*\)", " ");
        s = Regex.Replace(s, @"\[([^\]\n]+)\]\((?:[^()\n]|\([^()\n]*\))*\)", "$1");
        s = Regex.Replace(s, @"\[([^\]\n]+)\]\([^)\n]*$", "$1", RegexOptions.Multiline);
        s = Regex.Replace(s, @"(?:https?|ftp)://[^\s，。！？；：、（）【】《》〈〉「」『』“”‘’]+", " ", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\bwww\.[^\s，。！？；：、（）【】《》〈〉「」『』“”‘’]+", " ", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<[^>\n]{1,500}>", " ");
        s = Regex.Replace(s, @"\*\*|__|~~|`", "");
        s = Regex.Replace(s, @"^\s{0,3}#{1,6}\s+", "", RegexOptions.Multiline);
        s = Regex.Replace(s, @"^\s{0,3}>\s?", "", RegexOptions.Multiline);
        s = Regex.Replace(s, @"^\s*(?:[-*+•]|\d+[.)])\s+", "", RegexOptions.Multiline);
        s = Regex.Replace(s, @"\*", "");
        s = Regex.Replace(s, @"[ \t]*([，。！？；：、])[ \t]*", "$1");
        s = Regex.Replace(s, @"([，。！？；：、])\1+", "$1");
        s = Regex.Replace(s, @"[，；：、]+([。！？])", "$1");
        s = Regex.Replace(s, @"[（(]\s*[)）]", " ");
        s = Regex.Replace(s, @"\s+", " ");
        return s.Trim();
    }

    private void UpdateStatusText(string? detail = null)
    {
        string s;
        string fastLabel = _fastEyeModeKind == "fast" ? "Fast" : "日常";
        switch (_state)
        {
            case EngineState.Listening:
                s = _fastEyeModeArmed
                    ? $"● {fastLabel}模式待唤醒 — 说「{_settings.WakeWord}」开始连续看屏"
                    : $"● 监听中 — 说「{_settings.WakeWord}」" + (_settings.YieldToOtherMicApps ? "" : "（共享麦克风）");
                break;
            case EngineState.Woken:
                if (_fastEyeActive)
                    s = _engine.FollowUpActive
                        ? $"{fastLabel}模式续听中 — 直接说，说「好的，停止吧」结束"
                        : $"{fastLabel}模式正在聆听…";
                else
                    s = _engine.FollowUpActive
                        ? $"续听中 — 直接说，不用唤醒（{Math.Max(1, _settings.FollowUpWaitMs) / 1000.0:0.#} 秒）"
                        : "正在聆听…";
                break;
            case EngineState.Recognizing: s = "正在识别…"; break;
            case EngineState.Showing:
                s = _assistantWorking
                    ? "语音助手正在工作…"
                    : "已识别" + (string.IsNullOrEmpty(detail) ? "" : "：" + Shorten(detail, 24));
                break;
            case EngineState.Paused: s = "已暂停监听"; break;
            case EngineState.Yielding: s = "让路中 — 别的应用正在用麦克风"; break;
            case EngineState.Error: s = "出错：" + Shorten(detail ?? "", 40); break;
            default: s = "启动中…"; break;
        }
        _statusItem.Text = s;
        _tray.Text = Shorten(s, 60);
        SetIconColor(_state switch
        {
            EngineState.Listening => Color.FromArgb(110, 168, 254),
            EngineState.Woken => Color.FromArgb(92, 214, 160),
            EngineState.Recognizing => Color.FromArgb(92, 214, 160),
            EngineState.Yielding => Color.FromArgb(245, 180, 84),
            EngineState.Paused => Color.FromArgb(140, 144, 156),
            EngineState.Error => Color.FromArgb(240, 96, 96),
            _ => Color.FromArgb(110, 168, 254)
        });
        _pauseItem.Text = _engine.UserPaused ? "继续监听" : "暂停监听";
    }

    private void SetIconColor(Color c)
    {
        var old = _icon;
        _icon = BuildIcon(c);
        _tray.Icon = _icon;
        try { old?.Dispose(); } catch { }
    }

    private void TogglePause()
    {
        _engine.SetUserPaused(!_engine.UserPaused);
        if (_engine.UserPaused) StopFastEyeMode("paused");
        _pauseItem.Text = _engine.UserPaused ? "继续监听" : "暂停监听";
    }

    // ---- Fast eye modes: armed in tray, start on first wake, stay until stop phrase ----
    private static string FastEyeModeStatePath => Path.Combine(AppPaths.DataDir, "voice-bridge", "fast-eye-mode.json");

    private void WriteFastEyeModeState()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FastEyeModeStatePath)!);
            if (_fastEyeActive)
                File.WriteAllText(FastEyeModeStatePath,
                    JsonSerializer.Serialize(new { mode = _fastEyeModeKind, active = true, at = DateTime.UtcNow.ToString("o") }),
                    new UTF8Encoding(false));
            else if (File.Exists(FastEyeModeStatePath)) File.Delete(FastEyeModeStatePath);
        }
        catch (Exception ex) { Log.Warn("fast-eye state write failed: " + ex.Message); }
    }

    private void OnFastEyeMenuClick()
    {
        if (_fastEyeItem.Checked) ArmFastEyeMode("daily");
        else if (_fastEyeModeKind == "daily") StopFastEyeMode("daily menu unchecked");
    }

    private void OnFastModeMenuClick()
    {
        if (_fastModeItem.Checked) ArmFastEyeMode("fast");
        else if (_fastEyeModeKind == "fast") StopFastEyeMode("Fast menu unchecked");
    }

    private void ArmFastEyeMode(string kind)
    {
        if (_fastEyeActive || _fastEyeModeArmed) StopFastEyeMode("switch mode");
        _fastEyeModeKind = kind;
        _fastEyeModeArmed = true;
        _fastEyeItem.Checked = kind == "daily";
        _fastModeItem.Checked = kind == "fast";
        string label = kind == "fast" ? "Fast" : "日常";
        Log.Info($"fast-eye mode: {kind} ARMED — next wake starts continuous 10Hz screen + continuous voice");
        _overlay.ShowNotice(kind == "fast"
            ? "Fast 模式已开：唤醒后全程 FastEye，直接鼠标/窗口快操作；说「好的，停止吧」结束。"
            : "日常模式已开：唤醒后持续看屏、连续听；复杂任务仍交给 DSH；说「好的，停止吧」结束。");
        UpdateStatusText();
    }

    private void EnsureFastEyeActiveFromWake()
    {
        if (!_fastEyeModeArmed || _fastEyeActive) return;
        _fastEyeActive = true;
        _engine.SetFastEyeMode(true);
        StartFastEyeWatcher();
        WriteFastEyeModeState();
        Log.Info($"fast-eye mode: {(_fastEyeModeKind == "fast" ? "fast" : "daily")} ACTIVE after wake — 10Hz primary-screen watcher + continuous voice until stop phrase");
    }

    private void StartFastEyeWatcher()
    {
        StopFastEyeWatcher();
        string exe = Path.Combine(AppPaths.Root, "dist", "FastEyeCapture", "FastEyeCapture.exe");
        if (!File.Exists(exe))
            exe = Path.Combine(AppPaths.Root, "src", "FastEyeCapture", "bin", "Release", "net8.0-windows", "FastEyeCapture.exe");
        if (!File.Exists(exe))
        {
            Log.Warn("fast-eye: FastEyeCapture.exe missing; bridge will use one-shot capture fallback");
            return;
        }
        try
        {
            var dir = Path.Combine(AppPaths.DataDir, "voice-bridge", "fast-eye");
            Directory.CreateDirectory(dir);
            _fastEyeLivePath = Path.Combine(dir, "live.jpg");
            _fastEyeMetaPath = _fastEyeLivePath + ".meta";
            try { File.Delete(_fastEyeLivePath); File.Delete(_fastEyeMetaPath); } catch { }
            var psi = new System.Diagnostics.ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
            };
            psi.ArgumentList.Add("--out"); psi.ArgumentList.Add(_fastEyeLivePath);
            psi.ArgumentList.Add("--interval"); psi.ArgumentList.Add("100");
            psi.ArgumentList.Add("--duration"); psi.ArgumentList.Add("3600000");
            // 21:31 实测：同一可见 Notepad「文件」，1280×720 主屏快眼点成功(25.1% diff)；
            // 1920×1060 并屏图模型返回 wait。快眼默认只用主屏1280×720；多屏交给 DSH CUA。
            psi.ArgumentList.Add("--width"); psi.ArgumentList.Add("1280");
            psi.ArgumentList.Add("--height"); psi.ArgumentList.Add("720");
            _fastEyeCapture = System.Diagnostics.Process.Start(psi);
            Log.Info("fast-eye: 10Hz watcher started pid=" + (_fastEyeCapture?.Id.ToString() ?? "?") + " out=" + _fastEyeLivePath);
        }
        catch (Exception ex)
        {
            Log.Warn("fast-eye watcher start failed: " + ex.Message);
        }
    }

    private void StopFastEyeWatcher()
    {
        var p = _fastEyeCapture;
        _fastEyeCapture = null;
        if (p != null)
        {
            try
            {
                if (!p.HasExited) { p.Kill(true); p.WaitForExit(1200); Log.Info("fast-eye: watcher stopped pid=" + p.Id); }
            }
            catch { }
            try { p.Dispose(); } catch { }
        }
        var live = _fastEyeLivePath;
        var meta = _fastEyeMetaPath;
        _fastEyeLivePath = "";
        _fastEyeMetaPath = "";
        if (!string.IsNullOrEmpty(live)) { try { File.Delete(live); } catch { } }
        if (!string.IsNullOrEmpty(meta)) { try { File.Delete(meta); } catch { } }
    }

    private void StopFastEyeMode(string reason)
    {
        bool was = _fastEyeActive || _fastEyeModeArmed;
        if (!was) return;
        string previousKind = _fastEyeModeKind;
        _fastEyeModeArmed = false;
        _fastEyeActive = false;
        _fastEyeModeKind = "";
        try { _engine.SetFastEyeMode(false); } catch { }
        StopFastEyeWatcher();
        try { _fastEyeItem.Checked = false; _fastModeItem.Checked = false; } catch { }
        WriteFastEyeModeState();
        Log.Info("fast-eye mode: OFF (" + reason + ", was=" + previousKind + ")");
        UpdateStatusText();
    }

    private void SetAutostart(bool on)
    {
        try { Autostart.Set(on); Log.Info("autostart -> " + on); }
        catch (Exception ex) { Log.Warn("autostart failed: " + ex.Message); }
        _autostartItem.Checked = Autostart.IsEnabled();
    }

    private static void OpenFolder(string dir)
    {
        try { Directory.CreateDirectory(dir); System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true }); } catch { }
    }

    private void ExitApp()
    {
        Log.Info("exit requested");
        try { StopFastEyeMode("exit"); } catch { }
        try { SpeakerMute.RestoreAfterListening(); } catch { }
        try { _tray.Visible = false; _tray.Dispose(); } catch { }
        try { _engine.Dispose(); } catch { }
        try { _overlay.Dispose(); } catch { }
        ExitThread();
    }

    private static string Shorten(string s, int n) => string.IsNullOrEmpty(s) ? "" : (s.Length <= n ? s : s.Substring(0, n) + "…");

    // ---- tray icon drawn on the fly ----
    private static System.Drawing.Icon BuildIcon(Color accent)
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        using (var b = new SolidBrush(accent)) g.FillEllipse(b, 1, 1, 30, 30);
        using (var wb = new SolidBrush(Color.White))
        {
            g.FillEllipse(wb, 13, 6, 6, 11);
            using var pen = new Pen(Color.White, 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawArc(pen, 9, 10, 14, 12, 0, 180);
            g.DrawLine(pen, 16, 23, 16, 27);
            g.DrawLine(pen, 11, 27, 21, 27);
        }
        var h = bmp.GetHicon();
        return (System.Drawing.Icon)System.Drawing.Icon.FromHandle(h).Clone();
    }

    private sealed class CommandRecord
    {
        public string ts { get; set; } = "";
        public string text { get; set; } = "";
        public long tFinal { get; set; }
        public long speechEndAt { get; set; }
        public long utteranceDoneAt { get; set; }
    }
}

internal static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "VoiceWake";

    public static bool IsEnabled()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(ValueName) != null;
        }
        catch { return false; }
    }

    public static void Set(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on)
        {
            // At logon start the full launcher, not VoiceWake alone: the voice bridge runs inside
            // DSH Desktop. Starting only VoiceWake made voice commands time out after every reboot
            // until the user manually opened DSH. The launcher also waits for the bridge to report
            // ready before starting VoiceWake.
            var launcher = Path.Combine(AppPaths.Root, "scripts", "start-voice-assistant.ps1");
            if (File.Exists(launcher))
            {
                var ps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
                k.SetValue(ValueName, $"\"{ps}\" -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{launcher}\"");
            }
            else
            {
                var exe = Environment.ProcessPath ?? "";
                k.SetValue(ValueName, $"\"{exe}\" --autostart");
            }
        }
        else
        {
            k.DeleteValue(ValueName, false);
        }
    }
}
