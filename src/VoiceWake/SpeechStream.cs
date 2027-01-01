using System.Threading.Channels;
using Part = VoiceWake.BridgeClient.SpeechPart;

namespace VoiceWake;

/// <summary>
/// The UI writes verified cumulative snapshots. One audio consumer plays each new
/// sentence exactly once, prefetching at most its immediate successor. Silence
/// between snapshots does not mean the model has finished.
/// </summary>
internal sealed class SpeechStream
{
    private readonly Channel<Part> _queue = Channel.CreateUnbounded<Part>(new()
    {
        SingleWriter = true, SingleReader = true, AllowSynchronousContinuations = false
    });
    private int _published;
    private int _delivered;
    internal int Delivered => Volatile.Read(ref _delivered);
    internal Part[] Parts { get; private set; } = [];
    internal bool Complete { get; private set; }

    // The transport validates the immutable prefix and the limit of eight parts.
    public void Publish(Part[] parts, bool final)
    {
        if (Complete) return;
        Parts = parts;
        while (_published < parts.Length) _queue.Writer.TryWrite(parts[_published++]);
        if (!final) return;
        Complete = true;
        _queue.Writer.TryComplete();
    }

    public Task PlayAsync(Func<Part, CancellationToken, Task<string>> prepare,
        Func<Part, string, CancellationToken, Task> play, CancellationToken token) =>
        PlayAsync<string>(prepare, play, token);

    internal async Task PlayAsync<T>(Func<Part, CancellationToken, Task<T>> prepare,
        Func<Part, T, CancellationToken, Task> play, CancellationToken token)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        var ct = lifetime.Token;
        async Task<(Part Part, T Audio)?> Next()
        {
            if (!await _queue.Reader.WaitToReadAsync(ct).ConfigureAwait(false)) return null;
            ct.ThrowIfCancellationRequested();
            var part = await _queue.Reader.ReadAsync(ct).ConfigureAwait(false);
            return (part, await prepare(part, ct).ConfigureAwait(false));
        }

        var pending = Next();
        try
        {
            while (await pending.ConfigureAwait(false) is { } current)
            {
                ct.ThrowIfCancellationRequested();
                pending = Next();
                await play(current.Part, current.Audio, ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                Interlocked.Increment(ref _delivered);
            }
        }
        finally
        {
            // A failed device or an interruption must also retire any in-flight Edge helper.
            lifetime.Cancel();
            try { await pending.ConfigureAwait(false); } catch { /* preserve the original exception */ }
        }
    }
}
