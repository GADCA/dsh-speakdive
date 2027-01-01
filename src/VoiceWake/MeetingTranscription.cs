using System.Threading.Channels;

namespace VoiceWake;

// PCM never leaves this process. Work in 20 ms frames so endpoints and hard
// limits are independent of WASAPI packet size, thread scheduling and UI load.
internal sealed class MeetingTranscription
{
    private readonly object _gate = new();
    private readonly int _rate, _frame;
    private readonly float[] _buffer;
    private readonly Channel<float[]> _pending = Channel.CreateBounded<float[]>(new BoundedChannelOptions(4)
    {
        SingleReader = true,
        AllowSynchronousContinuations = false
    });
    private int _used, _voicedFrames, _quietFrames;
    private double _floor = .0015;
    private bool _paused, _finished;
    private volatile bool _abandoned;
    private string? _error;
    internal Task Completion { get; }
    internal bool Accepting { get { lock (_gate) return !_paused && !_finished; } }

    internal MeetingTranscription(int sampleRate, Func<float[], int, Task<string>> decode,
        Action<string> onLine, Action<string> onError)
    {
        _rate = sampleRate;
        _frame = sampleRate / 50;
        _buffer = new float[15 * 50 * _frame];
        Completion = Task.Run(() => ConsumeAsync(decode, onLine, onError));
    }

    // Never wait for ASR or call UI code on the capture thread.
    internal bool Push(ReadOnlySpan<float> pcm, int rate)
    {
        lock (_gate)
        {
            if (_finished || _paused) return false;
            if (rate != _rate)
            {
                Finish("麦克风输入已变化，请重新开始转写。");
                return false;
            }
            while (!pcm.IsEmpty && !_finished)
            {
                int size = Math.Min(pcm.Length, _frame - _used % _frame);
                pcm[..size].CopyTo(_buffer.AsSpan(_used));
                pcm = pcm[size..];
                _used += size;
                if (_used % _frame != 0) continue;
                double energy = 0;
                for (int i = _used - _frame; i < _used; ++i) energy += _buffer[i] * _buffer[i];
                double rms = Math.Sqrt(energy / _frame);
                if (rms > Math.Clamp(_floor * 3, .005, .03))
                {
                    _voicedFrames++;
                    _quietFrames = 0;
                }
                else
                {
                    _floor += (rms - _floor) * (rms < _floor ? .10 : .015);
                    if (_voicedFrames == 0)
                    {
                        // Retain only the immediate onset of a possible phrase.
                        if (_used > _frame * 10)
                        {
                            Array.Copy(_buffer, _frame, _buffer, 0, _used - _frame);
                            _used -= _frame;
                        }
                        continue;
                    }
                    ++_quietFrames;
                }
                // Keep short hesitations in one sentence. Prefer a natural gap
                // after 8 seconds, but bound sustained speech at 15 seconds.
                if (_quietFrames >= 36 || _used >= 400 * _frame && _quietFrames >= 12 || _used == _buffer.Length)
                    Flush();
            }
            return !_finished;
        }
    }

    private void Flush()
    {
        if (_voicedFrames >= 5)
        {
            int end = _used - Math.Max(0, _quietFrames - 10) * _frame;
            float[] segment = _buffer[..end];
            if (!_pending.Writer.TryWrite(segment))
            {
                Array.Clear(segment);
                _error = "本机识别速度暂时跟不上，已停止转写。请核对末尾内容。";
                _finished = true;
                _pending.Writer.TryComplete();
            }
        }
        ResetSegment();
    }

    private void ResetSegment()
    {
        Array.Clear(_buffer, 0, Math.Min(_buffer.Length, _used + _frame));
        _used = _voicedFrames = _quietFrames = 0;
    }

    internal bool SetPaused(bool paused)
    {
        lock (_gate)
        {
            if (_finished || _paused == paused) return false;
            _paused = paused;
            if (paused) Flush();
            _floor = .0015;
            return true;
        }
    }

    internal void Finish(string? error = null)
    {
        lock (_gate)
        {
            if (_finished) return;
            Flush();
            _error ??= error;
            _finished = true;
            _pending.Writer.TryComplete();
        }
    }

    internal void Abandon()
    {
        lock (_gate)
        {
            _abandoned = _finished = true;
            ResetSegment();
            _pending.Writer.TryComplete();
        }
    }

    private async Task ConsumeAsync(Func<float[], int, Task<string>> decode,
        Action<string> onLine, Action<string> onError)
    {
        try
        {
            if (!_abandoned) await decode([], _rate).ConfigureAwait(false);
            await foreach (var segment in _pending.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                string text;
                try
                {
                    if (_abandoned) continue;
                    text = (await decode(segment, _rate).ConfigureAwait(false)).Trim();
                }
                finally { Array.Clear(segment); }
                // Never send the text to the wake processor, command parser,
                // assistant, notes store or logs, even for a trigger phrase.
                if (!_abandoned && text.Any(char.IsLetterOrDigit)) onLine(text);
            }
        }
        catch (Exception)
        {
            lock (_gate)
            {
                _error = "本机语音转写中断，请核对已转写的内容并检查语音模型。";
                _finished = true;
                ResetSegment();
                _pending.Writer.TryComplete();
            }
            while (_pending.Reader.TryRead(out var segment)) Array.Clear(segment);
        }
        if (!_abandoned && _error != null)
        {
            try { onError(_error); }
            catch (Exception) { /* the window may already be closed */ }
        }
    }
}
