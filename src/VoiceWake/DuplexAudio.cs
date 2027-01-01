using System.Runtime.InteropServices;
using NAudio.Wave;

namespace VoiceWake;

/// <summary>
/// A playback reference for one TTS reply. Only the samples already being passed to WaveOut
/// are measured. No desktop loopback device is opened and the reference never reaches ASR.
/// The output buffer, capture callback and loudspeaker path have different delays, so look
/// for delayed copies in the last 600 ms instead of comparing simultaneous volume peaks.
/// </summary>
internal sealed class DuplexReference(long generation)
{
    internal long Generation { get; } = generation;
    internal const int Rate = 4000;
    private readonly float[] _history = new float[Rate * 6 / 10];
    private int _count;
    private long _lastWrite;

    internal void Clear()
    {
        lock (_history) _count = 0;
    }

    internal bool Ready
    {
        get
        {
            lock (_history)
                return _count >= DuplexGate.Frame && Environment.TickCount64 - _lastWrite <= 280;
        }
    }

    internal IWaveProvider Tap(IWaveProvider audio) => new MeasuredProvider(audio, this);

    private sealed class MeasuredProvider(IWaveProvider source, DuplexReference reference) : IWaveProvider
    {
        public WaveFormat WaveFormat => source.WaveFormat;

        public int Read(byte[] buffer, int offset, int count)
        {
            int bytes = source.Read(buffer, offset, count);
            var format = WaveFormat;
            if (bytes > 0 && format.Encoding == WaveFormatEncoding.IeeeFloat && format.BitsPerSample == 32)
                reference.Append(MemoryMarshal.Cast<byte, float>(buffer.AsSpan(offset, bytes)), format.SampleRate, format.Channels);
            return bytes;
        }
    }

    internal void Append(ReadOnlySpan<float> pcm, int rate, int channels)
    {
        if (rate < Rate || channels < 1) return;
        int n = Math.Min(_history.Length, (int)((long)pcm.Length * Rate / (channels * rate)));
        if (n == 0) return;
        pcm = pcm[^(n * rate / Rate * channels)..];
        lock (_history)
        {
            if (Environment.TickCount64 - _lastWrite > 280) _count = 0;
            int retained = Math.Min(_count, _history.Length - n);
            Array.Copy(_history, _count - retained, _history, 0, retained);
            int left = 0;
            for (int i = 0; i < n; i++)
            {
                int right = (i + 1) * rate / Rate * channels;
                double sum = 0;
                for (int j = left; j < right; j++) sum += pcm[j];
                _history[retained + i] = (float)(sum / (right - left));
                left = right;
            }
            _count = retained + n;
            _lastWrite = Environment.TickCount64;
        }
    }

    // Short normalized correlation rejects attenuated, delayed and polarity-inverted copies.
    // This is a conservative double-talk gate, not an adaptive echo canceller.
    internal bool AllowsSpeech(ReadOnlySpan<float> mic, double energy)
    {
        Span<float> samples = stackalloc float[_history.Length];
        lock (_history)
        {
            if (!Ready) return false;
            samples = samples[.._count];
            _history.AsSpan(0, _count).CopyTo(samples);
        }
        double power = 0;
        for (int i = 0; i < mic.Length; i++) power += samples[i] * samples[i];
        for (int start = 0; ; start++)
        {
            if (power > 1e-6)
            {
                double dot = 0;
                for (int i = 0; i < mic.Length; i++) dot += mic[i] * samples[start + i];
                if (dot * dot > .48 * .48 * energy * power) return false;
            }
            int end = start + mic.Length;
            if (end == samples.Length) break;
            power += samples[end] * samples[end] - samples[start] * samples[start];
        }
        return true;
    }
}

/// <summary>
/// Evidence is counted in 40 ms windows, independent of the WASAPI callback block size.
/// Discard isolated clicks, DC, low rumble and broadband hiss before committing an input.
/// </summary>
internal sealed class DuplexGate
{
    internal const int Frame = DuplexReference.Rate * 40 / 1000;
    private readonly float[] _frame = new float[Frame];
    private int _used, _phase, _samples, _voiced;
    private double _sum;
    private long _candidateAt;
    internal bool Candidate => _voiced != 0 && Environment.TickCount64 - _candidateAt < 140;

    internal void Reset()
    {
        _used = _phase = _samples = _voiced = 0;
        _sum = 0;
    }

    internal bool Detect(ReadOnlySpan<float> mono, int rate, double floor, bool speaking, DuplexReference? reference)
    {
        if (rate < DuplexReference.Rate || speaking && reference?.Ready != true)
        {
            Reset();
            return false;
        }

        foreach (float sample in mono)
        {
            _phase += DuplexReference.Rate;
            _sum += sample;
            _samples++;
            if (_phase < rate) continue;
            _phase -= rate;
            _frame[_used++] = (float)(_sum / _samples);
            _sum = _samples = 0;
            if (_used != Frame) continue;
            _used = 0;

            double energy = 0;
            int crossings = 0;
            for (int i = 0; i < Frame; i++)
            {
                energy += _frame[i] * _frame[i];
                if (i != 0 && (_frame[i] > 0) != (_frame[i - 1] > 0)) crossings++;
            }
            double threshold = Math.Max(speaking ? .014 : .008, floor * (speaking ? 4 : 3));
            if (!(energy > Frame * threshold * threshold) || crossings is < 4 or > 65 ||
                speaking && !reference!.AllowsSpeech(_frame, energy))
            {
                _voiced = 0;
                continue;
            }
            _candidateAt = Environment.TickCount64;
            if (++_voiced >= (speaking ? 3 : 2)) return true;
        }
        return false;
    }
}
