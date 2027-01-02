using System.Text.Json;

namespace VoiceWake;

public sealed partial class VoiceEngine
{
    // Exercise playback ownership and listening transitions without ever opening a device.
    internal static VoiceEngine OfflineEngine(AppSettings settings) => new(settings)
    {
        _state = EngineState.Listening, _keywordState = EngineState.Listening, _captureOnline = true
    };

    internal void SimulateInputState(EngineState state) => SetState(state, "");
}

internal sealed partial class TrayContext
{
    private Func<SpeechStream, CancellationToken, Task>? _offlineStreamPlayer;
    // Skip the production constructor (capture, visible icon, global listeners and timers).
    private TrayContext(AppSettings offlineSettings)
    {
        _settings = offlineSettings;
        _engine = VoiceEngine.OfflineEngine(_settings);
        _engine.StateChanged += OnStateChanged;
        _state = _engine.State;
        _overlay = new OverlayForm(_settings) { Offscreen = true };
        _tray = new NotifyIcon();
        _menu = new TrayMenu(_updatesItem, _updates.CurrentVersion);
    }

    internal static void RunConversationUiSelfTest(DirectoryInfo temporaryRoot)
    {
        if (AppPaths.Root != temporaryRoot.FullName || Directory.Exists(AppPaths.DataDir))
            throw new InvalidOperationException("Conversation UI test needs an empty temporary root");
        using var tray = new TrayContext(new AppSettings
        {
            PlayCueSound = false, CopyTranscript = false, TtsEnabled = false, MuteOtherSpeakersWhileListening = false
        });
        try { tray.CheckConversation(); }
        finally
        {
            tray.ShutdownUpdates();
            tray._poll.Dispose();
            tray._engine.Dispose();
            tray._tray.Dispose();
            tray._menu.Dispose();
            tray._icon?.Dispose();
            tray._overlay.Dispose();
            tray._ui.Dispose();
        }
        Console.WriteLine("Conversation UI: confirmed work, interruption, reply priority, exit and cancellation passed.");
    }

    private void CheckConversation()
    {
        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("Conversation UI: " + message);
        }
        static void Write(string path, object value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(value));
        }
        string ConfirmTask()
        {
            OnFinalText("新任务，整理文件");
            Check(_desk.Proposal == "整理文件" && _bridge.Active == null, "must wait for confirmation");
            PollConversation();
            OnFinalText("确认执行");
            Check(_desk.Busy && _assistantWorking && _desk.Proposal == null, "confirmation did not start work");
            string file = _bridge.Active ?? throw new InvalidOperationException("No task");
            Check(File.Exists(Path.Combine(AppPaths.DataDir, "inbox", file)), "missing desktop command");
            return file;
        }

        const string instanceId = "offline-ui";
        string bridge = _bridge.Folder, dialogue = Path.Combine(bridge, "dialogue");
        Write(Path.Combine(bridge, "heartbeat.json"),
            new { version = 2, duplex = 1, instanceId, at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });
        StartChat();
        Check(_desk.Active && _engine.DuplexMode && _overlay.Duplex, "conversation did not start");
        var work = ConfirmTask();
        OnFinalText("为什么天空是蓝色的");
        var first = _dialogue.Active ?? throw new InvalidOperationException("No first question");
        _settings.DuplexNoiseGuard = true;
        OnFinalText("嗯……", handsFree: true);
        OnFinalText("我刚才不是跟你说的。", handsFree: true);
        Check(_dialogue.Active == first && _bridge.Active == work, "an aside replaced the question or interrupted the task");
        _engine.SimulateInputState(EngineState.Woken);
        _engine.SimulateInputState(EngineState.Listening);
        Check(_dialogue.Active == first && !File.Exists(Path.Combine(dialogue, "cancel", first)),
            "unrecognized noise cancelled a pending question");
        _engine.SimulateInputState(EngineState.Woken);
        Check(_bridge.Active == work && _desk.Busy && !File.Exists(Path.Combine(bridge, "cancel", work)),
            "interruption cancelled background task");
        _engine.SimulateInputState(EngineState.Recognizing);
        _engine.SimulateInputState(EngineState.Showing);
        OnFinalText("为什么海水是咸的");
        Check(File.Exists(Path.Combine(dialogue, "cancel", first)), "real interruption did not retire previous question");
        var current = _dialogue.Active ?? throw new InvalidOperationException("No replacement question");
        Check(current != first && File.Exists(Path.Combine(dialogue, "inbox", current)), "missing replacement");
        Write(Path.Combine(dialogue, "out", current),
            new { file = current, instanceId, state = "done", id = "answer", text = "前台回答" });
        Write(Path.Combine(bridge, "reply.json"), new { file = work, id = "result", text = "后台结果" });
        PollConversation();
        Check(_lastReply == "前台回答" && _desk.Answer == null && _desk.Completion?.text == "后台结果" &&
              !_assistantWorking && !_desk.Busy, "simultaneous answers did not prioritize conversation");
        _announceAfter = _replyHold = 0;
        PollConversation();
        Check(_lastReply.Contains("后台结果") && _desk.Completion == null, "lost task result");
        OnFinalText("再说一遍");
        PollConversation();
        Check(_lastReply.Contains("后台结果") && _dialogue.Active == null && _bridge.Active == null &&
            Directory.GetFiles(Path.Combine(AppPaths.DataDir, "inbox")).Length == 1, "replay re-submitted work");

        var next = ConfirmTask();
        OnFinalText("结束聊天");
        Check(!_desk.Active && !_engine.DuplexMode && _assistantWorking && _bridge.Active == next &&
              !File.Exists(Path.Combine(bridge, "cancel", next)), "ending chat stopped the task");
        OnFinalText("取消后台任务");
        Check(!_desk.Busy && !_assistantWorking && _bridge.Active == null &&
              File.Exists(Path.Combine(bridge, "cancel", next)), "explicit cancellation missing");
        _sideTurn = false;
        OnFinalText("普通唤醒的任务");
        var original = _bridge.Active;
        Check(original != null && !_managedTask, "ordinary task fixture");
        StartChat();
        _lastActivity = Environment.TickCount64 - _settings.DuplexIdleSeconds * 1000L - 1;
        PollConversation();
        Check(!_desk.Active && !_engine.DuplexMode && _bridge.Active == original, "idle exit leaves task running");
        Write(Path.Combine(bridge, "reply.json"), new { file = original, id = "late", text = "任务完成", followUp = true });
        PollConversation();
        _announceAfter = _replyHold = 0;
        PollConversation();
        Check(_lastReply.Contains("任务完成") && !_followUpPending && !_engine.DuplexMode,
            "late task must not reopen a retired conversation");
        _settings.DuplexOnWake = true;
        _engine.SimulateInputState(EngineState.Woken);
        Check(_desk.Active && _engine.DuplexMode, "opted-in wake did not open chat");
        _engine.SimulateInputState(EngineState.Showing);
        OnFinalText("帮我打开记事本");
        Check(_desk.Proposal != null && !_assistantWorking, "opted-in wake bypassed confirmation");
        OnFinalText("现在几点");
        PollConversation();
        Check(_desk.Proposal == null && _lastReply.StartsWith("现在是"), "topic change retained stale proposal");
        OnFinalText("确认执行");
        PollConversation();
        Check(_bridge.Active == null && _lastReply.Contains("没有待确认"), "executed stale proposal");
        Write(Path.Combine(bridge, "heartbeat.json"),
            new { version = 2, instanceId, at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });
        OnFinalText("为什么天是蓝色的");
        PollConversation();
        Check(_lastReply.Contains("重载新版语音桥") && _bridge.Active == null && _dialogue.Active == null,
            "legacy bridge fallback handed a question to desktop tools");
        EndChat(false);
        Check(!_overlay.Visible && !_tray.Visible && _replyTask == null, "test enabled UI or sound");
        Write(Path.Combine(bridge, "heartbeat.json"),
            new { version = 2, duplex = 1, instanceId, at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });
        CheckStreaming(dialogue, instanceId);
        CheckPlaybackUi();
        CheckWindowUi(instanceId);
        CheckLookupUi(instanceId);
        CheckLongSpeechUi(dialogue);
        CheckNotebook(dialogue, instanceId);
    }
}
