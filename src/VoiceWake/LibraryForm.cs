using static VoiceWake.SettingsUi;

namespace VoiceWake;

internal sealed partial class LibraryForm : ModernWindow
{
    private const string All = "全部收藏", Recent = "最近七天", Pinned = "已置顶", Tasks = "待办", Done = "已完成";
    private readonly ClipLibrary _library;
    private readonly Action<Clip[], string> _ask;
    internal Action<Clip>? Promote { get; set; }
    internal event Action? CaptureRequested;
    internal bool Busy => _reading != null || _editor != null;
    private readonly ToolTip _tips = new() { ShowAlways = true };
    private readonly Panel _side = new() { BackColor = LibraryUi.Canvas };
    private readonly Label _brand = Caption("随手记", 14f, true), _groups = Caption("智能合集", 9f);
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
        AccessibleName = "搜索收藏", ForeColor = Ink, BackColor = LibraryUi.Canvas
    };
    private readonly LibraryAction _clear = new("", "\uE711", ActionStyle.Plain) { ForeColor = Muted, Visible = false };
    private readonly LibraryAction _capture = new("截图", "\uE722", ActionStyle.Plain), _paste = new("粘贴", "\uE77F", ActionStyle.Plain), _import = new("导入", "\uE8B7", ActionStyle.Plain),
        _askAll = new("问收藏", "\uE8F2", ActionStyle.Tint), _new = new("速记", "\uE710", ActionStyle.Primary),
        _cancelImport = new("取消", "\uE711", ActionStyle.Plain), _refresh = new("", "\uE72C", ActionStyle.Plain) { ForeColor = Muted };
    private readonly Panel _topLine = new() { BackColor = LibraryUi.Hairline }, _split = new() { BackColor = LibraryUi.Hairline };
    private readonly Label _scope = Caption(All, 12.3f, true), _count = Caption("", 9.7f);
    private readonly LibraryList _list = new();
    private readonly LibraryViewport _gallery;
    private readonly Label _noResults = Caption("");
    private readonly Label _status = Caption("", 9f);
    private readonly System.Windows.Forms.Timer _notice = new() { Interval = 2600 };
    private readonly System.Windows.Forms.Timer _debounce = new() { Interval = 145 };
    private string _tab = All;
    private bool _reloading;
    private Clip[] _clips = [], _filtered = [];
    private CancellationTokenSource? _reading;
    private string? _readError;
    private LibraryEditor? _editor;

    internal LibraryForm(ClipLibrary library, Action openMemory, Action<Clip[], string> ask) : base(true, 64)
    {
        _library = library;
        _ask = ask;
        SuspendLayout();
        Text = "随手记 · SpeakDive";
        ShowIcon = false;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Microsoft YaHei UI", 9.8f);
        ForeColor = Ink;
        BackColor = Surface;
        DoubleBuffered = true;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(766, 462);
        ClientSize = new Size(1024, 642);

        _gallery = new LibraryViewport(_list);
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
            Box(e.Graphics, _searchBox.ClientRectangle, D(11), LibraryUi.Canvas, _search.Focused ? Blue : null);
            Symbol(e.Graphics, "\uE721", 10.8f, new(D(10), 0, D(20), h), Muted);
            if (_search.Focused || _search.TextLength != 0) return;
            string hint = w < D(260) ? "搜索收藏" : "搜索标题、正文或标签";
            TextRenderer.DrawText(e.Graphics, hint, Font, new Rectangle(D(37), 0, w - D(103), h), Muted, LeftText);
            TextRenderer.DrawText(e.Graphics, "Ctrl+F", Font, new Rectangle(w - D(59), 0, D(47), h), LibraryUi.Faint, LeftText | TextFormatFlags.Right);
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
        _capture.Click += (_, _) => { if (!Busy) CaptureRequested?.Invoke(); };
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
        _list.SelectedIndexChanged += (_, _) => { if (!_reloading) ShowSelection(); };
        _list.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left && _list.IndexFromPoint(e.Location) >= 0) EditSelection();
        };
        Tip(_capture, "截图收藏   Ctrl+Shift+S");
        Tip(_paste, "粘贴文字、图片或文件   Ctrl+V");
        Tip(_import, "导入单个文件或图片   Ctrl+I");
        Tip(_cancelImport, "取消提取文字   Esc");
        Tip(_new, "新建速记   Ctrl+N");
        Tip(_refresh, "刷新   F5");
        Tip(_clear, "清空搜索");
        _notice.Tick += (_, _) => Status();
        _status.AutoSize = false;
        _status.AutoEllipsis = true;
        _status.TextAlign = ContentAlignment.MiddleLeft;
        Controls.AddRange([_searchBox, _capture, _paste, _import, _cancelImport, _askAll, _new, _side, _topLine, _split, _scope, _count,
            _refresh, _gallery, _noResults, _status]);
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
        _search.SetBounds(D(37), (_searchBox.Height - _search.Height) / 2, width, _search.Height);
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
        bool slim = w < D(928);
        int side = D(slim ? 167 : 191), pad = D(slim ? 12 : 19), top = D(64);
        _side.SetBounds(0, 0, side, h);
        _logo.SetBounds(D(17), D(15), D(34), D(34));
        _brand.Location = new(D(57), (top - _brand.Height) / 2);
        int lh = Math.Min(D(39), (h - top - D(18)) / (_tabs.Length + 2));
        int y = top + D(5);
        for (int i = 0; i < _tabs.Length; i++)
        {
            if (i == 5)
            {
                _groups.Location = new(D(23), y + (lh - _groups.Height) / 2 + D(2));
                y += lh;
            }
            _tabs[i].SetBounds(D(10), y, side - D(20), lh - D(2));
            y += lh;
        }
        _personal.SetBounds(D(10), h - lh - D(9), side - D(20), lh - D(2));

        int x = w - D(134), buttonH = D(36);
        foreach (var button in new[] { _new, _import, _paste, _capture })
        {
            int bw = button == _new ? D(82) : D(slim ? 37 : 72);
            button.Compact = slim && button != _new;
            x -= bw;
            button.SetBounds(x, (top - buttonH) / 2, bw, buttonH);
            x -= button == _new ? D(10) : D(3);
        }
        _cancelImport.Bounds = _import.Bounds;
        int listW = Math.Clamp((w - side) * 39 / 100, D(246), D(388));
        int split = side + listW, header = D(63);
        int searchW = Math.Min(x - side - pad - D(12), listW - pad);
        _searchBox.SetBounds(side + pad, (top - buttonH) / 2, searchW, buttonH);
        LayoutSearch();
        _clear.SetBounds(searchW - D(31), D(5), D(26), buttonH - D(10));
        _topLine.SetBounds(side, top, w - side, 1);
        _split.SetBounds(split, top, 1, h - top);
        _scope.Location = new(side + pad, top + (header - _scope.Height) / 2);
        _count.Location = new(_scope.Right + D(4), top + (header - _count.Height) / 2 + D(1));
        _askAll.SetBounds(split - pad - D(90), top + (header - D(32)) / 2, D(90), D(32));
        _refresh.SetBounds(_askAll.Left - D(35), _askAll.Top, D(31), D(32));
        bool welcome = _clips.Length == 0 && _readError == null && _tab == All && Query.Length == 0;
        _scope.Visible = _count.Visible = _split.Visible = _askAll.Visible = !welcome;
        _refresh.Visible = !welcome && _refresh.Left > _count.Right + D(4);
        _noResults.Visible = !welcome && _filtered.Length == 0;
        _gallery.SetBounds(side + D(10), top + header, listW - D(13), h - top - header - D(_status.Text.Length == 0 ? 9 : 35));
        _noResults.Location = new(side + pad, top + header + D(14));
        _status.SetBounds(side + pad, h - D(34), listW - pad * 2, D(34));
        int detail = welcome ? side : split + 1;
        ArrangePreview(detail, top + 1, w - detail, h - top - 1);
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
        var matches = FilterByQuery(_clips, query);
        foreach (var tab in _tabs) tab.UpdateTab(_tab, matches.Count(c => Matches(c, tab.Key)));
        _filtered = matches.Where(c => Matches(c, _tab)).ToArray();
        if (_tab == Tasks && query.Length == 0)
            _filtered = _filtered.OrderBy(c => c.Due ?? DateTimeOffset.MaxValue).ToArray();
        _scope.Text = _tab;
        _count.Text = $"{_filtered.Length}";
        _askAll.Enabled = _reading == null && _filtered.Length > 0;
        Tip(_askAll, $"向当前列表中的 {_filtered.Length} 条收藏提问");
        _noResults.Text = _readError != null ? "读取失败，请重试" : query.Length != 0 ? "没有匹配的收藏"
            : _tab == Tasks ? "没有未完成的待办" : _tab == Done ? "还没有已完成的待办" : "这里还没有收藏";
        _gallery.Visible = _filtered.Length != 0;
        _reloading = true;
        try { _list.LoadItems(_filtered, query, id); }
        finally { _reloading = false; }
        ShowSelection();
        Status();
    }

    private static Clip[] FilterByQuery(Clip[] clips, string query)
    {
        if (query.Length == 0) return clips;
        if (query[0] != '#' || query.Length == 1) return ClipLibrary.Search(clips, query);
        string tag = query[1..].Trim();
        return clips.Where(c => c.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase)).ToArray();
    }

    private void Status(string? message = null)
    {
        string? error = _readError ?? (_library.SkippedCount > 0 ? $"已跳过 {_library.SkippedCount} 条异常记录" : null);
        _notice.Stop();
        string previous = _status.Text;
        _status.ForeColor = error == null ? LibraryUi.Subtle : ErrorColor;
        _status.Text = _reading != null ? "正在提取文字…    Esc 取消" : error ?? message ?? "";
        _status.Visible = _status.Text.Length != 0;
        if (message != null && error == null && _reading == null) _notice.Start();
        if ((previous.Length == 0) != (_status.Text.Length == 0)) Arrange();
        _tips.SetToolTip(_status, _status.Text);
    }

    internal void NewDraft(Clip draft)
    {
        if (_editor != null) { _editor.Activate(); return; }
        if (!Visible || WindowState == FormWindowState.Minimized) Present();
        using var editor = new LibraryEditor(_library, draft);
        _editor = editor;
        _capture.Enabled = false;
        try
        {
            if (editor.ShowDialog(this) != DialogResult.OK || editor.Saved is not { } saved) return;
            if (draft.Id.Length == 0 || !Matches(saved, _tab) || FilterByQuery([saved], Query).Length == 0)
            {
                _tab = All;
                _search.Clear();
            }
            Reload(saved.Id);
            Status("已保存到本机");
        }
        finally { _editor = null; if (!IsDisposed) _capture.Enabled = true; }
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
        foreach (Button button in new Button[] { _capture, _paste, _new, _personal, _single, _promote, _edit, _delete, _pin, _finish, _start })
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
            case Keys.Control | Keys.Shift | Keys.S: _capture.PerformClick(); return true;
            case Keys.Control | Keys.I when !Busy: _import.PerformClick(); return true;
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
            _notice.Dispose();
            _tips.Dispose();
        }
        base.Dispose(disposing);
    }
}
