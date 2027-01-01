namespace VoiceWake;

public sealed partial class VoiceEngine
{
    private MeetingTranscription? _meeting;
    private bool _meetingWindow;
    private long _meetingBoundary;
    private bool _dropBoundaryBlock;
    private bool MeetingOwnsInput => _meetingWindow || _meeting != null;

    // A stopped or failed meeting keeps the command path disarmed until the
    // meeting window has acknowledged it. A device restart must not resume it.
    internal bool MeetingActive { get { lock (_gate) return _meeting != null; } }

    // Opening the editor alone disarms commands but does not record audio.
    // This guard spans typed notes and stopped sessions until the pad closes.
    internal void SetMeetingWindow(bool open)
    {
        lock (_gate)
        {
            if (_disposed || _meetingWindow == open) return;
            _meetingWindow = open;
            ClearInput();
            ResetKws();
            ChangeMeetingBoundary();
            if (_state is EngineState.Woken or EngineState.Recognizing or EngineState.Showing)
                SetIdleState();
        }
    }

    internal bool TryBeginMeeting(Action<string> onLine, Action<string> onError, out string error)
    {
        lock (_gate)
        {
            if (!_asrReady && (!File.Exists(_s.Asr.Model) || !File.Exists(_s.Asr.Tokens)))
            {
                error = "找不到本机语音识别模型，请先完成语音组件安装。";
                return false;
            }
            return BeginMeetingLocked(onLine, onError, TranscribeMeetingAsync, out error);
        }
    }

    // Called with _gate held, so no capture callback can race the ownership change.
    private bool BeginMeetingLocked(Action<string> onLine, Action<string> onError,
        Func<float[], int, Task<string>> decode, out string error)
    {
        if (_disposed || !_captureOnline || _keywordState != EngineState.Listening || _userPaused || _yielding)
        {
            error = "请先检查麦克风并恢复监听，再开始转写。";
            return false;
        }
        if (!CanStartInput(forMeeting: true) || _fastEyeMode || _duplexMode || _assistantWorking || _ttsSpeaking || _followUp)
        {
            error = "请先结束当前对话或语音任务，再开始会议转写。";
            return false;
        }
        if (_sampleRate is < 8000 or > 192000)
        {
            error = "当前麦克风采样率不受支持。";
            return false;
        }
        _meeting = new MeetingTranscription(_sampleRate, decode, onLine, onError);
        ClearInput();
        ResetKws();
        ChangeMeetingBoundary();
        error = "";
        return true;
    }

    private void ChangeMeetingBoundary()
    {
        Interlocked.Increment(ref _meetingBoundary);
        _inputLevel = 0;
        _dropBoundaryBlock = true;
    }

    internal void SetMeetingPaused(bool paused)
    {
        lock (_gate)
        {
            if (_meeting?.SetPaused(paused) == true) ChangeMeetingBoundary();
        }
    }

    // Stop accepting new samples synchronously. Final audio is drained on the
    // worker. No callback is invoked after this method returns to its awaiter.
    internal async Task EndMeetingAsync()
    {
        MeetingTranscription session;
        lock (_gate)
        {
            if (_meeting == null) return;
            session = _meeting;
            _inputLevel = 0;
            session.Finish();
        }
        await session.Completion.ConfigureAwait(false);
        lock (_gate)
        {
            if (_disposed || _meeting != session) return;
            _meeting = null;
            ClearInput();
            ResetKws();
            ChangeMeetingBoundary();
            SetIdleState();
        }
    }

    private async Task<string> TranscribeMeetingAsync(float[] pcm, int sampleRate)
    {
        await _asrLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed) return "";
            EnsureAsr();
            if (!_asrReady) throw new InvalidOperationException();
            // The worker sends an empty packet once to check and warm the model.
            return pcm.Length == 0 ? "" : TranscribeUnlocked(pcm, sampleRate);
        }
        finally { _asrLock.Release(); }
    }
}
