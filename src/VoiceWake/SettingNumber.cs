using System.Drawing.Drawing2D;
using System.Globalization;
using static VoiceWake.SettingsUi;

namespace VoiceWake;

/// <summary>One tab stop for keyboard entry, with explicit decrement/increment buttons for pointer users.</summary>
internal sealed class SettingNumber : UserControl
{
    private readonly StepButton _minus = new(false), _plus = new(true);
    private readonly TextBox _input = new()
    {
        BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", 10f),
        AccessibleRole = AccessibleRole.SpinButton, TabIndex = 0
    };
    private readonly decimal _min, _max, _step;
    private readonly int _digits;
    private readonly string _unit;
    private decimal _value, _committed;
    private bool _formatting;
    private bool _conflict;
    internal bool InvalidInput { get; private set; }
    internal string RangeMessage => $"{AccessibleName?.Split('（')[0]}应在 {_min} 到 {_max}{_unit}之间";

    internal bool Conflict
    {
        get => _conflict;
        set { if (_conflict != value) { _conflict = value; Invalidate(); } }
    }

    internal void SelectValue() { _input.Focus(); _input.SelectAll(); }

    internal event EventHandler? ValueChanged;
    internal decimal Value
    {
        get => _value;
        set => SetValue(value, true);
    }

    internal SettingNumber(decimal value, decimal min, decimal max, decimal step, int digits, string unit)
    {
        // Preserve existing preferences even when imported from outside the editor's usual range.
        _min = Math.Min(min, value);
        _max = Math.Max(max, value);
        _step = step;
        _digits = digits;
        _unit = unit;
        DoubleBuffered = true;
        ResizeRedraw = true;
        Size = new Size(140, 32);
        TabStop = false;
        _input.TextAlign = unit.Length == 0 ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        ApplyColors();
        Controls.AddRange([_input, _minus, _plus]);
        _minus.Click += (_, _) => Step(-_step);
        _plus.Click += (_, _) => Step(_step);
        _input.PreviewKeyDown += (_, e) =>
        {
            if (e.KeyCode is Keys.Up or Keys.Down) e.IsInputKey = true;
        };
        _input.KeyDown += (_, e) =>
        {
            if (e.KeyCode is not (Keys.Up or Keys.Down)) return;
            e.SuppressKeyPress = true;
            Step(e.KeyCode == Keys.Up ? _step : -_step);
        };
        _input.TextChanged += (_, _) =>
        {
            if (_formatting) return;
            // Reading Value during a dirty-state check must never reformat a partial entry such as "0.".
            const NumberStyles style = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
            bool valid = decimal.TryParse(_input.Text.Trim(), style, CultureInfo.CurrentCulture, out var n);
            if (!valid || n < _min || n > _max)
            {
                if (!InvalidInput)
                {
                    InvalidInput = true;
                    Invalidate();
                    ValueChanged?.Invoke(this, EventArgs.Empty);
                }
                return;
            }
            SetValue(decimal.Round(n, _digits, MidpointRounding.AwayFromZero), false);
        };
        _input.GotFocus += (_, _) => Invalidate();
        _input.LostFocus += (_, _) => { if (!InvalidInput) SetValue(_value, true); };
        Value = value;
    }

    internal void CancelInvalidInput()
    {
        if (InvalidInput) Value = _committed;
    }

    private void Step(decimal delta)
    {
        Value += delta;
        SelectValue();
    }

    private void SetValue(decimal value, bool format)
    {
        decimal previous = _value;
        bool wasInvalid = InvalidInput;
        InvalidInput = false;
        _value = Math.Clamp(value, _min, _max);
        if (format)
        {
            _committed = _value;
            _formatting = true;
            try { _input.Text = _value.ToString($"F{_digits}", CultureInfo.CurrentCulture); }
            finally { _formatting = false; }
        }
        _minus.Enabled = _value > _min;
        _plus.Enabled = _value < _max;
        PerformLayout();
        Invalidate();
        if (wasInvalid || previous != _value) ValueChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        SelectValue();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _input.AccessibleName = AccessibleName;
        _input.AccessibleDescription = $"{AccessibleDescription} 使用上下方向键调整。";
        _minus.AccessibleName = "减小" + AccessibleName;
        _plus.AccessibleName = "增大" + AccessibleName;
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_plus?.Parent == null) return;
        int pad = LogicalToDeviceUnits(3), side = Math.Max(1, Height - 2 * pad);
        _minus.SetBounds(pad, pad, side, side);
        _plus.SetBounds(Width - pad - side, pad, side, side);
        int left = _minus.Right + pad, right = Width - left;
        if (_unit.Length != 0)
        {
            int Measure(string text, Font font) => TextRenderer.MeasureText(text, font, Size.Empty,
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
            int suffix = Measure(_unit, Font) + pad;
            int digits = Measure(_input.Text, _input.Font) + pad;
            right = Math.Min(right - suffix, (Width + digits - suffix) / 2);
        }
        _input.SetBounds(left, (Height - _input.Height) / 2, Math.Max(1, right - left), _input.Height);
    }

    private void ApplyColors()
    {
        BackColor = _input.BackColor = Surface;
        ForeColor = _input.ForeColor = Ink;
    }

    protected override void OnSystemColorsChanged(EventArgs e)
    {
        base.OnSystemColorsChanged(e);
        ApplyColors();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        Box(g, ClientRectangle, LogicalToDeviceUnits(8), Surface, Conflict || InvalidInput ? ErrorColor : _input.Focused ? Blue : Edge);
        if (_unit.Length != 0)
        {
            int x = _input.Right + LogicalToDeviceUnits(3);
            TextRenderer.DrawText(g, _unit, Font, new Rectangle(x, 0, _plus.Left - x, Height),
                Enabled ? Muted : SystemColors.GrayText, LeftText);
        }
    }

    private sealed class StepButton : Button
    {
        private readonly bool _increment;
        internal StepButton(bool increment)
        {
            _increment = increment;
            Cursor = Cursors.Hand;
            TabStop = false;
            DoubleBuffered = true;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var color = Enabled ? Ink : SystemColors.GrayText;
            if (Enabled && ClientRectangle.Contains(PointToClient(MousePosition)))
            {
                Box(g, ClientRectangle, LogicalToDeviceUnits(5), Capture || HC ? Selected : Hover);
                if (HC) color = SystemColors.HighlightText;
            }
            using var p = new Pen(color, 1.35f * DeviceDpi / 96f)
                { StartCap = LineCap.Round, EndCap = LineCap.Round };
            float c = Width / 2f, r = Width * .19f;
            g.DrawLine(p, c - r, c, c + r, c);
            if (_increment) g.DrawLine(p, c, c - r, c, c + r);
        }
    }
}
