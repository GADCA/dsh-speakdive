namespace VoiceWake;

internal sealed partial class TrayContext
{
    private string LibraryPath => Path.Combine(_bridge.Folder, "library");
    private ClipLibrary Library => _library ??= new(LibraryPath);
    private ClipLibrary? _library;
    private ClipConversation? _clips;
    private LibraryForm? _libraryWindow;
    private string? _lastLookup, _lastClipId;

    private void OpenLibrary(LibraryCommand command = LibraryCommand.Open, string query = "", string? id = null)
    {
        if (_meetingPad != null) { _meetingPad.Activate(); return; }
        if (command is LibraryCommand.Screen or LibraryCommand.ScreenReview)
        { StartScreenClip(command == LibraryCommand.ScreenReview); return; }
        if (ScreenClipBusy) return;
        if (_libraryWindow is { Enabled: false } || _preferences is { Enabled: false })
        {
            _overlay.ShowNotice("请先处理打开的对话框", "随手记");
            return;
        }
        try
        {
            if (_libraryWindow == null || _libraryWindow.IsDisposed)
            {
                var form = new LibraryForm(Library, ShowMemory, AskLibrary);
                form.CaptureRequested += () => StartScreenClip();
                form.MeetingRequested += title => OpenMeeting(form, title);
                form.Promote = item =>
                {
                    ShowPreferences();
                    _preferences?.AddFromClip(item);
                };
                form.FormClosed += (_, _) => _libraryWindow = null;
                _libraryWindow = form;
            }
            var window = _libraryWindow;
            window.Present(command == LibraryCommand.Open ? query : "", id);
            if (window.Busy) return;
            switch (command)
            {
                case LibraryCommand.Meeting: window.RequestMeeting(); break;
                case LibraryCommand.Prepare: window.PrepareMeeting(id); break;
                case LibraryCommand.New: window.NewDraft(ClipLibrary.Draft("", "速记")); break;
                case LibraryCommand.Paste: window.PasteClip(); break;
                case LibraryCommand.LastReply:
                    if (string.IsNullOrWhiteSpace(_lastReply)) _overlay.ShowNotice("还没有可收藏的回复", "随手记");
                    else window.NewDraft(ClipLibrary.Draft(_lastReply, "速记", "最近回复"));
                    break;
                case LibraryCommand.Ask: AskLibrary(Library.Read(), query); break;
            }
        }
        catch (Exception e)
        {
            Log.Warn("library window: " + e.GetType().Name);
            _overlay.ShowNotice("暂时无法打开随手记", "请检查资料目录或稍后重试");
        }
    }

    private void ReviewScreenClip(Clip draft, bool review)
    {
        if (_exiting) return;
        OpenLibrary();
        _libraryWindow?.NewDraft(draft, review);
    }

    private void AskLibrary(Clip[] scope, string query)
    {
        if (_libraryWindow == null || !_libraryWindow.Enabled) return;
        using var ask = new LibraryAskForm(Library, scope, query);
        ask.ShowDialog(_libraryWindow);
    }

    private System.Windows.Forms.Timer? _reminderTimer;
    private ReminderForm? _reminder;

    private ClipTurn? SnoozeAlert(string text)
    {
        var key = FollowUp.NormalizeStopText(text);
        var match = System.Text.RegularExpressions.Regex.Match(key, MemoryConversation.Prefix +
            @"(?<all>都|全部)?(?<delay>10分钟|十分钟|半小时|半个小时|三十分钟|30分钟|一小时|一个小时|1小时|1个小时|60分钟)(?:之|以)?后再提醒我(?:一下)?$");
        if (!match.Success) return null;
        static ClipTurn Reply(string message) => new(new(message, "随手记", message));
        if (_reminder is not { Visible: true, IsAhead: false } notice)
            return Reply("当前没有弹出的提醒。");
        if (notice.Count > 1 && !match.Groups["all"].Success)
            return Reply($"有 {notice.Count} 项提醒。可说「全部半小时后再提醒我」。");
        int minutes = match.Groups["delay"].Value switch
        {
            "10分钟" or "十分钟" => 10,
            "半小时" or "半个小时" or "三十分钟" or "30分钟" => 30,
            _ => 60
        };
        notice.Snooze(minutes);
        return Reply($"好的，{minutes} 分钟后再提醒你。");
    }

    private void StartReminders()
    {
        var timer = _reminderTimer = new() { Interval = 8000 };
        var schedule = new ClipReminders(LibraryPath);
        timer.Tick += async (_, _) =>
        {
            if (_reminder != null || _exiting || ScreenClipBusy || _meetingPad != null) return;
            timer.Stop();
            try
            {
                int count = await Task.Run(() => schedule.CountDue(DateTimeOffset.Now));
                if (_exiting || ScreenClipBusy || _meetingPad != null) return;
                var ahead = count == 0 ? schedule.Ahead : null;
                if (count == 0 && (ahead == null || ahead.Due <= DateTimeOffset.Now || !Library.EarlyMeetings ||
                    _inputBusy || _replySpeaking || _libraryWindow is { Enabled: false } or { Busy: true })) return;
                var notice = _reminder = new ReminderForm(count, ahead?.Due);
                string? first = ahead?.Id ?? schedule.FirstAlertId;
                notice.FormClosed += (_, _) =>
                {
                    _reminder = null;
                    if (ahead == null) schedule.Dismiss(DateTimeOffset.Now, notice.Postpone, notice.DelayMinutes);
                    if (notice.View && !_exiting) Ui(() =>
                    {
                        if (ahead != null) OpenLibrary(LibraryCommand.Prepare, id: first);
                        else OpenLibrary(query: "未完成待办", id: first);
                    });
                };
                notice.Show();
                if (ahead != null) schedule.MarkAhead();
                Program.EnsureVisible(notice, false);
            }
            catch (Exception ex) { Log.Warn("local reminders: " + ex.GetType().Name); }
            finally
            {
                if (!_exiting) { timer.Interval = 30000; timer.Start(); }
            }
        };
        timer.Start();
    }
}
