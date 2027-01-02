using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace VoiceWake;

public static class AppPaths
{
    public static string Root { get; private set; } = "";

    public static string FindRoot()
    {
        // 1) explicit override
        var env = Environment.GetEnvironmentVariable("VOICEWAKE_ROOT");
        if (!string.IsNullOrWhiteSpace(env) && Directory.Exists(env)) { Root = env; return Root; }

        // 2) walk up from the executable dir looking for config\settings.json
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "config", "settings.json")) &&
                Directory.Exists(Path.Combine(dir.FullName, "models")))
            { Root = dir.FullName; return Root; }
        }
        Root = AppContext.BaseDirectory;
        return Root;
    }

    public static string Abs(string p) => Path.IsPathRooted(p) ? p : Path.Combine(Root, p);

    public static string DataDir => Path.Combine(Root, "data");
    public static string LogDir => Path.Combine(Root, "logs");
}

public sealed class KwsSettings
{
    public string ModelDir { get; set; } = "models/sherpa-onnx-kws-zipformer-zh-en-3M-2025-12-20";
    public string Encoder { get; set; } = "";
    public string Decoder { get; set; } = "";
    public string Joiner { get; set; } = "";
    public string Tokens { get; set; } = "";
    public float Threshold { get; set; } = 0.25f;
    public float Score { get; set; } = 1.0f;
    public int NumThreads { get; set; } = 1;
}

public sealed class AsrSettings
{
    public string Model { get; set; } = "models/sensevoice-official/model.int8.onnx";
    public string Tokens { get; set; } = "config/sensevoice-tokens.txt";
    public string Language { get; set; } = "zh";
    public bool UseItn { get; set; } = true;
    public int NumThreads { get; set; } = 2;
}

public sealed class VadSettings
{
    internal const int MinLimitSeconds = 15, MaxLimitSeconds = 300;
    private const int DefaultLimitMs = 120_000;
    public int SilenceMs { get; set; } = 1300;
    /// <summary>Allow earlier submission of a complete short utterance. Zero disables this shortcut.</summary>
    public int EarlySilenceMs { get; set; } = 700;
    public int MaxUtteranceMs { get; set; } = DefaultLimitMs;
    public int NoSpeechTimeoutMs { get; set; } = 5000;
    public int MinSpeechMs { get; set; } = 150;
    // Fast eye mode: allow natural pauses during a continuous command session.
    public int FastEyeSilenceMs { get; set; } = 1800;
    public int FastEyeEarlySilenceMs { get; set; } = 1300;
    public int FastEyeMaxUtteranceMs { get; set; } = DefaultLimitMs;
    public int FastEyeNoSpeechTimeoutMs { get; set; } = 15000;

    internal int LimitMs(bool continuous) => Math.Clamp(continuous ? FastEyeMaxUtteranceMs : MaxUtteranceMs,
        MinLimitSeconds * 1000, MaxLimitSeconds * 1000);
}

public sealed class AppSettings
{
    public string WakeWord { get; set; } = "你好小yi";
    public string KeywordsFile { get; set; } = "config/keywords.txt";
    public KwsSettings Kws { get; set; } = new();
    public AsrSettings Asr { get; set; } = new();
    public VadSettings Vad { get; set; } = new();
    /// <summary>旧版「让路」开关，默认关闭：VoiceWake 以 WASAPI 共享模式与其他应用完全共享麦克风，
    /// 不抢麦、不中断其他应用，也不在自己的 KWS 上主动暂停。</summary>
    public bool YieldToOtherMicApps { get; set; } = false;
    /// <summary>仅当 YieldToOtherMicApps=true 时生效的旧版名单；默认空。</summary>
    public string[] YieldOnlyProcesses { get; set; } = Array.Empty<string>();
    public bool PlayCueSound { get; set; } = true;
    /// <summary>True = while actively listening to a command, mute all playback endpoints, then restore.</summary>
    public bool MuteOtherSpeakersWhileListening { get; set; } = true;
    public bool CopyTranscript { get; set; }
    public bool ReduceMotion { get; set; }
    public bool FollowActiveScreen { get; set; } = true;
    public const int CompactScale = 82;
    private int _overlayScalePercent = CompactScale;
    public int OverlayScalePercent
    {
        get => _overlayScalePercent;
        set => _overlayScalePercent = value is CompactScale or 90 or 100 ? value : CompactScale;
    }
    public int OverlayMs { get; set; } = 6000;
    /// <summary>ASR 模型空闲多少分钟后卸载（0 = 不卸载）。下次唤醒时再懒加载。</summary>
    public double AsrIdleMinutes { get; set; } = 5;
    /// <summary>是否朗读回复。下方音色和语速用于 Edge-TTS 备用语音。</summary>
    public bool TtsEnabled { get; set; } = true;
    public bool PreferLocalVoice { get; set; }
    public string TtsVoice { get; set; } = "zh-CN-XiaoxiaoNeural";
    public string TtsRate { get; set; } = "+0%";
    public string TtsPython { get; set; } = "";
    /// <summary>回复播完后自动续听的等待时长（毫秒，默认 5 秒）。</summary>
    public int FollowUpWaitMs { get; set; } = 5000;
    /// <summary>true（默认）= 每轮回复后都自动续听 5 秒；false = 只有模型输出 [[FOLLOW_UP]] 标记才续听的旧行为。</summary>
    public bool FollowUpAlways { get; set; } = true;
    // Opt-in only. A fresh launch still waits for a deliberate wake or tray gesture.
    public bool DuplexOnWake { get; set; }
    public bool DuplexStreamSpeech { get; set; } = true;
    public bool DuplexNoiseGuard { get; set; }
    public bool WindowActionsEnabled { get; set; } = true;
    private WindowShortcut[] _shortcuts = [];
    [JsonInclude]
    internal WindowShortcut[] WindowShortcuts
    {
        get => _shortcuts;
        set => _shortcuts = WindowCommands.Validate(value);
    }
    // An optional local override for installations whose DSH bridge uses memoryDir.
    public string MemoryDir { get; set; } = "";
    private int _duplexIdleSeconds = 60;
    public int DuplexIdleSeconds
    {
        get => _duplexIdleSeconds;
        set => _duplexIdleSeconds = Math.Clamp(value, 10, 300);
    }
    /// <summary>续听时额外的「停止词」；内置还识别 不用了 / 算了 / 取消 / 停止 … 的常见变体。</summary>
    public string[] FollowUpStopWords { get; set; } = { "不用了", "不用", "算了", "取消", "停止", "不需要了", "没事了", "先这样", "结束" };

    public static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,   // settings.json 用 camelCase（wakeWord…），属性是 PascalCase
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static string LocalFile => Path.Combine(AppPaths.DataDir, "settings.local.json");

    private static JsonObject ReadObject(string path)
    {
        if (!File.Exists(path)) return new JsonObject(new JsonNodeOptions { PropertyNameCaseInsensitive = true });
        return JsonNode.Parse(File.ReadAllText(path),
            new JsonNodeOptions { PropertyNameCaseInsensitive = true },
            new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })
            as JsonObject ?? throw new JsonException("配置内容应为 JSON 对象。");
    }

    private static void Merge(JsonObject target, JsonObject overrides)
    {
        foreach (var (key, value) in overrides)
        {
            if (value is JsonObject nested && target[key] is JsonObject group) Merge(group, nested);
            else target[key] = value?.DeepClone();
        }
    }

    private static AppSettings ReadSettings(bool includeLocal)
    {
        var source = ReadObject(Path.Combine(AppPaths.Root, "config", "settings.json"));
        // Incremental updates keep config/settings.json. Omit old shipped values
        // before merging, so even a matching override in settings.local.json wins.
        if (source["vad"] is JsonObject vad)
        {
            void OmitLegacyDefault(string key, int previous)
            {
                if (vad[key] is JsonValue node && node.TryGetValue<int>(out var ms) && ms == previous)
                    vad.Remove(key);
            }
            OmitLegacyDefault("maxUtteranceMs", 20_000);
            OmitLegacyDefault("fastEyeMaxUtteranceMs", 45_000);
            OmitLegacyDefault("silenceMs", 1100);
        }
        if (includeLocal) Merge(source, ReadObject(LocalFile));
        var result = source.Deserialize<AppSettings>(JsonOpts);
        if (result?.Kws == null || result.Vad == null || result.Asr == null)
            throw new JsonException("语音配置缺少必要的参数组。");
        return result;
    }

    public static AppSettings Load()
    {
        if (File.Exists(LocalFile))
        {
            try { return ReadSettings(true); }
            catch (Exception ex) { Log.Warn("local settings ignored: " + ex.Message); }
        }
        try { return ReadSettings(false); }
        catch (Exception ex) { Log.Warn("settings load failed: " + ex.Message); return new AppSettings(); }
    }

    // Persist only edited preferences, never the absolute model paths produced by Validate().
    // Re-read the local document so unrelated keys (including nested keys) survive the save.
    internal void SavePreferences(AppSettings edited)
    {
        var defaults = ReadSettings(false);
        var local = ReadObject(LocalFile);
        var apply = new List<Action>();
        void Set<T>(string key, Func<AppSettings, T> get, Action<T> update, string? section = null)
        {
            T value = get(edited);
            if (EqualityComparer<T>.Default.Equals(value, get(this))) return;
            var group = section == null ? local : (local[section] ??= new JsonObject()).AsObject();
            if (EqualityComparer<T>.Default.Equals(value, get(defaults))) group.Remove(key);
            else group[key] = JsonValue.Create(value);
            if (section != null && group.Count == 0) local.Remove(section);
            apply.Add(() => update(value));
        }
        Set("followUpAlways", s => s.FollowUpAlways, v => FollowUpAlways = v);
        Set("duplexOnWake", s => s.DuplexOnWake, v => DuplexOnWake = v);
        Set("duplexStreamSpeech", s => s.DuplexStreamSpeech, v => DuplexStreamSpeech = v);
        Set("duplexNoiseGuard", s => s.DuplexNoiseGuard, v => DuplexNoiseGuard = v);
        Set("windowActionsEnabled", s => s.WindowActionsEnabled, v => WindowActionsEnabled = v);
        if (!WindowShortcuts.SequenceEqual(edited.WindowShortcuts))
        {
            var shortcuts = edited.WindowShortcuts.ToArray();
            if (shortcuts.SequenceEqual(defaults.WindowShortcuts)) local.Remove("windowShortcuts");
            else local["windowShortcuts"] = JsonSerializer.SerializeToNode(shortcuts);
            apply.Add(() => WindowShortcuts = shortcuts);
        }
        Set("duplexIdleSeconds", s => s.DuplexIdleSeconds, v => DuplexIdleSeconds = v);
        Set("followUpWaitMs", s => s.FollowUpWaitMs, v => FollowUpWaitMs = v);
        Set("playCueSound", s => s.PlayCueSound, v => PlayCueSound = v);
        Set("muteOtherSpeakersWhileListening", s => s.MuteOtherSpeakersWhileListening, v => MuteOtherSpeakersWhileListening = v);
        Set("copyTranscript", s => s.CopyTranscript, v => CopyTranscript = v);
        Set("reduceMotion", s => s.ReduceMotion, v => ReduceMotion = v);
        Set("followActiveScreen", s => s.FollowActiveScreen, v => FollowActiveScreen = v);
        Set("overlayScalePercent", s => s.OverlayScalePercent, v => OverlayScalePercent = v);
        Set("ttsEnabled", s => s.TtsEnabled, v => TtsEnabled = v);
        Set("preferLocalVoice", s => s.PreferLocalVoice, v => PreferLocalVoice = v);
        Set("ttsVoice", s => s.TtsVoice, v => TtsVoice = v);
        Set("ttsRate", s => s.TtsRate, v => TtsRate = v);
        Set("silenceMs", s => s.Vad.SilenceMs, v => Vad.SilenceMs = v, "vad");
        Set("earlySilenceMs", s => s.Vad.EarlySilenceMs, v => Vad.EarlySilenceMs = v, "vad");
        Set("maxUtteranceMs", s => s.Vad.MaxUtteranceMs, v => Vad.MaxUtteranceMs = v, "vad");
        Set("fastEyeMaxUtteranceMs", s => s.Vad.FastEyeMaxUtteranceMs, v => Vad.FastEyeMaxUtteranceMs = v, "vad");
        Set("noSpeechTimeoutMs", s => s.Vad.NoSpeechTimeoutMs, v => Vad.NoSpeechTimeoutMs = v, "vad");
        Set("threshold", s => s.Kws.Threshold, v => Kws.Threshold = v, "kws");
        if (apply.Count == 0) return;

        Directory.CreateDirectory(AppPaths.DataDir);
        string temp = LocalFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, local.ToJsonString(JsonOpts));
            File.Move(temp, LocalFile, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        foreach (var update in apply) update();
    }

    public void Validate()
    {
        var kwsDir = AppPaths.Abs(Kws.ModelDir);
        if (string.IsNullOrEmpty(Kws.Encoder)) Kws.Encoder = Path.Combine(kwsDir, "encoder-epoch-13-avg-2-chunk-16-left-64.int8.onnx");
        if (string.IsNullOrEmpty(Kws.Decoder)) Kws.Decoder = Path.Combine(kwsDir, "decoder-epoch-13-avg-2-chunk-16-left-64.onnx");
        if (string.IsNullOrEmpty(Kws.Joiner)) Kws.Joiner = Path.Combine(kwsDir, "joiner-epoch-13-avg-2-chunk-16-left-64.int8.onnx");
        if (string.IsNullOrEmpty(Kws.Tokens)) Kws.Tokens = Path.Combine(kwsDir, "tokens.txt");
        Kws.Encoder = AppPaths.Abs(Kws.Encoder);
        Kws.Decoder = AppPaths.Abs(Kws.Decoder);
        Kws.Joiner = AppPaths.Abs(Kws.Joiner);
        Kws.Tokens = AppPaths.Abs(Kws.Tokens);
        Asr.Model = AppPaths.Abs(Asr.Model);
        Asr.Tokens = AppPaths.Abs(Asr.Tokens);
        KeywordsFile = AppPaths.Abs(KeywordsFile);
    }
}

/// <summary>Tiny file logger (one file per day, thread safe).</summary>
public static class Log
{
    private static readonly object Gate = new();

    public static void Info(string msg) => Write("INFO", msg);
    public static void Warn(string msg) => Write("WARN", msg);
    public static void Error(string msg) => Write("ERROR", msg);

    private static void Write(string level, string msg)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppPaths.LogDir);
                var f = Path.Combine(AppPaths.LogDir, $"voicewake.{DateTime.Now:yyyy-MM-dd}.log");
                File.AppendAllText(f, $"{DateTime.Now:HH:mm:ss.fff} [{level}] {msg}{Environment.NewLine}");
            }
        }
        catch { /* logging must never crash the app */ }
    }
}
