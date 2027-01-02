namespace VoiceWake;

/// <summary>
/// One disposable speech mailbox client per sentence. It cannot submit a chat
/// or desktop request. The caller may try another voice on a null response.
/// </summary>
internal static class BridgeSpeech
{
    internal static Task<ReplyAudio?> SpeakAsync(string text, CancellationToken ct) =>
        RequestAsync(AppPaths.DataDir, text, ct);

    internal static async Task<ReplyAudio?> RequestAsync(string data, string text, CancellationToken ct, int budgetMs = 1450)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(text) || text.Length > 600 || budgetMs <= 0) return null;
        text = text.Trim();
        long end = Environment.TickCount64 + budgetMs;
        var client = new DialogueClient(data, lane: "speech");
        try
        {
            client.Submit(text, true, 0, 0, Guid.NewGuid().ToString("N"));
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                long remaining = end - Environment.TickCount64;
                if (remaining <= 0) return null;
                await Task.Delay((int)Math.Min(25, remaining), ct).ConfigureAwait(false);
                var result = client.Poll(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                if (result == null || result.state == "working") continue;
                if (OwnedWave(result, text) is not { } path) return null;
                try
                {
                    ct.ThrowIfCancellationRequested();
                    if (Environment.TickCount64 >= end) return null;
                    var audio = ReplyAudio.TryReadWave(path);
                    ct.ThrowIfCancellationRequested();
                    return Environment.TickCount64 < end ? audio : null;
                }
                finally { RemoveWave(path); }
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            ct.ThrowIfCancellationRequested();
            return null;
        }
        finally
        {
            if (client.Active != null)
            {
                // Cancellation can land between publication and the next poll.
                // Discard our late WAV without decoding or playing it.
                var late = client.Poll(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                if (OwnedWave(late, text) is { } path) RemoveWave(path);
            }
            client.Cancel();
            ct.ThrowIfCancellationRequested();
        }
    }

    private static string? OwnedWave(BridgeClient.Event? result, string text)
    {
        // Poll has already validated the instance, command file, UUID and exact
        // cache path. Refuse redirects before reading or deleting the wave.
        if (result is not { state: "done", taskSuggested: false, audioPath: { } path } || result.text != text ||
            result.speechText != null && result.speechText != text) return null;
        try
        {
            // Check the file, tts, speech, and voice-bridge itself.
            string entry = path;
            for (int i = 0; i < 4; i++)
            {
                if ((File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0) return null;
                entry = Path.GetDirectoryName(entry)!;
            }
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private static void RemoveWave(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
