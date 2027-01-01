namespace VoiceWake;

/// <summary>Everything here is synthetic, including the displays and their contents. Never call CaptureAsync.</summary>
internal static class ScreenClipSelfTest
{
    internal static void Run(Action<bool, string> check)
    {
        Rectangle left = new(-800, -120, 800, 460), right = new(0, 20, 1200, 680);
        Rectangle[] screens = [left, right];
        Point start = new(38, 80), end = new(-47, -2);
        var area = ScreenClip.Between(start, end);
        check(area == new Rectangle(-47, -2, 86, 83) && area == ScreenClip.Between(end, start),
            "框选支持反向拖动与负坐标");
        var a = ScreenClipVisual.Layout(left, 144, area, end, null);
        var b = ScreenClipVisual.Layout(right, 96, area, end, null);
        check(a.Frame == new Rectangle(753, 118, 86, 83) && b.Frame == new Rectangle(-47, -22, 86, 83)
            && !a.Hint.IsEmpty && b.Hint.IsEmpty && new Rectangle(Point.Empty, left.Size).Contains(a.Hint),
            "混合 DPI 只缩放提示，不缩放选区；提示只在指针所在屏显示");
        var corner = ScreenClipVisual.Layout(left, 192, area, new(-1, -120), null);
        check(new Rectangle(Point.Empty, left.Size).Contains(corner.Hint), "高缩放率时选区尺寸提示留在屏幕内");
        var reads = new List<(Rectangle part, Point at)>();
        int calls = 0;
        bool pixelsMatch = false;
        void Read(Graphics g, Rectangle part, Point at)
        {
            reads.Add((part, at));
            g.FillRectangle(part.Left < 0 ? Brushes.Blue : Brushes.Red, new Rectangle(at, part.Size));
        }
        Task<Clip> Ocr(Bitmap pixels, CancellationToken _)
        {
            calls++;
            pixelsMatch = pixels.Size == area.Size && pixels.GetPixel(0, 0).ToArgb() == Color.Blue.ToArgb() &&
                pixels.GetPixel(85, 82).ToArgb() == Color.Red.ToArgb() && pixels.GetPixel(84, 0).ToArgb() == Color.White.ToArgb();
            return Task.FromResult(ClipLibrary.Draft("会议记录", "图片", "剪贴板"));
        }
        Clip? Extract(Rectangle? r, CancellationToken ct = default) =>
            ScreenClip.ExtractAsync(r, screens, Read, Ocr, ct).GetAwaiter().GetResult();
        check(Extract(null) == null && Extract(new Rectangle(0, -50, 30, 10)) == null && reads.Count == 0 && calls == 0,
            "取消或空白区域不读取像素、不识别");
        bool canceled = false;
        try { Extract(area, new CancellationToken(true)); }
        catch (OperationCanceledException) { canceled = true; }
        check(canceled && reads.Count == 0 && calls == 0, "外部取消不读取屏幕");
        bool Rejected(Rectangle box)
        {
            try { Extract(box); return false; }
            catch (InvalidOperationException) { return true; }
        }
        check(Rejected(ScreenClip.Between(start, start)) && Rejected(new(0, 0, 10001, 11)) &&
            Rejected(new(0, 0, 6000, 4000)) && reads.Count == 0, "点按、过小或过大选区不触发读取");
        var result = Extract(area);
        check(reads.Count == 2 && reads[0] == (new Rectangle(-47, -2, 47, 83), Point.Empty)
            && reads[1] == (new Rectangle(0, 20, 39, 61), new Point(47, 22)) && pixelsMatch,
            "只读取各屏与选区交集，错位屏幕之间的空隙留白");
        check(calls == 1 && result is { Id: "", Source: "图片", Origin: "屏幕选区", Text: "会议记录" },
            "屏幕文字只生成可编辑草稿，不自动保存");
    }
}
