using static VoiceWake.SettingsUi;

namespace VoiceWake;

internal sealed partial class LibraryForm : Form
{
    private const string All = "全部收藏", Recent = "最近七天", Pinned = "已置顶", Tasks = "待办", Done = "已完成";
    private readonly ClipLibrary _library;
    private readonly Action<Clip[], string> _ask;
    internal Action<Clip>? Promote { get; set; }
    internal bool Busy => _reading != null || _editor != null;
    private readonly ToolTip _tips = new() { ShowAlways = true };
    private readonly Panel _side = new() { BackColor = Side };
    private readonly Label _brand = Caption("随手记", 13.5f, true), _groups = Caption("智能合集", 8.5f);
    private readonly PictureBox _logo = new() { SizeMode = PictureBoxSizeMode.Zoom };
    private readonly LibraryTab[] _tabs = [
        new(All, "\uE8B7"), new(Recent, "\uE823"), new(Pinned, "\uE718"), new(Tasks, "\uE73A"), new(Done, "\uE73E"),
        .. ClipLibrary.Groups.Where(g => g != Tasks).Select(g => new LibraryTab(g, ""))
    ];
    private readonly LibraryTab _personal = new("个人记忆", "\uE77B");
    private readonly Panel _searchBox = new();
    private readonly TextBox _search = new()
    {
        BorderStyle = BorderStyle.None, MaxLength = 300,
        AccessibleName = "搜索收藏", ForeColor = Ink, BackColor = Surface
    };
    private readonly LibraryButton _clear = new("", "\uE711") { ForeColor = Muted, Visible = false };
    private readonly LibraryButton _paste = new("粘贴", "\uE77F"), _import = new("导入", "\uE8E5"),
        _askAll = new("问收藏", "\uE8BD", accent: true), _new = new("速记", "\uE710", solid: true),
        _cancelImport = new("取消", "\uE711"), _refresh = new("", "\uE72C") { ForeColor = Muted };
    private readonly Panel _topLine = new() { BackColor = Line }, _split = new() { BackColor = Line };
    private readonly Label _scope = Caption(All, 10.5f, true), _count = Caption("");
    private readonly LibraryList _list = new();
    private readonly Label _noResults = Caption("");
    private readonly Label _status = Caption("", 8.5f);
    private readonly System.Windows.Forms.Timer _debounce = new() { Interval = 145 };
    private string _tab = All;
    private Clip[] _clips = [], _filtered = [];
    private CancellationTokenSource? _reading;
    private string? _readError;
    private LibraryEditor? _editor;

    internal LibraryForm(ClipLibrary library, Action openMemory, Action<Clip[], string> ask)
    {
        _library = library;
        _ask = ask;
        SuspendLayout();
        Text = "随手记 · SpeakDive";
        ShowIcon = false;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Microsoft YaHei UI", 9f);
        ForeColor = Ink;
        BackColor = Surface;
        DoubleBuffered = true;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(744, 446);
        ClientSize = new Size(990, 613);

        var icon = new Bitmap(88, 88);
        using (var orb = new LightOrb())
        using (var g = Graphics.FromImage(icon))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            orb.Draw(g, 44, 44, 35, .06f, 2);
        }
        _logo.Image = icon;
        _logo.Disposed += (_, _) => icon.Dispose();
        _side.Controls.AddRange([_logo, _brand, _groups, .. _tabs, _personal]);
        foreach (var item in _tabs)
            item.Click += (_, _) => { _tab = item.Key; ApplyFilter(); };
        _personal.Click += (_, _) => openMemory();
        _searchBox.Controls.AddRange([_search, _clear]);
        _searchBox.Paint += (_, e) =>
        {
            int w = _searchBox.Width, h = _searchBox.Height;
            Box(e.Graphics, _searchBox.ClientRectangle, D(9), Surface, _search.Focused ? Blue : Edge);
            Symbol(e.Graphics, "\uE721", 9.5f, new(D(8), 0, D(20), h), Muted);
            if (_search.Focused || _search.TextLength != 0) return;
            string hint = w < D(244) ? "搜索收藏" : "搜索标题、正文或标签";
            TextRenderer.DrawText(e.Graphics, hint, Font, new Rectangle(D(34), 0, w - D(105), h), Muted, LeftText);
            TextRenderer.DrawText(e.Graphics, "Ctrl+F", Font, new Rectangle(w - D(58), 0, D(47), h), Muted, LeftText | TextFormatFlags.Right);
        };
        _searchBox.Cursor = Cursors.IBeam;
        _searchBox.Click += (_, _) => _search.Focus();
        _search.GotFocus += (_, _) => LayoutSearch();
        _search.LostFocus += (_, _) => LayoutSearch();
        _search.TextChanged += (_, _) =>
        {
            _clear.Visible = _search.TextLength != 0;
            LayoutSearch();
            _debounce.Stop();
            _debounce.Start();
        };
        _debounce.Tick += (_, _) => ApplyFilter();
        _clear.Click += (_, _) => { _search.Clear(); ApplyFilter(); _search.Focus(); };
        _refresh.Click += (_, _) => RefreshLibrary();
        _new.Click += (_, _) => NewDraft(ClipLibrary.Draft("", "速记"));
        _paste.Click += (_, _) => PasteClip();
        _cancelImport.Visible = false;
        _cancelImport.Click += (_, _) => _reading?.Cancel();
        _import.Click += (_, _) =>
        {
            using var picker = new OpenFileDialog { Title = "导入到随手记", Filter = ClipImport.Filter, RestoreDirectory = true };
            if (picker.ShowDialog(this) == DialogResult.OK) ImportFiles([picker.FileName]);
        };
        _askAll.Click += (_, _) =>
        {
            if (_debounce.Enabled) ApplyFilter();
            if (_filtered.Length > 0) _ask(_filtered, Query);
        };
        _list.SelectedIndexChanged += (_, _) => ShowSelection();
        _list.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left && _list.IndexFromPoint(e.Location) >= 0) EditSelection();
        };
        Tip(_paste, "粘贴文字、图片或文件   Ctrl+V");
        Tip(_import, "导入单个文件或图片   Ctrl+I");
        Tip(_cancelImport, "取消提取文字   Esc");
        Tip(_new, "新建速记   Ctrl+N");
        Tip(_refresh, "刷新   F5");
        Tip(_clear, "清空搜索");
        _status.AutoSize = false;
        _status.AutoEllipsis = true;
        _status.TextAlign = ContentAlignment.MiddleLeft;
        Controls.AddRange([_searchBox, _paste, _import, _cancelImport, _askAll, _new, _side, _topLine, _split, _scope, _count,
            _refresh, _list, _noResults, _status]);
        BuildPreview();
        AllowDrop = true;
        DragEnter += (_, e) =>
        {
            if (_reading == null && e.Data is { } data && (data.GetDataPresent(DataFormats.FileDrop) ||
                data.GetDataPresent(DataFormats.UnicodeText) || data.GetDataPresent(DataFormats.Bitmap)))
                e.Effect = DragDropEffects.Copy & e.AllowedEffect;
        };
        DragDrop += (_, e) => { if (e.Data != null) ReadData(e.Data); };
        Resize += (_, _) => Arrange();
        DpiChanged += (_, _) => Arrange();
        Load += (_, _) =>
        {
            var area = Screen.FromControl(this).WorkingArea;
            if (Width > area.Width || Height > area.Height)
            {
                Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
                CenterToScreen();
            }
            Arrange();
            RefreshLibrary();
            ActiveControl = _list.Visible ? _list : _tabs[0];
            LayoutSearch();
        };
        ResumeLayout();
    }

    private int D(int logical) => LogicalToDeviceUnits(logical);
    private string Query => _search.Text.Trim();

    private void LayoutSearch()
    {
        int width = _search.Focused || _search.TextLength != 0 ? Math.Max(1, _searchBox.Width - D(67)) : 1;
        _search.SetBounds(D(33), (_searchBox.Height - _search.Height) / 2, width, _search.Height);
        _searchBox.Invalidate();
    }

    private void Tip(Button button, string hint)
    {
        _tips.SetToolTip(button, hint);
        if (button.Text.Length == 0) button.AccessibleName = hint;
    }

    private void Arrange()
    {
        if (WindowState == FormWindowState.Minimized || ClientSize.Width < D(500)) return;
        int w = ClientSize.Width, h = ClientSize.Height;
        bool slim = w < D(890);
        int side = D(slim ? 146 : 176), pad = D(slim ? 13 : 18), gap = D(slim ? 6 : 9);
        int top = h < D(510) ? D(56) : D(69);
        _side.SetBounds(0, 0, side, h);
        _logo.SetBounds(D(17), (top - D(31)) / 2, D(31), D(31));
        _brand.Location = new(D(54), (top - _brand.Height) / 2);
        int lh = Math.Min(D(37), (h - top - D(4)) / (_tabs.Length + 2));
        int y = top;
        for (int i = 0; i < _tabs.Length; i++)
        {
            if (i == 5)
            {
                _groups.Location = new(D(21), y + (lh - _groups.Height) / 2 + D(2));
                y += lh;
            }
            _tabs[i].SetBounds(D(9), y, side - D(18), lh - D(2));
            y += lh;
        }
        _personal.SetBounds(D(9), h - lh - D(4), side - D(18), lh - D(2));
        _topLine.SetBounds(side, top, w - side, 1);
        int x = w - pad, buttonH = D(34);
        foreach (var button in new[] { _new, _askAll, _import, _paste })
        {
            int bw = D(slim ? 68 : 80) + (button == _askAll ? D(12) : 0);
            x -= bw;
            button.SetBounds(x, (top - buttonH) / 2, bw, buttonH);
            x -= gap;
        }
        _cancelImport.Bounds = _import.Bounds;
        _searchBox.SetBounds(side + pad, (top - buttonH) / 2, x - side - pad - gap, buttonH);
        LayoutSearch();
        _clear.SetBounds(_searchBox.Width - D(30), D(5), D(24), buttonH - D(10));
        int listW = Math.Clamp((w - side) * 39 / 100, D(224), D(402));
        int split = side + listW, header = D(50);
        _split.SetBounds(split, top, 1, h - top);
        _scope.Location = new(side + pad, top + (header - _scope.Height) / 2);
        _count.Location = new(_scope.Right + D(7), top + (header - _count.Height) / 2);
        _refresh.SetBounds(split - D(44), top + (header - D(30)) / 2, D(30), D(30));
        _list.SetBounds(side + D(9), top + header, listW - D(18), h - top - header - D(34));
        _noResults.Location = new(side + pad, top + header + D(14));
        _status.SetBounds(side + pad, h - D(34), listW - pad * 2, D(34));
        ArrangePreview(split + 1, top + 1, w - split - 1, h - top - 1);
    }

    internal void Present(string query = "", string? id = null)
    {
        if (_editor != null) { _editor.Activate(); return; }
        if (query == "未完成待办") { _tab = Tasks; _search.Clear(); }
        else if (query == "已完成待办") { _tab = Done; _search.Clear(); }
        else if (query.Length > 0 || id != null) { _tab = All; _search.Text = query; }
        if (!Visible)
        {
            Show();
            if (id != null) ApplyFilter(id);
        }
        else Reload(id ?? (query.Length > 0 ? null : _list.Current?.Id));
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Program.EnsureVisible(this);
        Activate();
    }

    internal void RefreshLibrary() => Reload(_list.Current?.Id);

    private void Reload(string? id)
    {
        try { _clips = _library.Read(); _readError = null; }
        catch (InvalidOperationException ex) { _clips = []; _readError = ex.Message; }
        ApplyFilter(id);
    }

    private static bool IsTask(Clip clip) => clip.Group == Tasks || clip.Due != null;
    private static bool Matches(Clip clip, string key) => key switch
    {
        All => true,
        Recent => clip.Created.LocalDateTime >= DateTime.Today.AddDays(-6),
        Pinned => clip.Pinned,
        Tasks => IsTask(clip) && !clip.Done,
        Done => IsTask(clip) && clip.Done,
        _ => clip.Group == key
    };

    private void ApplyFilter(string? id = null)
    {
        _debounce.Stop();
        var query = Query;
        var matches = query.Length == 0 ? _clips : ClipLibrary.Search(_clips, query);
        foreach (var tab in _tabs) tab.UpdateTab(_tab, matches.Count(c => Matches(c, tab.Key)));
        _filtered = matches.Where(c => Matches(c, _tab)).ToArray();
        if (_tab == Tasks && query.Length == 0)
            _filtered = _filtered.OrderBy(c => c.Due ?? DateTimeOffset.MaxValue).ToArray();
        _scope.Text = _tab;
        _count.Text = $"{_filtered.Length} 条";
        _askAll.Enabled = _reading == null && _filtered.Length > 0;
        Tip(_askAll, $"向当前列表中的 {_filtered.Length} 条收藏提问");
        _noResults.Visible = _filtered.Length == 0;
        _noResults.Text = _readError != null ? "读取失败，请重试" : query.Length != 0 ? "没有匹配的收藏"
            : _tab == Tasks ? "没有未完成的待办" : _tab == Done ? "还没有已完成的待办" : "这里还没有收藏";
        _list.Visible = _filtered.Length != 0;
        _list.LoadItems(_filtered, query, id);
        ShowSelection();
        Status();
    }

    private void Status(string? message = null)
    {
        string? error = _readError ?? (_library.SkippedCount > 0 ? $"已跳过 {_library.SkippedCount} 条异常记录" : null);
        _status.ForeColor = error == null ? Muted : ErrorColor;
        _status.Text = _reading != null ? "正在本机提取文字…    Esc 取消" : error ?? message ?? "仅保存在本机";
        _tips.SetToolTip(_status, _status.Text);
    }

    internal void NewDraft(Clip draft)
    {
        if (_editor != null) { _editor.Activate(); return; }
        if (!Visible || WindowState == FormWindowState.Minimized) Present();
        using var editor = new LibraryEditor(_library, draft);
        _editor = editor;
        try
        {
            if (editor.ShowDialog(this) != DialogResult.OK || editor.Saved is not { } saved) return;
            if (draft.Id.Length == 0 || !Matches(saved, _tab) || Query.Length > 0 && ClipLibrary.Search([saved], Query).Length == 0)
            {
                _tab = All;
                _search.Clear();
            }
            Reload(saved.Id);
            Status("已保存到本机");
        }
        finally { _editor = null; }
    }

    private void EditSelection() { if (!Busy && _list.Current is { } clip) NewDraft(clip); }

    private void Change(Func<Clip, Clip> transform)
    {
        if (_list.Current is not { } clip) return;
        try { Reload(_library.Save(transform(clip)).Id); }
        catch (InvalidOperationException ex) { Warn(ex.Message); RefreshLibrary(); }
    }

    private void Remove()
    {
        if (Busy || _list.Current is not { } clip || MessageBox.Show(this, $"确定删除「{clip.Title}」吗？\n删除后无法恢复。",
            "删除收藏", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        try { _library.Delete(clip); }
        catch (InvalidOperationException ex) { Warn(ex.Message); }
        RefreshLibrary();
    }

    private void Warn(string message) => MessageBox.Show(this, message, "随手记", MessageBoxButtons.OK, MessageBoxIcon.Information);

    internal void PasteClip()
    {
        if (_editor != null) { _editor.Activate(); return; }
        if (!Visible || WindowState == FormWindowState.Minimized) Present();
        // Read only on an explicit paste. No listener, polling, or history access.
        try
        {
            if (Clipboard.GetDataObject() is { } data) ReadData(data);
            else Warn("剪贴板中还没有内容。");
        }
        catch (System.Runtime.InteropServices.ExternalException) { Warn("剪贴板正在被占用，请稍后重试。"); }
    }

    private void ReadData(IDataObject data)
    {
        if (_reading != null) return;
        try
        {
            if (data.GetData(DataFormats.FileDrop) is string[] paths) ImportFiles(paths);
            else if (data.GetData(DataFormats.UnicodeText) is string text && !string.IsNullOrWhiteSpace(text))
                NewDraft(ClipImport.FromText(text));
            else if (data.GetData(DataFormats.Bitmap) is Bitmap image)
            {
                using (image) ImportAsync(ct => ClipImport.FromImageAsync(image, ct));
            }
            else Warn("请先复制文字、图片或一个文件。");
        }
        catch (InvalidOperationException ex) { Warn(ex.Message); }
        catch (Exception) { Warn("无法读取这些内容，请重新复制或选择文件。"); }
    }

    private void ImportFiles(string[] paths)
    {
        if (paths.Length != 1) { Warn("请每次导入一个文件，以便核对和保存。"); return; }
        ImportAsync(ct => ClipImport.FromFileAsync(paths[0], ct));
    }

    private void SetReading(CancellationTokenSource? source)
    {
        _reading = source;
        if (IsDisposed) return;
        bool ready = source == null;
        _cancelImport.Visible = !ready;
        _import.Visible = ready;
        _askAll.Enabled = ready && _filtered.Length > 0;
        foreach (Button button in new Button[] { _paste, _new, _personal, _single, _promote, _edit, _delete, _pin, _finish, _start })
            button.Enabled = ready;
        Status();
    }

    private async void ImportAsync(Func<CancellationToken, Task<Clip>> extract)
    {
        if (Busy) return;
        using var cts = new CancellationTokenSource();
        SetReading(cts);
        Clip? draft = null;
        try
        {
            draft = await extract(cts.Token);
        }
        catch (OperationCanceledException) { }
        catch (InvalidOperationException ex) { if (!IsDisposed && !cts.IsCancellationRequested) Warn(ex.Message); }
        catch (Exception) { if (!IsDisposed && !cts.IsCancellationRequested) Warn("提取文字失败，请检查文件或换一份重试。"); }
        finally { SetReading(null); }
        if (!IsDisposed && !cts.IsCancellationRequested && draft != null) NewDraft(draft);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Control | Keys.F: _search.Focus(); _search.SelectAll(); return true;
            case Keys.Control | Keys.V when !_search.Focused: _paste.PerformClick(); return true;
            case Keys.Control | Keys.N: _new.PerformClick(); return true;
            case Keys.Control | Keys.I: _import.PerformClick(); return true;
            case Keys.F5: RefreshLibrary(); return true;
            case Keys.Escape when _reading != null: _reading.Cancel(); return true;
            case Keys.Escape when _search.TextLength != 0: _clear.PerformClick(); return true;
            case Keys.Enter when _search.Focused: ApplyFilter(); _list.Focus(); return true;
            case Keys.Enter when _list.Focused: EditSelection(); return true;
            case Keys.Delete when _list.Focused: Remove(); return true;
            default: return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _reading?.Cancel();
            _debounce.Dispose();
            _tips.Dispose();
        }
        base.Dispose(disposing);
    }
}
