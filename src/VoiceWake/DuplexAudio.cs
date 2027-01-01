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
    // Written under VoiceEngine's input lock only when a segment actually starts.
    // The next prepared sentence may arrive while the previous sound is decaying.
    internal string PlayedText { get; set; } = "";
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
    internal bool AllowsSpeech(ReadOnlySpan<float> mic, double energy, bool noiseGuard)
    {
        Span<float> samples = stackalloc float[_history.Length];
        lock (_history)
        {
            if (!Ready) return false;
            samples = samples[.._count];
            _history.AsSpan(0, _count).CopyTo(samples);
        }
        double limit = noiseGuard ? .40 : .48;
        double power = 0;
        for (int i = 0; i < mic.Length; i++) power += samples[i] * samples[i];
        for (int start = 0; ; start++)
        {
            if (power > 1e-6)
            {
                double dot = 0;
                for (int i = 0; i < mic.Length; i++) dot += mic[i] * samples[start + i];
                if (dot * dot > limit * limit * energy * power) return false;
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
    private int _used, _phase, _samples, _voiced, _pitched, _strong;
    private double _sum;
    private long _candidateAt;
    internal bool Candidate => _voiced != 0 && Environment.TickCount64 - _candidateAt < 140;

    internal void Reset()
    {
        _used = _phase = _samples = _voiced = _pitched = _strong = 0;
        _sum = 0;
    }

    internal bool Detect(ReadOnlySpan<float> mono, int rate, double floor, bool speaking,
        DuplexReference? reference, bool noiseGuard)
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

            double energy = 0, absolute = 0;
            int crossings = 0;
            for (int i = 0; i < Frame; i++)
            {
                energy += _frame[i] * _frame[i];
                absolute += Math.Abs(_frame[i]);
                if (i != 0 && (_frame[i] > 0) != (_frame[i - 1] > 0)) crossings++;
            }
            // Guard raises the level above both digital silence and ambient noise.
            // Volume is only a rough cue. It cannot identify a speaker or distance.
            double threshold = noiseGuard
                ? Math.Max(speaking ? .022 : .014, floor * (speaking ? 5 : 4))
                : Math.Max(speaking ? .014 : .008, floor * (speaking ? 4 : 3));
            // The normalized absolute sum is small for a few isolated spikes,
            // including a train of clicks whose spacing happens to be periodic.
            if (!(energy > Frame * threshold * threshold) || crossings is < 6 or > 65 ||
                absolute * absolute < .15 * Frame * energy || IsSingleTone(_frame) ||
                speaking && !reference!.AllowsSpeech(_frame, energy, noiseGuard))
            {
                _voiced = _pitched = _strong = 0;
                continue;
            }
            if (_voiced > 0 && Environment.TickCount64 - _candidateAt > 240)
                _voiced = _pitched = _strong = 0;
            _candidateAt = Environment.TickCount64;
            if (HasPitch(_frame)) _pitched++;
            if (energy > Frame * 4 * threshold * threshold) _strong++;
            _voiced++;
            // A clear, short “停” can still interrupt in 80/120 ms. Less distinct
            // sound must persist for an extra frame when the guard is enabled.
            int needed = (speaking ? 3 : 2) + (noiseGuard && _strong < 2 ? 1 : 0);
            if (_voiced < needed) continue;
            if (_pitched >= (noiseGuard ? 2 : 1)) return true;
            _voiced = _pitched = _strong = 0;
        }
        return false;
    }

    // A pure sinusoid obeys x[n] + x[n-2] = k*x[n-1]. Reject only an almost
    // exact fit (notification beeps), preserving harmonics in sustained vowels.
    private static bool IsSingleTone(ReadOnlySpan<float> samples)
    {
        double xx = 0, yy = 0, xy = 0;
        for (int i = 2; i < samples.Length; i++)
        {
            double x = samples[i - 1], y = samples[i - 2] + samples[i];
            xx += x * x;
            yy += y * y;
            xy += x * y;
        }
        return xx * yy - xy * xy < 1e-6 * xx * xx;
    }

    // Look for periodic energy in part of a syllable (about 75–500 Hz).
    // Other frames may include unvoiced consonants or breath.
    private static bool HasPitch(ReadOnlySpan<float> samples)
    {
        for (int lag = DuplexReference.Rate / 500; lag <= DuplexReference.Rate / 75; lag++)
        {
            double xx = 0, yy = 0, xy = 0;
            for (int i = lag; i < samples.Length; i++)
            {
                double x = samples[i], y = samples[i - lag];
                xx += x * x;
                yy += y * y;
                xy += x * y;
            }
            if (xy > 0 && xy * xy > .36 * .36 * xx * yy) return true;
        }
        return false;
    }
}
