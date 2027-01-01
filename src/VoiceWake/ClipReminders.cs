using System.Text.Json;
using static VoiceWake.SettingsUi;

namespace VoiceWake;

// Only opaque ids and timestamps go in the notification ledger. Rebuilding
// after a restart also catches items that became due while the app was closed.
internal sealed class ClipReminders(string directory)
{
    private readonly string _ledger = Path.Combine(Path.GetDirectoryName(directory)!, "library-reminders.json");
    private Dictionary<string, long>? _seen;
    private string[] _alert = [];
    internal string? FirstAlertId => _alert.Length == 0 ? null : _alert[0][..32];
    internal Clip? Ahead { get; private set; }
    private readonly ClipLibrary _source = new(directory);

    private static string Occurrence(Clip item) => item.Id + "-" + item.Due!.Value.UtcTicks;

    internal int CountDue(DateTimeOffset now)
    {
        _alert = [];
        Ahead = null;
        if (!Directory.Exists(directory)) return 0;
        if (_seen == null)
        {
            try { _seen = JsonSerializer.Deserialize<Dictionary<string, long>>(File.ReadAllBytes(_ledger)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
            _seen ??= [];
        }
        var scheduled = _source.ReadScheduled(now);
        var pending = scheduled.ToDictionary(Occurrence, c => c.Due!.Value);
        if (_source.EarlyMeetings)
        {
            // A repeating item may still have an overdue occurrence. Project
            // the next one only for the preview, leaving the due alert intact.
            Ahead = ClipAgenda.Upcoming(scheduled.Where(MeetingPlan.IsMeeting), now)
                .FirstOrDefault(c => c.Due > now && c.Due - now <= TimeSpan.FromMinutes(15) &&
                    !_seen.ContainsKey("pre-" + Occurrence(c)));
        }
        if (_source.SkippedCount == 0)
        {
            bool changed = false;
            foreach (var key in _seen.Keys.Where(k => k.StartsWith("pre-", StringComparison.Ordinal)
                ? _seen[k] <= now.UtcTicks : !pending.ContainsKey(k)).ToArray())
                changed |= _seen.Remove(key);
            if (changed) Persist();
        }
        _alert = pending.Where(p => p.Value <= now && _seen.GetValueOrDefault(p.Key) <= now.UtcTicks)
            .Select(p => p.Key).ToArray();
        return _alert.Length;
    }

    internal void MarkAhead()
    {
        if (_seen == null || Ahead == null) return;
        // Expire at the actual meeting time even if a recurring item still
        // points at the previous day or the user temporarily disables previews.
        if (_seen.TryAdd("pre-" + Occurrence(Ahead), Ahead.Due!.Value.UtcTicks)) Persist();
    }

    internal void Dismiss(DateTimeOffset now, bool postpone, int minutes = 10)
    {
        if (_seen == null) return;
        foreach (var id in _alert) _seen[id] = postpone ? now.AddMinutes(minutes).UtcTicks : long.MaxValue;
        _alert = [];
        Persist();
    }

    private void Persist()
    {
        try
        {
            string tmp = _ledger + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(tmp, JsonSerializer.SerializeToUtf8Bytes(_seen));
                File.Move(tmp, _ledger, true);
            }
            finally { File.Delete(tmp); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { Log.Warn("could not save reminder status"); }
    }
}

// Keep update balloons independent, don't take keyboard focus or show private
// content over a shared screen. The reminder is local, not a scheduled OS job.
internal sealed class ReminderForm : ModernWindow
{
    private readonly System.Windows.Forms.Timer _hide = new() { Interval = 30000 };
    internal bool Postpone { get; private set; }
    internal int DelayMinutes { get; private set; } = 10;
    internal int Count { get; }
    internal bool IsAhead { get; }
    internal bool View { get; private set; }
    protected override bool ShowWithoutActivation => true;

    internal ReminderForm(int count, DateTimeOffset? ahead = null) : base(false, 66, radius: 19)
    {
        Count = count;
        IsAhead = ahead.HasValue;
        SuspendLayout();
        Text = "随手记 · SpeakDive";
        AutoScaleDimensions = new(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        ClientSize = new(336, 137);
        BackColor = Surface;
        var mark = new LibraryMark(true) { Bounds = new(19, 16, 45, 45), AccessibleName = "提醒" };
        var label = Caption(ahead is { } due ? $"会议将在 {due.LocalDateTime:HH:mm} 开始" : $"{count} 项待办已到期", 12.4f, true);
        label.AutoSize = false;
        label.TextAlign = ContentAlignment.MiddleLeft;
        label.Bounds = new(76, 14, 211, 47);
        var later = new LibraryAction(IsAhead ? "知道了" : "10 分钟后", IsAhead ? "" : "\uE823") { Bounds = new(19, 79, 144, 39) };
        var open = new LibraryAction(IsAhead ? "会前准备" : "查看待办", style: ActionStyle.Primary) { Bounds = new(173, 79, 144, 39) };
        later.Click += (_, _) => Snooze(10);
        open.Click += (_, _) => { View = true; Close(); };
        Controls.AddRange([mark, label, later, open]);
        AcceptButton = open;
        if (IsAhead) CancelButton = later;
        ResumeLayout(true);
        Load += (_, _) =>
        {
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            int inset = LogicalToDeviceUnits(20);
            Location = new(area.Right - Width - inset, area.Bottom - Height - inset);
        };
        _hide.Tick += (_, _) => Snooze(10);
        Shown += (_, _) => _hide.Start();
    }

    internal void Snooze(int minutes)
    {
        if (!IsAhead)
        {
            DelayMinutes = minutes;
            Postpone = true;
        }
        Close();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _hide.Dispose();
        base.Dispose(disposing);
    }
}
