using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace VoiceWake;

internal sealed class SpeechOutputException(string userMessage) : Exception(userMessage)
{
    internal string UserMessage => Message;
}

// Validate and close the source file before opening the device. An interrupted
// bridge write or a bad MP3 can then be replaced without playing half a sentence.
internal sealed record ReplyAudio(byte[] Pcm, WaveFormat Format)
{
    private const int MaxBytes = 32 * 1024 * 1024;
    internal double Duration => (double)Pcm.Length / Format.AverageBytesPerSecond;

    internal static ReplyAudio? TryReadWave(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            if (file.Length is < 44 or > MaxBytes) throw new InvalidDataException();
            Span<byte> header = stackalloc byte[12];
            file.ReadExactly(header);
            if (!header[..4].SequenceEqual("RIFF"u8) || !header[8..].SequenceEqual("WAVE"u8) ||
                BinaryPrimitives.ReadUInt32LittleEndian(header[4..]) != file.Length - 8) throw new InvalidDataException();
            file.Position = 0;
            using var reader = new WaveFileReader(file);
            if (reader.Length is <= 0 or > MaxBytes) throw new InvalidDataException();
            byte[] pcm = new byte[(int)reader.Length];
            reader.ReadExactly(pcm);
            return Validate(pcm, reader.WaveFormat);
        }
        catch (Exception ex)
        {
            Log.Warn("tts: invalid or missing WAV (" + ex.GetType().Name + ")");
            return null;
        }
    }

    internal static ReplyAudio ReadMp3(string path)
    {
        if (new FileInfo(path).Length is < 500 or > MaxBytes) throw new InvalidDataException();
        using var source = new AudioFileReader(path);
        var reader = source.ToWaveProvider16();
        using var pcm = new MemoryStream();
        var buffer = new byte[16384];
        int count;
        while ((count = reader.Read(buffer, 0, buffer.Length)) != 0)
        {
            if (pcm.Length + count > MaxBytes) throw new InvalidDataException();
            pcm.Write(buffer, 0, count);
        }
        return Validate(pcm.ToArray(), reader.WaveFormat);
    }

    internal static ReplyAudio Validate(byte[] pcm, WaveFormat format)
    {
        if (format.Encoding != WaveFormatEncoding.Pcm || format.BitsPerSample != 16 ||
            format.Channels is not (1 or 2) || format.SampleRate is < 8000 or > 96000 ||
            format.BlockAlign != 2 * format.Channels || format.AverageBytesPerSecond != format.BlockAlign * format.SampleRate ||
            pcm.Length > MaxBytes || pcm.Length < format.AverageBytesPerSecond / 20 || pcm.Length % format.BlockAlign != 0)
            throw new InvalidDataException();
        // Require more than a click, DC offset or quantization noise.
        int changes = 0, previous = 0;
        foreach (short sample in MemoryMarshal.Cast<byte, short>(pcm))
        {
            if (Math.Abs(sample - previous) >= 8 && ++changes >= format.SampleRate / 400)
                return new(pcm, format);
            previous = sample;
        }
        throw new InvalidDataException("Silent reply");
    }
}

internal static class ReplyPlayback
{
    // Count actual buffer pulls. A device that opens but accepts no samples
    // must not advance the sentence bookmark or claim successful playback.
    private sealed class Meter(IWaveProvider source) : IWaveProvider
    {
        private int _bytes;
        internal int Bytes => Volatile.Read(ref _bytes);
        public WaveFormat WaveFormat => source.WaveFormat;
        public int Read(byte[] buffer, int offset, int count)
        {
            int read = source.Read(buffer, offset, count);
            Interlocked.Add(ref _bytes, read);
            return read;
        }
    }

    private static IWavePlayer OpenOutput(bool alternate) => alternate
        ? new WasapiOut(AudioClientShareMode.Shared, false, 120)
        : new WaveOutEvent { DesiredLatency = 120, NumberOfBuffers = 3 };

    private static void CheckVolume()
    {
        // Read only. A missing volume control is not evidence of a muted device.
        try
        {
            using var devices = new MMDeviceEnumerator();
            using var output = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var volume = output.AudioEndpointVolume;
            if (volume.Mute || volume.MasterVolumeLevelScalar == 0)
                throw new SpeechOutputException("系统已静音，请检查音量");
            var manager = output.AudioSessionManager;
            manager.RefreshSessions();
            bool muted = false;
            for (int i = 0; i < manager.Sessions.Count; i++)
            {
                using var session = manager.Sessions[i];
                if (session.GetProcessID != Environment.ProcessId) continue;
                var app = session.SimpleAudioVolume;
                if (!app.Mute && app.Volume > 0) return;
                muted = true;
            }
            if (muted) throw new SpeechOutputException("请检查应用音量合成器");
        }
        catch (Exception ex) when (ex is not SpeechOutputException) { }
    }

    internal static async Task PlayAsync(ReplyAudio audio, VoiceEngine? engine, DuplexReference? reference,
        Func<bool, IWavePlayer>? factory, Action started, Action<double> progress, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        bool probeVolume = factory == null;
        factory ??= OpenOutput;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            using var samples = new RawSourceWaveStream(new MemoryStream(audio.Pcm, false), audio.Format);
            // The echo reference observes float samples. Feed the driver PCM16,
            // which also works with devices that refuse IEEE float WaveOut input.
            var provider = reference == null ? (IWaveProvider)samples :
                reference.Tap(samples.ToSampleProvider().ToWaveProvider()).ToSampleProvider().ToWaveProvider16();
            var meter = new Meter(provider);
            try
            {
                using var output = factory(attempt != 0);
                var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                output.PlaybackStopped += (_, e) =>
                {
                    if (e.Exception != null) done.TrySetException(e.Exception);
                    else done.TrySetResult();
                };
                output.Init(meter);
                if (probeVolume) CheckVolume();
                void Begin()
                {
                    ct.ThrowIfCancellationRequested();
                    output.Play();
                }
                if (reference == null) Begin();
                else if (!await engine!.StartPlaybackAsync(reference, Begin, ct).ConfigureAwait(false))
                    throw new OperationCanceledException("Superseded playback", ct);
                try
                {
                    await MonitorAsync(output, meter, audio, done.Task, started, progress, ct).ConfigureAwait(false);
                    return;
                }
                catch
                {
                    // Stop off the UI thread, before releasing the duplex gate.
                    try { output.Stop(); } catch { }
                    throw;
                }
                finally { if (reference != null) engine!.EndPlayback(reference); }
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or SpeechOutputException))
            {
                ct.ThrowIfCancellationRequested();
                Log.Warn($"tts: output {(attempt == 0 ? "WaveOut" : "WASAPI")} {ex.GetType().Name}, bytes={meter.Bytes}");
                // Once samples have reached the device, never risk playing
                // them again. A fresh device can retry only before that point.
                if (meter.Bytes > 0) throw new SpeechOutputException("播报中断，请检查输出设备");
                if (attempt != 0) throw new SpeechOutputException("无法播放，请检查输出设备");
            }
        }
    }

    private static async Task MonitorAsync(IWavePlayer output, Meter meter, ReplyAudio audio, Task done,
        Action started, Action<double> progress, CancellationToken ct)
    {
        var time = Stopwatch.StartNew();
        bool announced = false;
        int sent = 0;
        long lastRead = 0;
        double last = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (done.IsCompleted) await done.ConfigureAwait(false);
            int bytes = meter.Bytes;
            if (bytes > sent)
            {
                sent = bytes;
                lastRead = time.ElapsedMilliseconds;
                if (!announced)
                {
                    announced = true;
                    started();
                    progress(0);
                }
            }
            if (done.IsCompletedSuccessfully)
            {
                if (sent < audio.Pcm.Length) throw new IOException("Incomplete playback");
                progress(1);
                return;
            }
            if (time.Elapsed.TotalSeconds > audio.Duration + 3 ||
                sent < audio.Pcm.Length && time.ElapsedMilliseconds - lastRead > 2500)
                throw new TimeoutException("Audio output stalled");
            if (announced)
            {
                double seconds = time.Elapsed.TotalSeconds;
                if (output is IWavePosition position)
                {
                    try
                    {
                        var device = (double)position.GetPosition() / position.OutputWaveFormat.AverageBytesPerSecond;
                        // Some devices report a constant zero or an unsupported
                        // clock. Do not let that freeze a multi-page caption.
                        if (device >= 0 && device <= seconds + .3 && seconds - device < .5) seconds = device;
                    }
                    catch { /* A driver may report no clock. Use elapsed time. */ }
                }
                double next = Math.Min(.999, Math.Min(seconds / audio.Duration, (double)sent / audio.Pcm.Length));
                if (next > last) progress(last = next);
            }
            await Task.WhenAny(done, Task.Delay(65, ct)).ConfigureAwait(false);
        }
    }
}
