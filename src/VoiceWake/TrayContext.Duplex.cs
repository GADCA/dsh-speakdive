namespace VoiceWake;

/// <summary>All transitions and both file clients are owned by the tray thread.
/// Recording preempts conversation, never desktop work. Completed work waits for an audio gap.</summary>
internal sealed partial class TrayContext
{
    private readonly ConversationDesk _desk = new();
    private readonly DialogueClient _dialogue = new(AppPaths.DataDir);
    private TasksForm? _tasks;
    private BridgeClient.Event? _repeatable;
    private bool _sideTurn, _managedTask, _announcingTask, _autoSession;
    private string? _lastPreviewFile;
    private long _lastActivity, _replyHold, _announceAfter, _refreshStandby;
    private bool _showStandby;
    private bool _inputBusy => _engine.State is EngineState.Woken or EngineState.Recognizing;
    private bool _canPresent => _meetingPad == null && !_engine.UserPaused && !_inputBusy && !_previewing && !_replySpeaking &&
        _engine.State is EngineState.Listening or EngineState.Showing;

    private void StartChat(bool fromWake = false)
    {
        if (_meetingPad != null) { _meetingPad.Activate(); return; }
        if (_engine.UserPaused || _engine.State is EngineState.Error or EngineState.Yielding or EngineState.Starting)
        {
            _overlay.ShowNotice("暂时无法开始对话", "请先恢复监听并检查麦克风");
            return;
        }
        ++_previewId;
        _previewing = false;
        InterruptVoice();
        EndContinuous();
        _desk.Decline();
        _engine.SetDuplexMode(true);
        if (!_engine.DuplexMode)
        {
            _overlay.ShowNotice("麦克风暂不可用", "请先恢复监听");
            return;
        }
        _desk.Open();
        if (_assistantWorking) _managedTask = true;
        if (_desk.Completion is { } pending) pending.SessionResult = true;
        _autoSession = fromWake || _settings.DuplexOnWake;
        _overlay.Duplex = true;
        _lastActivity = Environment.TickCount64;
        _sideTurn = true;
        _poll.Interval = 80;
        TaskChanged();
        UpdateStatusText();
        if (!fromWake && !_inputBusy) RenderStandby();
    }

    private void EndChat(bool announce = true)
    {
        CloseNote();
        bool active = _desk.Active;
        bool discarded = _desk.Waiting != 0;
        InterruptVoice();
        StopLookups();
        _desk.Close();
        _lastWindow = null;
        _repeatable = null;
        _paused = null;
        _overlay.Duplex = _autoSession = _sideTurn = false;
        EndContinuous();
        _engine.CloseConversation();
        ++_listenMuteEpoch;
        SpeakerMute.RestoreAfterListening();
        TaskChanged();
        UpdateStatusText();
        if (announce && (active || _assistantWorking))
        {
            _overlay.ShowNotice("对话已结束",
                discarded ? "正在处理的事继续，排队已清除" : _assistantWorking ? "我会把手头的事做完" : "说唤醒词可再次开始", 2000);
            _replyHold = Environment.TickCount64 + 2100;
        }
        else _overlay.FadeOut();
    }

    private void ShowTasks()
    {
        if (_tasks == null || _tasks.IsDisposed)
        {
            _tasks = new TasksForm(_desk,
                () =>
                {
                    if (_inputBusy) return;
                    InterruptVoice();
                    RouteSpeech(new(VoiceIntent.Confirm), _tasks?.Handle ?? 0);
                },
                CancelBackground,
                () => { _desk.ClearWaiting(); TaskChanged(); },
                () => { StopLookups(); RenderStandby(); },
                ReplayActivity) { SpeechEnabled = () => _settings.TtsEnabled };
            _tasks.FormClosed += (_, _) => _tasks = null;
        }
        _tasks.RefreshTasks();
        _tasks.Show();
        if (_tasks.WindowState == FormWindowState.Minimized) _tasks.WindowState = FormWindowState.Normal;
        Program.EnsureVisible(_tasks);
        _tasks.Activate();
    }

    private void TaskChanged()
    {
        if (_desk.Proposal == null) _windowProposal = null;
        _tasks?.RefreshTasks();
        _overlay.SetTask(_desk.Proposal != null || _desk.Searching || (_desk.Active || _sideTurn) && (_desk.Busy || _desk.Waiting > 0)
            ? _desk.TaskBadge : null);
    }

    private void CancelBackground()
    {
        if (!_assistantWorking)
        {
            if (_desk.Waiting > 0) { _desk.ClearWaiting(); TaskChanged(); Say("已取消排队。"); }
            else if (_desk.Searching) { StopLookups(); Say("好，不查了。"); }
            else Say("现在没有正在处理的事。");
            return;
        }
        bool sent = CancelWindow() || _bridge.Cancel();
        EndWorkingState();
        var message = sent ? "已请求停止，已清除排队。已完成的操作不会撤销。" : "未能通知语音桥，请在 DSH 中检查任务。";
        _desk.Cancelled(message);
        TaskChanged();
        if (_dialogue.Active != null || _desk.Answer != null || _inputBusy) return;
        if (_desk.Active || _sideTurn) Say(message);
        else _overlay.ShowNotice(sent ? "已请求停止" : "未能通知语音桥", sent ? "已完成的操作不会撤销" : "请在 DSH 中检查任务", 3000);
    }

    private void SubmissionFailed(string text, string error)
    {
        _desk.ClearQueue();
        _desk.Remember(text, error);
        TaskChanged();
        Say(error);
    }

    private void Say(string text, string? spoken = null)
    {
        _sideTurn = true;
        _desk.Answer = new() { text = text, speechText = spoken };
        _poll.Interval = 80;
    }

    private void OfferTask(string text, bool replyToTask = false)
    {
        _windowProposal = null;
        if (!replyToTask && HandleLookup(text)) return;
        if (!replyToTask && WindowCommands.Parse(text, _settings.WindowShortcuts) is { } window &&
            HandleWindow(window, ask: true)) return;
        string prompt = _desk.Suggest(replyToTask ? "补充任务，" + text : text, Environment.TickCount64);
        // Never read the confirmation keyword into an open microphone.
        Say(prompt, "请先核对一下，没问题再告诉我。");
        TaskChanged();
    }

    private void RouteSpeech(VoiceRoute request, nint confirmFrom = 0)
    {
        long now = Environment.TickCount64;
        _lastActivity = now;
        if (request.Intent == VoiceIntent.Revise)
        {
            var revision = _desk.Revise(request.Text, now);
            if (revision.Intent == VoiceIntent.Suggest) OfferTask(revision.Text);
            else { TaskChanged(); Say(revision.Text); }
            return;
        }
        if (request.Intent == VoiceIntent.Count)
        {
            _taskCountReply = _desk.CountTasks(now);
            Say(_taskCountReply);
            TaskChanged();
            return;
        }
        if (request.Intent == VoiceIntent.Confirm)
        {
            if (ConfirmWindow(now, confirmFrom)) return;
            var decision = _desk.Confirm(now);
            TaskChanged();
            if (decision.Intent == VoiceIntent.Confirm)
            {
                SubmitBackground(decision.Text);
            }
            else Say(decision.Text);
            return;
        }
        // Changing the subject invalidates an outstanding proposal. A later “确认执行”
        // cannot accidentally approve a command which has disappeared from the capsule.
        if (_desk.Proposal != null)
        {
            _desk.Decline();
            TaskChanged();
        }
        switch (request.Intent)
        {
            case VoiceIntent.Begin: StartChat(); break;
            case VoiceIntent.End: EndChat(); break;
            case VoiceIntent.Quiet:
                _sideTurn = _desk.Active;
                _announceAfter = now + 2500;
                _paused = null;
                RenderStandby();
                break;
            case VoiceIntent.Resume:
                if (_paused is { } bookmark && bookmark.Remaining() is { } tail)
                {
                    _resuming = _desk.Answer = tail;
                    _paused = null;
                }
                else Say("没有暂停的内容。");
                break;
            case VoiceIntent.Replay:
                _paused = null;
                if (_repeatable is { } previous) _desk.Answer = previous;
                else Say("还没有可以重播的回答。");
                break;
            case VoiceIntent.Decline: Say("好，这条不执行。"); break;
            case VoiceIntent.Status:
                if (_desk.Searching || _desk.Busy)
                {
                    var progress = new List<string>();
                    if (_desk.Searching) progress.Add("正在查" + string.Join("和", _desk.Lookups));
                    if (_desk.Busy) progress.Add(_desk.Progress.TrimEnd('。', '…'));
                    if (_desk.Waiting > 0) progress.Add($"还有 {_desk.Waiting} 项排队");
                    Say(string.Join("，", progress) + "。");
                }
                else ReadResult();
                break;
            case VoiceIntent.Result:
                ReadResult();
                break;
            case VoiceIntent.StopWork: CancelBackground(); break;
            case VoiceIntent.ClearQueue: _desk.ClearQueue(); TaskChanged(); Say("已清除排队，正在执行的任务不受影响。"); break;
            case VoiceIntent.Local: Say(request.Text); break;
            case VoiceIntent.Suggest: OfferTask(request.Text, request.ReplyToTask); break;
            case VoiceIntent.Ask:
                _paused = null;
                _lastWindow = null;
                try
                {
                    _dialogue.Submit(request.Text, _settings.TtsEnabled, _engine.LastSpeechEndUtcMs,
                        _engine.LastUtteranceFinishedUtcMs, _desk.Id, _desk.Active && _settings.DuplexStreamSpeech,
                        _desk.Active && MemoryConversation.WantsContext(request.Text) ? MemoryLocation.DirectoryFor(_settings) : null,
                        preferLocalVoice: _settings.PreferLocalVoice);
                    _silentTurn = null;
                    _desk.Question = request.Text;
                    _questionSentAt = Environment.TickCount64;
                    _poll.Interval = 80;
                    TaskChanged();
                    _overlay.ShowConversation(request.Text, "正在回答 · 可随时插话", true);
                }
                catch (InvalidOperationException) { Say(MemoryConversation.WantsContext(request.Text)
                    ? "无法使用记忆库，请重载新版语音桥并核对目录。" : "对话未连接，请在 DSH 重载新版语音桥。"); }
                catch (Exception ex)
                {
                    Log.Warn("dialogue submit: " + ex.GetType().Name);
                    Say("问题没有发出，请检查本机目录权限。");
                }
                break;
        }
    }

    private void ReadResult(bool latest = false)
    {
        if (!latest && _desk.Completion == null && (_desk.Searching || _desk.Busy))
        {
            Say("还没完成，等会儿我直接告诉你。");
            return;
        }
        var answer = latest ? _desk.LastAnswer : _desk.Completion ?? _desk.LastAnswer;
        if (answer == null)
        {
            Say(_desk.HasResults ? _desk.LastResult : "还没有结果。");
            return;
        }
        _desk.Presented(answer);
        _desk.Answer = new() { text = answer.error ?? answer.text, speechText = answer.speechText,
            audioPath = answer.audioPath, resultUnconfirmed = answer.resultUnconfirmed,
            SourceNote = answer.SourceNote, memoryCount = answer.memoryCount, file = answer.file };
        _poll.Interval = 80;
        TaskChanged();
    }

    private void RenderStandby()
    {
        if (!_canPresent || _desk.Answer != null || _followUpPending) return;
        TaskChanged();
        if (_dialogue.Active != null)
            _overlay.ShowConversation(_desk.Question, "正在回答 · 可随时插话", true);
        else if (_desk.Proposal != null)
            ShowAnswer(_desk.Proposal, false);
        else if (_desk.Searching)
        {
            _refreshStandby = Environment.TickCount64 + 3000;
            _overlay.ShowConversation(_desk.LookupTitles.Count == 1 ? "正在查" + _desk.LookupTitles[0] : "正在查 " + _desk.LookupTitles.Count + " 项",
                _desk.Active ? "你可以接着说" : "查到后告诉你", true);
        }
        else if (_desk.Active)
        {
            _refreshStandby = Environment.TickCount64 + 3000;
            var available = _dialogue.IsAvailable(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            _overlay.ShowConversation(available ? "我在听" : "仅本机问答",
                available ? "说「结束聊天」退出" : "请在 DSH 重载新版语音桥");
        }
        else if (_assistantWorking)
            _overlay.ShowWorking(0, _desk.Progress, "");
        else _overlay.FadeOut();
    }

    private void PollConversation()
    {
        long tick = Environment.TickCount64;
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (_desk.Searching) PollLookups(now);
        if ((_notebook?.Expire(tick) == true || _clips?.Expire(tick) == true) && !_inputBusy)
        {
            if (_activeNote != null) CancelReplySpeech();
            _memoryAnswer = new("确认已过期，没有更改。", "请重新说一遍", "确认已过期。");
        }
        if (_desk.Expire(tick))
        {
            TaskChanged();
            if (_canPresent && _dialogue.Active == null && _desk.Answer == null) Say("等待超时，过期的任务没有执行。");
        }
        if (!_inputBusy && _state is not (EngineState.Woken or EngineState.Recognizing)) PollForeground(now);

        var task = _windowRun != null ? null : _bridge.Poll(now, !_desk.Active && !_sideTurn && _canPresent &&
            _engine.State is EngineState.Listening or EngineState.Showing);
        if (task != null && (task.id != null || task.state == "error"))
        {
            task.SessionResult = _managedTask || _desk.Active || _sideTurn || _inputBusy || PendingNote || _memoryAnswer != null || _activeNote != null;
            EndWorkingState();
            _desk.Completed(task, tick);
            _announceAfter = tick + (task.SessionResult ? 180 : 0);
            TaskChanged();
        }
        else if (task?.state == "working" && (tick - _lastProgress >= 300 ||
            task.stage == "正在准备语音" && _lastPreviewFile != task.file))
        {
            if (task.stage == "正在准备语音") _lastPreviewFile = task.file;
            _lastProgress = tick;
            _desk.Report(task);
            TaskChanged();
            if (_canPresent && !_desk.Active && !_sideTurn && _replyHold == 0 && !PendingNote && _memoryAnswer == null)
                _overlay.ShowWorking(task.step, task.stage ?? "正在处理", task.action ?? "");
        }

        if (_replySpeaking || _inputBusy || _dialogue.Active != null || _desk.Searching || PendingNote || _memoryAnswer != null) _lastActivity = tick;
        if (_memoryAnswer != null || PendingNote || _activeNote != null)
        {
            if (_memoryAnswer is { } answer && _canPresent) PresentNote(answer);
            return;
        }
        if (_desk.Active && tick - _lastActivity > _settings.DuplexIdleSeconds * 1000L &&
            _desk.Answer == null && _desk.Proposal == null && _desk.Waiting == 0)
        {
            EndChat();
            return;
        }
        // Allow a spoken cancellation to land before dispatching another desktop operation.
        if (_desk.Waiting > 0 && !_assistantWorking && tick >= _announceAfter &&
            _desk.TakeNext(tick, !_canPresent || _state is EngineState.Woken or EngineState.Recognizing) is { } next)
            SubmitBackground(next);
        if (!_canPresent || _dialogue.Active != null) return;
        if (_replyHold != 0 && tick >= _replyHold)
        {
            _replyHold = 0;
            _sideTurn = _desk.Active || _desk.Proposal != null;
            _showStandby = true;
        }

        var ready = _desk.Ready(_followUpPending);
        bool isTask = ready != null && ready == _desk.Completion;
        if (isTask && (tick < _announceAfter || _replyHold != 0)) return;
        if (ready != null)
        {
            _announcingTask = isTask;
            if (isTask && ready.SessionResult) _sideTurn = true;
            string text = ready.error ?? ready.text ?? "";
            var spoken = ready.speechText;
            string audio = ready.audioPath ?? "";
            var parts = isTask ? null : ready.speechParts;
            if (!OnAssistantReply(text, ready.followUp, ready.endConversation, audio, spoken, ready.resultUnconfirmed,
                parts, silent: !isTask && ready.file != null && ready.file == _silentTurn,
                memoryCount: ready.memoryCount, sourceNote: ready.SourceNote, localText: ready.file == null || ready.effort == "local")) return;
            // Replaying speech must not repeat a desktop effect or re-arm an old confirmation.
            if (_desk.Active && _desk.Proposal == null && !ready.endConversation && ready.error == null &&
                !ReferenceEquals(ready, _resuming))
                _repeatable = new() { text = text, speechText = spoken, audioPath = audio, resultUnconfirmed = ready.resultUnconfirmed,
                    speechParts = parts, memoryCount = ready.memoryCount, SourceNote = ready.SourceNote };
            _resuming = null;
            _desk.Presented(ready);
            TaskChanged();
            _showStandby = false;
        }
        else if (_showStandby) { _showStandby = false; RenderStandby(); }
        else if (_desk.Active && tick >= _refreshStandby && _replyHold == 0 && _desk.Proposal == null)
            RenderStandby();
    }
}
