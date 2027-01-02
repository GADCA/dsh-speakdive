using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VoiceWake;

/// <summary>
/// The UI thread owns this one-turn mailbox. It never writes a command, history entry
/// or cancel marker to the tool-capable session, even when the bridge is out of date.
/// </summary>
internal sealed class DialogueClient
{
    private readonly string _heartbeat, _folder;
    private string? _instance;
    private bool _ttsEnabled, _streamSpeech, _withMemory;
    private long _started, _lastBeat;
    private (string? stage, string? action, int count)? _progress;
    // Snapshot the values, never the mutable event handed to the playback queue.
    private (string id, string text, string? path)[]? _prefix;
    private const int MaxParts = 8, MaxSpeech = 4096;
    private static readonly JsonSerializerOptions CommandOptions = new()
        { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    public string? Active { get; private set; }

    private readonly bool _knowledge;
    private readonly string? _lane;
    internal DialogueClient(string data, bool knowledge = false, string? lane = null)
    {
        if (lane != null && (knowledge || lane is not ("speech" or "lookup1" or "lookup2")))
            throw new ArgumentException("Unknown dialogue channel", nameof(lane));
        _lane = lane;
        var bridge = Path.GetFullPath(Path.Combine(data, "voice-bridge"));
        _heartbeat = Path.Combine(bridge, "heartbeat.json");
        _knowledge = knowledge;
        _folder = Path.Combine(bridge, lane ?? (knowledge ? "knowledge" : "dialogue"));
    }

    private sealed record Beat(int version, int duplex, long at, string? instanceId, int memory = 0, string? memoryDir = null,
        int knowledge = 0, int speech = 0, int lookups = 0);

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
                && !string.IsNullOrWhiteSpace(beat.instanceId) && (_lane switch
                {
                    "speech" => beat.speech == 1,
                    "lookup1" or "lookup2" => beat.lookups == 2,
                    _ => true
                }) ? beat : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public bool IsAvailable(long now) => Heartbeat(now) != null;

    internal static bool MatchesDirectory(string directory, string? reported)
    {
        if (string.IsNullOrWhiteSpace(reported) || !Path.IsPathFullyQualified(reported)) return false;
        try { return string.Equals(directory, Path.TrimEndingDirectorySeparator(Path.GetFullPath(reported)), StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException) { return false; }
    }

    public string Submit(string text, bool ttsEnabled, long speechEndAt, long utteranceDoneAt, string conversationId,
        bool streamSpeech = false, string? memoryDirectory = null, string[]? excerpts = null, bool preferLocalVoice = false)
    {
        if (Active != null) throw new InvalidOperationException("上一句对话仍在处理中");
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        if (conversationId.Length > 128) throw new ArgumentOutOfRangeException(nameof(conversationId));
        var now = DateTimeOffset.Now;
        long tFinal = now.ToUnixTimeMilliseconds();
        var beat = Heartbeat(tFinal) ?? throw new InvalidOperationException("对话不可用，请检查或重载新版语音桥");
        if (_knowledge && beat.knowledge != 1) throw new InvalidOperationException("请重载新版语音桥以使用资料问答。");
        if (_knowledge != (excerpts != null) || _knowledge && (ttsEnabled || streamSpeech || memoryDirectory != null ||
            text.Length > 240 || excerpts!.Length is < 1 or > 3 || excerpts.Any(s => string.IsNullOrWhiteSpace(s) || s.Length > 700)))
            throw new InvalidOperationException("请重新选取资料片段。");
        if (memoryDirectory != null && (beat.memory != 1 || !MatchesDirectory(memoryDirectory, beat.memoryDir)))
            throw new InvalidOperationException("请重载新版语音桥，并核对记忆库目录。");
        var name = $"cmd-{now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.json";
        var packet = new
        {
            ts = now.ToString("yyyy-MM-dd HH:mm:ss"), text, tFinal, speechEndAt, utteranceDoneAt,
            ttsEnabled, instanceId = beat.instanceId, conversationId,
            localVoice = ttsEnabled && preferLocalVoice ? 1 : (int?)null,
            streamSpeech = ttsEnabled && streamSpeech ? 1 : (int?)null,
            useMemory = memoryDirectory != null ? true : (bool?)null, excerpts
        };
        string inbox = Path.Combine(_folder, "inbox");
        Directory.CreateDirectory(inbox);
        string path = Path.Combine(inbox, name);
        try
        {
            File.WriteAllBytes(path + ".tmp", JsonSerializer.SerializeToUtf8Bytes(packet, CommandOptions));
            File.Move(path + ".tmp", path);
        }
        catch
        {
            TryDelete(path + ".tmp");
            throw;
        }
        _instance = beat.instanceId;
        _ttsEnabled = ttsEnabled;
        _streamSpeech = ttsEnabled && streamSpeech;
        _withMemory = memoryDirectory != null;
        _prefix = null;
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
        _prefix = null;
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
            if (_knowledge || _lane != null) TryDelete(Path.Combine(_folder, "inbox", file));
            var path = Path.Combine(_folder, "out", file);
            if (Read(path, file, out bool invalid) != null || invalid) TryDelete(path);
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private BridgeClient.Event? Read(string path, string name, out bool invalid)
    {
        invalid = false;
        try
        {
            if (!File.Exists(path)) return null;
            using var file = Open(path);
            if (file.Length > 1024 * 1024) return null;
            using var doc = JsonDocument.Parse(file);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("instanceId", out var id) ||
                id.ValueKind != JsonValueKind.String || id.GetString() != _instance ||
                !root.TryGetProperty("file", out var command) || command.ValueKind != JsonValueKind.String ||
                command.GetString() != name) return null;
            // A matching but malformed stream must interrupt playback immediately.
            // A foreign or partially written file above is never grounds for cancellation.
            invalid = _prefix != null;
            if (_streamSpeech && root.TryGetProperty("speechParts", out var parts))
            {
                invalid = true;
                if (parts.ValueKind != JsonValueKind.Array || parts.GetArrayLength() > MaxParts) return null;
            }
            var ev = root.Deserialize<BridgeClient.Event>();
            invalid = false;
            return ev?.file == name ? ev : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return null; }
    }

    public BridgeClient.Event? Poll(long now)
    {
        if (Active is not { } name) return null;
        BridgeClient.Event Error(string message) => new() { file = name, state = "error", error = message };
        BridgeClient.Event Abort(string message) { Cancel(); return Error(message); }

        // A live bridge can still have a wedged model stream. Never revive a
        // stale answer after a machine has slept through its deadline.
        if (now - _started >= 45000) return Abort("回答超时，请重新提问");
        var beat = Heartbeat(now);
        if (beat != null)
        {
            if (beat.instanceId != _instance) return Abort("语音桥已重启，请重新提问");
            _lastBeat = beat.at;
        }
        else if (now - _lastBeat is >= 18000 or < -5000) return Abort("对话连接已断开");

        var path = Path.Combine(_folder, "out", name);
        var ev = Read(path, name, out bool invalid);
        if (ev != null && (!_withMemory || ev.memoryCount is < 0 or > 3)) ev.memoryCount = null;
        if (invalid || (ev?.state is "working" or "done" && !AcceptSpeech(ev)))
            return Abort("分句语音与回答不一致，已停止播报");
        if (ev?.state is "done" or "error" or "cancelled")
        {
            Active = null;
            _progress = null;
            _prefix = null;
            TryDelete(path);
            if (ev.state == "cancelled") return Error("已停止本次回答");
            if (ev.state == "error") return Error(string.IsNullOrWhiteSpace(ev.error) || ev.error.Length > MaxSpeech ||
                HasControlWords(ev.error) ? "暂时无法回答" : ev.error);
            if (string.IsNullOrWhiteSpace(ev.id) || string.IsNullOrWhiteSpace(ev.text))
                return Error("未收到完整回答，请重新提问");
            // Dialogue playback is restricted to this bridge's dedicated cache.
            if (!_ttsEnabled || !ValidAudio(ev.audioPath, ev.id)) ev.audioPath = null;
            return ev;
        }
        if (ev?.state == "working")
        {
            var progress = (ev.stage, ev.action, ev.speechParts?.Length ?? 0);
            if (_progress == progress) return null;
            _progress = progress;
            return new BridgeClient.Event { file = name, state = "working", stage = ev.stage,
                action = ev.action, speechParts = ev.speechParts, memoryCount = ev.memoryCount };
        }
        if (_progress == null && now - _started >= 5000) return Abort("对话未响应，请检查语音桥");
        return null;
    }

    private bool AcceptSpeech(BridgeClient.Event ev)
    {
        if (!_streamSpeech)
        {
            ev.speechParts = null;
            return true;
        }
        // A legacy bridge never advertises parts. Once streaming starts (even []),
        // falling back to a whole reply would replay speech the user already heard.
        if (ev.speechParts is not { } parts) return _prefix == null;
        if (parts.Length < (_prefix?.Length ?? 0) || ev.audioPath != null ||
            ev.taskSuggested && parts.Length != 0) return false;
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var snapshot = new (string, string, string?)[parts.Length];
        var spoken = new StringBuilder();
        for (int i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            if (part?.id is not { } id || !ValidId(id) || !ids.Add(id) ||
                part.audioPath != null && !ValidAudio(part.audioPath, id) ||
                part.text is not { } text || text.Length + spoken.Length > MaxSpeech ||
                !text.EnumerateRunes().Any(r => Rune.IsLetter(r) || Rune.IsNumber(r))) return false;
            snapshot[i] = (id, text, part.audioPath);
            if (_prefix != null && i < _prefix.Length && _prefix[i] != snapshot[i]) return false;
            spoken.Append(text);
        }

        string joined = spoken.ToString();
        if (HasControlWords(joined)) return false;
        if (ev.state == "done" && !ev.taskSuggested)
        {
            if (parts.Length == 0 || ev.id == null || ids.Contains(ev.id) ||
                ev.speechText is not { Length: <= MaxSpeech } final ||
                !joined.Where(c => !char.IsWhiteSpace(c)).SequenceEqual(final.Where(c => !char.IsWhiteSpace(c))))
                return false;
        }
        _prefix = snapshot;
        return true;
    }

    private static bool HasControlWords(string text)
    {
        // Check across sentence boundaries, including punctuation or spaces inserted by a model.
        string compact = new(text.Normalize(NormalizationForm.FormKC).Where(c => !char.IsWhiteSpace(c)).ToArray());
        string key = new(compact.Where(char.IsLetterOrDigit).ToArray());
        return key.Contains("确认执行") || key.Contains("确认排队") || key.Contains("确认提交") ||
            compact.Contains("[[") || compact.Contains("]]") || compact.Contains("【【") || compact.Contains("】】");
    }

    private static bool ValidId(string id)
    {
        const string prefix = "dialogue-";
        return id.Length == prefix.Length + 36 && id.StartsWith(prefix, StringComparison.Ordinal) &&
            Guid.TryParseExact(id.AsSpan(prefix.Length), "D", out var guid) && guid != Guid.Empty;
    }

    private bool ValidAudio(string? path, string id) => path != null && ValidId(id) &&
        string.Equals(path, Path.Combine(_folder, "tts", id + ".wav"), StringComparison.OrdinalIgnoreCase);
}
