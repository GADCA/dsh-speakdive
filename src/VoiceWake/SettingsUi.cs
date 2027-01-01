using System.Drawing.Drawing2D;
using static VoiceWake.SettingsUi;

namespace VoiceWake;

/// <summary>All settings panels use logical coordinates at 96 DPI. Paint in device pixels.</summary>
internal static class SettingsUi
{
    internal static bool HC => SystemInformation.HighContrast;
    internal static Color Surface => HC ? SystemColors.Window : Color.White;
    internal static Color Ink => HC ? SystemColors.WindowText : Color.FromArgb(36, 37, 41);
    internal static Color Muted => HC ? SystemColors.WindowText : Color.FromArgb(102, 105, 112);
    internal static Color Line => HC ? SystemColors.WindowFrame : Color.FromArgb(230, 231, 234);
    internal static Color Edge => HC ? SystemColors.WindowFrame : Color.FromArgb(221, 223, 227);
    internal static Color Side => HC ? SystemColors.Window : Color.FromArgb(247, 247, 248);
    internal static Color Hover => HC ? SystemColors.Control : Color.FromArgb(240, 240, 242);
    internal static Color Selected => HC ? SystemColors.Highlight : Color.FromArgb(231, 231, 234);
    internal static Color Blue => HC ? SystemColors.Highlight : Color.FromArgb(39, 103, 219);
    internal static Color ErrorColor => HC ? SystemColors.WindowText : Color.FromArgb(183, 49, 42);
    internal const int ContentWidth = 492;
    internal const int RowHeight = 64;
    internal const TextFormatFlags LeftText = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix |
        TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
    internal const TextFormatFlags CenterText = LeftText | TextFormatFlags.HorizontalCenter;

    internal static Label Caption(string text, float size = 9, bool strong = false) => new()
    {
        AutoSize = true, Text = text, UseMnemonic = false, ForeColor = strong ? Ink : Muted,
        Font = new("Microsoft YaHei UI", size, strong ? FontStyle.Bold : FontStyle.Regular)
    };

    internal static void Box(Graphics g, Rectangle rect, int radius, Color fill, Color? stroke = null)
    {
        var d = Math.Min(2 * radius, Math.Min(rect.Width, rect.Height) - 1);
        if (d < 1) return;
        using var path = new GraphicsPath();
        float x = rect.Left + .5f, y = rect.Top + .5f, r = rect.Right - d - .5f, b = rect.Bottom - d - .5f;
        path.AddArc(x, y, d, d, 180, 90);
        path.AddArc(r, y, d, d, 270, 90);
        path.AddArc(r, b, d, d, 0, 90);
        path.AddArc(x, b, d, d, 90, 90);
        path.CloseFigure();
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        using var brush = new SolidBrush(fill);
        g.FillPath(brush, path);
        if (stroke is Color color)
        {
            using var pen = new Pen(color);
            g.DrawPath(pen, path);
        }
        g.Restore(state);
    }

    internal static void Symbol(Graphics g, string glyph, float size, Rectangle area, Color color)
    {
        using var font = new Font("Segoe Fluent Icons", size);
        TextRenderer.DrawText(g, glyph, font, area, color, CenterText);
    }

    internal static SettingSwitch Toggle(bool value) => new() { Size = new Size(38, 24), Checked = value };

    internal static void Row(Panel group, int index, string label, string hint, Control editor, string unit = "")
    {
        int y = RowHeight * index;
        var name = Caption(label, 9.7f);
        name.ForeColor = Ink;
        name.Location = new Point(14, y + 11);
        var description = Caption(hint, 8.7f);
        description.Location = new Point(14, y + 34);
        editor.AccessibleName = unit.Length == 0 ? label : $"{label}（{unit}）";
        editor.AccessibleDescription = hint;
        editor.Location = new Point(ContentWidth - 16 - editor.Width, y + (RowHeight - editor.Height) / 2);
        if (editor is SettingSwitch toggle)
        {
            name.Cursor = Cursors.Hand;
            name.Click += (_, _) => { if (toggle.Enabled) toggle.PerformToggle(); };
        }
        if (index > 0)
            group.Controls.Add(new Panel { Bounds = new(16, y, ContentWidth - 32, 1), BackColor = Line });
        group.Controls.AddRange([name, description, editor]);
    }
}

internal class SettingsGroup : Panel
{
    internal SettingsGroup() { DoubleBuffered = true; BackColor = Surface; }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Box(e.Graphics, ClientRectangle, LogicalToDeviceUnits(12), Surface, Edge);
    }
}

internal class SettingsButton : Button
{
    private readonly bool _primary;
    private bool _hot, _down;

    internal SettingsButton(string text, bool primary)
    {
        Text = text;
        _primary = primary;
        Cursor = Cursors.Hand;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        DoubleBuffered = true;
        UseMnemonic = false;
        BackColor = Surface;
        ForeColor = Ink;
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hot = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _down = _hot = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); _down = true; Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _down = false; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (HC) { base.OnPaint(e); return; }
        e.Graphics.Clear(Parent?.BackColor ?? Surface);
        var fill = !Enabled ? Hover : _primary
            ? _down ? Color.Black : _hot ? Color.FromArgb(62, 63, 67) : Ink
            : _down ? Selected : _hot ? Side : Surface;
        Color? border = Focused && ShowFocusCues ? Blue : _primary ? null : Edge;
        Box(e.Graphics, ClientRectangle, LogicalToDeviceUnits(8), fill, border);
        var color = !Enabled ? Muted : _primary ? Surface : Ink;
        DrawCaption(e.Graphics, color);
    }

    protected virtual void DrawCaption(Graphics g, Color color) =>
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, color, CenterText);
}

internal sealed class SettingSwitch : CheckBox
{
    internal SettingSwitch()
    {
        DoubleBuffered = true;
        Cursor = Cursors.Hand;
    }

    // Route label clicks through OnClick as well, including immediate update preferences.
    internal void PerformToggle() => OnClick(EventArgs.Empty);

    protected override void OnPaint(PaintEventArgs e)
    {
        if (HC) { base.OnPaint(e); return; }
        var g = e.Graphics;
        g.Clear(BackColor);
        int y = LogicalToDeviceUnits(2), d = Height - 2 * y;
        Box(g, new Rectangle(0, y, Width, d), d / 2, Checked ? Blue : Color.FromArgb(174, 177, 184));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int inset = Math.Max(2, (int)Math.Round(d * .125));
        g.FillEllipse(Brushes.White, (Checked ? Width - d : 0) + inset, y + inset, d - inset * 2, d - inset * 2);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle);
    }
}

internal sealed class SettingsTab(string glyph) : RadioButton
{
    private bool _hot;
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hot = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hot = false; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        int D(int value) => LogicalToDeviceUnits(value);
        var g = e.Graphics;
        g.Clear(BackColor);
        if (_hot || Checked || Focused && ShowFocusCues)
            Box(g, ClientRectangle, D(8), Checked ? Selected : Hover, Focused && ShowFocusCues ? Blue : null);
        Color color = Checked && HC ? SystemColors.HighlightText : Ink;
        Symbol(g, glyph, 10.8f, new Rectangle(D(9), 0, D(20), Height), color);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(D(38), 0, Width - D(40), Height), color, LeftText);
    }
}
