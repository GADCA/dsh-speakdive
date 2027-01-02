namespace VoiceWake;

internal sealed partial class TrayContext
{
    private bool _canCaption, _playbackStarted;
    private string? _playbackFailure;
    private BridgeClient.Event? _lastAudio;
    private int _readerEpoch;

    private void PlaybackBegan(int epoch, SpeechStream? stream, string? sentence, int number)
    {
        if (epoch != _replyEpoch || !_replySpeaking || _inputBusy || _meetingPad != null) return;
        _playbackStarted = true;
        UpdateStatusText();
        SetReaderStatus();
        if (!_canCaption) return;
        if (stream != null && !string.IsNullOrEmpty(sentence))
            CaptionSentence(epoch, sentence, number);
        else if (!string.IsNullOrWhiteSpace(sentence))
            _overlay.ShowSentence(sentence, number, _memoryCount);
    }

    private void CaptionProgress(int epoch, string segment, double fraction)
    {
        if (epoch != _replyEpoch || !_replySpeaking || !_canCaption || _activeNote != null ||
            !_playbackStarted || _inputBusy || _meetingPad != null || string.IsNullOrWhiteSpace(segment)) return;
        _overlay.SetSpeechProgress(segment, fraction);
    }

    // A replay carries only the approved spoken text and its media. Never replay
    // a command, proposal, action result flag or a personal-memory prompt.
    private void TrackReply(BridgeClient.Event? audio)
    {
        _lastAudio = audio;
        if (_reader != null && _readerEpoch == _replyEpoch) _reader.UpdateMessage(_lastReply);
        SetReaderStatus();
    }

    private void SetReaderStatus()
    {
        if (_reader is not { IsDisposed: false } reader) return;
        if (_readerEpoch != _replyEpoch || _activeNote != null)
        {
            reader.SetPlayback(false, false, "");
            return;
        }
        var status = _replySpeaking ? (_playbackStarted ? "正在播报" : "正在准备语音") :
            _playbackFailure ?? (!_settings.TtsEnabled ? "语音播报已关闭" : "");
        reader.SetPlayback(_settings.TtsEnabled && (_lastAudio != null || _replySpeaking && _canCaption),
            _replySpeaking, status);
    }

    private void ReaderPlayback()
    {
        if (_reader == null || _readerEpoch != _replyEpoch || _meetingPad != null || !_settings.TtsEnabled) return;
        if (_replySpeaking)
        {
            CancelReplySpeech();
            _readerEpoch = _replyEpoch;
            _playbackFailure = null;
            _replyHold = Environment.TickCount64 + 1800;
            _overlay.FinishCaptions("已停止播报", _lastSummary);
            UpdateStatusText();
            SetReaderStatus();
            return;
        }
        if (_engine.UserPaused || _assistantWorking || _dialogue.Active != null || PendingNote ||
            _desk.Answer != null || _desk.Proposal != null || _engine.MeetingActive || _previewing || ScreenClipBusy ||
            _inputBusy && !_engine.TryLeaveIdleFollowUp())
        {
            _reader.SetPlayback(true, false, "请先结束当前操作");
            return;
        }
        if (_lastAudio == null) return;
        ApplyListeningMute(EngineState.Showing, false);
        _pinnedReply = null;
        _followUpPending = false;
        _replyHold = 0;
        if (StartReplay()) _readerEpoch = _replyEpoch;
        SetReaderStatus();
    }

    private bool StartReplay()
    {
        if (_lastAudio is not { } previous) return false;
        return OnAssistantReply(previous.text!, false, false, previous.audioPath ?? "", previous.speechText,
            false, previous.speechParts, memoryCount: previous.memoryCount, sourceNote: previous.SourceNote,
            localText: previous.speechParts == null && string.IsNullOrEmpty(previous.audioPath));
    }

    private void QueueReplay()
    {
        if (_lastAudio is { } previous)
        {
            _desk.Answer = previous;
            _poll.Interval = 80;
            PollConversation();
        }
        else Say("还没有可以重播的回答。");
    }
}
