namespace VoiceWake;

internal sealed partial class TrayContext
{
    private Func<WindowTarget[]> _snapshot = DesktopWindows.Snapshot;
    private Func<WindowTarget, WindowVerb, CancellationToken, Task<WindowOutcome>> _applyWindow = DesktopWindows.ApplyAsync;
    private sealed record WindowProposal(WindowCommand Command, WindowTarget Target, string Instance);
    private WindowProposal? _windowProposal;
    private (WindowTarget Target, long Until)? _lastWindow;
    private nint? _spokenFocus;
    private CancellationTokenSource? _windowRun;
    private BridgeClient.Event? _windowCompletion;

    private bool HandleWindow(WindowCommand command, bool ask)
    {
        // Turning off the fast path restores the normal task route. Shortcut names
        // and local inventory questions never become instructions for another agent.
        bool inspect = command.Verb == WindowVerb.Inspect;
        if (!_settings.WindowActionsEnabled && command.Shortcut == null && !inspect) return false;
        // Only resolve "把它最大化" after a verified local action. Leave ordinary
        // app-launch continuations with the bridge that actually opened the app.
        bool refersBack = command.App == WindowCommands.Previous;
        if (refersBack && _lastWindow == null) return false;
        var reference = _lastWindow;
        _lastWindow = null;
        if (refersBack) command = command with { App = WindowCommands.Current };
        _desk.Decline();
        _windowProposal = null;
        _paused = null;
        _sideTurn = _desk.Active || ask;
        if (ask) _lastActivity = Environment.TickCount64;
        _poll.Interval = 80;
        if (!_settings.WindowActionsEnabled) WindowNotice("窗口直达已关闭，可在设置的电脑操作里开启。");
        else if (inspect)
        {
            string answer = WindowCommands.Resolve(command, command.App == "" ? [] : WindowSnapshot(), out _);
            _repeatable = null;
            // Use the existing device-only speech path, including when cloud TTS is preferred.
            _memoryAnswer = new(answer, "本机窗口 · 点击查看", answer);
        }
        else if (_assistantWorking || _desk.Busy || _desk.Waiting > 0)
            WindowNotice("后台还有任务。等它完成后，再说一次窗口指令。");
        else
        {
            var status = _bridge.Status(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            if (!status.Online || status.NeedsReload) WindowNotice("请在 DSH 启动或重载新版语音桥。");
            else if (!status.WindowActions) WindowNotice("当前语音桥未允许窗口直达，没有执行。");
            else
            {
                string reason = WindowCommands.Resolve(command, WindowSnapshot(), out var target);
                if (target == null) WindowNotice(reason);
                else if (refersBack && (reference is not { } last || last.Until <= Environment.TickCount64 ||
                    !SameWindow(target.Value, last.Target)))
                    WindowNotice("刚才的窗口已不在前台或已超时，请重新说出应用名。");
                else if (command.App == WindowCommands.Current && _spokenFocus is { } focus && focus != target.Value.Handle)
                    WindowNotice("说话期间前台窗口变了，请重新说一次。");
                else if (ask)
                {
                    _windowProposal = new(command, target.Value, status.Instance!);
                    // Show the concrete action, including when the user spoke just an alias.
                    string prompt = _desk.Suggest(command.Description, Environment.TickCount64);
                    Say(prompt, $"要{command.Description}吗？请核对后再确认。");
                }
                else StartWindow(command, target.Value);
            }
        }
        TaskChanged();
        if (!ask && _windowRun == null) PollBridge();
        return true;
    }

    private WindowTarget[] WindowSnapshot()
    {
        try { return _snapshot(); }
        catch (Exception ex) { Log.Warn("window snapshot: " + ex.GetType().Name); return []; }
    }

    private void WindowNotice(string message) => _desk.Answer = new() { text = message };

    private static bool SameWindow(WindowTarget left, WindowTarget right) =>
        left.Handle == right.Handle && left.ProcessId == right.ProcessId && left.Stamp == right.Stamp &&
        left.ProcessName == right.ProcessName;

    private bool ConfirmWindow(long now, nint confirmFrom)
    {
        if (_windowProposal is not { } pending || _desk.Proposal == null) return false;
        _windowProposal = null;
        // Never place a focus-dependent action in the general queue.
        if (_desk.Busy || _desk.Waiting > 0 || _assistantWorking)
        {
            _desk.Decline();
            TaskChanged();
            Say("后台还有任务，窗口操作没有排队。");
            return true;
        }
        var decision = _desk.Confirm(now);
        TaskChanged();
        if (decision.Intent != VoiceIntent.Confirm) { Say(decision.Text); return true; }
        var command = pending.Command;
        var status = _bridge.Status(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        if (!_settings.WindowActionsEnabled || status.Instance != pending.Instance || !status.WindowActions || status.NeedsReload ||
            decision.Text != command.Description || command.Shortcut != null &&
            WindowCommands.Parse("快捷口令" + command.Shortcut, _settings.WindowShortcuts) != command)
        {
            Say("设置或连接已改变，窗口操作没有执行。");
            return true;
        }
        var windows = WindowSnapshot();
        WindowCommands.Resolve(command, windows, out var selected);
        // Only an explicit click in our own task dialog may mediate focus.
        // Still require the exact original process, thread, class and window.
        if (command.App == WindowCommands.Current && confirmFrom != 0 &&
            windows.FirstOrDefault().Focus == confirmFrom)
            selected = windows.FirstOrDefault(w => w.Handle == pending.Target.Handle);
        if (selected is not { } current || !SameWindow(current, pending.Target))
        {
            Say("窗口已经变化，请重新指定要操作的窗口。");
            return true;
        }
        StartWindow(command, current);
        return true;
    }

    private void StartWindow(WindowCommand command, WindowTarget target)
    {
        _windowRun = new();
        _lastWindow = null;
        _bridge.ResetWindowContext();
        _assistantWorking = true;
        _desk.Started(command.Description);
        _desk.Report(new() { stage = "正在核对窗口" });
        _engine.SetAssistantWorking(true);
        _poll.Interval = 80;
        TaskChanged();
        UpdateStatusText();
        _ = RunWindowAsync(command, target, _windowRun);
    }

    private async Task RunWindowAsync(WindowCommand command, WindowTarget target, CancellationTokenSource owner)
    {
        long start = Environment.TickCount64;
        WindowOutcome outcome;
        try { outcome = await _applyWindow(target, command.Verb, owner.Token); }
        catch (Exception ex)
        {
            Log.Warn("window action: " + ex.GetType().Name);
            outcome = WindowOutcome.Unconfirmed;
        }
        finally { owner.Dispose(); }
        if (_exiting || _windowRun != owner) return;
        _windowRun = null;
        long tick = Environment.TickCount64;
        if ((outcome is WindowOutcome.Changed or WindowOutcome.Already) && command.Verb != WindowVerb.Minimize)
            _lastWindow = (target, tick + 30000);
        Log.Info($"window: result={outcome}, elapsedMs={tick - start}");
        _managedCompletion = _desk.Active || _sideTurn || _inputBusy;
        EndWorkingState();
        _windowCompletion = new() { text = WindowCommands.Report(command, outcome) };
        _desk.Completed(_windowCompletion, tick);
        _announceAfter = tick;
        TaskChanged();
        PollBridge();
    }

    private bool CancelWindow()
    {
        if (_windowRun is not { } run) return false;
        _windowRun = null;
        run.Cancel();
        return true;
    }
}
