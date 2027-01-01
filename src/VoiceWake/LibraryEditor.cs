using static VoiceWake.SettingsUi;

namespace VoiceWake;

internal sealed class LibraryEditor : Form
{
    private readonly Clip _draft;
    private readonly ClipLibrary _library;
    private readonly Label _heading = Caption("", 13, true), _source = Caption(""), _counter = Caption("", 8.5f),
        _groupLabel = Caption("合集"), _tagsLabel = Caption("标签"), _dueLabel = Caption("到期时间"),
        _reminder = Caption("助手运行时，到期显示本机提醒", 8.5f), _note = Caption("", 8.5f);
    private readonly TextBox _title = Input("标题", "标题可留空，将从正文提取"), _body = Input("正文", "写下想记住的事…"),
        _tags = Input("标签", "用逗号分隔");
    private readonly SettingsGroup _paper = new(), _tagBox = new();
    private readonly Panel _line = new() { BackColor = Line };
    private readonly MemorySectionPicker _group;
    private readonly DateTimePicker _due = new()
    {
        Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd   HH:mm", ShowCheckBox = true,
        AccessibleName = "到期时间", AccessibleDescription = "助手运行时，到期显示本机提醒"
    };
    private readonly SettingsButton _cancel = new("取消", false) { DialogResult = DialogResult.Cancel },
        _save = new("保存", true);
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 285 };
    private bool _groupSet, _tagsSet, _titleSet, _dueSet, _suggesting;
    internal Clip? Saved { get; private set; }

    private static TextBox Input(string label, string placeholder) => new()
    {
        AccessibleName = label, PlaceholderText = placeholder, ForeColor = Ink, BackColor = Surface,
        BorderStyle = BorderStyle.None
    };

    internal LibraryEditor(ClipLibrary library, Clip draft)
    {
        _library = library;
        _draft = draft;
        SuspendLayout();
        Text = "随手记 · SpeakDive";
        ShowIcon = ShowInTaskbar = MinimizeBox = false;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Microsoft YaHei UI", 9f);
        BackColor = Surface;
        ForeColor = Ink;
        DoubleBuffered = true;
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(489, 427);
        ClientSize = new Size(556, 506);
        _heading.Text = draft.Id != "" ? "编辑收藏" : draft.Source == "速记" ? "新建速记" : "确认收藏";
        _source.Text = draft.Source + (draft.Origin.Length > 0 ? "   ·   " + draft.Origin : "");
        _source.AutoSize = _note.AutoSize = false;
        _source.TextAlign = _note.TextAlign = ContentAlignment.MiddleLeft;
        _source.AutoEllipsis = _note.AutoEllipsis = true;
        _title.Font = new Font(Font.FontFamily, 11f, FontStyle.Bold);
        _title.Text = draft.Title;
        _titleSet = draft.Source is "文件" or "链接" && !string.IsNullOrWhiteSpace(draft.Title);
        _body.Multiline = true;
        _body.ScrollBars = ScrollBars.Vertical;
        _body.Font = new Font(Font.FontFamily, 10f);
        _body.AcceptsReturn = true;
        _body.MaxLength = 160000;
        _body.Text = draft.Text.ReplaceLineEndings();
        _paper.Controls.AddRange([_title, _line, _body, _counter]);
        _group = new(draft.Group) { AccessibleName = "合集" };
        _group.SetOptions(ClipLibrary.Groups);
        _tags.Text = string.Join("，", draft.Tags);
        _tagBox.Controls.Add(_tags);
        _due.Value = DateTime.Now.AddHours(1);
        SetDue(draft.Due);
        Controls.AddRange([_heading, _source, _paper, _groupLabel, _group, _tagsLabel, _tagBox, _dueLabel,
            _due, _reminder, _note, _cancel, _save]);
        CancelButton = _cancel;
        _save.Click += (_, _) => SaveDraft();
        _group.Changed += () => _groupSet = true;
        _tags.TextChanged += (_, _) => { if (!_suggesting) _tagsSet = true; };
        _title.TextChanged += (_, _) =>
        {
            if (!_suggesting) { _titleSet = true; QueueSuggestion(); }
        };
        _due.ValueChanged += (_, _) => { if (!_suggesting) _dueSet = true; };
        _body.TextChanged += (_, _) => { Counter(); QueueSuggestion(); };
        _timer.Tick += (_, _) => Suggest();
        Counter();
        Hint();
        Resize += (_, _) => Arrange();
        DpiChanged += (_, _) => Arrange();
        Load += (_, _) =>
        {
            var area = Screen.FromControl(this).WorkingArea;
            if (Height > area.Height) Height = area.Height;
            Arrange();
            ActiveControl = _body;
            _body.Select(0, 0);
        };
        ResumeLayout();
    }

    private void SetDue(DateTimeOffset? due)
    {
        if (due != null && due.Value.LocalDateTime >= _due.MinDate && due.Value.LocalDateTime <= _due.MaxDate)
        {
            _due.Value = due.Value.LocalDateTime;
            _due.Checked = true;
        }
        else _due.Checked = false;
    }

    private void Hint()
    {
        _note.ForeColor = Muted;
        _note.Text = _draft.Id.Length != 0 ? "更改仅保存在本机"
            : _draft.Source is "文件" or "图片" ? "仅保存提取的文字，请核对后再保存"
            : "会按内容推荐合集和标签，可自行调整";
    }

    private void QueueSuggestion()
    {
        if (_draft.Id.Length != 0) return;
        _timer.Stop();
        _timer.Start();
    }

    private void Suggest()
    {
        _timer.Stop();
        _suggesting = true;
        try
        {
            var sample = ClipLibrary.Draft(_body.Text, _draft.Source, _draft.Origin, _titleSet ? _title.Text : "");
            if (!_titleSet) _title.Text = sample.Title;
            if (!_groupSet) _group.Text = sample.Group;
            if (!_tagsSet) _tags.Text = string.Join("，", sample.Tags);
            if (!_dueSet) SetDue(sample.Due);
            Hint();
        }
        catch (ArgumentException) { _note.ForeColor = ErrorColor; _note.Text = "请检查输入的字符。"; }
        finally { _suggesting = false; }
    }

    private void Counter()
    {
        int n = _body.Text.ReplaceLineEndings("\n").Length;
        _counter.Text = $"{n:N0} / 64,000";
        _counter.ForeColor = n > 64000 ? ErrorColor : Muted;
    }

    internal bool SaveDraft()
    {
        if (_timer.Enabled) Suggest();
        try
        {
            string text = _body.Text.ReplaceLineEndings("\n");
            if (text == _draft.Text.ReplaceLineEndings("\n")) text = _draft.Text;
            var tags = !_tagsSet && _draft.Id.Length > 0 ? _draft.Tags :
                _tags.Text.Split([',', '，', '、', ';', '；'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            DateTimeOffset? due = null;
            if (_due.Checked)
            {
                var dt = DateTime.SpecifyKind(_due.Value, DateTimeKind.Unspecified);
                if (TimeZoneInfo.Local.IsInvalidTime(dt)) throw new InvalidOperationException("此时间在本地时区内不存在，请调整。");
                due = new DateTimeOffset(dt.Date.AddHours(dt.Hour).AddMinutes(dt.Minute));
            }
            Saved = _library.Save(_draft with
            {
                Text = text, Title = _title.Text, Group = _group.Text, Tags = tags, Due = due,
                Done = _draft.Done && (_group.Text == "待办" || due != null) && due == _draft.Due
            });
            DialogResult = DialogResult.OK;
            Close();
            return true;
        }
        catch (InvalidOperationException ex)
        {
            _note.Text = ex.Message;
            _note.ForeColor = ErrorColor;
            return false;
        }
    }

    private void Arrange()
    {
        if (WindowState == FormWindowState.Minimized) return;
        int D(int v) => LogicalToDeviceUnits(v);
        int w = ClientSize.Width, h = ClientSize.Height, pad = D(22);
        int r = w - pad, inner = r - pad;
        bool small = h < D(456);
        int y = D(small ? 13 : 21);
        _heading.Location = new(pad, y);
        _source.SetBounds(_heading.Right + D(10), y, r - _heading.Right - D(10), _heading.Height);
        y += _heading.Height + D(small ? 10 : 16);
        int bottom = h - D(small ? 155 : 181);
        _paper.SetBounds(pad, y, inner, bottom - y);
        _title.SetBounds(D(14), D(12), inner - D(28), _title.Height);
        _line.SetBounds(D(14), _title.Bottom + D(10), inner - D(28), 1);
        _counter.Location = new(D(12), _paper.Height - D(27));
        _body.SetBounds(D(15), _line.Bottom + D(12), inner - D(26), _counter.Top - _line.Bottom - D(17));
        y = bottom + D(small ? 11 : 17);
        int row = D(33);
        _groupLabel.Location = new(pad, y + (row - _groupLabel.Height) / 2);
        _group.SetBounds(pad + D(62), y, D(114), row);
        _tagsLabel.Location = new(_group.Right + D(21), y + (row - _tagsLabel.Height) / 2);
        _tagBox.SetBounds(_tagsLabel.Right + D(8), y, r - _tagsLabel.Right - D(8), row);
        _tags.SetBounds(D(11), (row - _tags.Height) / 2, _tagBox.Width - D(22), _tags.Height);
        y += row + D(small ? 9 : 17);
        _dueLabel.Location = new(pad, y + (row - _dueLabel.Height) / 2);
        _due.SetBounds(_group.Left, y + (row - _due.Height) / 2, D(190), _due.Height);
        _reminder.Location = new(_due.Right + D(8), y + (row - _reminder.Height) / 2);
        y = h - row - D(small ? 13 : 20);
        _save.SetBounds(r - D(82), y, D(82), row);
        _cancel.SetBounds(_save.Left - D(91), y, D(81), row);
        _note.SetBounds(pad, y, _cancel.Left - D(8) - pad, row);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData != (Keys.Control | Keys.S)) return base.ProcessCmdKey(ref msg, keyData);
        SaveDraft();
        return true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }
}
