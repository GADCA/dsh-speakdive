using System.Globalization;
using static VoiceWake.SettingsUi;

namespace VoiceWake;

internal sealed class LibraryEditor : ModernWindow
{
    private readonly Clip _draft;
    private readonly ClipLibrary _library;
    private readonly Label _heading = Caption("", 12.1f, true), _source = Caption("", 9.5f),
        _counter = Caption("", 9.2f), _note = Caption("", 9.3f);
    private readonly TextBox _title = Input("标题", "标题"), _body = Input("正文", "写下想记住的事…"),
        _tags = Input("标签", "添加标签");
    private readonly LibraryViewport _article;
    private readonly Panel _tagBox = new(), _line = new() { BackColor = LibraryUi.Hairline };
    private readonly LibraryAction _group = new("", "\uE8B7") { AccessibleName = "合集" },
        _due = new("到期时间", "\uE823") { AccessibleName = "到期时间" },
        _cancel = new("取消", style: ActionStyle.Plain) { DialogResult = DialogResult.Cancel },
        _save = new("保存", style: ActionStyle.Primary);
    private readonly Panel _choices = new();
    private readonly LibrarySchedule _schedule;
    private readonly ToolTip _tips = new() { ShowAlways = true };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 285 };
    private bool _groupSet, _tagsSet, _titleSet, _dueSet, _suggesting;
    private DateTimeOffset? _date;
    internal Clip? Saved { get; private set; }

    private static TextBox Input(string label, string placeholder) => new()
    {
        AccessibleName = label, PlaceholderText = placeholder, ForeColor = Ink, BackColor = Surface,
        BorderStyle = BorderStyle.None
    };

    internal LibraryEditor(ClipLibrary library, Clip draft) : base(false, 56)
    {
        _library = library;
        _draft = draft;
        SuspendLayout();
        Text = "随手记 · SpeakDive";
        ShowInTaskbar = false;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Microsoft YaHei UI", 9.8f);
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(598, 476);
        _heading.Text = draft.Id != "" ? "编辑收藏" : draft.Source == "速记" ? "新建速记" : "确认收藏";
        _source.Text = draft.Source == "速记" && draft.Origin == "" ? "" :
            draft.Source + (draft.Origin.Length > 0 ? "   ·   " + draft.Origin : "");
        _source.AutoSize = _note.AutoSize = false;
        _source.TextAlign = _note.TextAlign = ContentAlignment.MiddleLeft;
        _source.AutoEllipsis = _note.AutoEllipsis = true;
        _title.Font = new Font(Font.FontFamily, 16, FontStyle.Bold);
        _title.Text = draft.Title;
        _titleSet = draft.Source is "文件" or "链接" && !string.IsNullOrWhiteSpace(draft.Title);
        _body.Multiline = true;
        _body.ScrollBars = ScrollBars.Vertical;
        _body.Font = new Font(Font.FontFamily, 11f);
        _body.AcceptsReturn = true;
        _body.MaxLength = 160000;
        _body.Text = draft.Text.ReplaceLineEndings();
        _article = new LibraryViewport(_body);
        _group.Text = draft.Group;
        _tags.BackColor = LibraryUi.Canvas;
        _tags.Text = string.Join("，", draft.Tags);
        _tagBox.Controls.Add(_tags);
        _tagBox.Cursor = Cursors.IBeam;
        _tagBox.Click += (_, _) => _tags.Focus();
        _tags.GotFocus += (_, _) => _tagBox.Invalidate();
        _tags.LostFocus += (_, _) => _tagBox.Invalidate();
        _tagBox.Paint += (_, e) =>
        {
            Box(e.Graphics, _tagBox.ClientRectangle, D(11), LibraryUi.Canvas, _tags.Focused ? Blue : null);
            Symbol(e.Graphics, "\uE8EC", 10.5f, new(D(11), 0, D(19), _tagBox.Height), LibraryUi.Subtle);
        };

        _schedule = new LibrarySchedule(value =>
        {
            _dueSet = true;
            SetDue(value);
            CloseMenus();
            _due.Focus();
        }, CloseMenus);
        _schedule.Visible = _choices.Visible = false;
        _choices.Paint += (_, e) => Box(e.Graphics, _choices.ClientRectangle, D(13), Surface, Edge);
        foreach (string name in ClipLibrary.Groups)
        {
            var item = new LibraryAction(name, style: ActionStyle.Plain);
            item.Click += (_, _) =>
            {
                _groupSet = true;
                _group.Text = name;
                CloseMenus();
                _group.Focus();
            };
            _choices.Controls.Add(item);
        }
        _group.Click += (_, _) =>
        {
            bool show = !_choices.Visible;
            CloseMenus();
            if (!show) return;
            foreach (LibraryAction item in _choices.Controls) item.Style = item.Text == _group.Text ? ActionStyle.Tint : ActionStyle.Plain;
            _choices.Visible = true;
            _choices.Controls.Cast<Control>().FirstOrDefault(x => x.Text == _group.Text)?.Focus();
        };
        _due.Click += (_, _) =>
        {
            bool show = !_schedule.Visible;
            CloseMenus();
            if (show) _schedule.Open(_date);
        };
        _tips.SetToolTip(_tags, "用逗号分隔标签，最多 12 个");
        _tips.SetToolTip(_group, "选择合集");
        _tips.SetToolTip(_due, "助手运行时，到期显示本机提醒");
        _tips.SetToolTip(_save, "保存   Ctrl+S");
        SetDue(draft.Due);
        Controls.AddRange([_schedule, _choices, _heading, _source, _title, _article, _line, _group, _tagBox,
            _due, _note, _counter, _cancel, _save]);
        CancelButton = _cancel;
        _save.Click += (_, _) => SaveDraft();
        _tags.TextChanged += (_, _) => { if (!_suggesting) _tagsSet = true; };
        _title.TextChanged += (_, _) =>
        {
            if (!_suggesting) { _titleSet = true; QueueSuggestion(); }
        };
        _body.TextChanged += (_, _) => { Counter(); QueueSuggestion(); };
        _timer.Tick += (_, _) => Suggest();
        foreach (var input in new[] { _title, _body, _tags }) input.GotFocus += (_, _) => CloseMenus();
        MouseDown += (_, _) => CloseMenus();
        Paint += (_, e) =>
        {
            var tile = new Rectangle(D(23), D(13), D(30), D(30));
            Box(e.Graphics, tile, D(10), LibraryUi.SoftBlue);
            Symbol(e.Graphics, LibraryUi.Glyph(_draft.Source), 11.5f, tile, Blue);
        };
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

    private int D(int v) => LogicalToDeviceUnits(v);

    private void SetDue(DateTimeOffset? date)
    {
        _date = date;
        _due.Text = date is { } time ? LibraryUi.DueDate(time) : "到期时间";
        _due.Style = date == null ? ActionStyle.Light : ActionStyle.Tint;
        _due.Invalidate();
    }

    private void CloseMenus()
    {
        _choices.Visible = _schedule.Visible = false;
    }

    private void Hint()
    {
        _note.ForeColor = LibraryUi.Subtle;
        _note.Text = _draft.Id.Length == 0 && _draft.Source is "文件" or "图片"
            ? "只保存提取的文字，请核对后保存" : "";
        _note.Visible = _note.Text.Length != 0;
        _counter.Visible = _note.Text.Length == 0;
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
        catch (ArgumentException) { Error("请检查输入的字符。"); }
        finally { _suggesting = false; }
    }

    private void Error(string message)
    {
        _counter.Visible = false;
        _note.ForeColor = ErrorColor;
        _note.Text = message;
        _note.Visible = true;
    }

    private void Counter()
    {
        int n = _body.Text.ReplaceLineEndings("\n").Length;
        _counter.Text = n >= 60000 ? $"{n:N0} / 64,000" : $"{n:N0} 字";
        _counter.ForeColor = n > 64000 ? ErrorColor : LibraryUi.Faint;
    }

    internal bool SaveDraft()
    {
        if (_schedule.Visible && !_schedule.Apply()) return false;
        if (_timer.Enabled) Suggest();
        try
        {
            string text = _body.Text.ReplaceLineEndings("\n");
            if (text == _draft.Text.ReplaceLineEndings("\n")) text = _draft.Text;
            var tags = !_tagsSet && _draft.Id.Length > 0 ? _draft.Tags :
                _tags.Text.Split([',', '，', '、', ';', '；'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            Saved = _library.Save(_draft with
            {
                Text = text, Title = _title.Text, Group = _group.Text, Tags = tags, Due = _date,
                Done = _draft.Done && (_group.Text == "待办" || _date != null) && _date == _draft.Due
            });
            DialogResult = DialogResult.OK;
            Close();
            return true;
        }
        catch (InvalidOperationException ex)
        {
            Error(ex.Message);
            return false;
        }
    }

    private void Arrange()
    {
        if (WindowState == FormWindowState.Minimized) return;
        int w = ClientSize.Width, h = ClientSize.Height, pad = D(25), r = w - pad;
        _heading.Location = new(D(60), (D(56) - _heading.Height) / 2);
        _source.SetBounds(_heading.Right + D(9), 0, w - _heading.Right - D(66), D(56));
        _title.SetBounds(pad, D(75), w - 2 * pad, _title.Height);
        int y = h - D(124);
        _article.SetBounds(pad + D(1), _title.Bottom + D(17), w - 2 * pad + D(7), y - _title.Bottom - D(31));
        _group.SetBounds(pad, y, D(94), D(36));
        _due.SetBounds(r - D(166), y, D(166), D(36));
        _tagBox.SetBounds(_group.Right + D(9), y, _due.Left - _group.Right - D(18), D(36));
        _tags.SetBounds(D(36), (_tagBox.Height - _tags.Height) / 2, _tagBox.Width - D(48), _tags.Height);
        _choices.SetBounds(pad - D(2), y - D(137), D(241), D(129));
        for (int i = 0; i < _choices.Controls.Count; i++)
            _choices.Controls[i].SetBounds(D(11 + i % 3 * 74), D(10 + i / 3 * 37), D(70), D(34));
        _schedule.SetBounds(r - D(316), y - D(212), D(316), D(204));
        _line.SetBounds(pad, y + D(55), w - 2 * pad, 1);
        y = h - D(53);
        _save.SetBounds(r - D(89), y, D(89), D(36));
        _cancel.SetBounds(_save.Left - D(86), y, D(77), D(36));
        _note.SetBounds(pad, y, _cancel.Left - D(8) - pad, D(36));
        _counter.Location = new(pad, y + (D(36) - _counter.Height) / 2);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && (_choices.Visible || _schedule.Visible))
        {
            CloseMenus();
            _body.Focus();
            return true;
        }
        if (keyData == Keys.Enter && _schedule.EditingField) { _schedule.Apply(); return true; }
        if (keyData != (Keys.Control | Keys.S)) return base.ProcessCmdKey(ref msg, keyData);
        SaveDraft();
        return true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _timer.Dispose(); _tips.Dispose(); }
        base.Dispose(disposing);
    }
}

// Quick days and an explicit local date/time share one confirmation step.
internal sealed class LibrarySchedule : Panel
{
    private readonly TextBox _date = Input("日期"), _time = Input("时间");
    private readonly Label _error = Caption("", 9f);
    private readonly Action<DateTimeOffset?> _commit;
    internal bool EditingField => _date.Focused || _time.Focused;

    private static TextBox Input(string name) => new()
    {
        AccessibleName = name, BorderStyle = BorderStyle.None, BackColor = LibraryUi.Canvas, ForeColor = Ink
    };

    internal LibrarySchedule(Action<DateTimeOffset?> commit, Action cancel)
    {
        _commit = commit;
        DoubleBuffered = true;
        BackColor = Surface;
        var title = Caption("到期时间", 10.3f, true);
        title.Location = new(14, 13);
        var remove = new LibraryAction("移除", style: ActionStyle.Plain) { Bounds = new(244, 7, 58, 31) };
        var today = new LibraryAction("今天") { Bounds = new(16, 44, 88, 32) };
        var tomorrow = new LibraryAction("明天") { Bounds = new(113, 44, 88, 32) };
        var monday = new LibraryAction("下周一") { Bounds = new(210, 44, 90, 32) };
        var back = new LibraryAction("取消", style: ActionStyle.Plain) { Bounds = new(167, 156, 60, 33) };
        var done = new LibraryAction("完成", style: ActionStyle.Primary) { Bounds = new(232, 156, 68, 33) };
        _date.SetBounds(29, 100, 126, 22);
        _time.SetBounds(202, 100, 87, 22);
        _error.Location = new(15, 134);
        _error.ForeColor = ErrorColor;
        remove.Click += (_, _) => commit(null);
        today.Click += (_, _) => Choose(DateTime.Today);
        tomorrow.Click += (_, _) => Choose(DateTime.Today.AddDays(1));
        monday.Click += (_, _) => Choose(DateTime.Today.AddDays(7 - ((int)DateTime.Today.DayOfWeek + 6) % 7));
        _date.GotFocus += (_, _) => Invalidate();
        _date.LostFocus += (_, _) => Invalidate();
        _time.GotFocus += (_, _) => Invalidate();
        _time.LostFocus += (_, _) => Invalidate();
        done.Click += (_, _) => Apply();
        back.Click += (_, _) => cancel();
        Controls.AddRange([title, remove, today, tomorrow, monday, _date, _time, _error, back, done]);
    }

    internal void Open(DateTimeOffset? value)
    {
        _error.Text = "";
        DateTime initial = value?.LocalDateTime ?? DateTime.Now.AddHours(1);
        Choose(initial.Date);
        _time.Text = initial.ToString("HH:mm", CultureInfo.InvariantCulture);
        BringToFront();
        Visible = true;
        _date.Focus();
        _date.SelectAll();
    }

    private void Choose(DateTime day) => _date.Text = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal bool Apply()
    {
        string text = _date.Text.Trim().Replace('/', '-') + " " + _time.Text.Trim().Replace('：', ':');
        if (!DateTime.TryParseExact(text, "yyyy-M-d H:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var local)
            || TimeZoneInfo.Local.IsInvalidTime(local))
        {
            _error.Text = $"请按 {DateTime.Today:yyyy-MM-dd} 和 09:30 的格式填写";
            return false;
        }
        try { _commit(new DateTimeOffset(local)); }
        catch (ArgumentException) { _error.Text = "请选择有效的日期和时间"; return false; }
        return true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        int D(int px) => LogicalToDeviceUnits(px);
        Box(e.Graphics, ClientRectangle, D(13), Surface, Edge);
        Box(e.Graphics, new(D(16), D(89), D(157), D(37)), D(9), LibraryUi.Canvas, _date.Focused ? Blue : null);
        Box(e.Graphics, new(D(183), D(89), D(117), D(37)), D(9), LibraryUi.Canvas, _time.Focused ? Blue : null);
    }
}
