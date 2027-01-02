using System.Text.Json;

namespace VoiceWake;

internal sealed partial class TrayContext
{
    // Uses the real tray routing and heartbeat reader. No desktop APIs, microphone or network.
    private void CheckWindowUi(string instanceId)
    {
        static void Check(bool condition, string test)
        {
            if (!condition) throw new InvalidOperationException("Window UI: " + test);
        }
        void Beat(int windowActions = 1, string? instance = null) =>
            File.WriteAllBytes(Path.Combine(_bridge.Folder, "heartbeat.json"), JsonSerializer.SerializeToUtf8Bytes(new
            {
                version = 2, duplex = 1, instanceId = instance ?? instanceId, at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                bridgeVersion = BridgeClient.RequiredVersion, windowActions
            }));
        var inbox = Path.Combine(AppPaths.DataDir, "inbox");
        int count = Directory.GetFiles(inbox).Length;
        void Voice(string text)
        {
            OnFinalText(text, handsFree: _desk.Active);
            PollConversation();
            Check(_bridge.Active == null && _dialogue.Active == null && Directory.GetFiles(inbox).Length == count,
                "local request escaped to DSH: " + text);
        }
        var pad = new WindowTarget(11, 21, "notepad", true, false, false) { Stamp = new(21, 123, "pad") };
        var chat = new WindowTarget(12, 22, "weixin", false, false, false);
        WindowTarget[] windows = [pad, chat];
        int reads = 0;
        _snapshot = () => { reads++; return windows; };
        var operations = new List<(WindowTarget, WindowVerb)>();
        _applyWindow = (target, verb, token) =>
        {
            operations.Add((target, verb));
            return Task.FromResult(WindowOutcome.Changed);
        };
        Beat(0);
        Voice("切换到微信");
        Check(reads == 0 && operations.Count == 0 && _lastReply.Contains("未允许"), "bridge restrictions");
        Beat();
        _spokenFocus = 99;
        Voice("把当前窗口最小化");
        Check(operations.Count == 0 && _lastReply.Contains("前台窗口变了"), "changed during recognition");
        _spokenFocus = null;
        Voice("把当前窗口最小化");
        Check(operations.SequenceEqual([(pad, WindowVerb.Minimize)]) && !_assistantWorking && !_desk.Busy &&
            _lastReply.Contains("已最小化"), "ordinary direct command");
        StartChat();
        Voice("我现在在用什么应用");
        Check(_lastReply.Contains("记事本") && _lastAudio == null && operations.Count == 1, "private read only");
        Voice("切到微信");
        Check(_desk.Proposal == "切换到微信" && operations.Count == 1, "hands-free waits for confirmation");
        Voice("确认执行？");
        Check(_desk.Proposal == null && operations.Count == 1, "question cannot approve");
        Voice("切到微信");
        Voice("还有几个任务");
        Check(_lastReply.Contains("等你确认") && _desk.Proposal != null &&
            _overlay.AccessibleName!.Contains("等你确认"), "asking about count keeps the pending action and displays count");
        Voice("不对，改成最大化记事本");
        Check(_desk.Proposal == "最大化记事本" && operations.Count == 1, "correction did not rebind");
        Voice("确认执行");
        Check(operations.Count == 2 && operations.Last() == (pad, WindowVerb.Maximize) &&
            _lastReply == "已最大化记事本。", "corrected target");
        Voice("再说一遍");
        Voice("确认执行");
        Check(operations.Count == 2 && _desk.Proposal == null, "no replay or double confirmation");
        Voice("最小化这个窗口");
        windows = [pad with { Stamp = new(21, 456, "pad") }, chat];
        Voice("确认执行");
        Check(_lastReply.Contains("窗口已经变化") && operations.Count == 2, "stale PID or handle");
        Voice("回复后台，切到微信");
        Check(_desk.Proposal == "补充任务，切到微信" && _windowProposal == null, "preserve reply to task");
        Voice("取消");
        windows = [chat, chat with { Handle = 24 }];
        Voice("切到微信");
        Check(_desk.Proposal == null && _lastReply.Contains("2 个") && operations.Count == 2, "ambiguous windows");
        windows = [pad, chat];
        Voice("切到微信");
        Beat(instance: "different");
        Voice("确认执行");
        Check(operations.Count == 2 && _lastReply.Contains("改变"), "reconnected bridge requires new approval");
        Beat();
        _settings.WindowShortcuts = [new("写作", "记事本", "切换到")];
        Voice("快捷口令，写作");
        Check(_desk.Proposal == "切换到记事本", "show actual shortcut destination");
        _settings.WindowShortcuts = [new("写作", "微信", "切换到")];
        Voice("确认执行");
        Check(operations.Count == 2 && _lastReply.Contains("改变"), "changed shortcut");
        _settings.WindowActionsEnabled = false;
        Voice("快捷口令，写作");
        Check(_desk.Proposal == null && _lastReply.Contains("已关闭"), "disabled shortcut");
        _settings.WindowActionsEnabled = true;
        _settings.WindowShortcuts = [];
        Voice("快捷口令，写作");
        Check(_desk.Proposal == null && _lastReply.Contains("没找到"), "missing shortcut");
        Voice("最小化当前窗口");
        windows = [pad with { Focus = 71, Foreground = false }];
        InterruptVoice();
        RouteSpeech(new(VoiceIntent.Confirm), 71);
        Check(operations.Count == 3 && operations.Last() == (windows[0], WindowVerb.Minimize),
            "task dialog can confirm only the original pinned window");
        windows = [pad, chat];
        Voice("切换到记事本");
        Voice("确认执行");
        Voice("把它最大化");
        Check(_desk.Proposal == "最大化当前窗口", "resolve a verified local follow-up");
        Voice("确认执行");
        Check(operations.Last() == (pad, WindowVerb.Maximize), "apply follow-up to original focus");
        windows = [chat with { Foreground = true }];
        Voice("把它最小化");
        Check(_desk.Proposal == null && _lastReply.Contains("不在前台"), "do not transfer pronoun to a different window");
        windows = [pad, chat];
        _lastWindow = (pad, Environment.TickCount64 - 1);
        Voice("把它还原");
        Check(_desk.Proposal == null && _lastReply.Contains("超时"), "reference timeout");
        _applyWindow = (_, _, _) => Task.FromResult(WindowOutcome.Unconfirmed);
        Voice("切换到微信");
        Voice("确认执行");
        Check(!_assistantWorking && _lastReply.Contains("没能确认"), "unconfirmed result never retries through DSH");
        var pending = new TaskCompletionSource<WindowOutcome>();
        CancellationToken cancelled = default;
        _applyWindow = (_, _, token) => { cancelled = token; return pending.Task; };
        Voice("切换到微信");
        Voice("确认执行");
        Check(_assistantWorking && _windowRun != null && _desk.Busy, "await verification");
        Voice("切换到记事本");
        Check(_desk.Proposal == null && _desk.Waiting == 0, "never queue a window action");
        Voice("取消后台任务");
        Check(cancelled.IsCancellationRequested && !_assistantWorking && !_desk.Busy, "cancel active local work");
        pending.SetResult(WindowOutcome.Changed);
        Application.DoEvents();
        Check(_desk.Completion == null && !_desk.LastResult.Contains("已切换"), "late verification ignored");
        EndChat(false);
        _snapshot = () => throw new InvalidOperationException("unexpected snapshot outside fixture");
        _applyWindow = (_, _, _) => throw new InvalidOperationException("unexpected local action outside fixture");
        Console.WriteLine("Window UI: ordinary and duplex routing, private queries, corrections, consent, stale targets, replay and cancellation passed.");
    }
}
