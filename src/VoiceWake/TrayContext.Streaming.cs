namespace VoiceWake;

internal sealed partial class TrayContext
{
    private SpeechStream? _speechStream;
    private BridgeClient.Event? _pendingPreview;
    private string? _silentTurn;
    private SpeechBookmark? _paused;
    private BridgeClient.Event? _resuming;
    private VoiceIntent? _awaitResume;
    private bool _captioning;
    private int? _memoryCount;

    private void CaptionSentence(int epoch, string sentence, int number)
    {
        if (epoch != _replyEpoch || !_replySpeaking || _speechStream == null || _inputBusy) return;
        _captioning = true;
        _overlay.ShowSentence(sentence, number, _memoryCount);
    }

    private sealed record SpeechBookmark(BridgeClient.SpeechPart[] Parts, int Count, int? MemoryCount = null)
    {
        internal BridgeClient.Event? Remaining()
        {
            if (Count >= Parts.Length) return null;
            var rest = Parts[Count..];
            string text = string.Join(" ", rest.Select(part => part.text));
            return new() { text = text, speechText = text, speechParts = rest, memoryCount = MemoryCount };
        }
    }

    private void RetireStream(bool interrupted = false)
    {
        // An interrupted utterance may be rejected as noise later. Keep the final
        // text readable, but never restart its first sentence or play the tail.
        if (_speechStream is { } stream)
        {
            if (!stream.Complete) _silentTurn = _dialogue.Active;
            if (interrupted && _desk.Active)
            {
                _paused = new(stream.Parts, stream.Delivered, _memoryCount);
                if (!stream.Complete) _repeatable = new SpeechBookmark(stream.Parts, 0, _memoryCount).Remaining();
            }
        }
        _speechStream = null;
        _captioning = false;
        _pendingPreview = null;
        _resuming = null;
    }

    // "Pause" can wait for the remainder silently. "Stop" or a new question
    // goes through InterruptVoice and cancels the unfinished generation, too.
    private bool HandleStreamControl(VoiceRoute route, string text)
    {
        if (_paused == null || _desk.Proposal != null) return false;
        if (route.Intent == VoiceIntent.Quiet && FollowUp.NormalizeStopText(text) == "暂停播报" &&
            (_dialogue.Active != null || _paused.Count < _paused.Parts.Length))
        {
            _awaitResume = null;
            _replyHold = Environment.TickCount64 + 3000;
            _overlay.ShowConversation("已暂停播报", "说「继续播报」从中断处接着听");
            return true;
        }
        if (_dialogue.Active == null || _dialogue.Active != _silentTurn) return false;
        if (route.Intent is not (VoiceIntent.Resume or VoiceIntent.Replay)) return false;
        _awaitResume = route.Intent;
        _overlay.ShowConversation("正在接收后文", "回答就绪后继续播报", true);
        return true;
    }

    private void PollForeground(long now)
    {
        if (_dialogue.Poll(now) is { } chat)
        {
            _pendingPreview = null;
            if (chat.state == "error" || chat.taskSuggested)
            {
                if (_speechStream != null) CancelReplySpeech();
                _paused = null;
                _awaitResume = null;
                if (chat.state == "error") _repeatable = null;
                if (chat.taskSuggested) OfferTask(_desk.Question);
                else Say(chat.error ?? "暂时无法回答。");
                return;
            }
            if (_speechStream is { Complete: false } audio)
            {
                // The transport verified the cumulative prefix. Never open a second
                // player when the final answer arrives during the first sentence.
                bool final = chat.state == "done";
                audio.Publish(chat.speechParts!, final);
                if (final)
                {
                    _lastLookup = null;
                    _lastReply = chat.text!;
                    _lastSummary = DisplayReply(_lastReply);
                    TrackReply(new() { text = chat.text, speechText = chat.speechText, speechParts = chat.speechParts,
                        memoryCount = chat.memoryCount });
                    _replyEndConversation = chat.endConversation;
                    if (!chat.endConversation)
                        _repeatable = new() { text = chat.text, speechText = chat.speechText, speechParts = chat.speechParts, memoryCount = chat.memoryCount };
                    _desk.DropQuestion();
                }
                else if (!string.IsNullOrWhiteSpace(chat.action))
                {
                    _lastLookup = null;
                    _lastReply = chat.action;
                    _lastSummary = DisplayReply(_lastReply);
                    TrackReply(null);
                }
                if (!_captioning) ShowAnswer(_lastSummary, false, "正在准备语音");
                return;
            }
            if (chat.state == "done")
            {
                // May have missed every intermediate snapshot. Play the validated
                // final sequence once using the usual foreground priority rules.
                if (chat.file == _silentTurn && _paused != null && chat.speechParts is { } all)
                {
                    _paused = _paused with { Parts = all };
                    if (_awaitResume is { } command)
                    {
                        _awaitResume = null;
                        _repeatable = new SpeechBookmark(all, 0, chat.memoryCount).Remaining();
                        RouteSpeech(new(command));
                        return;
                    }
                }
                _desk.Answer = chat;
                return;
            }
            if (chat.file == _silentTurn) return;
            if (_canPresent)
                _overlay.ShowConversation(string.IsNullOrEmpty(chat.action) ? _desk.Question : chat.action,
                    chat.stage ?? "正在回答", true);
            if (chat.speechParts is { Length: > 0 } && _settings.TtsEnabled && _desk.Active)
                _pendingPreview = chat;
        }
        // The microphone may need a few frames to distinguish noise from onset.
        // Retry on the next poll even if no new text has been received.
        if (_canPresent && _pendingPreview is { speechParts: { Length: > 0 } parts } preview &&
            preview.file == _dialogue.Active && _settings.TtsEnabled && _desk.Active)
        {
            _announcingTask = false;
            if (OnAssistantReply(string.IsNullOrEmpty(preview.action) ? parts[0].text! : preview.action,
                false, false, "", parts[0].text, false, parts, partial: true, memoryCount: preview.memoryCount))
                _pendingPreview = null;
        }
    }
}
