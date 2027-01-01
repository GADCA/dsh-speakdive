using static VoiceWake.SettingsUi;

namespace VoiceWake;

internal sealed partial class LibraryForm
{
    private readonly Panel _preview = new(), _empty = new();
    private readonly Label _headline = Caption("", 16.5f, true), _meta = Caption("", 9.6f), _origin = Caption("", 9.4f),
        _task = Caption("", 10), _repeat = Caption("", 9.4f), _group = Caption("", 10, true);
    private readonly Panel _rule = new() { BackColor = LibraryUi.Hairline }, _footLine = new() { BackColor = LibraryUi.Hairline };
    private readonly LibraryAction _pin = new("", "\uE718", ActionStyle.Plain), _edit = new("", "\uE70F", ActionStyle.Plain),
        _delete = new("", "\uE74D", ActionStyle.Plain), _copy = new("", "\uE8C8", ActionStyle.Plain),
        _single = new("问这条", "\uE8F2", ActionStyle.Tint), _promote = new("加入个人记忆", "\uE77B", ActionStyle.Plain),
        _finish = new("完成", "\uE73E");
    private readonly List<LibraryAction> _tags = [];
    private readonly TextBox _body = new()
    {
        BorderStyle = BorderStyle.None, ReadOnly = true, Multiline = true, WordWrap = true, BackColor = Surface,
        ScrollBars = ScrollBars.Vertical, ForeColor = Ink, Font = new("Microsoft YaHei UI", 11f), AccessibleName = "收藏原文"
    };
    private LibraryViewport _article = null!;
    private readonly Label _emptyTitle = Caption("", 15f, true), _emptyHelp = Caption("", 10f);
    private readonly LibraryAction _start = new("写一条速记", style: ActionStyle.Primary);

    private void BuildPreview()
    {
        foreach (var label in new[] { _headline, _meta, _origin, _task, _repeat, _group, _emptyTitle, _emptyHelp })
        {
            label.AutoSize = false;
            label.AutoEllipsis = true;
            label.TextAlign = ContentAlignment.MiddleLeft;
        }
        _article = new LibraryViewport(_body);
        _preview.Controls.AddRange([_group, _pin, _edit, _delete, _headline, _meta, _origin, _rule, _task, _repeat,
            _finish, _article, _footLine, _promote, _copy, _single, _review]);
        _preview.Paint += (_, e) =>
        {
            if (_list.Current is not { } c) return;
            var dot = new Rectangle(_group.Left - D(14), _group.Top + (_group.Height - D(8)) / 2, D(8), D(8));
            Box(e.Graphics, dot, D(4), LibraryUi.Accent(c.Group));
            if (_meta.Visible)
                Symbol(e.Graphics, LibraryUi.Glyph(c.Source), 10.5f, new(_meta.Left - D(21), _meta.Top, D(17), _meta.Height), Muted);
            if (_repeat.Visible)
                Symbol(e.Graphics, "\uE8EE", 10f, new(_repeat.Left - D(19), _repeat.Top, D(16), _repeat.Height), Muted);
        };
        _emptyTitle.TextAlign = _emptyHelp.TextAlign = ContentAlignment.MiddleCenter;
        _empty.Controls.AddRange([_emptyTitle, _emptyHelp, _start]);
        _empty.Paint += (_, e) =>
        {
            var rect = new Rectangle((_empty.Width - D(58)) / 2, _emptyTitle.Top - D(72), D(58), D(58));
            Box(e.Graphics, rect, D(17), HC ? Side : Color.FromArgb(237, 243, 253));
            Symbol(e.Graphics, DayView && Query.Length == 0 ? "\uE706" : _clips.Length == 0 ? "\uE70B" : "\uE721", 19, rect, Blue);
        };
        Controls.AddRange([_preview, _empty]);
        _pin.Click += (_, _) => Change(c => c with { Pinned = !c.Pinned });
        _edit.Click += (_, _) => EditSelection();
        _delete.Click += (_, _) => Remove();
        _finish.Click += (_, _) => Complete();
        _promote.Click += (_, _) => { if (_list.Current is { } c) Promote?.Invoke(c); };
        _review.Click += (_, _) => { if (_list.Current is { } c) ReviewSelection(c); };
        _single.Click += (_, _) => { if (_list.Current is { } c) _ask([c], ""); };
        _copy.Click += (_, _) =>
        {
            if (_list.Current is not { } c) return;
            try { Clipboard.SetText(c.Text); Status("原文已复制"); }
            catch (System.Runtime.InteropServices.ExternalException) { Warn("剪贴板正在被占用，请稍后重试。"); }
        };
        _start.Click += (_, _) =>
        {
            if (_readError != null) RefreshLibrary();
            else if (DayView && Query.Length == 0) _new.PerformClick();
            else if (_clips.Length == 0) _new.PerformClick();
            else { _tab = All; _search.Clear(); ApplyFilter(); }
        };
        Tip(_delete, "删除收藏");
        Tip(_copy, "复制完整原文");
        Tip(_single, "只针对这条收藏提问");
        Tip(_promote, "选择要写入个人记忆的内容，确认后保存");
    }

    private void ShowSelection()
    {
        var clip = _list.Current;
        foreach (var button in _tags)
        {
            _tips.SetToolTip(button, null);
            button.Dispose();
        }
        _tags.Clear();
        _preview.Visible = clip != null;
        _empty.Visible = clip == null;
        if (clip == null)
        {
            _body.Clear();
            _emptyTitle.Text = _readError != null ? "暂时无法读取收藏" : _clips.Length == 0 ? "记下第一条收藏" : "没有找到收藏";
            _emptyHelp.Text = _readError ?? (_clips.Length == 0
                ? "写下灵感，截取屏幕，或把文件拖到这里。"
                : "试试更短的关键词，或查看全部收藏。");
            _start.Text = _readError != null ? "重新读取" : _clips.Length == 0 ? "写一条速记" : "查看全部";
            if (DayView && _readError == null && Query.Length == 0)
            {
                _emptyTitle.Text = $"{_tab}没有待办";
                _emptyHelp.Text = "在速记里写下时间和要做的事。";
                _start.Text = "写一条速记";
            }
        }
        else
        {
            _pin.Style = clip.Pinned ? ActionStyle.Tint : ActionStyle.Plain;
            _pin.Invalidate();
            Tip(_pin, clip.Pinned ? "取消置顶" : "置顶");
            Tip(_edit, clip.Repeat == null ? "编辑收藏" : "编辑整组重复提醒");
            _headline.Text = clip.Title;
            _group.Text = clip.Group;
            _group.ForeColor = LibraryUi.Accent(clip.Group);
            string stamp = clip.Created.LocalDateTime.ToString(clip.Created.LocalDateTime.Year == DateTime.Now.Year ? "M 月 d 日  HH:mm" : "yyyy/M/d  HH:mm");
            _meta.Text = $"{clip.Source}    ·    {stamp}    ·    {clip.Text.Length} 字";
            _tips.SetToolTip(_meta, $"最后修改于 {clip.Updated.LocalDateTime:yyyy/M/d HH:mm}");
            _origin.Text = clip.Origin;
            foreach (string tag in clip.Tags)
            {
                var button = new LibraryAction("# " + tag) { AccessibleName = $"查找标签 {tag}" };
                button.Click += (_, _) => { _tab = All; _search.Text = "#" + tag; ApplyFilter(); };
                _tips.SetToolTip(button, string.Join("  ·  ", clip.Tags));
                _tags.Add(button);
                _preview.Controls.Add(button);
            }
            bool preview = FuturePreview(clip);
            _finish.Glyph = preview ? "\uE72B" : clip.Done ? "\uE7A7" : "\uE73E";
            _finish.Text = preview ? "查看当前" : clip.Done ? "标为未完成" : clip.Repeat == null ? "标为完成" : "完成本次";
            _finish.Style = !clip.Done && !preview ? ActionStyle.Tint : ActionStyle.Light;
            Tip(_finish, preview ? "请先处理当前一期" : clip.Repeat == null ? _finish.Text : "本次完成，自动安排下一次");
            _task.Text = clip.Done ? "已完成" : clip.Due is { } date
                ? LibraryUi.DueDate(date) + (clip.Repeat == null ? " 到期" : "") : "待办 · 未完成";
            _task.ForeColor = !clip.Done && clip.Due < DateTimeOffset.Now ? LibraryUi.Late : Muted;
            _tips.SetToolTip(_task, _meta.Text);
            _repeat.Text = ClipSchedule.Label(clip.Repeat);
            _repeat.Visible = clip.Repeat != null && !clip.Done;
            _body.Text = clip.Text.ReplaceLineEndings();
            _body.Select(0, 0);
            _body.ScrollToCaret();
        }
        Arrange();
        _preview.Invalidate();
        _empty.Invalidate();
    }

    private void ArrangePreview(int left, int top, int w, int h)
    {
        _preview.SetBounds(left, top, w, h);
        _empty.Bounds = _preview.Bounds;
        if (_list.Current is not { } clip)
        {
            int center = (h - D(27)) / 2;
            _emptyTitle.SetBounds(D(12), center, w - D(24), D(29));
            _emptyHelp.SetBounds(D(12), center + D(33), w - D(24), D(55));
            _start.SetBounds((w - D(126)) / 2, center + D(101), D(126), D(37));
            return;
        }
        bool small = h < D(454);
        int pad = D(w < D(420) ? 20 : 32), right = w - pad, width = right - pad;
        int y = D(small ? 10 : 16);
        _group.SetBounds(pad + D(14), y, width - D(172), D(33));
        _pin.SetBounds(right - D(144), y, D(33), D(33));
        _copy.SetBounds(right - D(107), y, D(33), D(33));
        _edit.SetBounds(right - D(70), y, D(33), D(33));
        _delete.SetBounds(right - D(33), y, D(33), D(33));
        y += D(small ? 39 : 52);
        int line = _headline.Font.Height + D(2);
        bool wrap = !small && TextRenderer.MeasureText(clip.Title, _headline.Font).Width > width;
        _headline.SetBounds(pad - D(2), y, width + D(2), wrap ? line * 2 : line);
        y = _headline.Bottom + D(small ? 5 : 10);
        _meta.Visible = !DayView;
        if (!DayView)
        {
            _meta.SetBounds(pad + D(21), y, width - D(21), D(22));
            y += D(22);
        }
        else y = ArrangeTask(clip, pad, right, width, y);
        bool showOrigin = clip.Origin.Length != 0 && !(clip.Source == "速记" &&
            (clip.Origin == "会议笔记" && clip.Tags.Contains(clip.Origin) || clip.Link != null));
        _origin.Visible = showOrigin;
        if (showOrigin)
        {
            _origin.SetBounds(pad, y + D(3), width, D(21));
            y += D(24);
        }
        if (_tags.Count > 0)
        {
            y += D(small ? 6 : 13);
            int x = pad;
            foreach (var tag in _tags)
            {
                int tagW = Math.Min(width, TextRenderer.MeasureText(tag.Text, tag.Font).Width + D(14));
                tag.Visible = x + tagW <= right;
                tag.SetBounds(x, y, tagW, D(28));
                x += tagW + D(7);
            }
            y += D(28);
        }
        y += D(small ? 12 : 22);
        _rule.SetBounds(pad, y, width, 1);
        y += D(small ? 12 : 22);
        if (!DayView) y = ArrangeTask(clip, pad, right, width, y);
        int foot = h - D(small ? 57 : 73);
        _article.SetBounds(pad + D(2), y, width + D(8), Math.Max(D(25), foot - y - D(10)));
        _footLine.SetBounds(pad, foot, width, 1);
        y = foot + (h - foot - D(36)) / 2;
        _promote.Visible = Promote != null;
        _promote.Compact = width < D(350);
        _promote.SetBounds(pad - D(8), y, D(_promote.Compact ? 38 : 126), D(36));
        _single.SetBounds(right - D(96), y, D(96), D(36));
        SetReviewButton(clip, y);
    }

    private int ArrangeTask(Clip clip, int pad, int right, int width, int y)
    {
        _finish.Visible = _task.Visible = IsTask(clip);
        if (!IsTask(clip)) return y;
        int taskWidth = width - D(112);
        if (clip.Repeat != null && !clip.Done)
        {
            int ruleWidth = TextRenderer.MeasureText(_repeat.Text, _repeat.Font).Width;
            int timeWidth = TextRenderer.MeasureText(_task.Text, _task.Font).Width;
            taskWidth = Math.Min(timeWidth, taskWidth - ruleWidth - D(25));
            _repeat.SetBounds(pad + taskWidth + D(25), y, ruleWidth, D(32));
        }
        _task.SetBounds(pad, y, taskWidth, D(32));
        _finish.SetBounds(right - D(109), y, D(109), D(32));
        return y + D(DayView ? 32 : _preview.Height < D(454) ? 39 : 48);
    }
}
