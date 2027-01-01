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
        if (command == LibraryCommand.Screen) { StartScreenClip(); return; }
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
                form.CaptureRequested += StartScreenClip;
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

    private void ReviewScreenClip(Clip draft)
    {
        if (_exiting) return;
        OpenLibrary();
        _libraryWindow?.NewDraft(draft);
    }

    private void AskLibrary(Clip[] scope, string query)
    {
        if (_libraryWindow == null || !_libraryWindow.Enabled) return;
        using var ask = new LibraryAskForm(Library, scope, query);
        ask.ShowDialog(_libraryWindow);
    }

    private System.Windows.Forms.Timer? _reminderTimer;
    private ReminderForm? _reminder;

    private void StartReminders()
    {
        var timer = _reminderTimer = new() { Interval = 8000 };
        var schedule = new ClipReminders(LibraryPath);
        timer.Tick += async (_, _) =>
        {
            if (_reminder != null || _exiting || ScreenClipBusy) return;
            timer.Stop();
            try
            {
                int count = await Task.Run(() => schedule.CountDue(DateTimeOffset.Now));
                if (count == 0 || _exiting || ScreenClipBusy) return;
                var notice = _reminder = new ReminderForm(count);
                notice.FormClosed += (_, _) =>
                {
                    _reminder = null;
                    schedule.Dismiss(DateTimeOffset.Now, notice.Postpone);
                    if (notice.View && !_exiting) Ui(() => OpenLibrary(query: "未完成待办"));
                };
                notice.Show();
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
