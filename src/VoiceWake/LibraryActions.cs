using System.Drawing.Drawing2D;
using static VoiceWake.SettingsUi;

namespace VoiceWake;

internal enum ActionStyle { Light, Primary, Plain, Tint }

// A single hit target for both the caption and icon. No inner Win32 border.
internal sealed class LibraryAction : Button
{
    internal string Glyph { get; set; }
    internal ActionStyle Style { get; set; }
    internal bool Compact { get; set; }
    private bool _hover;
    internal LibraryAction(string text, string glyph = "", ActionStyle style = ActionStyle.Light)
    {
        Text = text;
        Style = style;
        Glyph = glyph;
        DoubleBuffered = true;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseMnemonic = false;
        Cursor = Cursors.Hand;
        Font = new("Microsoft YaHei UI", 9.8f);
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        int D(int px) => LogicalToDeviceUnits(px);
        var g = e.Graphics;
        Color under = Parent?.BackColor ?? Surface;
        bool hot = Enabled && _hover;
        Color bg = Style switch
        {
            ActionStyle.Primary when Enabled => HC ? SystemColors.Highlight
                : hot ? Color.FromArgb(29, 85, 205) : Color.FromArgb(44, 103, 226),
            ActionStyle.Plain when !hot => under,
            ActionStyle.Tint when !HC => hot ? Color.FromArgb(220, 233, 255) : Color.FromArgb(237, 244, 255),
            _ => HC || hot ? Hover : Color.FromArgb(243, 245, 249)
        };
        Color ink = !Enabled ? Muted : Style == ActionStyle.Primary ? HC ? SystemColors.HighlightText : Color.White
            : Style == ActionStyle.Tint ? Blue : Style == ActionStyle.Plain && !hot ? Muted : Ink;
        g.Clear(under);
        Box(g, ClientRectangle, D(11), bg, HC || Focused && ShowFocusCues ? Blue : null);
        int width = !Compact && Text.Length > 0 ? TextRenderer.MeasureText(g, Text, Font, Size.Empty,
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width : 0;
        int gap = Glyph == "" ? 0 : D(width == 0 ? 18 : 25);
        int x = Math.Max(D(3), (Width - width - gap) / 2);
        if (gap > 0) Symbol(g, Glyph, 11.5f, new(x, 0, D(18), Height), ink);
        if (width > 0) TextRenderer.DrawText(g, Text, Font,
            new Rectangle(x + gap, 0, Math.Max(0, Width - x - gap - D(3)), Height), ink, LeftText);
    }
}

// Painted marks remain sharp on either side of a DPI change.
internal sealed class LibraryMark(bool bell) : Control
{
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Surface);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.ScaleTransform(Width / 48f, Height / 48f);
        Box(g, new(0,0,48,48), 16, HC ? Side : Color.FromArgb(233, 242, 255));
        using var ink = new Pen(Blue, 2.15f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var sky = new LinearGradientBrush(new Point(12, 11), new Point(34, 36),
            HC ? Blue : Color.FromArgb(109, 176, 255), HC ? Blue : Color.FromArgb(31, 89, 224));
        using var shape = new GraphicsPath();
        if (bell)
        {
            shape.AddBezier(14, 24, 14, 8, 34, 8, 34, 24);
            shape.AddBezier(34, 24, 34, 27, 37, 28, 37, 30);
            shape.AddBezier(37, 30, 37, 33, 11, 33, 11, 30);
            shape.AddBezier(11, 30, 11, 28, 14, 27, 14, 24);
            g.FillPath(sky, shape);
            g.DrawArc(ink, 20, 30, 8, 7, 36, 108);
            g.DrawArc(ink, 9, 10, 16, 20, 187, 44);
            g.DrawArc(ink, 23, 10, 16, 20, 309, 44);
        }
        else
        {
            shape.AddBezier(9, 23, 9, 7, 39, 7, 39, 23);
            shape.AddBezier(39, 23, 39, 32, 31, 36, 21, 35);
            shape.AddLine(21, 35, 13, 38);
            shape.AddLine(13, 38, 14, 32);
            shape.AddBezier(14, 32, 11, 30, 9, 27, 9, 23);
            g.FillPath(sky, shape);
            ink.Color = HC ? Surface : Color.White;
            ink.Width = 2.8f;
            g.DrawLine(ink, 18, 20.5f, 30, 20.5f);
            g.DrawLine(ink, 18, 26, 25, 26);
        }
    }
}
