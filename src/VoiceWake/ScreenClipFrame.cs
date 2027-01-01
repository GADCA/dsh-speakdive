using System.Drawing.Drawing2D;

namespace VoiceWake;

/// <summary>Draw only the changed edges and hint, without allocating a full-screen back buffer per frame.</summary>
internal sealed class ScreenClipFrame : Form
{
    private readonly Rectangle _desktop;
    private ScreenClipVisual _visual;
    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 | 0x20 | 0x80; // WS_EX_NOACTIVATE | TRANSPARENT | TOOLWINDOW
            return cp;
        }
    }

    internal ScreenClipFrame(Rectangle desktop)
    {
        _desktop = desktop;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = TransparencyKey = Color.FromArgb(44, 57, 81);
        Bounds = desktop;
    }

    internal void Display(Rectangle? area, Point cursor, string? message)
    {
        var next = ScreenClipVisual.Layout(_desktop, DeviceDpi, area, cursor, message);
        if (next == _visual) return;
        using var dirty = new Region(Rectangle.Empty);
        _visual.InvalidateEdges(dirty);
        next.InvalidateEdges(dirty);
        _visual = next;
        if (Visible) Invalidate(dirty);
    }

    protected override void OnPaint(PaintEventArgs e) => _visual.Paint(e.Graphics);
}

internal readonly record struct ScreenClipVisual(int Dpi, Rectangle Frame, Rectangle Hint, string? Text, bool Warning)
{
    private int D(int n) => Math.Max(1, (n * Dpi + 48) / 96);
    private static readonly Color Blue = Color.FromArgb(34, 113, 241);
    private static readonly Color Ink = Color.FromArgb(25, 41, 66);

    internal static ScreenClipVisual Layout(Rectangle screen, int dpi, Rectangle? area, Point cursor, string? message)
    {
        int Px(int n) => Math.Max(1, (n * dpi + 48) / 96);
        if (area is not { } frame)
        {
            int width = Math.Min(Px(400), screen.Width);
            var label = new Rectangle((screen.Width - width) / 2, Px(26), width, Px(46));
            return new(dpi, default, label, message ?? "拖动框选文字，松手后在本机识别", message != null);
        }
        frame.Offset(-screen.X, -screen.Y);
        if (!screen.Contains(cursor)) return new(dpi, frame, default, null, false);

        bool oversized = ScreenClip.Problem(frame) != null && frame.Width >= 8 && frame.Height >= 8;
        string labelText = oversized ? "请缩小选区" : $"{frame.Width} × {frame.Height} px";
        int w = Math.Min(screen.Width, Px(144)), h = Math.Min(screen.Height, Px(32)), gap = Px(14);
        int x = cursor.X - screen.X, y = cursor.Y - screen.Y;
        // Prefer the space outside the edge being dragged. Switch sides near a monitor boundary.
        int left = x == frame.Left ? x - w - gap : x + gap;
        int top = y == frame.Top ? y - h - gap : y + gap;
        if (left < 0 || left + w > screen.Width) left = x == frame.Left ? x + gap : x - w - gap;
        if (top < 0 || top + h > screen.Height) top = y == frame.Top ? y + gap : y - h - gap;
        left = Math.Clamp(left, 0, screen.Width - w);
        top = Math.Clamp(top, 0, screen.Height - h);
        return new(dpi, frame, new(left, top, w, h), labelText, oversized);
    }

    internal void InvalidateEdges(Region dirty)
    {
        if (!Frame.IsEmpty)
        {
            int margin = D(8);
            using var ring = new Region(Rectangle.Inflate(Frame, margin, margin));
            if (Frame.Width > 2 * margin && Frame.Height > 2 * margin)
                ring.Exclude(Rectangle.Inflate(Frame, -margin, -margin));
            dirty.Union(ring);
        }
        if (!Hint.IsEmpty) dirty.Union(Rectangle.Inflate(Hint, D(3), D(3)));
    }

    internal void Paint(Graphics g)
    {
        if (Dpi == 0) return;
        var accent = Warning ? Color.FromArgb(183, 68, 40) : Blue;
        if (!Frame.IsEmpty)
        {
            using var outer = new Pen(Color.White, D(4));
            using var edge = new Pen(accent, D(2));
            var bounds = new Rectangle(Frame.Left, Frame.Top, Math.Max(1, Frame.Width - 1), Math.Max(1, Frame.Height - 1));
            g.DrawRectangle(outer, bounds);
            g.DrawRectangle(edge, bounds);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int r = D(4);
            foreach (int x in new[] { bounds.Left, bounds.Right })
                foreach (int y in new[] { bounds.Top, bounds.Bottom })
                {
                    g.FillEllipse(Brushes.White, x - r, y - r, r * 2, r * 2);
                    g.DrawEllipse(edge, x - r, y - r, r * 2, r * 2);
                }
        }
        if (Hint.IsEmpty || Text == null) return;
        using var font = new Font("Microsoft YaHei UI", D(13), FontStyle.Regular, GraphicsUnit.Pixel);
        using var format = new StringFormat
        {
            LineAlignment = StringAlignment.Center, Alignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap
        };
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        RoundBox(g, Hint, D(12), Frame.IsEmpty ? Color.White : Warning ? accent : Ink);
        if (!Frame.IsEmpty)
        {
            g.DrawString(Text, font, Brushes.White, Hint, format);
            return;
        }
        int mid = Hint.Top + Hint.Height / 2;
        int icon = Hint.Left + D(25), rIcon = D(9);
        using var stroke = new Pen(accent, D(2));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        foreach (int dx in new[] { -1, 1 })
            foreach (int dy in new[] { -1, 1 })
                g.DrawLines(stroke, new Point[] {
                    new(icon + dx * D(4), mid + dy * rIcon), new(icon + dx * rIcon, mid + dy * rIcon),
                    new(icon + dx * rIcon, mid + dy * D(4)) });
        g.DrawLine(stroke, icon - D(5), mid, icon + D(5), mid);
        var esc = new Rectangle(Hint.Right - D(128), mid - D(11), D(36), D(22));
        RoundBox(g, esc, D(5), Color.FromArgb(233, 238, 246));
        using var ink = new SolidBrush(Ink);
        g.DrawString("Esc", font, ink, esc, format);
        g.DrawString("或右键取消", font, ink, new Rectangle(esc.Right, Hint.Top, D(78), Hint.Height), format);
        format.Alignment = StringAlignment.Near;
        var textRect = new Rectangle(Hint.Left + D(44), Hint.Y, Math.Max(0, Hint.Width - D(179)), Hint.Height);
        using var label = new SolidBrush(Warning ? accent : Ink);
        g.DrawString(Text, font, label, textRect, format);
    }

    private static void RoundBox(Graphics g, Rectangle box, int radius, Color fill)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int d = radius * 2;
        using var path = new GraphicsPath();
        path.AddArc(box.Left, box.Top, d, d, 180, 90);
        path.AddArc(box.Right - d, box.Top, d, d, 270, 90);
        path.AddArc(box.Right - d, box.Bottom - d, d, d, 0, 90);
        path.AddArc(box.Left, box.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        using var brush = new SolidBrush(fill);
        g.FillPath(brush, path);
    }
}
