namespace VoiceWake;

internal static class CapsuleCaptionSelfTest
{
    internal static void Run(Action<bool, string> check)
    {
        using var renderer = new CapsuleRenderer();
        const string reply = "每周例会前可以查看会议安排，开会时可以记笔记，会后还可以把记录整理成待办。";
        var pages = renderer.CaptionPages(reply);
        check(pages.Length >= 2 && string.Concat(pages.Select(p => p.Text)) == reply,
            "capsule preserves the entire reply");
        check(pages.All(p => p.Text.Length != 0 && !"，。！？、：；".Contains(p.Text[0])),
            "captions avoid isolated punctuation");
        foreach (string sample in new[] { "👨‍👩‍👧‍👦", "🌍", "e\u0301", "👍🏽", "🇨🇳" })
        {
            var unicode = CapsuleCaptions.Wrap(string.Concat(Enumerable.Repeat(sample, 12)), s => s.Length <= sample.Length * 3);
            check(unicode.Length == 4 && unicode.All(p => p.Text == sample + sample + sample),
                "caption breaks only between graphemes");
        }
        var mixed = CapsuleCaptions.Wrap("当前版本 SpeakDive 1.11.0，明天下午 15:30 提醒你。", s => s.Length <= 12);
        check(mixed.Any(p => p.Text.Contains("SpeakDive")) && mixed.Any(p => p.Text.Contains("15:30")) &&
            mixed.Any(p => p.Text.Contains("1.11.0")), "captions keep English words and clocks together");

        var track = new CapsuleCaptions(renderer, reply, true, 0);
        check(!track.Tick(20000) && track.Position == 0, "pending speech does not consume the reply");
        track.Progress(reply, .99, 20000);
        check(track.Line == pages[^1].Text, "audio position selects the tail");
        track.Progress(reply, .1, 21000);
        check(track.Line == pages[^1].Text, "late progress cannot rewind an utterance");
        track.Step(-1, 22000);
        track.Progress(reply, 1, 22001);
        check(track.Position == pages.Length - 2 && !track.Tick(24000), "wheel review temporarily suspends tracking");
        check(track.Tick(25001) && track.Line == pages[^1].Text, "wheel review rejoins playback");
        track.Finish(reply, 27000);
        track.Step(-1, 29000);
        check(!track.Tick(45000) && track.Position == pages.Length - 2, "finished reply remains scrollable");

        var silent = new CapsuleCaptions(renderer, reply, false, 0);
        long now = 0;
        foreach (var page in pages)
        {
            check(silent.Line == page.Text, "silent reply advances in order");
            now += page.ReadMs;
            silent.Tick(now);
        }
        check(!silent.Tick(now + 60000) && silent.ReadMs >= now, "silent reply keeps the last page and allows reading time");
        var stream = new CapsuleCaptions(renderer, "第一句。", true, 0);
        stream.BeginSentence("第一句。", 1, 0);
        stream.BeginSentence(reply, 2, 2000);
        check(stream.Line == pages[0].Text, "each speech part gets its own timeline");
        stream.Step(-1, 2001);
        check(stream.Line == "第一句。", "stream keeps earlier sentences for review");
        stream.Progress(reply, 1, 6000);
        stream.Finish("第一句。" + reply, 7000);
        check(stream.Line.EndsWith("待办。"), "stream finishes on the full reply's final page");

        using var overlay = new OverlayForm(new AppSettings()) { Offscreen = true };
        overlay.ShowReply(reply, false, null, "正在准备语音");
        check(overlay.AccessibleName!.Contains("正在准备语音"), "loading status before playback");
        overlay.SetSpeechProgress(reply, 1);
        check(overlay.AccessibleName!.Contains("待办。") && overlay.AccessibleName.Contains("正在播报"),
            "playback changes the capsule's visible text and status");
        overlay.FinishCaptions(fullText: reply);
        overlay.ShowFollowUp(reply);
        check(overlay.AccessibleName!.Contains("待办。") && !overlay.AccessibleName.Contains("正在播报"),
            "follow-up keeps the last spoken page");
        overlay.ContinueReading();
        check(overlay.AccessibleName!.Contains("待办。") && !overlay.AccessibleName.Contains("接着说"),
            "expired follow-up stays on the same page without the listening hint");
        overlay.ShowReply(reply, false, null, "语音合成失败，请检查语音设置");
        overlay.ShowFollowUp(reply);
        overlay.ContinueReading();
        check(overlay.AccessibleName!.Contains("语音合成失败"), "follow-up retains the reason for silent playback");
        overlay.ShowListening("");
        var listening = overlay.AccessibleName;
        overlay.ContinueReading();
        overlay.SetSpeechProgress(reply, 1);
        overlay.FinishCaptions();
        check(overlay.AccessibleName == listening, "late speech does not replace listening");
        overlay.ShowWorking(1, "正在思考…", "");
        check(!overlay.AccessibleName!.Contains("第 1 步") && !overlay.AccessibleName.Contains("思考"),
            "normal task capsule has no step counter");
    }
}
