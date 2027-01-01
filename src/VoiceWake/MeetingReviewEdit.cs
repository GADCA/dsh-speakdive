using System.Globalization;
using static VoiceWake.SettingsUi;

namespace VoiceWake;

// Dates are local wall times. A blank reminder is an ordinary undated task;
// an invalid or expired time cannot be silently converted to one.
internal sealed class MeetingReviewEdit : ModernWindow
{
    private readonly MeetingPoint? _point;
    private readonly TextBox _title = Input("待办内容", 100), _date = Input("日期", 10),
        _time = Input("时间", 5), _owner = Input("负责人", 32);
    private readonly Label _error = Caption("", 9.2f);
    private readonly LibraryAction _apply = new("完成", style: ActionStyle.Primary);
    internal DateTimeOffset Reference { get; private set; }
    internal MeetingPoint? Result { get; private set; }

    private static TextBox Input(string name, int limit) => new()
    {
        AccessibleName = name, BorderStyle = BorderStyle.None, ForeColor = Ink, BackColor = LibraryUi.Canvas,
        PlaceholderText = name, MaxLength = limit
    };

    internal MeetingReviewEdit(MeetingPoint? point, DateTimeOffset reference) : base(false, 58)
    {
        _point = point;
        Reference = reference;
        SuspendLayout();
        Text = point == null ? "参考日期" : point.Title == "" ? "补充待办" : "编辑待办";
        AutoScaleDimensions = new(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new("Microsoft YaHei UI", 10.4f);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ClientSize = new(468, point == null ? 202 : 289);
        var header = Caption(Text, 12.3f, true);
        header.Location = new(23, 17);
        Controls.Add(header);
        int y = point == null ? 65 : 148;
        _date.PlaceholderText = "年-月-日";
        if (point != null)
        {
            var titleLabel = Caption("事项");
            titleLabel.Location = new(23, 52);
            var ownerLabel = Caption("负责人");
            ownerLabel.Location = new(335, 52);
            var dueLabel = Caption("提醒时间");
            dueLabel.Location = new(23, y - 24);
            Controls.AddRange([titleLabel, ownerLabel, dueLabel]);
            Field(_title, 24, 76, 300);
            Field(_owner, 336, 76, 108);
            Field(_date, 24, y, 136);
            Field(_time, 169, y, 81);
            _owner.PlaceholderText = "可留空";
            _time.PlaceholderText = "时:分";
            _title.Text = point.Title;
            _owner.Text = point.Owner;
            if (point.Due is { } due)
            {
                SetDay(due.LocalDateTime);
                _time.Text = due.LocalDateTime.ToString("HH:mm", CultureInfo.InvariantCulture);
                if (due <= DateTimeOffset.Now) _error.Text = "提醒时间已过，请修改或移除。";
            }
            var today = new LibraryAction("今天") { Bounds = new(261, y, 49, 38) };
            var tomorrow = new LibraryAction("明天") { Bounds = new(316, y, 49, 38) };
            var remove = new LibraryAction("移除时间", style: ActionStyle.Plain) { Bounds = new(370, y, 74, 38) };
            today.Click += (_, _) => PickDay(0);
            tomorrow.Click += (_, _) => PickDay(1);
            remove.Click += (_, _) => { _date.Clear(); _time.Clear(); _error.Text = ""; };
            Controls.AddRange([today, tomorrow, remove]);
        }
        else
        {
            Field(_date, 24, y, 163);
            SetDay(reference.LocalDateTime);
            var yesterday = new LibraryAction("昨天") { Bounds = new(263, y, 85, 38) };
            var today = new LibraryAction("今天") { Bounds = new(359, y, 85, 38) };
            yesterday.Click += (_, _) => SetDay(DateTime.Today.AddDays(-1));
            today.Click += (_, _) => SetDay(DateTime.Today);
            _apply.Text = "重新整理";
            Controls.AddRange([yesterday, today]);
        }
        _error.ForeColor = ErrorColor;
        _error.Location = new(24, y + 47);
        var cancel = new LibraryAction("取消", style: ActionStyle.Plain)
            { Bounds = new(255, y + 79, 83, 39), DialogResult = DialogResult.Cancel };
        _apply.SetBounds(345, y + 79, 99, 39);
        _apply.Click += (_, _) => Apply();
        Controls.AddRange([_error, cancel, _apply]);
        AcceptButton = _apply;
        CancelButton = cancel;
        Shown += (_, _) => (point == null ? _date : _title).Focus();
        ResumeLayout(true);
    }

    private void Field(TextBox input, int left, int top, int width)
    {
        var panel = new Panel { Bounds = new(left, top, width, 39), BackColor = Surface };
        input.Bounds = new(11, 9, width - 22, 23);
        panel.Paint += (_, e) => Box(e.Graphics, panel.ClientRectangle, LogicalToDeviceUnits(10),
            LibraryUi.Canvas, input.Focused ? Blue : null);
        input.GotFocus += (_, _) => panel.Invalidate();
        input.LostFocus += (_, _) => panel.Invalidate();
        input.TextChanged += (_, _) => _error.Text = "";
        panel.Controls.Add(input);
        Controls.Add(panel);
    }

    private void SetDay(DateTime at) => _date.Text = at.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private void PickDay(int days)
    {
        SetDay(DateTime.Today.AddDays(days));
        _time.Focus();
        _time.SelectAll();
    }

    private void Apply()
    {
        string title = _title.Text.Trim(), owner = _owner.Text.Trim();
        static bool Multiline(string value) => value.Any(char.IsControl) || value.IndexOfAny(['\u2028', '\u2029']) >= 0;
        if (_point != null && (title.Length is < 1 or > 100 || owner.Length > 32 || Multiline(title) || Multiline(owner)))
        { _error.Text = "请填写 1 至 100 字的事项，负责人最多 32 字。"; return; }

        DateTimeOffset? due = null;
        if (_point == null || _date.Text.Trim() != "" || _time.Text.Trim() != "")
        {
            var time = _point == null ? "12:00" : _time.Text.Trim().Replace('：', ':');
            if (!DateTime.TryParseExact(_date.Text.Trim().Replace('/', '-') + " " + time, "yyyy-M-d H:mm",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var wall) || TimeZoneInfo.Local.IsInvalidTime(wall) ||
                wall.Year is < 2 or > 9998)
            { _error.Text = _point == null ? "请输入有效日期，例如 2027-01-12。" : "请填写有效的日期和时间，或移除时间。"; return; }
            due = new DateTimeOffset(wall);
            if (_point != null && due <= DateTimeOffset.Now)
            { _error.Text = "提醒时间已过，请修改或移除。"; return; }
        }
        if (_point == null) Reference = due!.Value;
        else Result = _point with { Title = title, Owner = owner, Due = due };
        DialogResult = DialogResult.OK;
        Close();
    }
}
