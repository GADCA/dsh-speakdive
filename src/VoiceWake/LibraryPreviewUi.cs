using static VoiceWake.SettingsUi;

namespace VoiceWake;

internal sealed partial class LibraryForm
{
    private readonly Panel _preview = new(), _empty = new();
    private readonly Label _headline = Caption("", 15, true), _meta = Caption(""), _origin = Caption("", 8.5f),
        _tags = Caption("", 9f), _task = Caption(""), _group = Caption("", 9, true);
    private readonly Panel _rule = new() { BackColor = Line }, _footLine = new() { BackColor = Line };
    private readonly LibraryButton _pin = new("", "\uE718"), _edit = new("", "\uE70F"),
        _delete = new("", "\uE74D"), _copy = new("复制", "\uE8C8"), _single = new("问这条", "\uE8BD", accent: true),
        _promote = new("加入个人记忆", "\uE77B");
    private readonly SettingsButton _finish = new("完成", false);
    private readonly TextBox _body = new()
    {
        BorderStyle = BorderStyle.None, ReadOnly = true, Multiline = true, WordWrap = true, BackColor = Surface,
        ForeColor = Ink, Font = new("Microsoft YaHei UI", 10.5f), AccessibleName = "收藏原文"
    };
    private readonly Label _emptyTitle = Caption("", 13.5f, true), _emptyHelp = Caption("", 9.5f);
    private readonly SettingsButton _start = new("写一条速记", true);

    private void BuildPreview()
    {
        foreach (var label in new[] { _headline, _meta, _origin, _tags, _task, _group, _emptyTitle, _emptyHelp })
        {
            label.AutoSize = false;
            label.AutoEllipsis = true;
            label.TextAlign = ContentAlignment.MiddleLeft;
        }
        _preview.Controls.AddRange([_group, _pin, _edit, _delete, _headline, _meta, _origin, _tags, _rule, _task,
            _finish, _body, _footLine, _promote, _copy, _single]);
        _preview.Paint += (_, e) =>
        {
            if (_list.Current is { } c)
                Symbol(e.Graphics, LibraryUi.Glyph(c.Source), 9.5f, new(_meta.Left - D(21), _meta.Top, D(17), _meta.Height), Muted);
        };
        _emptyTitle.TextAlign = _emptyHelp.TextAlign = ContentAlignment.MiddleCenter;
        _empty.Controls.AddRange([_emptyTitle, _emptyHelp, _start]);
        _empty.Paint += (_, e) =>
        {
            var rect = new Rectangle((_empty.Width - D(58)) / 2, _emptyTitle.Top - D(72), D(58), D(58));
            Box(e.Graphics, rect, D(17), HC ? Side : Color.FromArgb(237, 243, 253));
            Symbol(e.Graphics, _clips.Length == 0 ? "\uE70B" : "\uE721", 19, rect, Blue);
        };
        Controls.AddRange([_preview, _empty]);
        _pin.Click += (_, _) => Change(c => c with { Pinned = !c.Pinned });
        _edit.Click += (_, _) => EditSelection();
        _delete.Click += (_, _) => Remove();
        _finish.Click += (_, _) => Change(c => c with { Done = !c.Done });
        _promote.Click += (_, _) => { if (_list.Current is { } c) Promote?.Invoke(c); };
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
            else if (_clips.Length == 0) _new.PerformClick();
            else { _tab = All; _search.Clear(); ApplyFilter(); }
        };
        Tip(_edit, "编辑收藏");
        Tip(_delete, "删除收藏");
        Tip(_copy, "复制完整原文");
        Tip(_single, "只针对这条收藏提问");
        Tip(_promote, "选择要写入个人记忆的内容，确认后保存");
    }

    private void ShowSelection()
    {
        var clip = _list.Current;
        _preview.Visible = clip != null;
        _empty.Visible = clip == null;
        if (clip == null)
        {
            _body.Clear();
            _emptyTitle.Text = _readError != null ? "暂时无法读取收藏" : _clips.Length == 0 ? "把有用的内容收在一起" : "没有找到收藏";
            _emptyHelp.Text = _readError ?? (_clips.Length == 0
                ? "写下灵感，粘贴文字或拖入文件和图片。\n随手记会在本机提取文字，等你确认后保存。"
                : "试试更短的关键词，或查看全部收藏。");
            _start.Text = _readError != null ? "重新读取" : _clips.Length == 0 ? "写一条速记" : "查看全部";
        }
        else
        {
            _pin.Active = clip.Pinned;
            _pin.Invalidate();
            Tip(_pin, clip.Pinned ? "取消置顶" : "置顶");
            _headline.Text = clip.Title;
            _group.Text = clip.Group;
            _group.ForeColor = LibraryUi.Accent(clip.Group);
            _meta.Text = $"{clip.Source}   ·   {clip.Created.LocalDateTime:yyyy 年 M 月 d 日   HH:mm}   ·   {clip.Text.Length} 字";
            _tips.SetToolTip(_meta, $"最后修改于 {clip.Updated.LocalDateTime:yyyy/M/d HH:mm}");
            _origin.Text = clip.Origin;
            _tags.ForeColor = Blue;
            _tags.Text = string.Join("    ", clip.Tags.Select(t => "#" + t));
            _finish.Text = clip.Done ? "标为未完成" : "标为完成";
            _task.Text = clip.Done ? "已完成" : clip.Due.HasValue ? $"{LibraryUi.DueDate(clip.Due.Value)} 到期" : "待办 · 未完成";
            _task.ForeColor = !clip.Done && clip.Due < DateTimeOffset.Now ? ErrorColor : Muted;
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
            _start.SetBounds((w - D(108)) / 2, center + D(101), D(108), D(35));
            return;
        }
        bool small = h < D(430);
        int pad = D(w < D(400) ? 17 : 28), right = w - pad, width = right - pad;
        int y = D(small ? 8 : 16);
        _group.SetBounds(pad, y, width - D(116), D(31));
        _pin.SetBounds(right - D(108), y, D(31), D(31));
        _edit.SetBounds(right - D(70), y, D(31), D(31));
        _delete.SetBounds(right - D(32), y, D(31), D(31));
        y += D(small ? 35 : 43);
        int line = _headline.Font.Height + D(2);
        bool wrap = !small && TextRenderer.MeasureText(clip.Title, _headline.Font).Width > width;
        _headline.SetBounds(pad - D(2), y, width + D(2), wrap ? line * 2 : line);
        y = _headline.Bottom + D(small ? 5 : 9);
        _meta.SetBounds(pad + D(21), y, width - D(21), D(21));
        y += D(21);
        foreach (var label in new[] { _origin, _tags })
        {
            label.Visible = label.Text.Length > 0;
            if (label.Text.Length == 0) continue;
            y += D(small ? 2 : 6);
            label.SetBounds(pad, y, width, D(20));
            y += D(20);
        }
        y += D(small ? 9 : 17);
        _rule.SetBounds(pad, y, width, 1);
        y += D(small ? 11 : 19);
        _finish.Visible = _task.Visible = IsTask(clip);
        if (IsTask(clip))
        {
            _task.SetBounds(pad, y, width - D(90), D(29));
            _finish.SetBounds(right - D(85), y, D(85), D(29));
            y += D(small ? 37 : 44);
        }
        int foot = h - D(small ? 54 : 67);
        _body.SetBounds(pad + D(2), y, width - D(4), Math.Max(D(25), foot - y - D(10)));
        int lines = _body.GetLineFromCharIndex(Math.Max(0, _body.TextLength - 1)) + 1;
        _body.ScrollBars = lines * (_body.Font.Height + D(2)) >= _body.Height ? ScrollBars.Vertical : ScrollBars.None;
        _footLine.SetBounds(pad, foot, width, 1);
        y = foot + (h - foot - D(33)) / 2;
        _promote.Visible = Promote != null;
        _promote.SetBounds(pad, y, D(116), D(33));
        _copy.SetBounds(right - D(161), y, D(69), D(33));
        _single.SetBounds(right - D(84), y, D(84), D(33));
    }
}
