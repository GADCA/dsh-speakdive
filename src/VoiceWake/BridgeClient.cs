using System.Text;
using System.Text.Json;

namespace VoiceWake;

/// <summary>One active voice request per desktop. Match every event to its command file.</summary>
internal sealed class BridgeClient
{
    private readonly string _data;
    public string Folder { get; }
    public string? Active { get; private set; }
    private long _started, _doneSince, _lastContact;
    private bool _accepted;
    private string? _instance;
    // This opaque generation prevents an old launch hint from outliving a local
    // switch, even if the next command gets cancelled before the bridge reads it.
    private Guid _windowEpoch = Guid.NewGuid();
    internal void ResetWindowContext() => _windowEpoch = Guid.NewGuid();
    private string? _priorReply;
    private long _replyStamp;
    private readonly long _boot = Now;
    private readonly HashSet<string> _retired = new(StringComparer.Ordinal);
    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    internal BridgeClient(string data)
    {
        _data = data;
        Folder = Path.Combine(data, "voice-bridge");
        _priorReply = Read("reply.json")?.id;
    }

    internal sealed class SpeechPart
    {
        public string? id { get; set; }
        public string? text { get; set; }
        public string? audioPath { get; set; }
    }

    internal sealed class Event
    {
        internal bool IsLookup { get; set; }
        internal string? ForecastCity { get; set; }
        internal bool SessionResult { get; set; }
        internal string? SourceNote { get; init; }
        public string? file { get; set; }
        public string? id { get; set; }
        public string? text { get; set; }
        public string? speechText { get; set; }
        public string? effort { get; set; }
        public SpeechPart[]? speechParts { get; set; }
        public int? memoryCount { get; set; }
        public string? audioPath { get; set; }
        public bool followUp { get; set; }
        public bool endConversation { get; set; }
        public bool resultUnconfirmed { get; set; }
        public bool taskSuggested { get; set; }
        public string? status { get; set; }
        public string? state { get; set; }
        public int step { get; set; }
        public string? stage { get; set; }
        public string? action { get; set; }
        public string? error { get; set; }
    }

    private Event? Read(string name)
    {
        try
        {
            using var file = new FileStream(Path.Combine(Folder, name), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var ev = JsonSerializer.Deserialize<Event>(file);
            // Only DialogueClient can validate and authorize sentence playback.
            if (ev != null) ev.speechParts = null;
            return ev;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    internal const string RequiredVersion = "1.10.0";
    internal readonly record struct Connection(string? Instance, string? Release, bool Duplex, bool WindowActions = false)
    {
        public bool Online => Instance != null;
        public bool NeedsReload => Online && (!Version.TryParse(Release, out var v) || v < Version.Parse(RequiredVersion));
    }

    public bool IsOnline(long now) => Status(now).Online;
    private string? Heartbeat(long now) => Status(now).Instance;
    internal Connection Status(long now) => ReadStatus(Folder, now);

    internal static Connection ReadStatus(string folder, long now)
    {
        try
        {
            var file = Path.Combine(folder, "heartbeat.json");
            if (!File.Exists(file)) return default;
            using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (input.Length > 16384) return default;
            using var doc = JsonDocument.Parse(input);
            var root = doc.RootElement;
            if (!root.TryGetProperty("version", out var version) || !version.TryGetInt32(out int protocol) ||
                protocol < 2 || !root.TryGetProperty("at", out var at) || !at.TryGetInt64(out long stamp) ||
                now - stamp is < -5000 or >= 18000 || !root.TryGetProperty("instanceId", out var id) ||
                string.IsNullOrWhiteSpace(id.GetString())) return default;
            string? release = root.TryGetProperty("bridgeVersion", out var v) && v.ValueKind == JsonValueKind.String &&
                v.GetString() is { Length: <= 15 } label && Version.TryParse(label, out var parsed) &&
                parsed.Build >= 0 && parsed.Revision < 0 && parsed.ToString() == label ? label : null;
            bool duplex = root.TryGetProperty("duplex", out var flag) && flag.ValueKind == JsonValueKind.Number &&
                flag.TryGetInt32(out var enabled) && enabled == 1;
            bool windows = root.TryGetProperty("windowActions", out var local) && local.ValueKind == JsonValueKind.Number &&
                local.TryGetInt32(out var allow) && allow == 1;
            return new(id.GetString(), release, duplex, windows);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or IOException or UnauthorizedAccessException) { return default; }
    }

    public string Submit(string text, bool ttsEnabled, long speechEndAt, long utteranceDoneAt)
    {
        if (Active != null) throw new InvalidOperationException("上一条指令仍在处理");
        var now = DateTime.Now;
        string name = $"cmd-{now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.json";
        long tFinal = Now;
        _instance = Heartbeat(tFinal) ?? throw new InvalidOperationException("语音桥未连接");
        var record = new { ts = now.ToString("yyyy-MM-dd HH:mm:ss"), text, tFinal, speechEndAt, utteranceDoneAt,
            ttsEnabled, preview = 1, instanceId = _instance, windowEpoch = _windowEpoch };
        string json = JsonSerializer.Serialize(record, new JsonSerializerOptions
            { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        var inbox = Path.Combine(_data, "inbox");
        Directory.CreateDirectory(inbox);
        var file = Path.Combine(inbox, name);
        File.WriteAllText(file + ".tmp", json, new UTF8Encoding(false));
        File.Move(file + ".tmp", file);
        Active = name;
        _started = _lastContact = tFinal;
        _doneSince = 0;
        _accepted = false;
        // A history failure cannot turn a successfully submitted command into a retry.
        try
        {
            File.AppendAllText(Path.Combine(_data, "history.jsonl"), json + "\n", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(_data, "last-command.txt"), text, new UTF8Encoding(false));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("local history unavailable"); }
        return name;
    }

    public bool Cancel()
    {
        if (Active is not { } file) return true;
        try
        {
            var dir = Path.Combine(Folder, "cancel");
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, file), Array.Empty<byte>());
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warn("cancel marker unavailable");
            return false;
        }
        finally { Retire(); }
    }

    private void Retire()
    {
        if (Active != null) Remember(Active);
        Active = null;
        _doneSince = 0;
    }

    private void Remember(string file)
    {
        if (_retired.Count >= 512) _retired.Remove(_retired.First());
        _retired.Add(file);
    }

    public Event? Poll(long now, bool allowExternal = false)
    {
        // reply.json is immutable between atomic replacements. Avoid re-reading it in standby.
        var path = Path.Combine(Folder, "reply.json");
        long stamp = File.GetLastWriteTimeUtc(path).Ticks;
        if (File.Exists(path) && (stamp != _replyStamp || _doneSince != 0))
        {
            var reply = Read("reply.json");
            if (reply != null)
            {
                _replyStamp = stamp;
                if (!string.IsNullOrEmpty(reply.id) && reply.id != _priorReply)
                {
                    _priorReply = reply.id;
                    if (reply.file != null && !_retired.Contains(reply.file))
                    {
                        bool own = Active == reply.file;
                        // Controlled inbox tests may be sent directly, outside VoiceWake.
                        bool external = Active == null && allowExternal && stamp >= DateTimeOffset.FromUnixTimeMilliseconds(_boot).UtcTicks
                            && Read("last-delivery.json") is { status: "delivered" } ack && ack.file == reply.file;
                        if (own || external)
                        {
                            if (!own) Remember(reply.file);
                            Retire();
                            return reply;
                        }
                    }
                }
            }
        }
        if (Active == null) return null;
        var delivery = Read("last-delivery.json");
        var progress = Read("progress.json");
        if (delivery?.file != Active) delivery = null;
        if (progress?.file != Active) progress = null;
        if (delivery != null || progress != null) _accepted = true;
        if (delivery?.status is "error" or "cancelled" || progress?.state is "error" or "cancelled")
        {
            bool stopped = delivery?.status == "cancelled" || progress?.state == "cancelled";
            Retire();
            return new Event { state = "error", error = stopped ? "操作已取消" : progress?.error ?? delivery?.error ?? "指令未完成" };
        }
        if (progress?.state == "done" && _doneSince == 0) _doneSince = now;
        if (_accepted && now - _lastContact >= 5000 && Heartbeat(now) is { } instance)
        {
            if (instance != _instance)
            {
                Cancel();
                return new Event { state = "error", error = "语音桥重启，结果未确认" };
            }
            _lastContact = now;
        }
        if (!_accepted && now - _started >= 4800 || _accepted && now - _lastContact >= 22000
            || _doneSince != 0 && now - _doneSince >= 3000)
        {
            bool requested = Cancel();
            return new Event { state = "error", error = !requested ? "未能确认停止，请检查 DSH" :
                _doneSince != 0 ? "指令已结束，未收到回复" : _accepted ? "连接已中断，请检查 DSH" : "语音桥未响应，请检查 DSH" };
        }
        return progress;
    }
}
