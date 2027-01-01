using static VoiceWake.SettingsUi;

namespace VoiceWake;

/// <summary>Save failures leave the user's text available to copy or correct.</summary>
internal sealed class MemoryEditor : Form
{
    private readonly MemoryEntry? _entry;
    private readonly Func<string, string?, string?> _commit;
    private readonly TextBox _body = new()
    {
        AccessibleName = "记忆内容", BorderStyle = BorderStyle.None, Multiline = true,
        ScrollBars = ScrollBars.Vertical, ForeColor = Ink, BackColor = Surface,
        PlaceholderText = "例如，我喜欢喝淡茶。", Bounds = new(10, 10, 334, 74), TabIndex = 0
    };
    private readonly Button _save = new SettingsButton("保存记忆", true) { Bounds = new(282, 253, 92, 32), TabIndex = 3 };
    private readonly Label _message = Caption("", 8.7f);
    private readonly Label _count = Caption("", 8.7f);

    internal MemoryEditor(MemoryEntry? entry, string section, string[] sections, Func<string, string?, string?> commit,
        string? initial = null)
    {
        _entry = entry;
        _commit = commit;
        SuspendLayout();
        Text = entry == null ? "添加记忆" : "编辑记忆";
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScroll = true;
        Font = new Font("Microsoft YaHei UI", 9f);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ShowIcon = ShowInTaskbar = MinimizeBox = MaximizeBox = false;
        BackColor = Surface;
        ForeColor = Ink;
        ClientSize = new(394, 304);
        var title = Caption("记忆内容", 9.5f, true);
        title.Location = new(18, 18);
        _count.AutoSize = false;
        _count.TextAlign = ContentAlignment.MiddleRight;
        _count.Bounds = new(240, 16, 134, 23);
        var border = new SettingsGroup { Bounds = new(20, 48, 354, 94), TabIndex = 0 };
        border.Controls.Add(_body);
        var label = Caption("分类", 9, true);
        label.Location = new(18, 164);
        var category = new MemorySectionPicker(section)
        {
            AccessibleName = "记忆分类", Bounds = new(83, 156, 291, 32), TabIndex = 1
        };
        category.SetOptions(sections);
        _message.AutoSize = false;
        _message.Bounds = new(18, 201, 358, 47);
        var cancel = new SettingsButton("取消", false)
            { DialogResult = DialogResult.Cancel, Bounds = new(198, 253, 76, 32), TabIndex = 2 };
        CancelButton = cancel;
        var delete = new LinkLabel
        {
            LinkColor = ErrorColor, ActiveLinkColor = ErrorColor, LinkBehavior = LinkBehavior.HoverUnderline,
            Text = "删除记忆", Visible = entry != null, AutoSize = true, Location = new(19, 260), TabIndex = 4
        };
        delete.LinkClicked += (_, _) => ConfirmDelete(this);
        _body.Text = entry?.Body ?? initial ?? "";
        void ValidateDraft()
        {
            string text = _body.Text.Trim();
            _count.Text = $"{text.Length} / 240";
            _count.ForeColor = text.Length > 240 ? ErrorColor : Muted;
            bool single = text.IndexOfAny(['\r', '\n']) < 0;
            _save.Enabled = text.Length is > 0 and <= 240 && single && (text != entry?.Body || category.Text != entry.Section);
            _message.ForeColor = single ? Muted : ErrorColor;
            _message.Text = single ? "请勿记录密码或密钥。保存后立即生效。" : "一条记忆只能写一行，请去掉换行后再保存。";
        }
        _body.TextChanged += (_, _) => ValidateDraft();
        category.Changed += ValidateDraft;
        ValidateDraft();
        _save.Click += (_, _) =>
        {
            if (_commit(category.Text, _body.Text.Trim()) is { } error)
            {
                _message.ForeColor = ErrorColor;
                _message.Text = error;
            }
            else DialogResult = DialogResult.OK;
        };
        Controls.AddRange([title, _count, border, label, category, _message, delete, cancel, _save]);
        ResumeLayout(true);
        Shown += (_, _) => { _body.Focus(); _body.Select(_body.TextLength, 0); };
    }

    internal void ConfirmDelete(IWin32Window owner)
    {
        if (_entry == null) return;
        var preview = string.Concat(_entry.Body.EnumerateRunes().Take(70));
        if (preview.Length < _entry.Body.Length) preview += "…";
        if (MessageBox.Show(owner, $"确定删除这条记忆吗？\n\n{preview}\n\n删除后无法撤销，已发送的聊天记录不会被清除。",
            "删除记忆", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        if (_commit(_entry.Section, null) is { } error) MessageBox.Show(owner, error, "删除失败");
        else DialogResult = DialogResult.OK;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData is (Keys.Control | Keys.S) or (Keys.Control | Keys.Enter)) { _save.PerformClick(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
