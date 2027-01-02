using System.Drawing.Drawing2D;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace VoiceWake;

internal sealed partial class TrayContext : ApplicationContext
{
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly float _startupThreshold;
    private readonly VoiceEngine _engine;
    private readonly BridgeClient _bridge = new(AppPaths.DataDir);
    private readonly OverlayForm _overlay;
    private readonly NotifyIcon _tray;
    private readonly TrayMenu _menu;
    private readonly Control _ui = new();
    private ToolStripMenuItem _autostartItem => _menu.Autostart;
    private ToolStripMenuItem _continuousItem => _menu.Continuous;
    private readonly System.Windows.Forms.Timer _poll = new() { Interval = 100 };
    private readonly BridgeNotifications? _bridgeNotifications;
    private bool _pollingBridge;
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
    private ReplyForm? _reader;
    private SettingsForm? _preferences;
    private long _lastProgress;
    private bool _pollWarned;

    public TrayContext(string[] args)
    {
        _settings.Validate();
        _startupThreshold = _settings.Kws.Threshold;
        _ = _ui.Handle;
        _engine = new VoiceEngine(_settings);
        _menu = new TrayMenu(_updatesItem, _updates.CurrentVersion);
        _overlay = new OverlayForm(_settings)
        {
            LevelSource = () => _previewing ? CapsulePreview.SampleLevel((Environment.TickCount64 - _previewStart) / 1000f)
                                             : _engine.InputLevel
        };
        _overlay.StopRequested += StopInteraction;
        _overlay.TalkRequested += ListenNow;
        _overlay.TaskRequested += ShowTasks;
        _menu.Tasks.Click += (_, _) => ShowTasks();
        _menu.Duplex.Click += (_, _) =>
        {
            if (_desk.Active) EndChat();
            else StartChat();
        };
        _overlay.ReadRequested += () => { if (_previewing) StopInteraction(); else ShowLastReply(); };

        _menu.Pause.Click += (_, _) =>
        {
            if (!_engine.UserPaused) EndChat(announce: false);
            _engine.SetUserPaused(!_engine.UserPaused);
        };
        _continuousItem.ToolTipText = "下一次唤醒后直接接着说，不自动截屏。说「停止吧」或点击停止退出。";
        _continuousItem.Click += (_, _) =>
        {
            if (_continuousItem.Checked && _desk.Active) EndChat(announce: false);
            if (_continuousItem.Checked && !_overlay.HasAction)
                _overlay.ShowNotice("下次唤醒后连续对话", "说「停止吧」结束 · 仅按需看屏");
            else if (_continuous) StopInteraction();
            UpdateStatusText();
        };
        _autostartItem.Checked = Autostart.IsEnabled();
        _autostartItem.Click += (_, _) => SetAutostart(_autostartItem.Checked);
        _menu.Read.Click += (_, _) => ShowLastReply();
        _menu.Stop.Click += (_, _) => { if (_assistantWorking) CancelBackground(); else if (_desk.Searching && !_replySpeaking) StopLookups(); else StopInteraction(); };
        _menu.Start.Click += (_, _) => ListenNow();
        _menu.Preferences.Click += (_, _) => ShowPreferences();
        _menu.Memories.Click += (_, _) => ShowMemory();
        _menu.Library.Click += (_, _) => OpenLibrary();
        _menu.Today.Click += (_, _) => OpenLibrary(query: ClipAgenda.TodayView);
        _menu.Meeting.Click += (_, _) => OpenLibrary(LibraryCommand.Meeting);
        _menu.Early.Click += (_, _) => SetEarlyMeetings(_menu.Early.Checked);
        _menu.Preview.Click += (_, _) => Preview();
        _menu.Share.Checked = !_settings.YieldToOtherMicApps;
        _menu.Share.Click += (_, _) => _engine.SetYieldToOtherMicApps(!_menu.Share.Checked);
        _menu.DataFolder.Click += (_, _) => OpenFolder(AppPaths.DataDir);
        _menu.Logs.Click += (_, _) => OpenFolder(AppPaths.LogDir);
        _menu.Quit.Click += (_, _) => ExitApp();
        _menu.Opening += (_, _) =>
        {
            _menu.Early.Checked = Library.EarlyMeetings;
            _menu.Start.Enabled = _menu.Duplex.Enabled = _menu.Pause.Enabled = _menu.Preview.Enabled =
                _menu.Share.Enabled = _menu.Continuous.Enabled = _meetingPad == null;
            _menu.Stop.Available = _meetingPad == null && (_overlay.HasAction || _assistantWorking || _desk.Searching || _continuous || _replySpeaking);
            _menu.Stop.Text = _assistantWorking ? "停止当前操作" : _replySpeaking ? "停止播报" : _desk.Searching ? "停止查询" : "停止本轮";
            _menu.Duplex.Checked = _desk.Active;
            _menu.Duplex.Text = _desk.Active ? "结束边聊边办" : "边聊边办";
            _menu.Tasks.Text = "最近活动";
            _menu.SetConnection(_bridge.Status(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        };
        _iconColor = Color.FromArgb(47, 125, 236);
        _icon = BuildIcon(_iconColor);
        _tray = new NotifyIcon { Icon = _icon, Text = "dsh-speakdive", Visible = true, ContextMenuStrip = _menu };
        _tray.DoubleClick += (_, _) => ListenNow();
        _bridgeNotifications = new BridgeNotifications(_bridge.Folder, Ui, PollBridge);
        _poll.Tick += (_, _) =>
        {
            _bridgeNotifications.Maintain(Environment.TickCount64);
            PollBridge();
        };
        _poll.Start();

        _engine.StateChanged += (st, detail) => InputUi(() => OnStateChanged(st, detail));
        _engine.PartialText += text => InputUi(() => _overlay.ShowPartial(text));
        _engine.ListeningHint += text => InputUi(() => _overlay.ShowListeningHint(text));
        _engine.DraftReady += (text, reason) => InputUi(() => ShowInputDraft(text, reason));
        _engine.FinalText += text =>
        {
            bool handsFree = _engine.LastInputHandsFree;
            InputUi(() => OnFinalText(text, handsFree));
        };
        _engine.Notice += text => InputUi(() =>
        {
            _overlay.ShowNotice(text);
            if (_desk.Active || _sideTurn) _replyHold = Environment.TickCount64 + 1800;
        });
        _engine.FastEyeStopped += () => InputUi(() => { CloseNote(); EndContinuous(); });
        if (args.Contains("--paused")) _engine.SetUserPaused(true);
        _engine.Start();
        InitializeUpdates(args);
        StartReminders();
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
        Ui(() => { if (_meetingPad == null && generation == _engine.ListeningGeneration) action(); });
    }

    private void ListenNow()
    {
        if (_meetingPad != null) { _meetingPad.Activate(); return; }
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
                if (waitingForRequest && detail == "继续收音")
                {
                    _overlay.ShowListening(_settings.WakeWord);
                    break;
                }
                CaptureContinuation();
                _spokenFocus = _settings.WindowActionsEnabled && !_overlay.Offscreen ? DesktopWindows.Foreground : null;
                _previewing = false;
                ++_previewId;
                _sideTurn = _desk.Active || _assistantWorking || _desk.Proposal != null || _dialogue.Active != null
                    || _desk.Completion != null || _sideTurn && (_replySpeaking || _replyHold > Environment.TickCount64);
                if (!_desk.Active && !_continuousItem.Checked && _settings.DuplexOnWake && !_engine.FollowUpActive)
                    StartChat(fromWake: true);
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
                    // A short sound can be rejected as echo or empty input after ASR. Stop
                    // speech immediately but retire outstanding text only for a real utterance.
                    if (_desk.Active)
                    {
                        CancelReplySpeech();
                        _replyHold = 0;
                    }
                    else InterruptVoice();
                    _lastActivity = Environment.TickCount64;
                    if (!interrupt && !_desk.Active && !waitingForRequest && _settings.PlayCueSound)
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
                CloseNote();
                if (_desk.Active) EndChat(announce: false);
                if (!_replySpeaking) _overlay.ShowNotice("麦克风暂不可用", "请检查设备连接或麦克风权限");
                break;
            case EngineState.Listening:
            case EngineState.Paused:
            case EngineState.Yielding:
            case EngineState.Starting:
                if (st == EngineState.Listening && !_replySpeaking && _replyHold > Environment.TickCount64)
                    _overlay.ContinueReading();
                if (st is EngineState.Paused or EngineState.Yielding) CloseNote();
                if ((st is EngineState.Paused or EngineState.Yielding) && _desk.Active) EndChat(announce: false);
                if (st == EngineState.Listening && (_desk.Active || _assistantWorking || _desk.Searching) && _replyHold == 0)
                {
                    _sideTurn = _desk.Active || _dialogue.Active != null || _desk.Proposal != null;
                    RenderStandby();
                }
                if (!_replySpeaking && !_assistantWorking && !_desk.Searching && !_followUpPending && !_previewing && !_desk.Active
                    && _dialogue.Active == null && _replyHold <= Environment.TickCount64) _overlay.FadeOut();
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


    // The user's voice owns the foreground. Never send a desktop cancellation on a wake.
    private void InterruptVoice()
    {
        _continuation = null;
        _taskCountReply = null;
        _memoryAnswer = null;
        _awaitResume = null;
        _dialogue.Cancel();
        _desk.DropQuestion();
        CancelReplySpeech();
        _followUpPending = false;
        _pinnedReply = null;
        _replyHold = 0;
        _showStandby = false;
    }

    private void StopInteraction()
    {
        if (ScreenClipBusy) { CancelScreenClip(); return; }
        bool stopNote = PendingNote || _activeNote != null || _memoryAnswer != null;
        CloseNote();
        if (stopNote)
        {
            InterruptVoice();
            if (_engine.FollowUpActive) _engine.CancelListening();
            RenderStandby();
            return;
        }
        ++_previewId;
        if (_previewing) { _previewing = false; _overlay.FadeOut(); return; }
        if (_desk.Active && (_replySpeaking || _dialogue.Active != null))
        {
            InterruptVoice();
            RenderStandby();
        }
        else if (_assistantWorking && !_desk.Active && !_sideTurn && !_replySpeaking
                 && _engine.State is not (EngineState.Woken or EngineState.Recognizing)) CancelBackground();
        else EndChat();
    }

    private void OnFinalText(string text, bool handsFree = false)
    {
        if (_meetingPad != null) return;
        _previewing = false;
        ++_previewId;
        ApplyListeningMute(EngineState.Showing, false);
        if (ScreenClipBusy)
        {
            if (FollowUp.NormalizeStopText(text) is "取消" or "停止" or "取消截图" or "取消收藏" or "停止识别")
                CancelScreenClip();
            return;
        }
        if (handsFree && !_desk.Active) return;
        if (handsFree && ConversationDesk.IsAside(text, _settings.DuplexNoiseGuard))
        {
            CloseNote();
            // No clipboard write, request, or approval for a bystander's aside.
            _desk.Decline();
            TaskChanged();
            RenderStandby();
            return;
        }
        _lastActivity = Environment.TickCount64;
        if (HandleMemory(text)) { _weather.Reset(); return; }
        var route = ConversationDesk.Route(text, _desk.Proposal != null, DateTime.Now, _desk.Busy || _desk.Waiting > 0);
        if (_desk.Active && HandleStreamControl(route, text)) return;
        string? joined = JoinPendingQuestion(route, handsFree);
        InterruptVoice();
        if (!route.ReplyToTask && (route.Intent is VoiceIntent.Ask or VoiceIntent.Suggest) &&
            WindowCommands.Parse(route.Text, _settings.WindowShortcuts) is { } window &&
            HandleWindow(window, _desk.Active || _sideTurn || _assistantWorking || _desk.Proposal != null))
        {
            _weather.Reset();
            return;
        }
        _lastWindow = null;
        if (_settings.CopyTranscript)
        {
            try { Clipboard.SetText(joined ?? text); } catch (Exception) { Log.Warn("clipboard unavailable"); }
        }
        if (route.Intent == VoiceIntent.Begin) { StartChat(); return; }
        if (!route.ReplyToTask && (route.Intent is VoiceIntent.Ask or VoiceIntent.Suggest or VoiceIntent.End or VoiceIntent.Decline ||
            route.Intent == VoiceIntent.Revise && _desk.Proposal == null) &&
            HandleLookup(route.Intent == VoiceIntent.Suggest ? route.Text : text)) return;
        if (route.Intent is not (VoiceIntent.Replay or VoiceIntent.Quiet or VoiceIntent.Resume or VoiceIntent.Status or VoiceIntent.Result))
            _weather.Reset();
        if (route.Intent == VoiceIntent.Replay && !_desk.Active && _desk.Proposal == null)
        {
            QueueReplay();
            return;
        }
        if (route.Intent == VoiceIntent.Local && !_desk.Active && !_sideTurn && !_assistantWorking && _desk.Proposal == null)
        {
            // Ordinary follow-up still belongs to the original microphone mode.
            _desk.Answer = new() { text = route.Text };
            _poll.Interval = 80;
            PollConversation();
            return;
        }
        if (_desk.Active || _sideTurn || _assistantWorking || _desk.Proposal != null ||
            route.Intent is VoiceIntent.Quiet or VoiceIntent.Resume or VoiceIntent.Confirm or VoiceIntent.Status or VoiceIntent.Count or VoiceIntent.Revise or VoiceIntent.Result or VoiceIntent.StopWork or VoiceIntent.ClearQueue)
        {
            _sideTurn = true;
            RouteSpeech(joined == null ? route : route with { Text = joined });
            return;
        }
        SubmitBackground(text);
    }

    private void SubmitBackground(string text)
    {
        _lastWindow = null;
        try
        {
            // Never hand a command to a legacy bridge that cannot acknowledge scoped cancellation.
            _bridge.Submit(text, _settings.TtsEnabled && !_settings.PreferLocalVoice, _engine.LastSpeechEndUtcMs, _engine.LastUtteranceFinishedUtcMs);
        }
        catch (InvalidOperationException)
        {
            SubmissionFailed(text, "语音桥未连接，请启动 DSH 或重载语音桥。");
            return;
        }
        catch (Exception e)
        {
            Log.Warn($"submission failed: {e.GetType().Name}");
            SubmissionFailed(text, "指令未发出，请检查数据目录的写入权限。");
            return;
        }
        _lastProgress = Environment.TickCount64;
        _poll.Interval = 100;
        _assistantWorking = true;
        _desk.Started(text);
        _managedTask = _desk.Active || _sideTurn;
        TaskChanged();
        _engine.SetAssistantWorking(true);
        if (_desk.Active) RenderStandby();
        else _overlay.ShowFinal(text);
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
        if (_exiting || _pollingBridge) return;
        _pollingBridge = true;
        try
        {
            int interval = _assistantWorking || _desk.Searching || _dialogue.Active != null || _desk.Active || _desk.Proposal != null ||
                _desk.Answer != null || _desk.Completion != null || _replyHold != 0 || _memoryAnswer != null || PendingNote ? 80 : 700;
            if (_poll.Interval != interval) _poll.Interval = interval;
            PollConversation();
            _pollWarned = false;
        }
        catch (Exception ex)
        {
            if (!_pollWarned) Log.Warn("bridge poll: " + ex.GetType().Name);
            _pollWarned = true;
        }
        finally { _pollingBridge = false; }
    }

    private bool OnAssistantReply(string rawText, bool followUpFlag, bool endConversationFlag, string audioPath,
        string? spokenText, bool unconfirmed, BridgeClient.SpeechPart[]? parts = null, bool partial = false, bool silent = false,
        int? memoryCount = null, string? sourceNote = null, bool localText = false)
    {
        var parsed = FollowUp.StripMarker(rawText);
        string text = DisplayReply(parsed.Text, unconfirmed);
        string speakText = string.IsNullOrWhiteSpace(spokenText) ? text : spokenText.Trim();
        if (speakText.Length == 0) speakText = "点击胶囊可以查看完整内容。";
        if (!_engine.SetTtsSpeaking(true, speakText)) return false;
        ++_replyEpoch;
        _replyFollowUp = (followUpFlag || parsed.Flagged) && !endConversationFlag;
        _replyEndConversation = endConversationFlag;
        _lastLookup = null;
        _lastReply = string.IsNullOrWhiteSpace(parsed.Text) ? text : parsed.Text;
        if (sourceNote != null) _lastReply += "\n\n" + sourceNote;
        _lastSummary = text;
        _menu.Read.Enabled = true;
        _memoryCount = memoryCount;
        bool audible = _settings.TtsEnabled && !silent;
        _playbackStarted = false;
        _playbackFailure = null;
        _canCaption = !unconfirmed && _desk.Proposal == null;
        TrackReply(partial || !_canCaption ? null : new() { text = parsed.Text, speechText = speakText,
            audioPath = audioPath, speechParts = parts, memoryCount = memoryCount, SourceNote = sourceNote });
        ShowAnswer(text, false, audible && _canCaption ? "正在准备语音" : null);
        _replySpeaking = true;
        UpdateStatusText();
        SetReaderStatus();

        if (!audible)
        {
            FinishReply(false);
            return true;
        }
        var cts = new CancellationTokenSource();
        _replyCts = cts;
        var previous = _replyTask ?? Task.CompletedTask;
        if (parts is { Length: > 0 })
        {
            _speechStream = new SpeechStream();
            _speechStream.Publish(parts, !partial);
        }
        _replyTask = SpeakReplyAfterAsync(previous, speakText, _replyEpoch, cts, audioPath, _speechStream, localText: localText);
        return true;
    }

    private string? _taskCountReply;

    private void ShowAnswer(string text, bool spoken, string? status = null)
    {
        if (text == _taskCountReply && _desk.Proposal is { } pending)
            _overlay.ShowConversation(text, "待确认 · " + pending);
        else if (_desk.Proposal is { } proposal)
            _overlay.ShowConversation(proposal, _desk.Active ? "核对后说「确认执行」或「取消」" : "点任务条核对并确认");
        else _overlay.ShowReply(text, spoken, _memoryCount, status);
    }

    /// <summary>
    /// Serialize reply audio: wait for the canceled predecessor, then play the newest reply.
    /// CancelReplySpeech() stops WaveOut/Edge-TTS immediately, so two replies never overlap.
    /// </summary>
    private async Task SpeakReplyAfterAsync(Task previous, string text, int epoch, CancellationTokenSource cts,
        string audioPath, SpeechStream? stream, bool privateSpeech = false, bool localText = false)
    {
        bool allowOnline = !privateSpeech && _memoryCount is not > 0 && !MemoryConversation.IsSensitive(text);
        var speaker = new ReplySpeaker(_settings.TtsVoice, _settings.TtsRate,
            Path.Combine(AppPaths.Root, "scripts", "edge_tts_helper.py"), Path.Combine(_bridge.Folder, "tts-cache"),
            _settings.TtsPython, _engine, _settings.PreferLocalVoice, allowOnlineFallback: allowOnline);
        if (localText && allowOnline)
            speaker.NaturalVoice = BridgeSpeech.SpeakAsync;
        var origin = _engine.LastSpeechEndUtcMs;
        long queued = Environment.TickCount64;
        int sentenceNumber = 0;
        speaker.AudioStarted = sentence =>
        {
            int number = ++sentenceNumber;
            if (number == 1)
            {
                long elapsed = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - origin;
                Log.Info($"tts: playback started; segmented={stream != null}, queuedMs={Environment.TickCount64 - queued}, sinceSpeechMs={(elapsed is >= 0 and < 60000 ? elapsed : -1)}");
            }
            if (!privateSpeech) Ui(() => PlaybackBegan(epoch, stream, sentence, number));
        };
        if (!privateSpeech) speaker.AudioProgress = (segment, fraction) =>
            Ui(() => CaptionProgress(epoch, segment, fraction));
        try { await previous.ConfigureAwait(false); } catch { /* superseded */ }
        bool ok = false;
        Exception? error = null;
        try
        {
            if (cts.IsCancellationRequested) { cts.Dispose(); return; }
            if (_overlay.Offscreen)
            {
                if (_offlineStreamPlayer == null || stream == null)
                    throw new InvalidOperationException("No offline playback fixture");
                await _offlineStreamPlayer(stream, cts.Token).ConfigureAwait(false);
            }
            else if (privateSpeech) await speaker.SpeakMemoryAsync(text, cts.Token).ConfigureAwait(false);
            else if (stream != null) await speaker.SpeakStreamAsync(stream, cts.Token).ConfigureAwait(false);
            else if (!string.IsNullOrWhiteSpace(audioPath))
            {
                Log.Info("tts: validating bridge audio");
                await speaker.PlayAudioFileAsync(audioPath, text, cts.Token).ConfigureAwait(false);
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
            if (error != null)
            {
                _playbackFailure = error is SpeechOutputException failure ? failure.UserMessage : "语音暂不可用";
                Log.Warn(privateSpeech ? "Local note voice unavailable" :
                    $"tts: failed type={error.GetBaseException().GetType().Name}, started={_playbackStarted}");
            }
            cts.Dispose();
            FinishReply(ok, error != null ? _playbackFailure : null);
        });
    }

    /// <summary>Stop the current reply audio and invalidate its continuation (new reply / barge-in).</summary>
    private void CancelReplySpeech()
    {
        _activeNote = null;
        RetireStream(interrupted: true);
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
        SetReaderStatus();
    }

    private void FinishReply(bool spoke, string? failure = null)
    {
        if (!_replySpeaking) return;
        RetireStream();
        int epoch = _replyEpoch;
        Log.Info(spoke ? "assistant reply spoken" : "assistant reply shown (no audio)");
        _replySpeaking = false;
        _engine.SetTtsSpeaking(false);
        UpdateStatusText();
        if (_activeNote != null) { FinishNote(spoke, failure); return; }
        if (spoke && _canCaption) _overlay.FinishCaptions(fullText: _lastSummary);
        else if (!spoke) ShowAnswer(_lastSummary, false, failure);
        int hold = spoke ? (_desk.Completion != null ? 280 : 1000) : Math.Max(failure == null ? 3500 : 5200, _overlay.ReadingHoldMs);
        SetReaderStatus();
        bool followUp = _replyFollowUp;
        _replyFollowUp = false;
        bool endConversation = _replyEndConversation;
        _replyEndConversation = false;
        if (_desk.Active || _sideTurn)
        {
            _lastActivity = Environment.TickCount64;
            _replyHold = _lastActivity + hold;
            if (endConversation && _desk.Active && !_announcingTask) EndChat();
            return;
        }
        // Continuous mode remains armed until the stop phrase or explicit cancellation.
        // In normal mode the model's hidden END_CONVERSATION marker overrides the default
        // always-follow-up setting: reply is still spoken, then auto-listening is not restarted.
        bool shouldFollowUp = _continuous || (!endConversation && (_settings.FollowUpAlways || followUp));
        // A silent answer may need more time than the follow-up microphone.
        // Keep reading independently; never extend the recording deadline.
        if (!spoke) _replyHold = Environment.TickCount64 + hold;
        _followUpPending = shouldFollowUp;
        Task.Delay(shouldFollowUp ? (spoke ? 190 : 40) : hold).ContinueWith(_ => Ui(() =>
        {
            if (epoch != _replyEpoch) return;      // superseded by newer reply or barge-in
            if (_replySpeaking) { _followUpPending = false; return; }
            _followUpPending = false;
            if (_assistantWorking || _desk.Completion != null || _desk.Searching) return;
            if (shouldFollowUp && _engine.BeginFollowUp(_settings.FollowUpWaitMs))
            {
                if (!spoke || _lastSummary.Length > 18) _pinnedReply = _lastSummary;
                if (_continuous) Log.Info("continuous follow-up started");
                Log.Info(shouldFollowUp && _settings.FollowUpAlways
                    ? "auto follow-up -> listening (no wake word)"
                    : "follow-up requested by model -> auto listening");
                return;
            }
            if (shouldFollowUp) Log.Warn("follow-up requested but engine could not start listening");
            else if (endConversation) Log.Info("conversation ended by model marker -> no follow-up listening");
            if (_replyHold > Environment.TickCount64) return;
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
            _ when _meetingPad != null => _meetingPad.StatusText,
            EngineState.Paused => "已暂停监听",
            EngineState.Error => "麦克风或模型不可用",
            EngineState.Yielding => "等待麦克风空闲",
            EngineState.Woken => _continuous ? "连续对话中" : "正在听",
            EngineState.Recognizing => "正在识别语音",
            _ when _desk.Active && _assistantWorking => "正在处理 · 可以接着说",
            _ when _desk.Searching => "正在查询",
            _ when _replySpeaking => _playbackStarted || _activeNote != null ? "正在播报" : "正在准备语音",
            _ when _desk.Active => "正在听 · 可直接说话",
            _ when _assistantWorking => "正在执行任务",
            EngineState.Starting => "正在启动",
            _ => $"说「{_settings.WakeWord}」唤醒",
        };
        _menu.SetStatus(s);
        _tray.Text = Shorten("dsh-speakdive · " + s, 60);
        _menu.Pause.Text = _engine.UserPaused ? "恢复监听" : "暂停监听";
        var color = _state switch
        {
            _ when _meetingPad is { Active: true } => Color.FromArgb(21, 101, 225),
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

    private void ShowPreferences(bool updates = false)
    {
        if (_exiting) return;
        try
        {
            if (_preferences == null || _preferences.IsDisposed)
            {
                var settings = new SettingsForm(_settings, CreateUpdatePage(), _startupThreshold);
                _preferences = settings;
                settings.LibraryRequested += () => OpenLibrary();
                settings.FormClosed += (_, _) => _preferences = null;
                settings.Saved += () =>
                {
                    _tasks?.RefreshTasks();
                    if (!_settings.TtsEnabled && _replySpeaking) { CancelReplySpeech(); RenderStandby(); }
                    if (_autoSession && !_settings.DuplexOnWake) EndChat();
                    ApplyListeningMute(_state, false);
                };
            }
            _preferences.Present(updates);
        }
        catch (Exception e)
        {
            Log.Warn("settings open: " + e.GetType().Name);
            if (_preferences is { Visible: false }) { _preferences.Dispose(); _preferences = null; }
            _overlay.ShowNotice("无法打开设置", "请从托盘的更多菜单查看日志", 4500);
        }
    }

    private void ShowLastReply()
    {
        if (_lastLookup is { } query) { OpenLibrary(query: query, id: _lastClipId); return; }
        if (_lastReply.Length == 0) return;
        _reader?.Close();
        var reader = new ReplyForm(_lastReply);
        _readerEpoch = _replyEpoch;
        reader.PlaybackRequested += ReaderPlayback;
        reader.FormClosed += (_, _) => _reader = null;
        _reader = reader;
        SetReaderStatus();
        reader.Show();
        Program.EnsureVisible(reader);
    }

    private async void Preview()
    {
        if (_assistantWorking || _desk.Searching || _replySpeaking || _followUpPending || _desk.Active || _dialogue.Active != null ||
            _engine.State is EngineState.Woken or EngineState.Recognizing) return;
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
        await Task.Delay(_overlay.ReadingHoldMs);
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
        if (_meetingPad != null) { _meetingPad.Activate(); return; }
        if (ScreenClipBusy) { _quitAfterSelection = true; CancelScreenClip(); return; }
        if (_libraryWindow is { Busy: true } editing) { editing.Present(); return; }
        if (_preferences is { Enabled: false } || _libraryWindow is { Enabled: false }) return;
        // A cancelled draft-discard prompt must also cancel Quit, before any services stop.
        if (_preferences is { } preferences)
        {
            preferences.Close();
            if (!preferences.IsDisposed) return;
        }
        _exiting = true;
        StopLookups();
        _reminderTimer?.Dispose();
        _reminder?.Dispose();
        _libraryWindow?.Close();
        ShutdownUpdates();
        _bridgeNotifications?.Dispose();
        _poll.Dispose();
        InterruptVoice();
        CancelWindow();
        _bridge.Cancel();
        _tasks?.Close();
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

    private static string Shorten(string s, int n) => string.IsNullOrEmpty(s) ? "" :
        s.Length <= n ? s : s[..(char.IsHighSurrogate(s[n - 1]) ? n - 1 : n)] + "…";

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
