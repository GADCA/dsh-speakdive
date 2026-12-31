using System.Drawing.Drawing2D;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace VoiceWake;

internal sealed partial class TrayContext : ApplicationContext
{
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly VoiceEngine _engine;
    private readonly BridgeClient _bridge = new(AppPaths.DataDir);
    private readonly OverlayForm _overlay;
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _menu = new();
    private readonly Control _ui = new();
    private readonly ToolStripMenuItem _pauseItem = new("暂停监听");
    private readonly ToolStripMenuItem _autostartItem = new("开机自启") { CheckOnClick = true };
    private readonly ToolStripMenuItem _statusItem = new("正在启动") { Enabled = false };
    private readonly ToolStripMenuItem _continuousItem = new("连续对话") { CheckOnClick = true };
    private readonly ToolStripMenuItem _readItem = new("查看最近回复") { Enabled = false };
    private readonly ToolStripMenuItem _stopItem = new("停止当前任务");
    private readonly ToolStripMenuItem _hostItem = new("正在检查连接") { Enabled = false };
    private readonly System.Windows.Forms.Timer _poll = new() { Interval = 100 };
    private string _lastReply = "";
    private string _lastSummary = "";
    private string? _pinnedReply;
    private bool _replySpeaking, _replyFollowUp, _replyEndConversation, _followUpPending, _exiting;
    private CancellationTokenSource? _replyCts;
    private Task? _replyTask;
    private int _replyEpoch, _listenMuteEpoch;
    private EngineState _state = EngineState.Starting;
    private Icon? _icon;
    private Color _iconColor;
    private bool _assistantWorking;
    private bool _continuous;
    private int _previewId;
    private long _previewStart;
    private bool _previewing;
    private Form? _reader;
    private SettingsForm? _preferences;
    private long _lastProgress;
    private bool _pollWarned;

    public TrayContext(string[] args)
    {
        _settings.Validate();
        _ = _ui.Handle;
        _engine = new VoiceEngine(_settings);
        _overlay = new OverlayForm(_settings)
        {
            LevelSource = () => _previewing ? CapsulePreview.SampleLevel((Environment.TickCount64 - _previewStart) / 1000f)
                                             : _engine.InputLevel
        };
        _overlay.StopRequested += StopInteraction;
        _overlay.ReadRequested += () => { if (_previewing) StopInteraction(); else ShowLastReply(); };

        _pauseItem.Click += (_, _) =>
        {
            if (!_engine.UserPaused) StopInteraction();
            _engine.SetUserPaused(!_engine.UserPaused);
        };
        _continuousItem.ToolTipText = "下一次唤醒后直接接着说，不自动截屏。说「停止吧」或点击停止退出。";
        _continuousItem.Click += (_, _) =>
        {
            if (_continuousItem.Checked && !_overlay.HasAction)
                _overlay.ShowNotice("下次唤醒后连续对话", "说「停止吧」结束 · 仅按需看屏");
            else if (_continuous) StopInteraction();
            UpdateStatusText();
        };
        _autostartItem.Checked = Autostart.IsEnabled();
        _autostartItem.Click += (_, _) => SetAutostart(_autostartItem.Checked);
        _readItem.Click += (_, _) => ShowLastReply();
        _stopItem.Click += (_, _) => StopInteraction();
        _menu.Font = new Font("Microsoft YaHei UI", 9.5f);
        _menu.Items.Add(_statusItem);
        _menu.Items.Add(_hostItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("开始说话", null, (_, _) => ListenNow());
        _menu.Items.Add(_stopItem);
        _menu.Items.Add(_pauseItem);
        _menu.Items.Add(_continuousItem);
        _menu.Items.Add(_readItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("设置…", null, (_, _) => ShowPreferences());
        _menu.Items.Add(_updatesItem);
        _menu.Items.Add("预览悬浮窗", null, (_, _) => Preview());
        _menu.Items.Add(_autostartItem);
        var more = new ToolStripMenuItem("更多");
        var share = new ToolStripMenuItem("共享麦克风") { CheckOnClick = true, Checked = !_settings.YieldToOtherMicApps };
        share.Click += (_, _) => _engine.SetYieldToOtherMicApps(!share.Checked);
        more.DropDownItems.Add(share);
        more.DropDownItems.Add("数据目录", null, (_, _) => OpenFolder(AppPaths.DataDir));
        more.DropDownItems.Add("查看日志", null, (_, _) => OpenFolder(AppPaths.LogDir));
        _menu.Items.Add(more);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("退出", null, (_, _) => ExitApp());
        _menu.Opening += (_, _) =>
        {
            _stopItem.Enabled = _overlay.HasAction || _assistantWorking || _continuous || _replySpeaking;
            _hostItem.Text = _bridge.IsOnline(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
                ? "语音桥已连接" : "语音桥未就绪 · 请检查 DSH 插件";
        };
        _iconColor = Color.FromArgb(47, 125, 236);
        _icon = BuildIcon(_iconColor);
        _tray = new NotifyIcon { Icon = _icon, Text = "dsh-speakdive", Visible = true, ContextMenuStrip = _menu };
        _tray.DoubleClick += (_, _) => ListenNow();
        _poll.Tick += (_, _) => PollBridge();
        _poll.Start();

        _engine.StateChanged += (st, detail) => InputUi(() => OnStateChanged(st, detail));
        _engine.PartialText += text => InputUi(() => _overlay.ShowPartial(text));
        _engine.FinalText += text => InputUi(() => OnFinalText(text));
        _engine.Notice += text => InputUi(() => _overlay.ShowNotice(text));
        _engine.FastEyeStopped += () => InputUi(EndContinuous);
        if (args.Contains("--paused")) _engine.SetUserPaused(true);
        _engine.Start();
        InitializeUpdates(args);
        if (!string.IsNullOrWhiteSpace(Program.SimulateText))
            Task.Delay(1800).ContinueWith(_ => Ui(() => OnFinalText(Program.SimulateText!)));
    }

    private void Ui(Action action)
    {
        try
        {
            if (!_exiting && _ui.IsHandleCreated) _ui.BeginInvoke(new Action(() => { if (!_exiting) action(); }));
        }
        catch (InvalidOperationException) when (_exiting) { }
    }

    private void InputUi(Action action)
    {
        long generation = _engine.ListeningGeneration;
        Ui(() => { if (generation == _engine.ListeningGeneration) action(); });
    }

    private void ListenNow()
    {
        if (_engine.UserPaused) { _overlay.ShowNotice("监听已暂停", "请先从托盘恢复监听"); return; }
        if (!_engine.BeginManualListening() && !_overlay.HasAction) _overlay.ShowNotice("麦克风暂不可用", "请检查输入设备");
    }

    private void EndContinuous()
    {
        _continuous = _continuousItem.Checked = _overlay.Continuous = false;
        _engine.SetFastEyeMode(false);
    }

    private void OnStateChanged(EngineState st, string detail)
    {
        bool waitingForRequest = _state == EngineState.Recognizing;
        _state = st;
        bool chime = false;
        switch (st)
        {
            case EngineState.Woken:
                _previewing = false;
                ++_previewId;
                if (_continuousItem.Checked && !_continuous)
                {
                    _continuous = _overlay.Continuous = true;
                    _engine.SetFastEyeMode(true);
                }
                if (_engine.FollowUpActive)
                {
                    _overlay.ShowFollowUp(_pinnedReply);
                    _pinnedReply = null;
                }
                else
                {
                    bool interrupt = _assistantWorking || _replySpeaking;
                    if (interrupt || _followUpPending) Interrupt();
                    if (!interrupt && !waitingForRequest && _settings.PlayCueSound)
                    {
                        try { WakeChime.Play(Path.Combine(AppPaths.DataDir, "wake-chime.wav")); chime = true; }
                        catch (Exception e) { Log.Warn("cue chime failed: " + e.Message); }
                    }
                    _overlay.ShowListening(_settings.WakeWord);
                }
                break;
            case EngineState.Recognizing:
                _overlay.ShowThinking();
                break;
            case EngineState.Error:
                if (!_assistantWorking && !_replySpeaking) _overlay.ShowNotice("麦克风暂不可用", "请检查设备连接或麦克风权限");
                break;
            case EngineState.Listening:
            case EngineState.Paused:
            case EngineState.Yielding:
            case EngineState.Starting:
                if (!_replySpeaking && !_assistantWorking && !_followUpPending && !_previewing) _overlay.FadeOut();
                break;
        }
        ApplyListeningMute(st, chime);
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


    private bool Interrupt()
    {
        bool requested = _bridge.Cancel();
        EndWorkingState();
        CancelReplySpeech();
        _followUpPending = false;
        _pinnedReply = null;
        return requested;
    }

    private void StopInteraction()
    {
        ++_previewId;
        if (_previewing) { _previewing = false; _overlay.FadeOut(); return; }
        bool working = _assistantWorking;
        bool sent = Interrupt();
        EndContinuous();
        _engine.CancelListening();
        ++_listenMuteEpoch;
        SpeakerMute.RestoreAfterListening();
        _overlay.FadeOut();
        if (working) Ui(() => _overlay.ShowNotice(sent ? "已请求停止" : "未能通知语音桥",
            sent ? "不会继续播报这一轮" : "请检查 DSH 中的任务", 2200));
        UpdateStatusText();
    }

    private void OnFinalText(string text)
    {
        _previewing = false;
        ++_previewId;
        ApplyListeningMute(EngineState.Showing, false);
        Interrupt();
        if (_settings.CopyTranscript)
        {
            try { Clipboard.SetText(text); } catch (Exception) { Log.Warn("clipboard unavailable"); }
        }
        try
        {
            // Never hand a command to a legacy bridge that cannot acknowledge scoped cancellation.
            _bridge.Submit(text, _settings.TtsEnabled, _engine.LastSpeechEndUtcMs, _engine.LastUtteranceFinishedUtcMs);
        }
        catch (InvalidOperationException)
        {
            _overlay.ShowNotice("语音桥未连接", "请启动 DSH 或重载新版语音桥");
            return;
        }
        catch (Exception e)
        {
            Log.Warn($"submission failed: {e.GetType().Name}");
            _overlay.ShowNotice("指令未发出", "请检查数据目录的写入权限");
            return;
        }
        _lastProgress = Environment.TickCount64;
        _poll.Interval = 100;
        _assistantWorking = true;
        _engine.SetAssistantWorking(true);
        _overlay.ShowFinal(text);
        UpdateStatusText();
    }

    private void EndWorkingState()
    {
        if (!_assistantWorking) return;
        _assistantWorking = false;
        _engine.SetAssistantWorking(false);
        UpdateStatusText();
    }

    private void PollBridge()
    {
        try
        {
            int interval = _assistantWorking ? 100 : 700;
            if (_poll.Interval != interval) _poll.Interval = interval;
            var ev = _bridge.Poll(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                !_engine.UserPaused && !_previewing && !_replySpeaking && _engine.State is EngineState.Listening or EngineState.Showing);
            _pollWarned = false;
            if (ev == null) return;
            if (ev.id != null)
            {
                // KWS may have detected a barge-in before the UI's queued Woken notification.
                if (_engine.State is EngineState.Woken or EngineState.Recognizing or EngineState.Paused)
                {
                    EndWorkingState();
                    return;
                }
                OnAssistantReply(ev.text ?? "", ev.followUp, ev.endConversation, ev.audioPath ?? "", ev.speechText, ev.resultUnconfirmed);
                return;
            }
            if (ev.state == "error")
            {
                EndWorkingState();
                _overlay.ShowNotice(Shorten(ev.error ?? "这次没有完成", 60), "点击托盘查看连接状态");
                return;
            }
            if (ev.state != "working" || Environment.TickCount64 - _lastProgress < 380) return;
            string stage = ev.stage ?? "正在处理";
            string action = ev.action ?? "";
            _overlay.ShowWorking(ev.step, stage, action);
        }
        catch (Exception ex)
        {
            if (!_pollWarned) Log.Warn("bridge poll: " + ex.GetType().Name);
            _pollWarned = true;
        }
    }

    private void OnAssistantReply(string rawText, bool followUpFlag, bool endConversationFlag, string audioPath, string? spokenText, bool unconfirmed)
    {
        EndWorkingState();
        var parsed = FollowUp.StripMarker(rawText);
        string text = DisplayReply(parsed.Text, unconfirmed);
        string speakText = spokenText == null ? text : spokenText.Trim();
        if (speakText.Length == 0) speakText = "点击胶囊可以查看完整内容。";
        CancelReplySpeech();
        if (!_engine.SetTtsSpeaking(true)) return;
        _replyFollowUp = (followUpFlag || parsed.Flagged) && !endConversationFlag;
        _replyEndConversation = endConversationFlag;
        _lastReply = string.IsNullOrWhiteSpace(parsed.Text) ? text : parsed.Text;
        _lastSummary = text;
        _readItem.Enabled = true;
        _overlay.ShowReply(text, _settings.TtsEnabled);
        _replySpeaking = true;
        UpdateStatusText();

        if (!_settings.TtsEnabled)
        {
            FinishReply(false);
            return;
        }
        var cts = new CancellationTokenSource();
        _replyCts = cts;
        var previous = _replyTask ?? Task.CompletedTask;
        _replyTask = SpeakReplyAfterAsync(previous, speakText, _replyEpoch, cts, audioPath);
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
            var speaker = new ReplySpeaker(_settings.TtsVoice, _settings.TtsRate,
                Path.Combine(AppPaths.Root, "scripts", "edge_tts_helper.py"), Path.Combine(_bridge.Folder, "tts-cache"), _settings.TtsPython);
            if (!string.IsNullOrWhiteSpace(audioPath) && File.Exists(audioPath))
            {
                Log.Info("tts: playing pre-synthesized audio " + Path.GetFileName(audioPath));
                await speaker.PlayAudioFileAsync(audioPath, cts.Token).ConfigureAwait(false);
            }
            else
            {
                await speaker.SpeakAsync(text, cts.Token).ConfigureAwait(false);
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
        // Continuous mode remains armed until the stop phrase or explicit cancellation.
        // In normal mode the model's hidden END_CONVERSATION marker overrides the default
        // always-follow-up setting: reply is still spoken, then auto-listening is not restarted.
        bool shouldFollowUp = _continuous || (!endConversation && (_settings.FollowUpAlways || followUp));
        _followUpPending = shouldFollowUp;
        if (!spoke) _overlay.ShowReply(_lastSummary, false);
        Task.Delay(shouldFollowUp ? (spoke ? 190 : 40) : (spoke ? 750 : 3500)).ContinueWith(_ => Ui(() =>
        {
            if (epoch != _replyEpoch) return;      // superseded by newer reply or barge-in
            if (_replySpeaking) { _followUpPending = false; return; }
            _followUpPending = false;
            if (_assistantWorking) return;
            if (shouldFollowUp && _engine.BeginFollowUp(_settings.FollowUpWaitMs))
            {
                if (!spoke) _pinnedReply = _lastSummary;
                if (_continuous) Log.Info("continuous follow-up started");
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

    internal static string DisplayReply(string raw, bool unconfirmed = false)
    {
        if (unconfirmed) return "最后一步有报错，结果待核实";
        var text = CleanReply(raw);
        if (text.Length > 0) return text;
        return string.IsNullOrWhiteSpace(raw) ? "没有可显示的回复" : "点击查看完整内容";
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
        string s = _state switch
        {
            EngineState.Paused => "已暂停监听",
            EngineState.Error => "麦克风或模型不可用",
            EngineState.Yielding => "等待麦克风空闲",
            EngineState.Woken => _continuous ? "连续对话中" : "正在听",
            EngineState.Recognizing => "正在识别语音",
            _ when _assistantWorking => "正在执行任务",
            _ when _replySpeaking => "正在播报",
            EngineState.Starting => "正在启动",
            _ => $"说「{_settings.WakeWord}」唤醒",
        };
        _statusItem.Text = s;
        _tray.Text = Shorten("dsh-speakdive · " + s, 60);
        _pauseItem.Text = _engine.UserPaused ? "恢复监听" : "暂停监听";
        var color = _state switch
        {
            EngineState.Paused or EngineState.Yielding => Color.SlateGray,
            EngineState.Woken or EngineState.Recognizing => Color.FromArgb(1, 152, 170),
            EngineState.Error => Color.FromArgb(216, 75, 70),
            _ => Color.FromArgb(47, 125, 236)
        };
        if (_iconColor == color) return;
        _iconColor = color;
        var old = _icon;
        _tray.Icon = _icon = BuildIcon(color);
        old?.Dispose();
    }

    private void ShowPreferences()
    {
        if (_preferences != null) { _preferences.Activate(); return; }
        using var form = new SettingsForm(_settings);
        _preferences = form;
        try
        {
            if (form.ShowDialog() != DialogResult.OK || _exiting) return;
            if (!_settings.TtsEnabled && _replySpeaking) StopInteraction();
            ApplyListeningMute(_state, false);
            if (!_overlay.HasAction)
                _overlay.ShowNotice("已保存设置", form.RestartRequired ? "重启助手后应用唤醒灵敏度" : "新的偏好已生效", 2100);
        }
        finally { _preferences = null; }
    }

    private void ShowLastReply()
    {
        if (_lastReply.Length == 0) return;
        _reader?.Close();
        var reader = new Form
        {
            Text = "最近回复 · dsh-speakdive", StartPosition = FormStartPosition.CenterScreen,
            ClientSize = new Size(540, 320), MinimumSize = new Size(350, 210), BackColor = Color.White,
            Padding = new Padding(24), ShowIcon = false, AutoScaleMode = AutoScaleMode.Dpi
        };
        var message = new TextBox
        {
            Text = _lastReply.ReplaceLineEndings(), ReadOnly = true, Multiline = true, Dock = DockStyle.Fill,
            Font = new Font("Microsoft YaHei UI", 11f), BackColor = Color.White, ForeColor = Color.FromArgb(22, 45, 78),
            ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, AccessibleName = "完整回复"
        };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 8, 0, 0) };
        var copy = new Button { Text = "复制全文", Width = 100, Height = 32, FlatStyle = FlatStyle.System };
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(message.Text); copy.Text = "已复制"; }
            catch (Exception) { copy.Text = "请重试"; }
        };
        buttons.Controls.Add(copy);
        reader.Controls.Add(message);
        reader.Controls.Add(buttons);
        reader.FormClosed += (_, _) => _reader = null;
        _reader = reader;
        reader.Show();
        message.Select(0, 0);
    }

    private async void Preview()
    {
        if (_assistantWorking || _replySpeaking || _followUpPending || _engine.State is EngineState.Woken or EngineState.Recognizing) return;
        int id = ++_previewId;
        _previewStart = Environment.TickCount64;
        _previewing = true;
        _overlay.ShowListening("");
        _overlay.ShowPartial("帮我打开浏览器，查一下天气");
        await Task.Delay(2300);
        if (_exiting || id != _previewId) return;
        _overlay.ShowWorking(2, "正在查资料", "正在查看天气预报");
        await Task.Delay(2300);
        if (_exiting || id != _previewId) return;
        _overlay.ShowPreviewReply();
        await Task.Delay(2300);
        if (_exiting || id != _previewId) return;
        _overlay.ShowNotice("预览结束", "没有执行任何指令", 1500);
        _previewing = false;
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
        _exiting = true;
        ShutdownUpdates();
        _poll.Dispose();
        Interrupt();
        _preferences?.Close();
        _reader?.Close();
        _engine.Dispose();
        SpeakerMute.RestoreAfterListening();
        _tray.Visible = false;
        _tray.Dispose();
        _menu.Dispose();
        _icon?.Dispose();
        _overlay.Dispose();
        _ui.Dispose();
        ExitThread();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);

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
        try { return (Icon)Icon.FromHandle(h).Clone(); }
        finally { DestroyIcon(h); }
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
            // DSH Desktop. Use the wscript wrapper so no console window appears, and the PowerShell
            // launcher requests minimized startup without closing any windows.
            var launcher = Path.Combine(AppPaths.Root, "scripts", "start-voice-assistant.vbs");
            if (File.Exists(launcher))
            {
                var wscript = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "wscript.exe");
                k.SetValue(ValueName, $"\"{wscript}\" //B //NoLogo \"{launcher}\"");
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
