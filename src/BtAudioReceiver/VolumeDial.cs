using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace BtAudioReceiver;

/// <summary>
/// The volume control: a 270° glowing gradient ring with a white knob, surrounded by a halo of
/// light bars that pulse with the real output level. Drag around the ring, use the mouse wheel,
/// or the arrow keys. Raises <see cref="ValueChanged"/> only for user input.
/// </summary>
internal sealed class VolumeDial : FrameworkElement
{
    private const double StartAngle = 135; // Bottom-left, in screen degrees (0 = right, 90 = down).
    private const double Sweep = 270;      // Clockwise over the top to bottom-right.
    private const int BarCount = 54;

    private static readonly Color Cyan = Color.FromRgb(0x22, 0xD3, 0xEE);
    private static readonly Color Violet = Color.FromRgb(0x8B, 0x5C, 0xF6);
    private static readonly Color Pink = Color.FromRgb(0xEC, 0x48, 0x99);

    private double _value;
    private double _level;
    private bool _muted;
    private double _phase;

    public VolumeDial()
    {
        Focusable = true;
        Cursor = Cursors.Hand;
        FocusVisualStyle = null;
    }

    /// <summary>Raised with the new value (0-1) when the user changes the volume.</summary>
    public event Action<double>? ValueChanged;

    public double Value
    {
        get => _value;
        set { _value = Math.Clamp(value, 0, 1); InvalidateVisual(); }
    }

    /// <summary>Live audio level 0-1; each set also advances the halo animation.</summary>
    public double Level
    {
        get => _level;
        set { _level = Math.Clamp(value, 0, 1); _phase += 0.12; InvalidateVisual(); }
    }

    public bool Muted
    {
        get => _muted;
        set { _muted = value; InvalidateVisual(); }
    }

    public bool IsDragging { get; private set; }

    // ------------------------------------------------------------------ drawing

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        var ringR = size * 0.34;
        var thickness = size * 0.055;
        var dim = !IsEnabled || _muted;

        // Inner disc.
        var disc = new RadialGradientBrush(Color.FromRgb(0x1E, 0x23, 0x33), Color.FromRgb(0x11, 0x14, 0x1C));
        dc.DrawEllipse(disc, new Pen(new SolidColorBrush(Color.FromRgb(0x26, 0x2B, 0x3A)), 1), c,
            ringR - thickness * 1.2, ringR - thickness * 1.2);

        // Halo: bars that grow with the live level and ripple around the ring.
        var barWidth = size * 0.011;
        for (var i = 0; i < BarCount; i++)
        {
            var t = i / (double)(BarCount - 1);
            var angle = StartAngle + Sweep * t;
            var wave = 0.5 + 0.5 * Math.Sin(i * 0.55 + _phase * 2.2) * Math.Cos(i * 0.21 - _phase * 1.3);
            var length = size * 0.012 + _level * size * 0.095 * (0.3 + 0.7 * wave);
            var r1 = ringR + thickness * 0.9 + size * 0.02;
            var r2 = r1 + length;

            var col = dim ? Color.FromRgb(0x4B, 0x52, 0x63) : ColorAt(t);
            var strength = 0.25 + 0.75 * Math.Min(1, _level * 1.5);
            if (t > _value) strength *= 0.45; // Bars past the current volume are dimmer.
            var pen = new Pen(new SolidColorBrush(Color.FromArgb((byte)(255 * strength), col.R, col.G, col.B)), barWidth)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
            };
            dc.DrawLine(pen, PointAt(c, r1, angle), PointAt(c, r2, angle));
        }

        // Track.
        var track = new Pen(new SolidColorBrush(Color.FromRgb(0x24, 0x29, 0x37)), thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        dc.DrawGeometry(null, track, Arc(c, ringR, StartAngle, Sweep));

        // Value arc: gradient fixed to the whole ring so colours don't slide while dragging.
        if (_value > 0.002)
        {
            Brush brush = dim
                ? new SolidColorBrush(Color.FromRgb(0x5B, 0x63, 0x75))
                : new LinearGradientBrush(
                    new GradientStopCollection { new GradientStop(Cyan, 0), new GradientStop(Violet, 0.55), new GradientStop(Pink, 1) },
                    new Point(c.X - ringR, c.Y), new Point(c.X + ringR, c.Y))
                { MappingMode = BrushMappingMode.Absolute };
            var arcPen = new Pen(brush, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawGeometry(null, arcPen, Arc(c, ringR, StartAngle, Sweep * _value));
        }

        // Knob with a soft glow.
        var knob = PointAt(c, ringR, StartAngle + Sweep * _value);
        var glowColor = dim ? Color.FromRgb(0x9C, 0xA3, 0xAF) : ColorAt(_value);
        var glow = new RadialGradientBrush(Color.FromArgb(150, glowColor.R, glowColor.G, glowColor.B),
            Color.FromArgb(0, glowColor.R, glowColor.G, glowColor.B));
        dc.DrawEllipse(glow, null, knob, thickness * 1.6, thickness * 1.6);
        dc.DrawEllipse(Brushes.White, null, knob, thickness * 0.62, thickness * 0.62);
    }

    private static Geometry Arc(Point c, double r, double start, double sweep)
    {
        var figure = new PathFigure { StartPoint = PointAt(c, r, start), IsClosed = false, IsFilled = false };
        figure.Segments.Add(new ArcSegment(PointAt(c, r, start + sweep), new Size(r, r), 0, sweep > 180,
            SweepDirection.Clockwise, true));
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        return geometry;
    }

    private static Point PointAt(Point c, double r, double degrees)
    {
        var rad = degrees * Math.PI / 180;
        return new Point(c.X + r * Math.Cos(rad), c.Y + r * Math.Sin(rad));
    }

    private static Color ColorAt(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t < 0.55 ? Lerp(Cyan, Violet, t / 0.55) : Lerp(Violet, Pink, (t - 0.55) / 0.45);
    }

    private static Color Lerp(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t),
        (byte)(a.G + (b.G - a.G) * t),
        (byte)(a.B + (b.B - a.B) * t));

    // ------------------------------------------------------------------ input

    // Make the whole square clickable, not just the painted pixels.
    protected override HitTestResult HitTestCore(PointHitTestParameters hitTestParameters) =>
        new PointHitTestResult(this, hitTestParameters.HitPoint);

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!IsEnabled) return;
        Focus();
        CaptureMouse();
        IsDragging = true;
        SetFromPoint(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (IsDragging) SetFromPoint(e.GetPosition(this));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (IsDragging) ReleaseMouseCapture();
        IsDragging = false;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        IsDragging = false;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!IsEnabled) return;
        Nudge(e.Delta > 0 ? 0.02 : -0.02);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!IsEnabled) return;
        switch (e.Key)
        {
            case Key.Up or Key.Right: Nudge(0.02); e.Handled = true; break;
            case Key.Down or Key.Left: Nudge(-0.02); e.Handled = true; break;
            case Key.PageUp: Nudge(0.1); e.Handled = true; break;
            case Key.PageDown: Nudge(-0.1); e.Handled = true; break;
        }
    }

    private void Nudge(double delta)
    {
        Value = _value + delta;
        ValueChanged?.Invoke(_value);
    }

    private void SetFromPoint(Point p)
    {
        var dx = p.X - ActualWidth / 2;
        var dy = p.Y - ActualHeight / 2;
        if (Math.Abs(dx) < 1 && Math.Abs(dy) < 1) return;

        var angle = Math.Atan2(dy, dx) * 180 / Math.PI; // -180..180
        if (angle < 0) angle += 360;
        var rel = angle - StartAngle;
        if (rel < 0) rel += 360;

        // In the gap at the bottom: stick to the nearer end instead of jumping across.
        var v = rel <= Sweep ? rel / Sweep : (_value > 0.5 ? 1 : 0);
        Value = v;
        ValueChanged?.Invoke(_value);
    }
}
