using System.Text.RegularExpressions;

namespace VoiceWake;

internal sealed partial class TrayContext
{
    private long _questionSentAt;
    private string? _continuation;
    private static readonly Regex JoinPhrase = new(
        @"^(?:嗯[，, ]*)?(?:我的意思是|我是说|具体来说|也就是说|就是说|就是|换句话说|比如说?|并且|而且|另外一点|还有一点|然后呢?|第[二三四五六七八九十2-9][个点条项]?)(?=.{2,})");

    // Measure at onset, not when the user finishes the second part. PollForeground
    // won't present a late answer during capture. Bind to this exact pending turn.
    private void CaptureContinuation()
    {
        _continuation = _desk.Active && _desk.Proposal == null && !PendingNote && !_replySpeaking &&
            _speechStream == null && _paused == null && Environment.TickCount64 - _questionSentAt is >= 0 and <= 2200
                ? _dialogue.Active : null;
    }

    private string? JoinPendingQuestion(VoiceRoute route, bool handsFree)
    {
        string previous = _desk.Question;
        if (!handsFree || !_desk.Active || _continuation == null || _dialogue.Active != _continuation ||
            route.Intent != VoiceIntent.Ask || previous.Length == 0 || !JoinPhrase.IsMatch(route.Text) ||
            UtterancePolicy.ExplicitFinish(previous) || MemoryConversation.WantsContext(previous) ||
            MemoryConversation.WantsContext(route.Text) || MemoryConversation.IsSensitive(previous) ||
            MemoryConversation.IsSensitive(route.Text)) return null;
        // A continuation can only replace an unanswered, tool-free question.
        // Never reinterpret the combined text as a local action or a confirmation.
        string full = previous.TrimEnd(' ', '。', '，', '.', ',') + "，" + route.Text;
        return full.Length <= 4096 ? full : null;
    }

    private void ShowInputDraft(string text, string reason)
    {
        if (_meetingPad != null || ScreenClipBusy) return;
        ApplyListeningMute(EngineState.Showing, false);
        CloseNote();
        InterruptVoice();
        _desk.Decline();
        _weather.Reset();
        _paused = null;
        _repeatable = null;
        _lastLookup = null;
        _memoryCount = null;
        _lastReply = text;
        _lastSummary = "";
        _menu.Read.Enabled = true;
        TrackReply(null);
        _lastActivity = Environment.TickCount64;
        _replyHold = _lastActivity + 8500;
        TaskChanged();
        _overlay.ShowReply(reason, false, status: "未发送 · 点击查看转写");
    }
}
