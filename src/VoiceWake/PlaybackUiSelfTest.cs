namespace VoiceWake;

internal sealed partial class TrayContext
{
    private void CheckPlaybackUi()
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException("Playback UI: " + message);
        }

        static void PumpUntil(Func<bool> ready)
        {
            long until = Environment.TickCount64 + 2500;
            while (!ready() && Environment.TickCount64 < until)
            {
                Application.DoEvents();
                Thread.Sleep(5);
            }
            Check(ready(), "timeout waiting for player");
        }

        _settings.TtsEnabled = false;
        bool follow = _settings.FollowUpAlways;
        _settings.FollowUpAlways = false;
        OnFinalText("你好啊");
        Check(_lastReply.Contains("我在听") && _bridge.Active == null && _dialogue.Active == null &&
            !_assistantWorking && !_desk.Busy, "greeting stays local in ordinary mode");
        OnFinalText("12.5乘以4");
        Check(_lastReply == "等于50。" && !_sideTurn && _bridge.Active == null && !_engine.DuplexMode,
            "local answer does not start duplex or a desktop job");
        OnFinalText("再说一遍");
        Check(_lastReply == "等于50。" && _bridge.Active == null && _dialogue.Active == null, "no replayed tool call");

        _settings.TtsEnabled = true;
        const string text = "可以使用语音整理会议记录，核对原文后把任务加入日程。最后一句。";
        BridgeClient.SpeechPart[] parts = [new() { id = "dialogue-" + Guid.NewGuid(), text = text }];
        _offlineStreamPlayer = (_, _) => Task.FromException(new SpeechOutputException("系统已静音，请检查音量"));
        Check(OnAssistantReply(text, false, false, "", text, false, parts), "claim player");
        Check(_overlay.AccessibleName!.Contains("正在准备语音") && !_overlay.AccessibleName.Contains("正在播报"),
            "queued audio not shown as playing");
        PumpUntil(() => !_replySpeaking);
        Check(_overlay.AccessibleName!.Contains("静音") && _lastReply == text && _lastAudio?.text == text,
            "failure keeps reply and reason");

        using var window = new ReplyForm(_lastReply) { Opacity = 0, ShowInTaskbar = false };
        _reader = window;
        _readerEpoch = _replyEpoch;
        window.PlaybackRequested += ReaderPlayback;
        SetReaderStatus();
        window.Show();
        var retry = window.Controls.OfType<Panel>().SelectMany(p => p.Controls.OfType<FlowLayoutPanel>())
            .SelectMany(p => p.Controls.OfType<LibraryAction>()).Single(b => b.Text == "重新播报");
        Check(retry.Visible && retry.Text == "重新播报", "retry available");
        int plays = 0;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _offlineStreamPlayer = async (stream, ct) =>
        {
            plays++;
            await release.Task.WaitAsync(ct).ConfigureAwait(false);
        };
        retry.PerformClick();
        Check(plays == 1 && _replySpeaking && retry.Text == "停止播报" && _bridge.Active == null && _dialogue.Active == null,
            "retry uses saved media only");
        int epoch = _replyEpoch;
        PlaybackBegan(epoch, _speechStream, text, 1);
        CaptionProgress(epoch, text, 1);
        Check(_overlay.AccessibleName!.Contains("最后一句"), "progress reaches last page");
        retry.PerformClick();
        Check(!_replySpeaking && retry.Text == "重新播报", "stop playback");
        string? previous = _overlay.AccessibleName;
        CaptionProgress(epoch, text, 0);
        PlaybackBegan(epoch, _speechStream, "不应出现", 2);
        Check(_overlay.AccessibleName == previous, "stale callback ignored");
        release.TrySetResult();
        PumpUntil(() => _replyTask!.IsCompleted);
        window.Close();
        _reader = null;
        _offlineStreamPlayer = null;
        _settings.TtsEnabled = false;
        _settings.FollowUpAlways = follow;
        EndChat(false);
        Console.WriteLine("Playback UI: instant routing, visible failure, local replay, stop and final page passed.");
    }
}
