using static VoiceWake.SettingsUi;

namespace VoiceWake;

/// <summary>Save failures leave the user's text available to copy or correct.</summary>
internal sealed class MemoryEditor : ModernWindow
{
    private readonly MemoryEntry? _entry;
    private readonly Func<string, string?, string?> _commit;
    private readonly TextBox _body = new()
    {
        AccessibleName = "记忆内容", BorderStyle = BorderStyle.None, Multiline = true,
        ForeColor = Ink, BackColor = Surface, Font = new("Microsoft YaHei UI", 10.5f),
        PlaceholderText = "例如，我喜欢喝淡茶。", Bounds = new(14, 14, 374, 62), TabIndex = 0
    };
    private readonly Button _save = new LibraryAction("保存记忆", style: ActionStyle.Primary) { Bounds = new(322, 311, 104, 38), TabIndex = 4 };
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
        ShowIcon = ShowInTaskbar = MinimizeBox = MaximizeBox = false;
        BackColor = Surface;
        ForeColor = Ink;
        ClientSize = new(450, 371);
        var title = Caption(Text, 13, true);
        title.Location = new(20, 17);
        _count.AutoSize = false;
        _count.TextAlign = ContentAlignment.MiddleRight;
        _count.Bounds = new(242, 79, 144, 20);
        var border = new SettingsGroup { Bounds = new(24, 64, 402, 110), TabIndex = 0 };
        border.Controls.AddRange([_body, _count]);
        var label = Caption("分类", 10);
        label.Location = new(21, 198);
        var category = new MemorySectionPicker(section)
        {
            AccessibleName = "记忆分类", Bounds = new(98, 190, 328, 36), TabIndex = 1
        };
        category.SetOptions(sections);
        var expiryLabel = Caption("有效期", 10);
        expiryLabel.Location = new(21, 245);
        string original = entry?.Body ?? initial ?? "";
        var expires = MemoryLifetime.Until(original);
        var options = new Dictionary<string, DateOnly?> { ["长期"] = null };
        if (expires != null) options[$"至 {expires:yyyy/M/d}"] = expires;
        foreach (int days in new[] { 7, 30, 90 }) options[days + " 天"] = MemoryLifetime.Today.AddDays(days - 1);
        var lifetime = new MemorySectionPicker(expires == null ? "长期" : $"至 {expires:yyyy/M/d}")
            { AccessibleName = "记忆有效期", Bounds = new(98, 237, 328, 36), TabIndex = 2 };
        lifetime.SetOptions(options.Keys.ToArray());
        string Draft() => MemoryLifetime.StampBody(_body.Text.Trim(), options[lifetime.Text]);
        _message.AutoSize = false;
        _message.Bounds = new(21, 281, 406, 24);
        var cancel = new LibraryAction("取消")
            { DialogResult = DialogResult.Cancel, Bounds = new(230, 311, 82, 38), TabIndex = 3 };
        CancelButton = cancel;
        var delete = new LibraryAction("删除", "\uE74D", ActionStyle.Plain)
        {
            AccessibleName = "删除记忆", Visible = entry != null, Bounds = new(14, 311, 82, 38), TabIndex = 5
        };
        delete.Click += (_, _) => ConfirmDelete(this);
        _body.Text = MemoryLifetime.Content(original);
        void ValidateDraft()
        {
            string text = Draft();
            _count.Text = $"{text.Length} / 240";
            _count.ForeColor = text.Length > 240 ? ErrorColor : Muted;
            bool single = text.IndexOfAny(['\r', '\n']) < 0;
            _save.Enabled = !string.IsNullOrWhiteSpace(_body.Text) && text.Length <= 240 && single &&
                (text != entry?.Body || category.Text != entry.Section);
            _message.ForeColor = single ? Muted : ErrorColor;
            _message.Text = !single ? "一条记忆只能写一行。" : MemoryLifetime.Expired(text) ?
                "已过期，续期后可以重新用于回答。" : options[lifetime.Text] is { } until ? $"有效至 {until:yyyy/M/d}，到期后保留原文。" : "";
        }
        _body.TextChanged += (_, _) => ValidateDraft();
        category.Changed += ValidateDraft;
        lifetime.Changed += ValidateDraft;
        ValidateDraft();
        _save.Click += (_, _) =>
        {
            if (_commit(category.Text, Draft()) is { } error)
            {
                _message.ForeColor = ErrorColor;
                _message.Text = error;
            }
            else DialogResult = DialogResult.OK;
        };
        Controls.AddRange([title, border, label, category, expiryLabel, lifetime, _message, delete, cancel, _save]);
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
