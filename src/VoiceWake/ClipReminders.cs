using System.Text.Json;
using static VoiceWake.SettingsUi;

namespace VoiceWake;

// Only opaque ids and timestamps go in the notification ledger. Rebuilding
// after a restart also catches items that became due while the app was closed.
internal sealed class ClipReminders(string directory)
{
    private readonly string _ledger = Path.Combine(Path.GetDirectoryName(directory)!, "library-reminders.json");
    private Dictionary<string, long>? _seen;
    private Dictionary<string, DateTimeOffset> _pending = [];
    private string[] _alert = [];
    private readonly ClipLibrary _source = new(directory);

    internal int CountDue(DateTimeOffset now)
    {
        if (!Directory.Exists(directory)) return 0;
        if (_seen == null)
        {
            try { _seen = JsonSerializer.Deserialize<Dictionary<string, long>>(File.ReadAllBytes(_ledger)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
            _seen ??= [];
        }
        _pending = _source.ReadScheduled().ToDictionary(c => c.Id + "-" + c.Due!.Value.UtcTicks, c => c.Due!.Value);
        if (_source.SkippedCount == 0)
        {
            bool changed = false;
            foreach (var key in _seen.Keys.Where(k => !_pending.ContainsKey(k)).ToArray())
                changed |= _seen.Remove(key);
            if (changed) Persist();
        }
        _alert = _pending.Where(p => p.Value <= now && _seen.GetValueOrDefault(p.Key) <= now.UtcTicks)
            .Select(p => p.Key).ToArray();
        return _alert.Length;
    }

    internal void Dismiss(DateTimeOffset now, bool postpone)
    {
        if (_seen == null) return;
        foreach (var id in _alert) _seen[id] = postpone ? now.AddMinutes(10).UtcTicks : long.MaxValue;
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
internal sealed class ReminderForm : Form
{
    private readonly System.Windows.Forms.Timer _hide = new() { Interval = 30000 };
    internal bool Postpone { get; private set; }
    internal bool View { get; private set; }
    protected override bool ShowWithoutActivation => true;

    internal ReminderForm(int count)
    {
        SuspendLayout();
        Text = "随手记 · SpeakDive";
        AutoScaleDimensions = new(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        ShowInTaskbar = false;
        TopMost = true;
        ClientSize = new(288, 106);
        BackColor = Surface;
        var label = Caption($"有 {count} 项待办已到时间", 11, true);
        label.Location = new(16, 16);
        var later = new LibraryButton("10 分钟后", "\uE823") { Bounds = new(18, 55, 115, 34) };
        var open = new LibraryButton("查看待办", "\uE8FD", true) { Bounds = new(144, 55, 126, 34) };
        later.Click += (_, _) => { Postpone = true; Close(); };
        open.Click += (_, _) => { View = true; Close(); };
        Controls.AddRange([label, later, open]);
        ResumeLayout(true);
        Load += (_, _) =>
        {
            var area = Screen.PrimaryScreen!.WorkingArea;
            Location = new(area.Right - Width - 18, area.Bottom - Height - 18);
        };
        _hide.Tick += (_, _) => { Postpone = true; Close(); };
        Shown += (_, _) => _hide.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _hide.Dispose();
        base.Dispose(disposing);
    }
}
