using System.Text.Json;

namespace VoiceWake;

/// <summary>
/// The UI thread owns this one-turn mailbox. It never writes a command, history entry
/// or cancel marker to the tool-capable session, even when the bridge is out of date.
/// </summary>
internal sealed class DialogueClient
{
    private readonly string _heartbeat, _folder;
    private string? _instance;
    private bool _ttsEnabled;
    private long _started, _lastBeat;
    private (string? stage, string? action)? _progress;
    public string? Active { get; private set; }

    internal DialogueClient(string data)
    {
        var bridge = Path.GetFullPath(Path.Combine(data, "voice-bridge"));
        _heartbeat = Path.Combine(bridge, "heartbeat.json");
        _folder = Path.Combine(bridge, "dialogue");
    }

    private sealed record Beat(int version, int duplex, long at, string? instanceId);

    private static FileStream Open(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private Beat? Heartbeat(long now)
    {
        try
        {
            if (!File.Exists(_heartbeat)) return null;
            using var file = Open(_heartbeat);
            if (file.Length > 16384) return null;
            var beat = JsonSerializer.Deserialize<Beat>(file);
            return beat is { version: >= 2, duplex: 1, at: > 0 } && now - beat.at is >= -5000 and < 18000
                && !string.IsNullOrWhiteSpace(beat.instanceId) ? beat : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public bool IsAvailable(long now) => Heartbeat(now) != null;

    public string Submit(string text, bool ttsEnabled, long speechEndAt, long utteranceDoneAt, string conversationId)
    {
        if (Active != null) throw new InvalidOperationException("上一句对话仍在处理中");
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        if (conversationId.Length > 128) throw new ArgumentOutOfRangeException(nameof(conversationId));
        var now = DateTimeOffset.Now;
        long tFinal = now.ToUnixTimeMilliseconds();
        var beat = Heartbeat(tFinal) ?? throw new InvalidOperationException("前台对话不可用，请检查或重载新版语音桥");
        var name = $"cmd-{now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.json";
        var packet = new
        {
            ts = now.ToString("yyyy-MM-dd HH:mm:ss"), text, tFinal, speechEndAt, utteranceDoneAt,
            ttsEnabled, instanceId = beat.instanceId, conversationId
        };
        string inbox = Path.Combine(_folder, "inbox");
        Directory.CreateDirectory(inbox);
        string path = Path.Combine(inbox, name);
        try
        {
            File.WriteAllBytes(path + ".tmp", JsonSerializer.SerializeToUtf8Bytes(packet));
            File.Move(path + ".tmp", path);
        }
        catch
        {
            TryDelete(path + ".tmp");
            throw;
        }
        _instance = beat.instanceId;
        _ttsEnabled = ttsEnabled;
        _lastBeat = beat.at;
        _started = tFinal;
        _progress = null;
        Active = name;
        return name;
    }

    public bool Cancel()
    {
        if (Active is not { } file) return true;
        // A late response must be ignored even if writing the marker fails.
        Active = null;
        _progress = null;
        try
        {
            var dir = Path.Combine(_folder, "cancel");
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, file), []);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        finally
        {
            var path = Path.Combine(_folder, "out", file);
            if (Read(path, file) != null) TryDelete(path);
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private BridgeClient.Event? Read(string path, string name)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var file = Open(path);
            if (file.Length > 1024 * 1024) return null;
            using var doc = JsonDocument.Parse(file);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("instanceId", out var id) ||
                id.ValueKind != JsonValueKind.String || id.GetString() != _instance) return null;
            var ev = root.Deserialize<BridgeClient.Event>();
            return ev?.file == name ? ev : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public BridgeClient.Event? Poll(long now)
    {
        if (Active is not { } name) return null;
        BridgeClient.Event Error(string message) => new() { file = name, state = "error", error = message };
        BridgeClient.Event Abort(string message) { Cancel(); return Error(message); }

        // A live bridge can still have a wedged model stream. Never revive a
        // stale answer after a machine has slept through its deadline.
        if (now - _started >= 45000) return Abort("前台回答超时，请重新提问");
        var beat = Heartbeat(now);
        if (beat != null)
        {
            if (beat.instanceId != _instance) return Abort("语音桥已重启，请重新提问");
            _lastBeat = beat.at;
        }
        else if (now - _lastBeat is >= 18000 or < -5000) return Abort("前台对话连接已断开");

        var path = Path.Combine(_folder, "out", name);
        var ev = Read(path, name);
        if (ev?.state is "done" or "error" or "cancelled")
        {
            Active = null;
            _progress = null;
            TryDelete(path);
            if (ev.state == "cancelled") return Error("已停止本次回答");
            if (ev.state == "error") return Error(string.IsNullOrWhiteSpace(ev.error) ? "暂时无法回答" : ev.error);
            if (string.IsNullOrWhiteSpace(ev.id) || string.IsNullOrWhiteSpace(ev.text))
                return Error("未收到完整回答，请重新提问");
            // Dialogue playback is restricted to this bridge's dedicated cache.
            if (!_ttsEnabled || !ValidAudio(ev.audioPath, ev.id)) ev.audioPath = null;
            return ev;
        }
        if (ev?.state == "working")
        {
            if (_progress == (ev.stage, ev.action)) return null;
            _progress = (ev.stage, ev.action);
            return new BridgeClient.Event { file = name, state = "working", stage = ev.stage, action = ev.action };
        }
        if (_progress == null && now - _started >= 5000) return Abort("前台对话未响应，请检查语音桥");
        return null;
    }

    private bool ValidAudio(string? path, string id)
    {
        const string prefix = "dialogue-";
        return !string.IsNullOrEmpty(path) && id.StartsWith(prefix, StringComparison.Ordinal) &&
            Guid.TryParseExact(id[prefix.Length..], "D", out _) &&
            string.Equals(path, Path.Combine(_folder, "tts", id + ".wav"), StringComparison.OrdinalIgnoreCase);
    }
}
