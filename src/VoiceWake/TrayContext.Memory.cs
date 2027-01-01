namespace VoiceWake;

internal sealed partial class TrayContext
{
    private MemoryConversation? _notebook;
    private MemoryConversation Notebook => _notebook ??= new MemoryConversation(() => MemoryLocation.Open(_settings),
        query => _clips?.Recall(query));
    private MemoryAnswer? _memoryAnswer, _activeNote;
    private bool PendingNote => _notebook?.Pending == true || _clips?.Pending == true || _clips?.NeedsTime == true;

    private void CloseNote()
    {
        _notebook?.Clear();
        _clips?.Clear();
        _memoryAnswer = _activeNote = null;
    }

    private void ShowMemory()
    {
        ShowPreferences();
        if (_preferences is { IsDisposed: false } settings) settings.OpenMemory();
    }

    private bool HandleMemory(string text)
    {
        var tick = Environment.TickCount64;
        var turn = SnoozeAlert(text);
        if (turn == null) turn = (_clips ??= new ClipConversation(Library)).Handle(text, tick);
        else _clips?.Clear();
        if (turn != null) _notebook?.Clear();
        var answer = turn != null ? turn.Answer : Notebook.Handle(text, tick);
        if (turn == null && answer == null && MemoryLocation.AllowSuggestions)
            answer = Notebook.Suggest(text, tick);
        if (answer == null && MemoryConversation.WantsContext(text) && !MemoryLocation.AllowReferences)
            answer = new("已关闭模型参考记忆", "设置 · 记忆库", "请先在记忆库开启允许模型参考。");
        if (answer == null && turn == null) return false;
        InterruptVoice();
        _desk.Decline();
        _repeatable = null;
        _paused = null;
        _sideTurn = _desk.Active;
        TaskChanged();
        if (answer == null)
        {
            RenderStandby();
            OpenLibrary(turn!.Command, turn.Query);
            return true;
        }
        if (answer.OpenPage)
        {
            ShowMemory();
            RenderStandby();
            return true;
        }
        _memoryAnswer = answer;
        if (answer.Changed)
        {
            if (turn == null) _preferences?.RefreshMemory();
            else _libraryWindow?.RefreshLibrary();
        }
        _poll.Interval = 80;
        return true;
    }

    // A local note has priority over a completed desktop task. In particular,
    // a completion cannot displace a request to check a change before confirming it.
    private void PresentNote(MemoryAnswer answer)
    {
        if (!_engine.SetTtsSpeaking(true, answer.Speech)) return;
        _memoryAnswer = null;
        _activeNote = answer;
        _lastLookup = answer.LibraryQuery;
        _lastClipId = answer.ClipId;
        _lastReply = answer.Detail.Length > 0 ? answer.Detail : answer.Title;
        _lastSummary = answer.Title;
        _lastAudio = null;
        _playbackFailure = null;
        _canCaption = false;
        SetReaderStatus();
        _menu.Read.Enabled = true;
        _overlay.ShowNote(answer);
        _replySpeaking = true;
        _replyFollowUp = _replyEndConversation = false;
        _announcingTask = false;
        ++_replyEpoch;
        UpdateStatusText();
        if (!_settings.TtsEnabled || _overlay.Offscreen)
        {
            FinishReply(false);
            return;
        }
        _replyCts = new CancellationTokenSource();
        _replyTask = SpeakReplyAfterAsync(_replyTask ?? Task.CompletedTask, answer.Speech,
            _replyEpoch, _replyCts, "", null, privateSpeech: true);
    }

    private void FinishNote(bool spoke, string? failure = null)
    {
        var answer = _activeNote!;
        _activeNote = null;
        _lastActivity = Environment.TickCount64;
        _replyHold = _lastActivity + (PendingNote ? 20000 : spoke ? 1800 : 5000);
        _overlay.ShowNote(failure == null || PendingNote ? answer : answer with { Caption = failure });
        // Normal mode briefly reopens listening for the distinct memory confirmation.
        // No new wake is needed in hands-free mode and no task is interrupted.
        if (_desk.Active || _assistantWorking || _overlay.Offscreen || !(PendingNote || _continuous)) return;
        int epoch = _replyEpoch;
        _followUpPending = true;
        Task.Delay(spoke ? 190 : 40).ContinueWith(_ => Ui(() =>
        {
            if (epoch != _replyEpoch) return;
            _followUpPending = false;
            if (_assistantWorking || _replySpeaking || _desk.Active || !(PendingNote || _continuous)) return;
            _pinnedReply = PendingNote ? answer.Caption : answer.Title;
            if (!_engine.BeginFollowUp(PendingNote ? Math.Max(_settings.FollowUpWaitMs, 8000) : _settings.FollowUpWaitMs))
                _pinnedReply = null;
        }));
    }
}
