namespace VoiceWake;

internal sealed partial class TrayContext
{
    private MeetingPad? _meetingPad;

    private void SetEarlyMeetings(bool enable)
    {
        try { Library.EarlyMeetings = enable; }
        catch (InvalidOperationException ex)
        {
            _menu.Early.Checked = Library.EarlyMeetings;
            _overlay.ShowNotice("未能更改会前提醒", ex.Message);
        }
    }

    private async void OpenMeeting(LibraryForm window, string title)
    {
        if (_meetingPad != null) { _meetingPad.Activate(); return; }
        if (_exiting || ScreenClipBusy || window.Busy || !window.Enabled) return;
        if (_assistantWorking || _desk.Searching || _desk.Waiting > 0 || _desk.Proposal != null || _dialogue.Active != null ||
            _inputBusy || _previewing || _replySpeaking || PendingNote)
        {
            _overlay.ShowNotice("请先结束当前对话或任务", "会议笔记");
            return;
        }
        using var pad = new MeetingPad(Library, title, _engine.TryBeginMeeting, _engine.SetMeetingPaused,
            _engine.EndMeetingAsync, () => _engine.InputLevel);
        _meetingPad = pad;
        try
        {
            _engine.SetMeetingWindow(true);
            EndChat(announce: false);
            _state = _engine.State;
            pad.StateChanged += () => UpdateStatusText();
            UpdateStatusText();
            pad.ShowDialog(window);
        }
        catch (Exception ex)
        {
            Log.Warn("meeting pad: " + ex.GetType().Name);
            _overlay.ShowNotice("无法打开会议笔记", "请稍后重试");
        }
        finally
        {
            if (_engine.MeetingActive) await _engine.EndMeetingAsync();
            _engine.SetMeetingWindow(false);
            _meetingPad = null;
            _state = _engine.State;
            if (!_exiting) UpdateStatusText();
        }
        if (pad.Saved is { } saved && !_exiting && !window.IsDisposed)
            window.ShowSavedMeeting(saved, pad.Review);
    }
}
