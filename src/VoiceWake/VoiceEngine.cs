using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;
using SherpaOnnx;

namespace VoiceWake;

public enum EngineState
{
    Starting,
    Listening,
    Woken,
    Recognizing,
    Showing,
    Paused,
    Yielding,
    Error
}

/// <summary>
/// The whole always-on voice pipeline:
/// WASAPI shared-mode capture -> streaming zipformer KWS -> (wake) -> record + energy VAD
/// -> SenseVoice ASR -> final text.
/// It uses a shared microphone and can optionally yield to other capture apps.
/// </summary>
public sealed partial class VoiceEngine : IDisposable
{
    public event Action<EngineState, string>? StateChanged;
    public event Action<string>? PartialText;
    internal event Action<string>? ListeningHint;
    internal event Action<string, string>? DraftReady;
    public event Action<string>? FinalText;
    public event Action<string>? Notice;
    /// <summary>Continuous conversation ended by a stop phrase. Retain the original event name for compatibility.</summary>
    public event Action? FastEyeStopped;

    private readonly AppSettings _s;
    private WasapiCapture? _capture;
    private bool _captureOnline;
    private EngineState _keywordState = EngineState.Starting;
    private KeywordSpotter? _kws;
    private OnlineStream? _kwsStream;
    private OfflineRecognizer? _asr;
    private volatile bool _asrReady;
    private long _lastAsrUseTicks = DateTime.UtcNow.Ticks;
    private int _asrIdleBusy;
    private readonly SemaphoreSlim _asrLock = new(1, 1);
    private readonly object _asrInitLock = new();

    private readonly object _gate = new();
    private readonly List<float> _ring = new();
    private readonly List<float> _utt = new();
    private UtteranceSegments _segments;
    private int _lastVoiceSample, _finalAttempt;
    private int _draftQuietRemaining;
    private bool _canResume;
    private string _hint = "";
    private int _sampleRate = 48000;
    private int _ringMax;
    private volatile float _inputLevel;
    private DateTime _playbackEndedAt;
    private DateTime _postPlaybackSpeechAt;
    private double _noiseFloor = 0.0015;

    private EngineState _state = EngineState.Starting;
    private bool _userPaused;
    private bool _yielding;
    private volatile bool _ttsSpeaking;
    private bool _assistantWorking;
    private bool _followUp;
    private bool _includesWake;
    private long _listeningGeneration;
    private bool _fastEyeMode;
    private readonly DuplexGate _duplex = new();
    private bool _duplexMode, _duplexInput;
    private DuplexReference? _reference;
    private string _speakingText = "", _interruptedText = "";
    private long? _deferPlaybackUntil;
    private int _followUpWaitMs;
    private int _followUpCount;
    private DateTime _speechStartedAt;
    private DateTime _wakeAt;
    private DateTime _lastSpeechAt;
    private string _lastPartialText = "";
    private DateTime _lastPartialTextAt = DateTime.MinValue;
    private DateTime _lastPartialRequestedAt = DateTime.MinValue;
    private DateTime _showAt;
    private int _partialBusy;
    private DateTime _lastPartial = DateTime.MinValue;
    private int _wakeCount;
    private readonly int _myPid = Environment.ProcessId;
    private System.Threading.Timer? _tick;
    private System.Threading.Timer? _yieldTimer;
    private volatile bool _disposed;

    /// <summary>UTC ms of the last voice sample of the last finished utterance (for latency telemetry).</summary>
    public long LastSpeechEndUtcMs { get; private set; }
    public long LastUtteranceFinishedUtcMs { get; private set; }

    public EngineState State { get { lock (_gate) return _state; } }
    /// <summary>Current microphone level while capturing a command, normalized to 0..1.</summary>
    public float InputLevel => _inputLevel;
    /// <summary>Check in queued UI callbacks to discard results invalidated since dispatch.</summary>
    public long ListeningGeneration { get { lock (_gate) return _listeningGeneration; } }
    public bool UserPaused => _userPaused;
    public bool FollowUpActive { get { lock (_gate) return _followUp; } }
    public bool FastEyeMode { get { lock (_gate) return _fastEyeMode; } }
    public bool DuplexMode { get { lock (_gate) return _duplexMode; } }
    internal bool LastInputHandsFree { get; private set; }
    public bool DuplexBargeInReady { get { lock (_gate) return _duplexMode && _ttsSpeaking && _reference?.Ready == true; } }
    internal DuplexReference? PlaybackReference { get { lock (_gate) return _reference; } }

    // A streaming reply may be spoken a sentence at a time. A cancelled segment
    // cannot change the text captured for the current interruption.
    internal void UpdateSpokenText(DuplexReference current, string text)
    {
        lock (_gate)
        {
            if (!_duplexMode || !ReferenceEquals(current, _reference) ||
                current.Generation != _listeningGeneration || string.IsNullOrWhiteSpace(text)) return;
            _speakingText = text;
        }
    }

    /// <summary>Retire every input belonging to the closing chat in one critical section,
    /// including manual wakes and completed transcripts still queued on the UI thread.
    /// Running desktop work has an independent lifetime.</summary>
    public void CloseConversation()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _duplexMode = _ttsSpeaking = false;
            _speakingText = "";
            _reference = null;
            CancelListening();
        }
    }

    /// <summary>Arm wake-free input only inside an explicit conversation. Waiting here
    /// does not enter Woken, reserve the audio output, or request system mute.</summary>
    public void SetDuplexMode(bool enabled)
    {
        lock (_gate)
        {
            if (_disposed || _duplexMode == enabled || enabled && (_userPaused || !_captureOnline || MeetingOwnsInput)) return;
            _duplexMode = enabled;
            _duplex.Reset();
            _ring.Clear();
            _deferPlaybackUntil = null;
            if (!enabled)
            {
                _reference = null;
                _speakingText = _interruptedText = "";
                // Also retire a finished duplex transcript whose UI callback may still
                // be queued. It must not run through the ordinary desktop-command path.
                if (_duplexInput && _state is EngineState.Woken or EngineState.Recognizing or EngineState.Showing)
                    CancelListening();
            }
        }
    }

    public void SetFastEyeMode(bool on)
    {
        lock (_gate)
        {
            if (_disposed || on && MeetingOwnsInput) return;
            _fastEyeMode = on;
        }
        Log.Info("voice engine: continuous conversation -> " + (on ? "ON (longer VAD, persistent follow-up)" : "OFF"));
    }

    public VoiceEngine(AppSettings settings)
    {
        _s = settings;
    }

    public void Start()
    {
        try
        {
            StartCapture();
        }
        catch (Exception ex)
        {
            Log.Error("capture start failed: " + ex);
            SetState(EngineState.Error, ex.Message);
            return;
        }

        _tick = new System.Threading.Timer(OnTick, null, 100, 100);
        _yieldTimer = new System.Threading.Timer(_ => CheckYield(), null, 500, 500);

        // warm up KWS model (small, ~13MB) on a background thread
        Task.Run(() =>
        {
            try
            {
                var kws = BuildKws();
                lock (_gate)
                {
                    if (_disposed) { kws.Dispose(); return; }
                    _kws = kws;
                    _kwsStream = kws.CreateStream();
                    _keywordState = EngineState.Listening;
                    SetIdleState();
                }
                Log.Info($"KWS ready: {_s.Kws.Encoder}");
            }
            catch (Exception ex)
            {
                Log.Error("KWS load failed: " + ex);
                lock (_gate)
                {
                    _keywordState = EngineState.Error;
                    SetIdleState();
                }
            }
        });

        // warm up ASR model so the first real command is fast
        Task.Run(() =>
        {
            try
            {
                var sw = Stopwatch.StartNew();
                EnsureAsr();
                Log.Info($"ASR warmed up in {sw.ElapsedMilliseconds}ms");
            }
            catch (Exception ex)
            {
                Log.Error("ASR warmup failed: " + ex);
            }
        });
    }

    // ---------------- capture ----------------

    private void StartCapture()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _capture = new WasapiCapture();
            var wf = _capture.WaveFormat;
            _sampleRate = wf.SampleRate;
            _ringMax = wf.SampleRate * 5 / 2; // 2.5s pre-roll for the wake phrase
            Log.Info($"capture device: {wf} ({wf.SampleRate}Hz, {wf.Channels}ch, {wf.BitsPerSample}bit)");
            _capture.DataAvailable += OnData;
            _capture.RecordingStopped += OnCaptureStopped;
            _capture.StartRecording();
            _captureOnline = true;
        }
    }

    private void OnCaptureStopped(object? sender, StoppedEventArgs e)
    {
        lock (_gate)
        {
            if (_disposed || !_captureOnline || !ReferenceEquals(sender, _capture)) return;
            MarkCaptureOffline();
        }
        Log.Warn("capture stopped: " + (e.Exception?.Message ?? "(no exception)"));
        Task.Delay(2000).ContinueWith(_ =>
        {
            if (_disposed) return;
            try
            {
                try { (sender as WasapiCapture)?.Dispose(); } catch { }
                StartCapture();
                lock (_gate)
                {
                    if (_disposed || !_captureOnline) return;
                    Log.Info("capture restarted");
                    ResetKws();
                    SetIdleState();
                }
            }
            catch (Exception ex) { Log.Error("capture restart failed: " + ex.Message); }
        });
    }

    private void MarkCaptureOffline()
    {
        _captureOnline = false;
        _meeting?.Finish("麦克风已断开，会议转写已停止。");
        SetDuplexMode(false);
        SetIdleState();
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        long boundary = Interlocked.Read(ref _meetingBoundary);
        if (sender is not WasapiCapture capture || !ReferenceEquals(capture, _capture)) return;
        // Ignore the WASAPI buffer itself while typing, paused or draining.
        // Process rechecks the generation after conversion for racing changes.
        lock (_gate)
        {
            if (_disposed || !_captureOnline || boundary != _meetingBoundary) return;
            if (MeetingOwnsInput && _meeting?.Accepting != true)
            {
                _inputLevel = 0;
                return;
            }
        }
        var wf = capture.WaveFormat;
        int ch = wf.Channels;
        int bytes = wf.BitsPerSample / 8;
        bool isFloat = wf.Encoding == WaveFormatEncoding.IeeeFloat;
        int frames = e.BytesRecorded / (bytes * ch);
        if (frames <= 0) return;
        var mono = new float[frames];
        for (int i = 0; i < frames; i++)
        {
            float sum = 0;
            for (int c = 0; c < ch; c++)
            {
                int off = (i * ch + c) * bytes;
                sum += isFloat ? BitConverter.ToSingle(e.Buffer, off) : BitConverter.ToInt16(e.Buffer, off) / 32768f;
            }
            mono[i] = sum / ch;
        }
        try { Process(mono, wf.SampleRate, boundary); }
        finally { Array.Clear(mono); }
    }

    // ---------------- audio processing ----------------

    private void Process(float[] mono, int sr, long? boundary = null)
    {
        if (mono.Length == 0) return;
        double sum = 0;
        for (int i = 0; i < mono.Length; i++) sum += mono[i] * mono[i];
        double rms = Math.Sqrt(sum / mono.Length);

        lock (_gate)
        {
            if (_disposed) return;
            // A buffer may have been filled on both sides of a recording-mode
            // change. Never allow its tail to enter wake detection or pre-roll.
            if (boundary.HasValue && boundary != _meetingBoundary) return;
            if (_dropBoundaryBlock) { _dropBoundaryBlock = false; return; }
            if (boundary.HasValue && !_captureOnline) return;
            if (_meeting != null)
            {
                _inputLevel = _meeting.Push(mono, sr) ? UtterancePolicy.InputLevel(rms) : 0;
                return;
            }
            if (_meetingWindow || boundary.HasValue && sr != _sampleRate) return;
            _sampleRate = sr;
            // The rest of an over-limit sentence is NOT a new command. Discard
            // it before KWS, pre-roll and hands-free onset until a real break.
            // Manual input or a new conversation resets this guard via ClearInput.
            if (_draftQuietRemaining > 0 && _state is EngineState.Listening or EngineState.Showing)
            {
                _draftQuietRemaining = rms > Math.Max(.008, _noiseFloor * 3) ? sr * 3 / 2 :
                    Math.Max(0, _draftQuietRemaining - mono.Length);
                return;
            }

            // A whole paragraph of sustained speech must not train the ambient
            // noise estimate upwards and turn a softer ending into "silence".
            if (!_ttsSpeaking && _state is EngineState.Listening or EngineState.Showing)
            {
                if (rms < _noiseFloor) _noiseFloor = rms;
                else _noiseFloor += (rms - _noiseFloor) * 0.002;
            }

            if (_userPaused || _yielding) return;

            // Wake words and manual input remain available even without a playback reference.
            if (_state is EngineState.Listening or EngineState.Showing)
            {
                if (_duplexMode)
                {
                    FeedKws(mono, sr);
                    if (CanStartInput()) DetectDuplexInput(mono, sr, rms);
                    return;
                }
                // Keep a very short post-playback tail for immediate answers. Never include
                // audio captured during TTS or before the current reply in a follow-up.
                var now = DateTime.UtcNow;
                bool afterReply = (now - _playbackEndedAt).TotalMilliseconds <= 1000;
                if (!_ttsSpeaking && (_state == EngineState.Listening || afterReply) && _ringMax > 0)
                {
                    _ring.AddRange(mono);
                    if (_ring.Count > _ringMax) _ring.RemoveRange(0, _ring.Count - _ringMax);
                    if (afterReply && rms > Math.Max(0.008, _noiseFloor * 3))
                        _postPlaybackSpeechAt = now;
                }
                FeedKws(mono, sr);
            }
            else if (_state == EngineState.Woken || _state == EngineState.Recognizing && _canResume)
            {
                _inputLevel = UtterancePolicy.InputLevel(rms);
                if (_state == EngineState.Recognizing &&
                    (_utt.Count - _lastVoiceSample > sr * 12 || ElapsedMs(DateTime.UtcNow) >= _s.Vad.LimitMs(_fastEyeMode)))
                {
                    _canResume = false;
                    return;
                }
                _utt.AddRange(mono);
                // Check every capture block, not just the block that happens to coincide
                // with a timer tick. Short answers such as “好” can otherwise disappear.
                if (rms > Math.Max(0.008, _noiseFloor * 3))
                {
                    _lastSpeechAt = DateTime.UtcNow;
                    _lastVoiceSample = _utt.Count;
                    if (_speechStartedAt == default) _speechStartedAt = _lastSpeechAt;
                    if (_state == EngineState.Recognizing) ResumeInput();
                    if (_hint == "可以接着说") SetListeningHint("");
                }
                else if (_speechStartedAt == default)
                {
                    // A long first-speech timeout must not turn the wake word
                    // and tens of seconds of silence into an ASR segment.
                    // Preserve KWS pre-roll plus the newest 250 ms for onset.
                    int prefix = _includesWake ? sr * 3 : 0;
                    if (_utt.Count > prefix + sr / 2)
                        _utt.RemoveRange(prefix, _utt.Count - prefix - sr / 4);
                }
            }
        }
    }

    private void DetectDuplexInput(float[] mono, int sr, double rms)
    {
        bool playbackOrTail = _ttsSpeaking || (DateTime.UtcNow - _playbackEndedAt).TotalMilliseconds < 110;
        if (playbackOrTail && _reference?.Ready != true)
        {
            // A sentence boundary can still have a usable reference. Otherwise
            // preserve the conservative post-playback gap.
            _ring.Clear();
            _duplex.Reset();
            return;
        }
        _ring.AddRange(mono);
        // The threshold may be crossed midway through a capture block. Preserve
        // the beginning of that block plus the preceding evidence windows.
        int keep = Math.Max(sr * (playbackOrTail ? 200 : 280) / 1000,
            Math.Min(sr / 2, mono.Length + sr * (_s.DuplexNoiseGuard ? 160 : 120) / 1000));
        if (_ring.Count > keep) _ring.RemoveRange(0, _ring.Count - keep);
        if (!_duplex.Detect(mono, sr, _noiseFloor, playbackOrTail, _reference, _s.DuplexNoiseGuard)) return;

        // Preserve the user's first syllable. Only the microphone pre-roll is copied here.
        var onset = _ring.ToArray();
        StartInput(includesWake: false, followUp: false);
        _duplexInput = true;
        _interruptedText = playbackOrTail ? _reference!.PlayedText : "";
        _utt.AddRange(onset);
        _lastVoiceSample = _utt.Count;
        _speechStartedAt = _wakeAt;
        _inputLevel = UtterancePolicy.InputLevel(rms);
        PrewarmAsr();
        RaiseState(EngineState.Woken, "我在听…");
    }

    private void FeedKws(float[] mono, int sr)
    {
        if (_kws == null || _kwsStream == null) return;
        try
        {
            _kwsStream.AcceptWaveform(sr, mono);
            while (_kws.IsReady(_kwsStream)) _kws.Decode(_kwsStream);
            var r = _kws.GetResult(_kwsStream);
            if (!string.IsNullOrEmpty(r.Keyword))
            {
                BeginWake(manual: false);
            }
        }
        catch (Exception ex)
        {
            Log.Error("KWS feed error: " + ex.Message);
        }
    }

    private void ResetKws()
    {
        try
        {
            if (_kws != null && _kwsStream != null) _kws.Reset(_kwsStream);
        }
        catch { }
    }

    // ---------------- state transitions ----------------

    // Access only under _gate. Each input owns a generation, including a second
    // attempt after an empty transcript. In-flight ASR may finish but cannot publish.
    private void ClearInput()
    {
        _listeningGeneration++;
        _segments = default;
        _lastVoiceSample = 0;
        _draftQuietRemaining = 0;
        _canResume = false;
        _hint = "";
        _duplex.Reset();
        _deferPlaybackUntil = null;
        _duplexInput = false;
        _interruptedText = "";
        _inputLevel = 0;
        _followUp = _includesWake = false;
        _followUpWaitMs = 0;
        _speechStartedAt = default;
        _lastPartialText = "";
        _lastPartial = _lastPartialTextAt = _lastPartialRequestedAt = default;
        _playbackEndedAt = _postPlaybackSpeechAt = default;
        _utt.Clear();
        _ring.Clear();
    }

    private void StartInput(bool includesWake, bool followUp, int waitMs = 0)
    {
        var now = DateTime.UtcNow;
        bool postPlayback = followUp && (now - _playbackEndedAt).TotalMilliseconds <= 1000;
        int keep = includesWake ? _ring.Count : postPlayback ? Math.Min(_ring.Count, _sampleRate / 4) : 0;
        bool immediateAnswer = postPlayback && keep > 0 && (now - _postPlaybackSpeechAt).TotalMilliseconds <= 250;
        var audio = keep > 0 ? _ring.GetRange(_ring.Count - keep, keep) : null;
        ClearInput();
        _state = EngineState.Woken;
        _includesWake = includesWake;
        _followUp = followUp;
        _followUpWaitMs = waitMs;
        _wakeAt = _lastSpeechAt = now;
        if (audio != null) _utt.AddRange(audio);
        if (immediateAnswer) { _speechStartedAt = now; _lastVoiceSample = _utt.Count; }
        ResetKws();
    }

    private void PrewarmAsr()
    {
        Interlocked.Exchange(ref _lastAsrUseTicks, DateTime.UtcNow.Ticks);
        if (_asrReady) return;
        _ = Task.Run(() =>
        {
            try { EnsureAsr(); }
            catch (Exception ex) { Log.Warn("ASR prewarm failed: " + ex.Message); }
        });
    }

    private void BeginWake(bool manual)
    {
        bool bargeIn = _ttsSpeaking || _assistantWorking;
        // No wake-phrase pre-roll on a tray click or during speech playback.
        StartInput(includesWake: !manual && !bargeIn, followUp: false);
        if (!manual && _duplexMode && _ttsSpeaking) _interruptedText = _speakingText;
        _wakeCount++;
        Log.Info($"{(manual ? "MANUAL WAKE" : bargeIn ? "BARGE-IN WAKE" : "WAKE")} #{_wakeCount} (noiseFloor={_noiseFloor:0.0000})");
        PrewarmAsr();
        RaiseState(EngineState.Woken, "我在听…");
    }

    /// <summary>Start a real command from the tray without a wake phrase.</summary>
    public bool BeginManualListening()
    {
        lock (_gate)
        {
            if (!CanStartInput())
                return false;
            BeginWake(manual: true);
            return true;
        }
    }

    /// <summary>Discard any unsubmitted input, including a pending ASR result.</summary>
    public void CancelListening()
    {
        lock (_gate)
        {
            if (_disposed) return;
            ClearInput();
            ResetKws();
            if (_state is not (EngineState.Woken or EngineState.Recognizing or EngineState.Showing)) return;
            SetIdleState();
        }
    }

    // Explicit replay may take back an empty follow-up, never a question already in progress.
    internal bool TryLeaveIdleFollowUp()
    {
        lock (_gate)
        {
            if (_disposed || _state != EngineState.Woken || !_followUp || _speechStartedAt != default ||
                _lastPartialText.Length != 0 || MeetingOwnsInput) return false;
            CancelListening();
            return true;
        }
    }

    /// <summary>Start listening after a reply, without requiring another wake word.</summary>
    public bool BeginFollowUp(int waitMs = 0)
    {
        lock (_gate)
        {
            if (!CanStartInput() || _ttsSpeaking || _assistantWorking || _duplexMode) return false;

            int wait = waitMs > 0 ? waitMs : _s.FollowUpWaitMs > 0 ? _s.FollowUpWaitMs : 5000;
            StartInput(includesWake: false, followUp: true, wait);
            PrewarmAsr();
            Log.Info($"FOLLOW-UP #{++_followUpCount} listening started (no wake word; wait={wait}ms)");
            RaiseState(EngineState.Woken, "继续聆听…");
            return true;
        }
    }

    private void OnTick(object? _)
    {
        try
        {
            lock (_gate)
            {
                if (_disposed || _meeting != null) return;
                var now = DateTime.UtcNow;
                if (!_meetingWindow && _state == EngineState.Woken)
                    TickInput(now);
                else if (_state == EngineState.Showing && !_assistantWorking &&
                         (now - _showAt).TotalMilliseconds > _s.OverlayMs)
                {
                    _state = EngineState.Listening;
                    ResetKws();
                    RaiseState(_state, "监听中");
                }
            }

            // 空闲卸载：ASR 常驻要 ~400-500MB，闲置一段时间就释放；下次识别 EnsureAsr() 再懒加载（约 0.9s）。
            if (_s.AsrIdleMinutes > 0 && _asrReady && Volatile.Read(ref _asrIdleBusy) == 0
                && (DateTime.UtcNow.Ticks - Interlocked.Read(ref _lastAsrUseTicks)) / (double)TimeSpan.TicksPerMinute > _s.AsrIdleMinutes)
            {
                _ = Task.Run(UnloadAsrIfIdle);
            }
        }
        catch (Exception ex)
        {
            Log.Error("tick error: " + ex.Message);
        }
    }

    // Called by the 100 ms timer under _gate. Only the asynchronous ASR worker
    // touches the model. A timer tick therefore never waits for transcription.
    private void TickInput(DateTime now)
    {
        var vad = _s.Vad;
        if (_speechStartedAt == default)
        {
            if (!UtterancePolicy.WaitExpired((now - _wakeAt).TotalMilliseconds,
                    _followUp, _fastEyeMode, _followUpWaitMs, vad)) return;
            if (_followUp)
            {
                Log.Info($"FOLLOW-UP timeout: no speech in {_followUpWaitMs}ms -> end");
                CancelListening();
            }
            else CancelUtterance("没听清，再叫一次我吧");
            return;
        }

        double duration = ElapsedMs(now);
        double silence = (now - _lastSpeechAt).TotalMilliseconds;
        int limit = vad.LimitMs(_fastEyeMode);
        bool fresh = _lastPartialTextAt >= _lastSpeechAt;
        int endpoint = Endpoint(fresh ? _lastPartialText : "");
        // Give a late punctuation probe a short chance to spot an unfinished
        // clause. Never extend the configured cap waiting for the model.
        if (!fresh && _partialBusy != 0) endpoint += 350;

        if (silence >= endpoint || duration >= limit)
        {
            bool capped = duration >= limit && silence < endpoint;
            Log.Info($"end of utterance: silence={silence:0}ms dur={duration:0}ms endpoint={endpoint}ms reason={(capped ? "limit" : "pause")}");
            FinishUtterance(capped);
            return;
        }
        SetListeningHint(limit - duration <= 10000 ? $"还可说 {Math.Ceiling((limit - duration) / 1000)} 秒" :
            silence >= 850 && endpoint >= 2000 ? "可以接着说" : "");

        // A long thinking pause has no new words to decode.
        bool partialDue = !fresh && (now - _lastPartial).TotalMilliseconds >= (duration < 3000 ? 700 : 1050);
        bool silenceProbe = silence >= 130 && _lastPartialRequestedAt < _lastSpeechAt;
        if (_asrReady && (partialDue || silenceProbe) && _utt.Count >= _sampleRate / 3)
            TryPartial(now);
    }

    private double ElapsedMs(DateTime now) => (now - _speechStartedAt).TotalMilliseconds;

    private int Endpoint(string text) => UtterancePolicy.EndpointMs(_s.Vad, _fastEyeMode, _duplexMode, text,
        (_lastSpeechAt - _speechStartedAt).TotalMilliseconds);

    private void SetListeningHint(string text)
    {
        if (text == _hint) return;
        _hint = text;
        ListeningHint?.Invoke(text);
    }

    private void ResumeInput()
    {
        // Keep the same turn, onset, pre-roll and limit. Supersede just the
        // in-flight final decode so it cannot publish after the next pause.
        _finalAttempt++;
        _canResume = false;
        _state = EngineState.Woken;
        _hint = "";
        RaiseState(EngineState.Woken, "继续收音");
        if (_lastPartialText.Length != 0) PartialText?.Invoke(_lastPartialText);
    }

    private float[] SnapshotAudio()
    {
        // Do not waste ASR work on e.g. ten seconds of "let me think" silence.
        int length = _lastVoiceSample > 0 ? Math.Min(_utt.Count, _lastVoiceSample + _sampleRate / 3) : _utt.Count;
        float[] snapshot = new float[length];
        _utt.CopyTo(0, snapshot, 0, length);
        return snapshot;
    }

    private bool IsCurrent(long generation, EngineState expected)
    {
        lock (_gate)
            return !_disposed && !MeetingOwnsInput && !_userPaused && !_yielding && generation == _listeningGeneration && _state == expected;
    }

    private void TryPartial(DateTime capturedAt)
    {
        if (Interlocked.CompareExchange(ref _partialBusy, 1, 0) != 0) return;
        _lastPartialRequestedAt = _lastPartial = capturedAt;
        var snapshot = SnapshotAudio();
        var segments = _segments;
        int sr = _sampleRate;
        long generation = _listeningGeneration;
        bool includesWake = _includesWake;

        _ = Task.Run(async () =>
        {
            try
            {
                await _asrLock.WaitAsync();
                UtteranceSegments.Snapshot decoded;
                try
                {
                    if (!_asrReady || !IsCurrent(generation, EngineState.Woken)) return;
                    decoded = segments.Decode(snapshot, sr, (samples, rate) =>
                        IsCurrent(generation, EngineState.Woken) ? TranscribeUnlocked(samples, rate) : "");
                }
                finally { _asrLock.Release(); }

                if (decoded.Missing) return;
                string clean = UtterancePolicy.Command(decoded.Text, includesWake, _s.WakeWord);
                if (clean.Length == 0) return;
                lock (_gate)
                {
                    if (!IsCurrent(generation, EngineState.Woken)) return;
                    if (decoded.Consumed > 0)
                    {
                        _segments = decoded.Stable;
                        _utt.RemoveRange(0, decoded.Consumed);
                        _lastVoiceSample -= decoded.Consumed;
                    }
                    // A partial may be displayed while the speaker continues, but only
                    // a snapshot covering the newest speech can shorten the silence.
                    _lastPartialText = clean;
                    _lastPartialTextAt = capturedAt;
                    PartialText?.Invoke(clean);
                }
            }
            catch (Exception ex) { Log.Warn("partial asr failed: " + ex.Message); }
            finally { Interlocked.Exchange(ref _partialBusy, 0); }
        });
    }

    private void FinishUtterance(bool capped)
    {
        long generation = _listeningGeneration;
        int attempt = ++_finalAttempt;
        var segments = _segments;
        _canResume = !capped;
        _state = EngineState.Recognizing;
        _inputLevel = 0;
        float[] snapshot = SnapshotAudio();
        int sr = _sampleRate;
        bool Current()
        {
            lock (_gate) return attempt == _finalAttempt && IsCurrent(generation, EngineState.Recognizing);
        }
        LastSpeechEndUtcMs = new DateTimeOffset(_lastSpeechAt).ToUnixTimeMilliseconds();
        LastUtteranceFinishedUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        RaiseState(EngineState.Recognizing, "正在识别…");
        Log.Info($"recognizing {snapshot.Length / (double)sr:0.0}s of audio");
        _ = Task.Run(async () =>
        {
            UtteranceSegments.Snapshot decoded;
            try
            {
                await _asrLock.WaitAsync();
                try
                {
                    if (!Current()) return;
                    EnsureAsr();
                    if (!_asrReady) throw new InvalidOperationException("ASR model unavailable");
                    decoded = segments.Decode(snapshot, sr, (samples, rate) =>
                        Current() ? TranscribeUnlocked(samples, rate) : "");
                }
                finally { _asrLock.Release(); }
            }
            catch (Exception ex)
            {
                Log.Error("final asr failed: " + ex);
                lock (_gate)
                {
                    if (Current())
                        CancelUtterance("语音识别失败，请检查本地模型");
                }
                return;
            }

            lock (_gate)
            {
                if (!Current()) return;
                _canResume = false;
                CompleteDecode(generation, decoded, capped, DateTime.UtcNow);
            }
        });
    }

    private void CompleteDecode(long generation, UtteranceSegments.Snapshot decoded, bool capped, DateTime now)
    {
        if (!IsCurrent(generation, EngineState.Recognizing)) return;
        string clean = UtterancePolicy.Command(decoded.Text, _includesWake, _s.WakeWord);
        if (decoded.Missing || capped || clean.Length > 4096)
        {
            // A hard cut may have lost a trailing negation or correction. Keep
            // a readable local draft, never route the fragment as an action.
            var reason = decoded.Missing ? "有一段没听清" : capped ? "本次收音已达上限" : "这段话太长";
            if (clean.Length == 0)
            {
                CancelUtterance(reason + "，请再说一次");
                _draftQuietRemaining = _sampleRate * 3 / 2;
                return;
            }
            ClearInput();
            _draftQuietRemaining = _sampleRate * 3 / 2;
            ResetKws();
            _state = EngineState.Showing;
            _showAt = now;
            DraftReady?.Invoke(clean, reason);
            RaiseState(EngineState.Showing, reason);
            return;
        }
        // A cold recognizer can miss the partial probe. Re-evaluate the final
        // sentence once before treating a hesitation as a completed command.
        if (clean.Length != 0 && (now - _lastSpeechAt).TotalMilliseconds < Endpoint(clean) &&
            ElapsedMs(now) < _s.Vad.LimitMs(_fastEyeMode))
        {
            _lastPartialText = clean;
            _lastPartialTextAt = now;
            ResumeInput();
            return;
        }
        AcceptTranscript(generation, decoded.Text);
    }

    private void AcceptTranscript(long generation, string text)
    {
        if (!IsCurrent(generation, EngineState.Recognizing)) return;
        string clean = UtterancePolicy.Command(text, _includesWake, _s.WakeWord);
        if (IsPlaybackCopy(clean))
        {
            ClearInput();
            SetIdleState();
            return;
        }
        if (_duplexInput)
        {
            // The short speech detector can fire before KWS recognizes the entire phrase.
            // Do not strip a standalone greeting or the subject of an ordinary sentence.
            if (clean.StartsWith("你好小") || clean.StartsWith("你好，小") ||
                !string.IsNullOrWhiteSpace(_s.WakeWord) && clean.StartsWith(_s.WakeWord, StringComparison.OrdinalIgnoreCase))
                clean = UtterancePolicy.Command(clean, true, _s.WakeWord);
            if (clean.Length == 0)
            {
                ClearInput();
                SetIdleState();
                return;
            }
        }
        if (clean.Length == 0)
        {
            if (_includesWake || (_followUp && _fastEyeMode))
            {
                // Pure wake phrase, or noise in a continuous session. The next segment
                // contains no keyword, so preserve its beginning exactly as spoken.
                StartInput(includesWake: false, followUp: _followUp, _followUpWaitMs);
                RaiseState(EngineState.Woken, _followUp ? "继续聆听…" : "我在听…");
            }
            else CancelUtterance(_followUp ? "没听清，先结束续听。" : "没听清，再说一次吧");
            return;
        }

        // Normal conversations use the model's semantic end decision. Only a
        // continuous conversation uses a local stop phrase.
        if (_fastEyeMode && !_duplexMode && FollowUp.LooksLikeStopWord(clean, _s.FollowUpStopWords))
        {
            _fastEyeMode = false;
            CancelUtterance("已结束连续对话");
            FastEyeStopped?.Invoke();
            return;
        }

        _followUp = false;
        LastInputHandsFree = _duplexInput;
        _duplexInput = _duplexMode; // Includes explicit wakes whose final text is now queued for this chat.
        _interruptedText = "";
        _followUpWaitMs = 0;
        _utt.Clear();
        _segments = default;
        _lastVoiceSample = 0;
        _state = EngineState.Showing;
        _showAt = DateTime.UtcNow;
        FinalText?.Invoke(clean);
        RaiseState(EngineState.Showing, clean);
    }

    private bool IsPlaybackCopy(string text)
    {
        if (_interruptedText.Length == 0) return false;
        var words = FollowUp.NormalizeStopText(text);
        return words.Length >= 3 && FollowUp.NormalizeStopText(_interruptedText).Contains(words, StringComparison.Ordinal);
    }

    private void CancelUtterance(string message)
    {
        ClearInput();
        _state = EngineState.Showing;
        _showAt = DateTime.UtcNow;
        Notice?.Invoke(message);
        RaiseState(EngineState.Showing, message);
    }

    public static string StripWakeWord(string text) => UtterancePolicy.Command(text, includesWake: true);

    // ---------------- ASR helpers ----------------

    private void EnsureAsr()
    {
        if (_asrReady) return;
        lock (_asrInitLock)
        {
            if (_asrReady || _disposed) return;
            if (!File.Exists(_s.Asr.Model) || !File.Exists(_s.Asr.Tokens))
            {
                Log.Warn("ASR model not present yet: " + _s.Asr.Model);
                return;
            }
            var sw = Stopwatch.StartNew();
            var cfg = new OfflineRecognizerConfig();
            cfg.FeatConfig.SampleRate = 16000;
            cfg.FeatConfig.FeatureDim = 80;
            cfg.ModelConfig.SenseVoice.Model = _s.Asr.Model;
            cfg.ModelConfig.SenseVoice.Language = _s.Asr.Language;
            cfg.ModelConfig.SenseVoice.UseInverseTextNormalization = _s.Asr.UseItn ? 1 : 0;
            cfg.ModelConfig.Tokens = _s.Asr.Tokens;
            cfg.ModelConfig.NumThreads = _s.Asr.NumThreads;
            cfg.ModelConfig.Provider = "cpu";
            cfg.ModelConfig.Debug = 0;
            cfg.DecodingMethod = "greedy_search";
            _asr = new OfflineRecognizer(cfg);
            _asrReady = true;
            Interlocked.Exchange(ref _lastAsrUseTicks, DateTime.UtcNow.Ticks);
            Log.Info($"ASR loaded in {sw.ElapsedMilliseconds}ms: {_s.Asr.Model}");
        }
    }

    private string TranscribeUnlocked(float[] samples, int sr)
    {
        if (_asr == null) return "";
        var st = _asr.CreateStream();
        try
        {
            st.AcceptWaveform(sr, samples);
            _asr.Decode(st);
            return (st.Result.Text ?? "").Trim();
        }
        finally
        {
            st.Dispose();
            Interlocked.Exchange(ref _lastAsrUseTicks, DateTime.UtcNow.Ticks);
        }
    }

    /// <summary>Idle-unload the SenseVoice recognizer; the next utterance reloads it lazily via EnsureAsr().</summary>
    private async Task UnloadAsrIfIdle()
    {
        if (Interlocked.CompareExchange(ref _asrIdleBusy, 1, 0) != 0) return;
        try
        {
            if (!_asrReady || _s.AsrIdleMinutes <= 0) return;
            double idle = (DateTime.UtcNow.Ticks - Interlocked.Read(ref _lastAsrUseTicks)) / (double)TimeSpan.TicksPerMinute;
            if (idle <= _s.AsrIdleMinutes) return;
            if (!await _asrLock.WaitAsync(0)) return; // busy recognizing: try again on a later tick
            try
            {
                if (!_asrReady) return;
                idle = (DateTime.UtcNow.Ticks - Interlocked.Read(ref _lastAsrUseTicks)) / (double)TimeSpan.TicksPerMinute;
                if (idle <= _s.AsrIdleMinutes) return;
                var asr = _asr;
                _asr = null;
                _asrReady = false;
                try { asr?.Dispose(); } catch { }
                Log.Info($"ASR unloaded after {idle:0.0} min idle (working set {Environment.WorkingSet / (1024 * 1024)} MB)");
            }
            finally { _asrLock.Release(); }
        }
        catch (Exception ex) { Log.Warn("ASR idle unload failed: " + ex.Message); }
        finally { Interlocked.Exchange(ref _asrIdleBusy, 0); }
    }

    // ---------------- KWS creation ----------------

    private KeywordSpotter BuildKws()
    {
        var cfg = new KeywordSpotterConfig();
        cfg.FeatConfig.SampleRate = 16000;
        cfg.FeatConfig.FeatureDim = 80;
        cfg.ModelConfig.Transducer.Encoder = _s.Kws.Encoder;
        cfg.ModelConfig.Transducer.Decoder = _s.Kws.Decoder;
        cfg.ModelConfig.Transducer.Joiner = _s.Kws.Joiner;
        cfg.ModelConfig.Tokens = _s.Kws.Tokens;
        cfg.ModelConfig.NumThreads = _s.Kws.NumThreads;
        cfg.ModelConfig.Provider = "cpu";
        cfg.ModelConfig.Debug = 0;
        cfg.KeywordsFile = _s.KeywordsFile;
        cfg.KeywordsScore = _s.Kws.Score;
        cfg.KeywordsThreshold = _s.Kws.Threshold;
        cfg.MaxActivePaths = 4;
        cfg.NumTrailingBlanks = 2;
        return new KeywordSpotter(cfg);
    }

    // ---------------- yielding to other microphone users ----------------

    private void CheckYield()
    {
        // 现在默认「完全共享麦克风」：不因任何其他应用占麦而暂停 KWS、也不抢麦/打断它。
        // 只有用户显式把旧开关 yieldToOtherMicApps 设成 true 才启用旧的让路行为。
        if (_disposed || !_s.YieldToOtherMicApps) return;
        bool other = false;
        string hits = "";
        try
        {
            using var en = new MMDeviceEnumerator();
            var dev = en.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console);
            var mgr = dev.AudioSessionManager;
            mgr.RefreshSessions();
            var names = new List<string>();
            var only = _s.YieldOnlyProcesses;
            for (int i = 0; i < mgr.Sessions.Count; i++)
            {
                var ss = mgr.Sessions[i];
                int pid = 0;
                try { pid = (int)ss.GetProcessID; } catch { }
                if (ss.State != AudioSessionState.AudioSessionStateActive || pid == 0 || pid == _myPid) continue;
                if (!_s.YieldToOtherMicApps) continue;
                string pname = "";
                try { pname = System.Diagnostics.Process.GetProcessById(pid).ProcessName; } catch { }
                // 只对名单里的程序让路（默认 settings.json: 闪电说）。录屏软件、会议软件等
                // 与 VoiceWake 共用 WASAPI 共享模式麦克风，不需要停顿。
                if (only != null && only.Length > 0 &&
                    !only.Any(x => string.Equals(x?.Trim(), pname, StringComparison.OrdinalIgnoreCase))) continue;
                names.Add(string.IsNullOrEmpty(pname) ? $"pid={pid}" : $"{pname} (pid={pid})");
            }
            other = names.Count > 0;
            hits = string.Join(", ", names);
        }
        catch { return; }

        lock (_gate)
        {
            if (_disposed || !_s.YieldToOtherMicApps) return;
            if (other == _yielding) return;
            if (_state is not (EngineState.Listening or EngineState.Yielding or EngineState.Showing)) return;
            _yielding = other;
            if (other && _meeting != null)
            {
                _inputLevel = 0;
                _meeting.Finish("麦克风已让给其他应用，会议转写已停止。");
            }
            _duplex.Reset();
            _ring.Clear();
            ResetKws();
            Log.Info(other ? $"yield: another app is capturing the mic [{hits}] -> pausing KWS"
                           : "yield: mic is free again -> resuming KWS");
            SetState(other ? EngineState.Yielding : EngineState.Listening,
                     other ? "别的应用正在用麦克风，我先让路" : "监听中");
        }
    }

    /// <summary>旧版让路开关（默认 false = 完全共享）。保持 API 兼容；新默认下 KWS 永远继续监听。</summary>
    public void SetYieldToOtherMicApps(bool enabled)
    {
        lock (_gate)
        {
            _s.YieldToOtherMicApps = enabled;
            if (!enabled && _yielding)
            {
                _yielding = false;
                ResetKws();
                if (!_userPaused) SetIdleState();
            }
        }
        Log.Info(enabled ? "mic sharing: yield-to-other-apps re-enabled (legacy)" : "mic sharing: fully shared (never yield)");
        CheckYield();
    }

    // ---------------- pause / resume ----------------

    /// <summary>
    /// Claim playback atomically. A late reply must never override a newer wake or
    /// recognition, even when its UI event is still queued on the desktop thread.
    /// </summary>
    public bool SetTtsSpeaking(bool speaking, string? speechText = null)
    {
        lock (_gate)
        {
            if (_disposed || (speaking && (_userPaused || _yielding || MeetingOwnsInput ||
                _state is EngineState.Woken or EngineState.Recognizing or EngineState.Paused or EngineState.Yielding)))
                return false;
            if (_duplexMode && speaking && _duplex.Candidate)
            {
                // Let an onset seen just before the reply finish crossing the gate. Bound
                // the delay so isolated sounds cannot starve the pending playback.
                _deferPlaybackUntil ??= Environment.TickCount64 + 120;
                if (Environment.TickCount64 < _deferPlaybackUntil) return false;
            }
            _deferPlaybackUntil = null;
            bool played = _ttsSpeaking;
            _reference = _duplexMode && speaking ? new DuplexReference(_listeningGeneration) : null;
            _speakingText = _duplexMode && speaking ? speechText ?? "" : "";
            // During synthesis and between sentences there is no output to echo.
            // Keep listening until the player actually starts the next buffer.
            if (_duplexMode && !played) return true;
            _ttsSpeaking = speaking && !_duplexMode;
            _duplex.Reset();
            _playbackEndedAt = speaking ? default : DateTime.UtcNow;
            _postPlaybackSpeechAt = default;
            _ring.Clear();
            ResetKws();
            return true;
        }
    }

    internal async Task<bool> StartPlaybackAsync(DuplexReference reply, Action play, CancellationToken ct)
    {
        long until = Environment.TickCount64 + 120;
        while (true)
        {
            lock (_gate)
            {
                ct.ThrowIfCancellationRequested();
                if (!_duplexMode || !ReferenceEquals(_reference, reply) || _ttsSpeaking ||
                    reply.Generation != _listeningGeneration || !CanStartInput()) return false;
                if (!_duplex.Candidate || Environment.TickCount64 >= until)
                {
                    // No input can race the last check and WaveOut.Play. A failed
                    // device start leaves the gate open for a new question.
                    reply.Clear();
                    play();
                    reply.PlayedText = _speakingText;
                    _ttsSpeaking = true;
                    _duplex.Reset();
                    _ring.Clear();
                    ResetKws();
                    return true;
                }
            }
            await Task.Delay(20, ct).ConfigureAwait(false);
        }
    }

    internal void EndPlayback(DuplexReference reply)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_reference, reply) || !_ttsSpeaking) return;
            _ttsSpeaking = false;
            _playbackEndedAt = DateTime.UtcNow;
            // An onset straddling two streamed sentences still gets priority
            // over the next player. Keep only evidence backed by a fresh tap.
            if (!_duplex.Candidate || !reply.Ready)
            {
                _duplex.Reset();
                _ring.Clear();
            }
            ResetKws();
        }
    }

    /// <summary>
    /// True from the moment a command is sent until its reply arrives: keep the engine in the
    /// Showing state (with KWS available for interruptions) instead of timing out to
    /// Listening.
    /// </summary>
    public void SetAssistantWorking(bool working)
    {
        lock (_gate)
        {
            _assistantWorking = working;
            if (!working && _state == EngineState.Showing) _showAt = DateTime.UtcNow;
        }
        Log.Info("assistant working: " + (working ? "on" : "off"));
    }

    public void SetUserPaused(bool paused)
    {
        lock (_gate)
        {
            if (_disposed || _userPaused == paused) return;
            ClearInput();
            ResetKws();
            _userPaused = paused;
            if (paused) _meeting?.Finish("监听已暂停，会议转写已停止。");
            if (paused) SetDuplexMode(false);
            Log.Info(paused ? "user paused listening" : "user resumed listening");
            SetIdleState();
        }
    }

    // ---------------- helpers ----------------

    private bool CanStartInput(bool forMeeting = false) => !_disposed && _meeting == null && (forMeeting || !_meetingWindow) &&
        !_userPaused && !_yielding && _captureOnline && _keywordState == EngineState.Listening &&
        _state is EngineState.Listening or EngineState.Showing;

    // Pausing is an input policy, never evidence of a healthy device. The initial
    // StartCapture failure also leaves the endpoint timer uninitialized.
    private void SetIdleState()
    {
        if (_userPaused) SetState(EngineState.Paused, "已暂停监听");
        else if (!_captureOnline) SetState(EngineState.Error, "麦克风不可用");
        else if (_keywordState == EngineState.Error) SetState(EngineState.Error, "唤醒模型加载失败");
        else if (_keywordState == EngineState.Starting) SetState(EngineState.Starting, "正在准备唤醒模型");
        else if (_yielding) SetState(EngineState.Yielding, "别的应用正在用麦克风，我先让路");
        else SetState(EngineState.Listening, "监听中");
    }

    private void SetState(EngineState st, string detail)
    {
        lock (_gate)
        {
            if (_disposed) return;
            if (st == EngineState.Error) ClearInput();
            _state = st;
            RaiseState(st, detail);
        }
    }

    private void RaiseState(EngineState st, string detail) => StateChanged?.Invoke(st, detail);

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _meeting?.Abandon();
            _meeting = null;
            _duplexMode = false;
            _reference = null;
            _speakingText = "";
            ClearInput();
        }
        try { _tick?.Dispose(); } catch { }
        try { _yieldTimer?.Dispose(); } catch { }
        try { _capture?.StopRecording(); } catch { }
        try { _capture?.Dispose(); } catch { }
        try { _kwsStream?.Dispose(); } catch { }
        try { _kws?.Dispose(); } catch { }
        // Never free the native recognizer during Decode(). No UI callback waits
        // on this semaphore while holding _gate.
        _asrLock.Wait();
        try { lock (_asrInitLock) _asr?.Dispose(); } catch { }
        finally { _asrLock.Release(); }
    }
}
