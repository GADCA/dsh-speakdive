namespace VoiceWake;

internal sealed partial class TrayContext
{
    private MemoryConversation? _notebook;
    private MemoryConversation Notebook => _notebook ??= new MemoryConversation(() => MemoryLocation.Open(_settings));
    private MemoryAnswer? _memoryAnswer, _activeNote;
    private bool PendingNote => _notebook?.Pending == true;

    private void CloseNote()
    {
        _notebook?.Clear();
        _memoryAnswer = _activeNote = null;
    }

    private void ShowMemory()
    {
        ShowPreferences();
        if (_preferences is { IsDisposed: false } settings) settings.OpenMemory();
    }

    private bool HandleMemory(string text)
    {
        var answer = Notebook.Handle(text, Environment.TickCount64);
        if (answer == null && MemoryConversation.WantsContext(text) && !MemoryLocation.AllowReferences)
            answer = new("已关闭模型参考记忆", "设置 · 记忆库", "请先在记忆库开启允许模型参考。");
        if (answer == null) return false;
        InterruptVoice();
        _desk.Decline();
        _repeatable = null;
        _paused = null;
        _sideTurn = _desk.Active;
        TaskChanged();
        if (answer.OpenPage)
        {
            ShowMemory();
            RenderStandby();
            return true;
        }
        _memoryAnswer = answer;
        if (answer.Changed) _preferences?.RefreshMemory();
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
        _lastReply = answer.Detail.Length > 0 ? answer.Detail : answer.Title;
        _lastSummary = answer.Title;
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

    private void FinishNote(bool spoke)
    {
        var answer = _activeNote!;
        _activeNote = null;
        _lastActivity = Environment.TickCount64;
        _replyHold = _lastActivity + (PendingNote ? 20000 : spoke ? 1800 : 5000);
        _overlay.ShowNote(answer);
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
