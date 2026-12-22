using System.Diagnostics;
using System.Text.RegularExpressions;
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
/// It never requests exclusive access to the microphone and yields to other apps
/// (e.g. 闪电说) that are actively capturing.
/// </summary>
public sealed class VoiceEngine : IDisposable
{
    public event Action<EngineState, string>? StateChanged;
    public event Action<string>? PartialText;
    public event Action<string>? FinalText;
    public event Action<string>? Notice;
    /// <summary>Fast eye mode ended by a stop phrase (TrayContext must stop the watcher/menu).</summary>
    public event Action? FastEyeStopped;

    private readonly AppSettings _s;
    private readonly string _root;

    private WasapiCapture? _capture;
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
    private int _sampleRate = 48000;
    private int _ringMax;
    private double _lastRms;
    private double _noiseFloor = 0.0015;

    private EngineState _state = EngineState.Starting;
    private bool _userPaused;
    private bool _yielding;
    private volatile bool _ttsSpeaking;
    private bool _assistantWorking;
    private bool _followUp;
    private bool _fastEyeMode;
    private int _followUpWaitMs;
    private int _followUpCount;
    private bool _speechSeen;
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
    private bool _disposed;

    /// <summary>UTC ms of the last voice sample of the last finished utterance (for latency telemetry).</summary>
    public long LastSpeechEndUtcMs { get; private set; }
    public long LastUtteranceFinishedUtcMs { get; private set; }

    public EngineState State { get { lock (_gate) return _state; } }
    public bool UserPaused => _userPaused;
    public bool FollowUpActive { get { lock (_gate) return _followUp; } }
    public bool FastEyeMode { get { lock (_gate) return _fastEyeMode; } }
    public void SetFastEyeMode(bool on)
    {
        lock (_gate) _fastEyeMode = on;
        Log.Info("voice engine: fast-eye mode -> " + (on ? "ON (longer VAD, persistent follow-up)" : "OFF"));
    }

    public VoiceEngine(AppSettings settings)
    {
        _s = settings;
        _root = AppPaths.Root;
        _ringMax = 0;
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
                _kws = BuildKws();
                _kwsStream = _kws.CreateStream();
                SetState(EngineState.Listening, "监听中");
                Log.Info($"KWS ready: {_s.Kws.Encoder}");
            }
            catch (Exception ex)
            {
                Log.Error("KWS load failed: " + ex);
                SetState(EngineState.Error, "唤醒模型加载失败: " + ex.Message);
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
        _capture = new WasapiCapture();
        var wf = _capture.WaveFormat;
        _sampleRate = wf.SampleRate;
        _ringMax = wf.SampleRate * 5 / 2; // 2.5s pre-roll so the whole wake phrase is kept for ASR
        Log.Info($"capture device: {wf} ({wf.SampleRate}Hz, {wf.Channels}ch, {wf.BitsPerSample}bit)");
        _capture.DataAvailable += OnData;
        _capture.RecordingStopped += OnCaptureStopped;
        _capture.StartRecording();
    }

    private void OnCaptureStopped(object? sender, StoppedEventArgs e)
    {
        if (_disposed || _userPaused) return;
        Log.Warn("capture stopped: " + (e.Exception?.Message ?? "(no exception)"));
        if (e.Exception != null)
        {
            SetState(EngineState.Error, "麦克风中断，正在重连…");
            Task.Delay(2000).ContinueWith(_ =>
            {
                if (_disposed) return;
                try
                {
                    try { _capture?.Dispose(); } catch { }
                    StartCapture();
                    ResetKws();
                    Log.Info("capture restarted");
                    if (!_yielding) SetState(EngineState.Listening, "监听中");
                }
                catch (Exception ex) { Log.Error("capture restart failed: " + ex.Message); SetState(EngineState.Error, ex.Message); }
            });
        }
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        var wf = _capture!.WaveFormat;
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
        Process(mono, wf.SampleRate);
    }

    // ---------------- audio processing ----------------

    private void Process(float[] mono, int sr)
    {
        _sampleRate = sr;
        double sum = 0;
        for (int i = 0; i < mono.Length; i++) sum += mono[i] * mono[i];
        double rms = Math.Sqrt(sum / mono.Length);

        lock (_gate)
        {
            if (_disposed) return;

            // adaptive noise floor: drops fast, rises slowly
            if (rms < _noiseFloor) _noiseFloor = rms;
            else _noiseFloor += (rms - _noiseFloor) * 0.002;

            if (_userPaused || _yielding) return;

            // Wake-word KWS stays alive while the assistant speaks or works: saying the wake
            // phrase then is an explicit barge-in (handled by TrayContext: stop TTS / cancel the
            // current DSH turn). The ordinary 2.5s pre-roll is only collected when truly idle.
            bool canKws = _state == EngineState.Listening ||
                          (_state == EngineState.Showing && (_assistantWorking || _ttsSpeaking));
            if (canKws)
            {
                if (_state == EngineState.Listening && !_ttsSpeaking && _ringMax > 0)
                {
                    _ring.AddRange(mono);
                    if (_ring.Count > _ringMax) _ring.RemoveRange(0, _ring.Count - _ringMax);
                }
                FeedKws(mono, sr);
            }
            else if (_state == EngineState.Woken)
            {
                _utt.AddRange(mono);
                _lastRms = rms;
            }
        }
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
                _kws.Reset(_kwsStream);
                BeginWake();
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

    private void BeginWake()
    {
        // called under _gate from audio thread
        bool bargeIn = _ttsSpeaking || _assistantWorking;
        _wakeCount++;
        _followUp = false;
        _followUpWaitMs = 0;
        _state = EngineState.Woken;
        _wakeAt = DateTime.UtcNow;
        _lastSpeechAt = DateTime.UtcNow;
        _speechSeen = false;
        _lastRms = 0;
        _utt.Clear();
        _lastPartialText = "";
        _lastPartialTextAt = DateTime.MinValue;
        _lastPartialRequestedAt = DateTime.MinValue;
        if (bargeIn) _ring.Clear();                  // old pre-roll may hold TTS / previous turn audio
        else _utt.AddRange(_ring);                   // normal: include the wake phrase's pre-roll
        _lastPartial = DateTime.MinValue;
        Log.Info($"{(bargeIn ? "BARGE-IN WAKE" : "WAKE")} #{_wakeCount} keyword matched (noiseFloor={_noiseFloor:0.0000})");

        // 空闲卸载过的 ASR：趁用户说话这几秒先在后台预热回来，别等说完了再等 ~0.8s 的加载。
        Interlocked.Exchange(ref _lastAsrUseTicks, DateTime.UtcNow.Ticks);
        _ = Task.Run(() =>
        {
            try { EnsureAsr(); }
            catch (Exception ex) { Log.Warn("ASR prewarm on wake failed: " + ex.Message); }
        });

        RaiseState(EngineState.Woken, "我在听…");
    }

    /// <summary>
    /// 模型回复带续听标记、且回复播放结束后，由 TrayContext 调用：不经过唤醒词，直接把引擎切到
    /// Woken（聆听中）。5 秒内没有语音或用户说「不用了 / 算了」等停止词就结束；说了后续指令则
    /// 照常识别并投递给同一个语音会话。
    /// </summary>
    public bool BeginFollowUp(int waitMs = 0)
    {
        var effectiveWait = waitMs > 0 ? waitMs : (_s.FollowUpWaitMs > 0 ? _s.FollowUpWaitMs : 5000);
        lock (_gate)
        {
            if (_disposed || _userPaused || _yielding || _ttsSpeaking)
            {
                Log.Info($"follow-up not started: busy (paused={_userPaused}, yielding={_yielding}, tts={_ttsSpeaking})");
                return false;
            }
            if (_state != EngineState.Listening && _state != EngineState.Showing)
            {
                Log.Info($"follow-up not started: state={_state}");
                return false;
            }
            _followUpCount++;
            _followUp = true;
            _followUpWaitMs = effectiveWait;
            _state = EngineState.Woken;
            _wakeAt = DateTime.UtcNow;
            _lastSpeechAt = DateTime.UtcNow;
            _speechSeen = false;
            _lastRms = 0;
            _utt.Clear();
            _ring.Clear();
            _lastPartialText = "";
            _lastPartialTextAt = DateTime.MinValue;
            _lastPartialRequestedAt = DateTime.MinValue;
            _lastPartial = DateTime.MinValue;
        }

        ResetKws();
        Interlocked.Exchange(ref _lastAsrUseTicks, DateTime.UtcNow.Ticks);
        _ = Task.Run(() =>
        {
            try { EnsureAsr(); }
            catch (Exception ex) { Log.Warn("ASR prewarm on follow-up failed: " + ex.Message); }
        });
        Log.Info($"FOLLOW-UP #{_followUpCount} listening started (no wake word; wait={effectiveWait}ms)");
        RaiseState(EngineState.Woken, "继续聆听…");
        return true;
    }

    private void OnTick(object? _)
    {
        try
        {
            EngineState st;
            lock (_gate) st = _state;

            if (st == EngineState.Woken)
            {
                DateTime now = DateTime.UtcNow;
                double noise, rms;
                bool speech;
                double dur, silence;
                bool followUp;
                bool fastEye;
                int followUpWait;
                string lastPartialText;
                bool partialFresh;
                DateTime lastSpeechAt;
                lock (_gate)
                {
                    if (_state != EngineState.Woken) return;
                    noise = _noiseFloor;
                    rms = _lastRms;
                    speech = _speechSeen;
                    dur = (now - _wakeAt).TotalMilliseconds;
                    silence = (now - _lastSpeechAt).TotalMilliseconds;
                    followUp = _followUp;
                    fastEye = _fastEyeMode;
                    followUpWait = _followUpWaitMs > 0 ? _followUpWaitMs : 5000;
                    lastPartialText = _lastPartialText;
                    partialFresh = _lastPartialTextAt >= _lastSpeechAt && _lastPartialTextAt != DateTime.MinValue;
                    lastSpeechAt = _lastSpeechAt;
                }
                int normalSilence = fastEye ? _s.Vad.FastEyeSilenceMs : _s.Vad.SilenceMs;
                int earlySilence = fastEye ? _s.Vad.FastEyeEarlySilenceMs : _s.Vad.EarlySilenceMs;
                int endpointSilence = normalSilence;
                if (earlySilence > 0 && partialFresh && LooksLikeCompleteSentence(lastPartialText))
                    endpointSilence = Math.Min(endpointSilence, earlySilence);

                double thr = Math.Max(0.008, noise * 3.0);
                if (rms > thr && rms > 0.006)
                {
                    lock (_gate)
                    {
                        if (!_speechSeen) Log.Info($"speech start (rms={rms:0.0000}, thr={thr:0.0000})");
                        _speechSeen = true;
                        _lastSpeechAt = now;
                    }
                    speech = true;
                    silence = 0;
                }

                // The normal cadence is 1s. When voice just stopped, ask for one fresh partial
                // immediately: if it ends a sentence, the early endpoint below uses EarlySilenceMs.
                bool partialDue = (now - _lastPartial).TotalMilliseconds > 1000;
                bool silenceProbe = silence > 130 && silence < normalSilence && _lastPartialRequestedAt < lastSpeechAt;
                if (speech && (partialDue || silenceProbe) && _asrReady && _utt.Count > sr20ms)
                {
                    _lastPartial = now;
                    TryPartial();
                }

                if (speech && silence > endpointSilence)
                {
                    if (!followUp && partialFresh && LooksLikeWakeOnlyText(lastPartialText))
                    {
                        // The user said just the wake phrase and paused before the request.
                        // Drop that audio and keep listening; do not send "你好小yi" to the model.
                        Log.Info("wake-only partial -> keep listening for the actual command");
                        lock (_gate)
                        {
                            _speechSeen = false;
                            _lastSpeechAt = DateTime.UtcNow;
                            _wakeAt = DateTime.UtcNow;
                            _utt.Clear();
                            _lastPartialText = "";
                            _lastPartialTextAt = DateTime.MinValue;
                        }
                        _lastPartial = DateTime.MinValue;
                        return;
                    }
                    Log.Info($"end of utterance: silence={silence:0}ms dur={dur:0}ms endpoint={endpointSilence}ms");
                    FinishUtterance();
                    return;
                }
                int noSpeechTimeout = fastEye ? _s.Vad.FastEyeNoSpeechTimeoutMs : _s.Vad.NoSpeechTimeoutMs;
                if (!speech && dur > noSpeechTimeout && !(followUp && fastEye))
                {
                    if (followUp)
                    {
                        Log.Info($"FOLLOW-UP timeout: no speech in {followUpWait}ms -> end");
                        lock (_gate)
                        {
                            if (_state != EngineState.Woken) return;
                            _followUp = false;
                            _followUpWaitMs = 0;
                            _state = EngineState.Listening;
                        }
                        ResetKws();
                        RaiseState(EngineState.Listening, "监听中");
                    }
                    else
                    {
                        Log.Info("no speech after wake - cancel");
                        CancelUtterance("没听清，再叫一次我吧");
                    }
                    return;
                }
                if (dur > (fastEye ? _s.Vad.FastEyeMaxUtteranceMs : _s.Vad.MaxUtteranceMs))
                {
                    Log.Info("max utterance reached - finish");
                    FinishUtterance();
                }
            }
            else if (st == EngineState.Showing)
            {
                DateTime now = DateTime.UtcNow;
                bool working;
                double elapsed;
                lock (_gate)
                {
                    if (_state != EngineState.Showing) return;
                    working = _assistantWorking;
                    elapsed = (now - _showAt).TotalMilliseconds;
                }
                if (!working && elapsed > _s.OverlayMs)
                {
                    lock (_gate) { if (_state == EngineState.Showing) _state = EngineState.Listening; }
                    ResetKws();
                    RaiseState(EngineState.Listening, "监听中");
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

    private const int sr20ms = 960; // roughly 20ms @48k

    // ---------------- partial / final recognition ----------------

    private void TryPartial()
    {
        int busy = Interlocked.CompareExchange(ref _partialBusy, 1, 0);
        if (busy != 0) return;
        _lastPartialRequestedAt = DateTime.UtcNow;
        float[] snapshot;
        int sr;
        DateTime snapshotCapturedAt;
        lock (_gate)
        {
            if (_utt.Count < _sampleRate / 2) { Interlocked.Exchange(ref _partialBusy, 0); return; }
            snapshot = _utt.ToArray();
            sr = _sampleRate;
            snapshotCapturedAt = DateTime.UtcNow;
        }
        _ = Task.Run(async () =>
        {
            try
            {
                await _asrLock.WaitAsync();
                try
                {
                    if (!_asrReady) return;
                    var txt = TranscribeUnlocked(snapshot, sr);
                    if (!string.IsNullOrEmpty(txt))
                    {
                        var clean = StripWakeWord(txt);
                    if (!string.IsNullOrEmpty(clean) && State == EngineState.Woken)
                    {
                        lock (_gate)
                        {
                            // Only a partial captured after the latest voice frame may shortcut the
                            // endpoint. Otherwise it would be old text and could cut the user off.
                            if (State == EngineState.Woken && snapshotCapturedAt >= _lastSpeechAt)
                            {
                                _lastPartialText = clean;
                                _lastPartialTextAt = DateTime.UtcNow;
                            }
                        }
                        PartialText?.Invoke(clean);
                    }
                    }
                }
                finally { _asrLock.Release(); }
            }
            catch (Exception ex) { Log.Warn("partial asr failed: " + ex.Message); }
            finally { Interlocked.Exchange(ref _partialBusy, 0); }
        });
    }

    private void FinishUtterance()
    {
        float[] snapshot;
        int sr;
        bool wasFollowUp;
        lock (_gate)
        {
            if (_state != EngineState.Woken) return;
            wasFollowUp = _followUp;
            _state = EngineState.Recognizing;
            snapshot = _utt.ToArray();
            sr = _sampleRate;
            LastSpeechEndUtcMs = new DateTimeOffset(_lastSpeechAt).ToUnixTimeMilliseconds();
            LastUtteranceFinishedUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        }
        RaiseState(EngineState.Recognizing, "正在识别…");
        Log.Info($"recognizing {snapshot.Length / (double)sr:0.0}s of audio");
        _ = Task.Run(async () =>
        {
            string text = "";
            try
            {
                await _asrLock.WaitAsync();
                try
                {
                    EnsureAsr();
                    text = TranscribeUnlocked(snapshot, sr);
                }
                finally { _asrLock.Release(); }
            }
            catch (Exception ex)
            {
                Log.Error("final asr failed: " + ex);
            }

            var full = (text ?? "").Trim();
            var clean = StripWakeWord(full);
            Log.Info($"ASR raw=\"{full}\" => command=\"{clean}\"");

            // Pure punctuation / noise ("。", "…") is not a command: never send it to the model.
            if (!string.IsNullOrWhiteSpace(clean) && !Regex.IsMatch(clean, @"[\p{L}\p{N}]"))
            {
                Log.Info($"ASR result has no words: \"{clean}\" -> ignored");
                clean = "";
            }

            if (!wasFollowUp && (string.IsNullOrWhiteSpace(clean) || LooksLikeWakeOnlyText(full)))
            {
                // Most likely the KWS fired and the user paused after saying only the wake word
                // (possibly ASR's homophone variant). Don't send that to the model and don't make
                // the user wake again: keep this Woken turn alive for the real request.
                Log.Info("wake phrase only -> keep listening for the actual command");
                lock (_gate)
                {
                    _followUp = false;
                    _followUpWaitMs = 0;
                    _state = EngineState.Woken;
                    _wakeAt = DateTime.UtcNow;
                    _lastSpeechAt = DateTime.UtcNow;
                    _speechSeen = false;
                    _lastRms = 0;
                    _utt.Clear();
                    _ring.Clear();
                    _lastPartialText = "";
                    _lastPartialTextAt = DateTime.MinValue;
                    _lastPartialRequestedAt = DateTime.MinValue;
                }
                _lastPartial = DateTime.MinValue;
                ResetKws();
                RaiseState(EngineState.Woken, "我在听…");
                return;
            }

            if (string.IsNullOrWhiteSpace(clean))
            {
                bool fastEyeKeep;
                lock (_gate) fastEyeKeep = _fastEyeMode;
                if (fastEyeKeep)
                {
                    // Noise / a stray echo must not end the continuous Fast eye session.
                    Log.Info("FAST-EYE empty ASR -> keep listening");
                    lock (_gate)
                    {
                        _followUp = true;
                        _followUpWaitMs = _s.FollowUpWaitMs > 0 ? _s.FollowUpWaitMs : 5000;
                        _state = EngineState.Woken;
                        _wakeAt = DateTime.UtcNow;
                        _lastSpeechAt = DateTime.UtcNow;
                        _speechSeen = false;
                        _lastRms = 0;
                        _utt.Clear();
                        _ring.Clear();
                        _lastPartialText = "";
                        _lastPartialTextAt = DateTime.MinValue;
                        _lastPartialRequestedAt = DateTime.MinValue;
                    }
                    _lastPartial = DateTime.MinValue;
                    ResetKws();
                    RaiseState(EngineState.Woken, "我在听…");
                    return;
                }
                CancelUtterance(wasFollowUp ? "没听清，先结束续听。" : "没听清，再说一次吧");
                return;
            }

            bool fastEyeAtStop;
            lock (_gate) fastEyeAtStop = _fastEyeMode;
            // Normal follow-up text is always sent to the model now. The model judges the
            // context and appends END_CONVERSATION when the user clearly ends the conversation.
            // The hard-coded stop-word shortcut remains only for the continuous Fast-eye mode,
            // where "好的，停止吧" must also stop the screen watcher immediately.
            if (fastEyeAtStop && FollowUp.LooksLikeStopWord(clean, _s.FollowUpStopWords))
            {
                lock (_gate) _fastEyeMode = false;
                Log.Info($"FAST-EYE stop phrase: \"{clean}\" -> end watching/listening");
                CancelUtterance("好，Fast eye 模式停止了。");
                FastEyeStopped?.Invoke();
                return;
            }

            lock (_gate)
            {
                _followUp = false;
                _followUpWaitMs = 0;
                _state = EngineState.Showing;
                _showAt = DateTime.UtcNow;
            }
            FinalText?.Invoke(clean);
            RaiseState(EngineState.Showing, clean);
        });
    }

    /// <summary>True when a streaming ASR partial looks like the end of a full sentence.</summary>
    private static bool LooksLikeCompleteSentence(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        string t = text.TrimEnd();
        if (t.Length == 0) return false;
        char c = t[t.Length - 1];
        if (!(c is '。' or '！' or '？' or '!' or '?' or '…')) return false;
        // After the wake phrase, do not cut the user off during a short helping pause before
        // the actual request. (A misheard/missed wake residue such as “你好，小米。” is common;
        // only the real command, after StripWakeWord, may take the fast endpoint.)
        if (LooksLikeWakeOnlyText(t)) return false;
        return true;
    }

    private static bool LooksLikeWakeOnlyText(string text)
    {
        string s = Regex.Replace(text ?? "", @"[\s，,。.!！?？、…~～]", "");
        // Require the greeting prefix; otherwise a short command such as “小明是谁” starts with
        // 小 and would be misclassified. A bare exact wake word is handled by StripWakeWord
        // returning an empty command before this helper is consulted.
        if (!s.StartsWith("你好") && !s.StartsWith("您好")) return false;
        s = s.Substring(2);
        if (s.Length == 0) return true;
        // “小易17”“小明是谁”不是纯唤醒词残留；只有 小/晓 + 1~3 个汉字的短残片才算。
        return Regex.IsMatch(s, @"^[小晓][\u4e00-\u9fff]{1,3}$");
    }

    private void CancelUtterance(string message)
    {
        lock (_gate)
        {
            _followUp = false;
            _followUpWaitMs = 0;
            _state = EngineState.Showing;
            _showAt = DateTime.UtcNow;
        }
        Notice?.Invoke(message);
        RaiseState(EngineState.Showing, message);
    }

    // Matches the wake phrase, tolerating ASR homophones ("小yi/小易/小意/小义…" + the legacy spelling,
    // kept as a Unicode escape so it is not used as display/brand text) and a missing leading 你
    // (the very beginning of the wake phrase may be clipped by the streaming KWS latency).
    private static readonly Regex WakePrefix = new(
        @"(?:[你您]?\s*好\s*[，,。.、\s]*)?\s*(?:小yi|小易|小意|小义|小忆|小奕|\u5c0f\u827a|小毕|小碧|小币|小秘|小米|小蜜|小咪|小幂|小一|小依|小伊|小姨|小医)(?:同学)?\s*[，,。.、!！?？\s]*",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static string StripWakeWord(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var t = text.Trim();
        var m = WakePrefix.Match(t);
        // only strip when the wake phrase is at (or very near) the beginning of the utterance
        if (m.Success && m.Index <= 6 && m.Length > 0) t = t.Substring(m.Index + m.Length).Trim();
        return t;
    }

    // ---------------- ASR helpers ----------------

    private void EnsureAsr()
    {
        if (_asrReady) return;
        lock (_asrInitLock)
        {
            if (_asrReady) return;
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

        bool changed = false;
        lock (_gate)
        {
            if (other == _yielding) return;
            if (_state == EngineState.Woken || _state == EngineState.Recognizing) return; // never interrupt active command
            _yielding = other;
            changed = true;
            if (other)
            {
                _ring.Clear();
            }
        }
        if (!changed) return;
        if (other)
        {
            ResetKws();
            Log.Info($"yield: another app is capturing the mic [{hits}] -> pausing KWS");
            RaiseState(EngineState.Yielding, "别的应用正在用麦克风，我先让路");
        }
        else
        {
            ResetKws();
            Log.Info("yield: mic is free again -> resuming KWS");
            if (!_userPaused) RaiseState(EngineState.Listening, "监听中");
        }
    }

    /// <summary>旧版让路开关（默认 false = 完全共享）。保持 API 兼容；新默认下 KWS 永远继续监听。</summary>
    public void SetYieldToOtherMicApps(bool enabled)
    {
        _s.YieldToOtherMicApps = enabled;
        Log.Info(enabled ? "mic sharing: yield-to-other-apps re-enabled (legacy)" : "mic sharing: fully shared (never yield)");
        CheckYield();
    }

    // ---------------- pause / resume ----------------

    /// <summary>
    /// Flag TTS playback (KWS stays alive for explicit barge-in). If a fresh assistant reply
    /// arrives while an auto-follow-up is Woken (e.g. an externally delivered prompt), abandon
    /// that follow-up so the microphone does not transcribe our own TTS as a new command.
    /// </summary>
    public void SetTtsSpeaking(bool speaking)
    {
        _ttsSpeaking = speaking;
        lock (_gate)
        {
            if (speaking && _state == EngineState.Woken)
            {
                _state = EngineState.Showing;
                _showAt = DateTime.UtcNow;
                _followUp = false;
                _followUpWaitMs = 0;
                _speechSeen = false;
                _lastPartialText = "";
                _lastPartialTextAt = DateTime.MinValue;
                _lastPartialRequestedAt = DateTime.MinValue;
            }
            _ring.Clear();
            ResetKws();
        }
    }

    /// <summary>
    /// True from the moment a command is sent until its reply arrives: keep the engine in the
    /// Showing state (so the overlay stays alive and KWS stays quiet) instead of timing out to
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
            _userPaused = paused;
            if (paused) { _state = EngineState.Paused; _followUp = false; _followUpWaitMs = 0; }
            else if (_yielding) _state = EngineState.Yielding;
            else { _state = EngineState.Listening; _ring.Clear(); }
        }
        if (paused)
        {
            Log.Info("user paused listening");
            RaiseState(EngineState.Paused, "已暂停监听");
        }
        else
        {
            ResetKws();
            Log.Info("user resumed listening");
            RaiseState(_yielding ? EngineState.Yielding : EngineState.Listening,
                       _yielding ? "别的应用正在用麦克风，我先让路" : "监听中");
        }
    }

    // ---------------- helpers ----------------

    private void SetState(EngineState st, string detail)
    {
        lock (_gate) _state = st;
        RaiseState(st, detail);
    }

    private void RaiseState(EngineState st, string detail) => StateChanged?.Invoke(st, detail);

    public void Dispose()
    {
        _disposed = true;
        try { _tick?.Dispose(); } catch { }
        try { _yieldTimer?.Dispose(); } catch { }
        try { _capture?.StopRecording(); } catch { }
        try { _capture?.Dispose(); } catch { }
        try { _kwsStream?.Dispose(); } catch { }
        try { _kws?.Dispose(); } catch { }
        try { _asr?.Dispose(); } catch { }
    }
}
