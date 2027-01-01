using System.Collections.Concurrent;
using System.Text.Json;
using Part = VoiceWake.BridgeClient.SpeechPart;

namespace VoiceWake;

internal static class SpeechStreamSelfTest
{
    internal static async Task Run(Action<bool, string> check)
    {
        foreach (string text in new[] { "嗯。", "呃", "啊……", "唉", "那个，那个" })
            check(ConversationDesk.IsAside(text, true) && !ConversationDesk.IsAside(text, false), "optional filler guard " + text);
        foreach (string text in new[] { "嗯？", "好", "不", "对", "确认执行", "停", "我在想，为什么会下雨", "再说一遍", "那个是什么" })
            check(!ConversationDesk.IsAside(text, true), "keep valid utterance " + text);
        check(ConversationDesk.IsAside("我在自言自语。", false), "explicit aside");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var stream = new SpeechStream();
        Part a = new() { text = "第一句" }, b = new() { text = "第二句" }, c = new() { text = "第三句" };
        var began = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var prefetched = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var prepared = new ConcurrentQueue<string>();
        var played = new ConcurrentQueue<string>();
        var player = stream.PlayAsync((part, token) =>
        {
            prepared.Enqueue(part.text!);
            if (part == b) prefetched.TrySetResult();
            return Task.FromResult(part.text!);
        }, async (part, path, token) =>
        {
            played.Enqueue(path);
            began.TrySetResult();
            await release.Task.WaitAsync(token).ConfigureAwait(false);
        }, deadline.Token);
        stream.Publish([a], false);
        await began.Task.WaitAsync(deadline.Token).ConfigureAwait(false);
        check(!stream.Complete && played.SequenceEqual(["第一句"]), "play before model completes");
        stream.Publish([a], false);
        stream.Publish([a, b, c], true);
        await prefetched.Task.WaitAsync(deadline.Token).ConfigureAwait(false);
        check(prepared.Count == 2 && played.Count == 1, "one sentence of look-ahead and serial output");
        release.TrySetResult();
        await player.ConfigureAwait(false);
        check(played.SequenceEqual(["第一句", "第二句", "第三句"]) && prepared.Count == 3,
            "skipped and repeated snapshots do not duplicate playback");

        var interrupted = new SpeechStream();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
        interrupted.Publish([a, b, c], true);
        int starts = 0;
        try
        {
            await interrupted.PlayAsync((part, token) => Task.FromResult(part.text!), (_, _, token) =>
            {
                starts++;
                cancel.Cancel();
                return Task.CompletedTask;
            }, cancel.Token).ConfigureAwait(false);
            check(false, "cancellation ignored");
        }
        catch (OperationCanceledException) { check(starts == 1, "cancel discards all unread speech"); }

        var failed = new SpeechStream();
        failed.Publish([a, b], false);
        bool retired = false;
        try
        {
            await failed.PlayAsync(async (part, token) =>
            {
                if (part == b)
                {
                    try { await Task.Delay(Timeout.Infinite, token).ConfigureAwait(false); }
                    finally { retired = true; }
                }
                return "ok";
            }, (_, _, _) => throw new IOException("simulated output failure"), deadline.Token).ConfigureAwait(false);
            check(false, "device failure ignored");
        }
        catch (IOException) { check(retired, "failed audio device cancels prefetch"); }
    }
}

internal sealed partial class TrayContext
{
    private void CheckStreaming(string folder, string instanceId)
    {
        _ = _ui.Handle;
        StartChat();
        _settings.TtsEnabled = true;
        var played = new ConcurrentQueue<string>();
        _offlineStreamPlayer = (stream, token) => stream.PlayAsync((part, ct) => Task.FromResult(part.text!),
            (_, sentence, ct) => { played.Enqueue(sentence); return Task.CompletedTask; }, token);
        void Until(Func<bool> done, string message)
        {
            long deadline = Environment.TickCount64 + 3500;
            while (!done() && Environment.TickCount64 < deadline)
            {
                Application.DoEvents();
                PollConversation();
                Thread.Sleep(5);
            }
            if (!done()) throw new InvalidOperationException("Stream UI: " + message);
        }
        Part A = new() { id = "dialogue-" + Guid.NewGuid(), text = "先回答第一句。" };
        Part B = new() { id = "dialogue-" + Guid.NewGuid(), text = "再回答第二句。" };
        string reply = A.text + B.text;
        void Snapshot(string file, bool final)
        {
            Directory.CreateDirectory(Path.Combine(folder, "out"));
            File.WriteAllBytes(Path.Combine(folder, "out", file), JsonSerializer.SerializeToUtf8Bytes(new
            {
                instanceId, file, id = "reply", state = final ? "done" : "working", action = A.text,
                text = reply, speechText = reply, speechParts = final ? new[] { A, B } : new[] { A }
            }));
        }
        OnFinalText("请说两句话");
        var first = _dialogue.Active!;
        Snapshot(first, false);
        Until(() => played.Count == 1 && _replySpeaking && _dialogue.Active == first, "no early speech");
        CaptionSentence(_replyEpoch, A.text!, 1);
        if (_overlay.AccessibleName?.StartsWith(A.text!, StringComparison.Ordinal) != true ||
            !_overlay.AccessibleName.Contains("第 1 句"))
            throw new InvalidOperationException("Spoken sentence missing from the capsule");
        Snapshot(first, true);
        Until(() => !_replySpeaking && _lastReply == reply && played.Count == 2, "missing final text or audio");
        OnFinalText("再说一遍");
        Until(() => !_replySpeaking && played.Count == 4, "cannot replay the full stream");
        if (!played.SequenceEqual(new[] { A.text, B.text, A.text, B.text }) || _dialogue.Active != null)
            throw new InvalidOperationException("Reordered/repeated voice or model resubmission");

        OnFinalText("请继续说");
        string second = _dialogue.Active!;
        Snapshot(second, false);
        Until(() => played.Count == 5 && _speechStream?.Delivered == 1, "missing second stream");
        int oldEpoch = _replyEpoch;
        _engine.SimulateInputState(EngineState.Woken);
        _engine.SimulateInputState(EngineState.Showing);
        OnFinalText("暂停播报");
        string? pausedCaption = _overlay.AccessibleName;
        CaptionSentence(oldEpoch, B.text!, 2);
        if (_overlay.AccessibleName != pausedCaption) throw new InvalidOperationException("Late caption after barge-in");
        if (_dialogue.Active != second) throw new InvalidOperationException("Pause cancelled the remaining text");
        Snapshot(second, true);
        Until(() => _dialogue.Active == null && _replyTask!.IsCompleted, "cancel did not unblock consumer");
        if (played.Count != 5 || _replySpeaking || _lastReply != reply)
            throw new InvalidOperationException("Late completion restarted interrupted playback");
        OnFinalText("继续播报");
        Until(() => !_replySpeaking && played.Count == 6, "resume unavailable");
        if (played.Last() != B.text) throw new InvalidOperationException("Resume repeated a finished sentence");
        OnFinalText("再说一遍");
        Until(() => !_replySpeaking && played.Count == 8, "full replay lost after resume");

        OnFinalText("再讲个例子");
        string third = _dialogue.Active!;
        Snapshot(third, false);
        Until(() => played.Count == 9 && _speechStream?.Delivered == 1, "missing third stream");
        _engine.SimulateInputState(EngineState.Woken);
        _engine.SimulateInputState(EngineState.Showing);
        OnFinalText("继续播报");
        Snapshot(third, true);
        Until(() => !_replySpeaking && played.Count == 10, "resume before final was ignored");
        if (played.Last() != B.text || _dialogue.Active != null)
            throw new InvalidOperationException("Resume before final submitted new work");
        OnFinalText("再举个例子");
        string last = _dialogue.Active!;
        Snapshot(last, false);
        Until(() => played.Count == 11 && _replySpeaking, "missing final stream");
        _engine.SimulateInputState(EngineState.Woken);
        _engine.SimulateInputState(EngineState.Showing);
        OnFinalText("停止播报");
        Snapshot(last, true);
        Until(() => _replyTask!.IsCompleted, "stop stalled");
        PollConversation();
        if (_dialogue.Active != null || played.Count != 11 || !File.Exists(Path.Combine(folder, "cancel", last)))
            throw new InvalidOperationException("Stop allowed a late tail");
        EndChat(false);
        _offlineStreamPlayer = null;
        _settings.TtsEnabled = false;
        Console.WriteLine("Stream UI: early playback, resume, replay, barge-in and late completion passed.");
    }
}
