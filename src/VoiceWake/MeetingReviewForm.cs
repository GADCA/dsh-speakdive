using System.Runtime.InteropServices;
using System.Text;
using static VoiceWake.SettingsUi;

namespace VoiceWake;

// A review is bound to one saved revision. Only the checked, current rows cross
// the commit boundary. Reading an excerpt or changing a date never saves a task.
internal sealed class MeetingReviewForm : ModernWindow
{
    private readonly Clip _source;
    private readonly Func<MeetingPoint, bool> _exists;
    private readonly Func<MeetingPoint[], string?> _commit;
    private readonly Panel _sheet = new() { AutoScroll = true };
    private readonly Label _title = Caption("", 13f, true), _feedback = Caption("", 9.4f);
    private readonly LibraryAction _reference = new("", "\uE787", ActionStyle.Light) { AccessibleName = "调整参考日期" },
        _sourceLink = new("原文", "\uE8A7", ActionStyle.Plain) { AccessibleName = "查看完整原文" },
        _copy = new("复制纪要", "\uE8C8", ActionStyle.Light),
        _save = new("加入待办", "\uE710", ActionStyle.Primary);
    private readonly ToolTip _tips = new();
    private readonly List<MeetingReviewRow> _points = [];
    private readonly System.Windows.Forms.Timer _clock = new() { Interval = 15000 };
    private DateTimeOffset _day;
    private bool _ready, _busy, _dirty, _arranging, _truncated;
    private readonly Label _decisions = Caption("结论", 11f, true), _tasks = Caption("待办", 11f, true),
        _empty = Caption("没找到明确的待办，可以手动补充。", 10f), _limit = Caption("仅列出部分结果，请核对原文。");
    private readonly LibraryAction _add = new("补充", "\uE710", ActionStyle.Tint) { AccessibleName = "手动补充待办" };
    private readonly Panel _topLine = new() { BackColor = LibraryUi.Hairline }, _bottomLine = new() { BackColor = LibraryUi.Hairline };

    internal MeetingReviewForm(Clip source, Func<MeetingPoint, bool> exists, Func<MeetingPoint[], string?> commit) : base(false, 75, radius: 19)
    {
        _source = source;
        _exists = exists;
        _commit = commit;
        SuspendLayout();
        Text = "整理笔记 · SpeakDive";
        AutoScaleDimensions = new(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new("Microsoft YaHei UI", 10);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ClientSize = new(660, 520);
        _title.AutoSize = _feedback.AutoSize = false;
        _title.AutoEllipsis = _feedback.AutoEllipsis = true;
        _title.TextAlign = _feedback.TextAlign = ContentAlignment.MiddleLeft;
        _title.Text = source.Title;
        _tips.SetToolTip(_title, source.Title);
        var type = Caption("整理笔记", 9.3f, true);
        type.Location = new(26, 13);
        type.ForeColor = Blue;
        _feedback.AccessibleRole = AccessibleRole.Alert;
        _sourceLink.Click += (_, _) => Read("");
        _reference.Click += (_, _) => ChangeDate();
        _add.Click += (_, _) => Edit(null);
        _copy.Click += (_, _) => CopyMinutes();
        _save.Click += (_, _) => SaveSelection();
        _sheet.Controls.AddRange([_decisions, _tasks, _empty, _limit, _add]);
        Controls.AddRange([type, _title, _reference, _sourceLink, _topLine, _sheet, _bottomLine, _copy, _feedback, _save]);
        _tips.SetToolTip(_copy, "复制结论和已勾选的待办");
        _tips.SetToolTip(_reference, "相对时间按这一天计算");
        _clock.Tick += (_, _) =>
        {
            if (!Enabled) return;
            bool changed = false;
            foreach (var row in _points) changed |= row.RefreshTime();
            if (changed) UpdateSelection();
        };
        Load += (_, _) =>
        {
            _ready = true;
            Analyze(_source.Created.ToLocalTime());
            _clock.Start();
        };
        ResumeLayout(true);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Arrange();
    }

    private int D(int n) => LogicalToDeviceUnits(n);

    private void Analyze(DateTimeOffset day)
    {
        var notes = MeetingNotes.Analyze(_source.Text, day);
        _day = day;
        _reference.Text = $"参考日  {day:yyyy/M/d}";
        _sheet.SuspendLayout();
        _sheet.AutoScrollPosition = Point.Empty;
        foreach (var row in _points) row.Dispose();
        _points.Clear();
        foreach (var decision in notes.Decisions) Append(decision, true);
        foreach (var action in notes.Actions) Append(action, false);
        _limit.Visible = _truncated = notes.Truncated;
        _sheet.ResumeLayout();
        _dirty = false;
        Arrange();
        UpdateSelection();
    }

    private MeetingReviewRow Append(MeetingPoint point, bool decision)
    {
        var row = new MeetingReviewRow(point, decision, !decision && _exists(point), Read, Edit);
        row.Changed += UpdateSelection;
        _points.Add(row);
        _sheet.Controls.Add(row);
        return row;
    }

    private void Read(string quote)
    {
        using var reader = new LibraryReader(_source, quote);
        reader.ShowDialog(this);
    }

    private void ChangeDate()
    {
        using var dialog = new MeetingReviewEdit(null, _day);
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Reference.Date == _day.Date) return;
        if ((_dirty || SelectedPoints().Length != 0) && MessageBox.Show(this,
            "重新整理会重置勾选和手动改动。要继续吗？", "调整参考日期", MessageBoxButtons.OKCancel,
            MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
        Analyze(dialog.Reference);
    }

    private void Edit(MeetingReviewRow? row)
    {
        if (_busy || row?.Exists == true) return;
        using var dialog = new MeetingReviewEdit(row?.Point ?? new MeetingPoint("", ""), _day);
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Result is not { } point) return;
        if (row == null)
        {
            row = Append(point, false);
            Arrange();
        }
        else row.SetPoint(point, _exists(point));
        _dirty = true;
        row.Chosen = !row.Exists;
        _sheet.ScrollControlIntoView(row);
        UpdateSelection();
    }

    private void Arrange()
    {
        if (!_ready || _arranging || IsDisposed) return;
        _arranging = true;
        try
        {
            var area = Screen.FromControl(this).WorkingArea;
            int width = Math.Min(D(660), area.Width - D(20));
            int left = D(26), inner = width - 2 * left;
            _title.SetBounds(left, D(31), inner - D(282), D(35));
            _sourceLink.SetBounds(width - D(132), D(21), D(75), D(35));
            _reference.SetBounds(_sourceLink.Left - D(181), D(21), D(174), D(35));
            _topLine.SetBounds(left, D(75), inner, 1);
            _sheet.SuspendLayout();
            _sheet.AutoScrollPosition = Point.Empty;
            int bodyWidth = inner;
            int y = D(15);
            if (_truncated) { _limit.Location = new(D(1), y); y += D(33); }
            var decisions = _points.Where(p => p.Decision).ToArray();
            var actions = _points.Where(p => !p.Decision).ToArray();
            _decisions.Visible = decisions.Length != 0;
            if (decisions.Length > 0)
            {
                _decisions.Location = new(D(1), y);
                y += D(31);
                foreach (var row in decisions) y += row.Arrange(bodyWidth, y);
                y += D(18);
            }
            _tasks.Text = $"待办   {actions.Length}";
            _tasks.Location = new(D(1), y + D(4));
            _add.SetBounds(bodyWidth - D(78), y - D(1), D(78), D(31));
            _add.Visible = actions.Length < 40;
            _empty.Visible = actions.Length == 0;
            y += D(37);
            if (actions.Length == 0) { _empty.Location = new(D(1), y + D(12)); y += D(61); }
            foreach (var row in actions) y += row.Arrange(bodyWidth, y, divider: row != actions[^1]);
            y += D(12);
            int height = Math.Min(y, Math.Max(D(132), Math.Min(D(454), area.Height - D(193))));
            _sheet.SetBounds(left, D(78), inner + D(22), height);
            _sheet.AutoScrollMinSize = new(0, y);
            _sheet.ResumeLayout(true);
            _bottomLine.SetBounds(left, _sheet.Bottom, inner, 1);
            int foot = _sheet.Bottom + D(16);
            _copy.SetBounds(left, foot, D(118), D(40));
            _save.SetBounds(width - left - D(156), foot, D(156), D(40));
            _feedback.SetBounds(_copy.Right + D(12), foot, Math.Max(1, _save.Left - _copy.Right - D(24)), D(40));
            ClientSize = new(width, foot + D(58));
            if (Visible) Location = new(Math.Clamp(Left, area.Left, Math.Max(area.Left, area.Right - Width)),
                Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - Height)));
        }
        finally { _arranging = false; }
    }

    private MeetingPoint[] SelectedPoints() => _points.Where(p => p.Chosen && !p.Exists).Select(p => p.Point).ToArray();

    private void UpdateSelection()
    {
        var selected = SelectedPoints();
        bool late = selected.Any(p => p.Due <= DateTimeOffset.Now);
        _save.Enabled = selected.Length > 0 && !late && !_busy;
        _save.Text = selected.Length > 0 ? $"添加 {selected.Length} 项待办" : "加入待办";
        _copy.Enabled = _points.Any(p => p.Decision) || selected.Length > 0;
        _copy.Text = "复制纪要";
        Status(late ? "请调整或移除已过的时间" : "", late);
    }

    private void Status(string message, bool error)
    {
        _feedback.ForeColor = error ? ErrorColor : LibraryUi.Subtle;
        _feedback.Text = message;
        _tips.SetToolTip(_feedback, message);
    }

    internal string Minutes()
    {
        var text = new StringBuilder(_source.Title).Append("  ").AppendLine(_day.ToString("yyyy/M/d"));
        var decisions = _points.Where(p => p.Decision).ToArray();
        if (decisions.Length != 0)
        {
            text.AppendLine().AppendLine("结论");
            foreach (var row in decisions) text.AppendLine("• " + row.Point.Title);
        }
        var selected = SelectedPoints();
        if (selected.Length != 0)
        {
            text.AppendLine().AppendLine("待办");
            foreach (var p in selected)
            {
                text.Append("☐ ").Append(p.Title);
                if (p.Owner != "") text.Append("  ·  ").Append(p.Owner);
                if (p.Due is { } at) text.Append("  ·  ").Append(at.LocalDateTime.ToString("yyyy/M/d HH:mm"));
                text.AppendLine();
            }
        }
        return text.ToString().TrimEnd();
    }

    private void CopyMinutes()
    {
        try { Clipboard.SetText(Minutes()); _copy.Text = "已复制"; }
        catch (ExternalException) { Status("剪贴板被占用，请稍后再试", true); }
    }

    private void SaveSelection()
    {
        if (_busy) return;
        UpdateSelection();
        if (!_save.Enabled) return;
        _busy = true;
        _save.Enabled = false;
        try
        {
            string? error = _commit(SelectedPoints());
            if (error == null) { DialogResult = DialogResult.OK; Close(); return; }
            foreach (var row in _points.Where(p => !p.Decision))
                if (_exists(row.Point)) row.SetPoint(row.Point, true);
            UpdateSelection();
            Status(error, true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        { Status("暂时无法添加，请稍后重试", true); }
        finally
        {
            _busy = false;
            if (!IsDisposed && DialogResult != DialogResult.OK)
                _save.Enabled = SelectedPoints() is { Length: > 0 } items && !items.Any(p => p.Due <= DateTimeOffset.Now);
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }
        if (keyData == (Keys.Control | Keys.N)) { if (_add.Visible) Edit(null); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _clock.Dispose(); _tips.Dispose(); }
        base.Dispose(disposing);
    }
}
