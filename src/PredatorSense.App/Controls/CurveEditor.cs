using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using PredatorSense.Core.Curves;

namespace PredatorSense.App.Controls;

/// <summary>
/// Interactive fan-curve editor. Drag points to move them, double-click empty space to add,
/// right-click a point to delete. Shades the zones where safety floors override the curve.
/// </summary>
public sealed class CurveEditor : FrameworkElement
{
    private const double PadL = 44, PadR = 14, PadT = 14, PadB = 32, HitRadius = 10;
    private const int MinPoints = 2, MaxPoints = 10;

    public static readonly DependencyProperty CurveProperty = DependencyProperty.Register(
        nameof(Curve), typeof(FanCurve), typeof(CurveEditor),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CurrentTempProperty = DependencyProperty.Register(
        nameof(CurrentTemp), typeof(double?), typeof(CurveEditor),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(
        nameof(Accent), typeof(Color), typeof(CurveEditor),
        new FrameworkPropertyMetadata(Color.FromRgb(0, 200, 255), FrameworkPropertyMetadataOptions.AffectsRender));

    public FanCurve? Curve { get => (FanCurve?)GetValue(CurveProperty); set => SetValue(CurveProperty, value); }
    public double? CurrentTemp { get => (double?)GetValue(CurrentTempProperty); set => SetValue(CurrentTempProperty, value); }
    public Color Accent { get => (Color)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

    /// <summary>Raised after any user edit to <see cref="Curve"/>.</summary>
    public event EventHandler? CurveEdited;

    private int _drag = -1;
    private int _hover = -1;

    public CurveEditor()
    {
        Focusable = true;
        Cursor = Cursors.Arrow;
        MinHeight = 200;
    }

    private Rect Plot => new(PadL, PadT, Math.Max(1, ActualWidth - PadL - PadR), Math.Max(1, ActualHeight - PadT - PadB));

    private Point ToScreen(double temp, double duty)
    {
        var p = Plot;
        return new Point(
            p.Left + (temp - FanCurve.MinTemp) / (FanCurve.MaxTemp - FanCurve.MinTemp) * p.Width,
            p.Bottom - duty / 100.0 * p.Height);
    }

    private (int Temp, int Duty) FromScreen(Point pt)
    {
        var p = Plot;
        var t = FanCurve.MinTemp + (pt.X - p.Left) / p.Width * (FanCurve.MaxTemp - FanCurve.MinTemp);
        var d = (p.Bottom - pt.Y) / p.Height * 100;
        return ((int)Math.Round(Math.Clamp(t, FanCurve.MinTemp, FanCurve.MaxTemp)), (int)Math.Round(Math.Clamp(d, 0, 100)));
    }

    private int HitTest(Point pt)
    {
        if (Curve is null) return -1;
        for (int i = 0; i < Curve.Points.Count; i++)
        {
            var s = ToScreen(Curve.Points[i].TempC, Curve.Points[i].Duty);
            if ((s - pt).Length <= HitRadius) return i;
        }
        return -1;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        if (Curve is null) return;
        var pt = e.GetPosition(this);
        var hit = HitTest(pt);
        if (e.ClickCount == 2 && hit < 0)
        {
            if (Curve.Points.Count >= MaxPoints) return;
            var (t, d) = FromScreen(pt);
            if (Curve.Points.Any(p => p.TempC == t)) return;
            Curve.Points.Add(new CurvePoint(t, d));
            Curve.Normalize();
            Edited();
            return;
        }
        if (hit >= 0)
        {
            _drag = hit;
            CaptureMouse();
            e.Handled = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var pt = e.GetPosition(this);
        if (_drag >= 0 && Curve is not null)
        {
            var pts = Curve.Points;
            var (t, d) = FromScreen(pt);
            // Keep points ordered and the curve non-decreasing while dragging.
            int minT = _drag > 0 ? pts[_drag - 1].TempC + 1 : FanCurve.MinTemp;
            int maxT = _drag < pts.Count - 1 ? pts[_drag + 1].TempC - 1 : FanCurve.MaxTemp;
            int minD = _drag > 0 ? pts[_drag - 1].Duty : 0;
            int maxD = _drag < pts.Count - 1 ? pts[_drag + 1].Duty : 100;
            pts[_drag] = new CurvePoint(Math.Clamp(t, minT, Math.Max(minT, maxT)), Math.Clamp(d, minD, Math.Max(minD, maxD)));
            InvalidateVisual();
            return;
        }
        var hover = HitTest(pt);
        if (hover != _hover)
        {
            _hover = hover;
            Cursor = hover >= 0 ? Cursors.Hand : Cursors.Arrow;
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_drag < 0) return;
        _drag = -1;
        ReleaseMouseCapture();
        Curve?.Normalize();
        Edited();
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        if (Curve is null) return;
        var hit = HitTest(e.GetPosition(this));
        if (hit >= 0 && Curve.Points.Count > MinPoints)
        {
            Curve.Points.RemoveAt(hit);
            _hover = -1;
            Edited();
            e.Handled = true;
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        if (_hover >= 0) { _hover = -1; InvalidateVisual(); }
    }

    private void Edited()
    {
        InvalidateVisual();
        CurveEdited?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var plot = Plot;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var accent = new SolidColorBrush(Accent);
        var grid = new Pen(new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), 1);
        var axisText = new SolidColorBrush(Color.FromRgb(140, 146, 160));

        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(22, 24, 30)), null, new Rect(0, 0, ActualWidth, ActualHeight));

        // Safety zones: warm floor (≥60 °C, ≥30 %) and forced full speed (≥90 °C).
        var warm = new SolidColorBrush(Color.FromArgb(28, 255, 170, 0));
        var hot = new SolidColorBrush(Color.FromArgb(40, 255, 60, 60));
        dc.DrawRectangle(warm, null, new Rect(ToScreen(FanCurve.WarmFloorTemp, FanCurve.WarmFloorDuty), ToScreen(FanCurve.ForceFullTemp, 0)));
        dc.DrawRectangle(hot, null, new Rect(ToScreen(FanCurve.ForceFullTemp, 100), ToScreen(FanCurve.MaxTemp, 0)));

        for (int t = FanCurve.MinTemp; t <= FanCurve.MaxTemp; t += 10)
        {
            var x = ToScreen(t, 0).X;
            dc.DrawLine(grid, new Point(x, plot.Top), new Point(x, plot.Bottom));
            DrawText(dc, $"{t}°", axisText, new Point(x, plot.Bottom + 6), dpi, center: true);
        }
        for (int d = 0; d <= 100; d += 20)
        {
            var y = ToScreen(0 + FanCurve.MinTemp, d).Y;
            dc.DrawLine(grid, new Point(plot.Left, y), new Point(plot.Right, y));
            DrawText(dc, $"{d}%", axisText, new Point(plot.Left - 8, y - 8), dpi, rightAlign: true);
        }

        if (Curve is not { Points.Count: > 0 } curve) return;

        // Effective curve (what the fans will actually get, safety floors included).
        var effective = new StreamGeometry();
        using (var g = effective.Open())
        {
            bool first = true;
            for (double t = FanCurve.MinTemp; t <= FanCurve.MaxTemp; t += 0.5)
            {
                var p = ToScreen(t, curve.Evaluate(t));
                if (first) { g.BeginFigure(p, false, false); first = false; }
                else g.LineTo(p, true, false);
            }
        }
        effective.Freeze();
        var fill = new StreamGeometry();
        using (var g = fill.Open())
        {
            g.BeginFigure(ToScreen(FanCurve.MinTemp, 0), true, true);
            for (double t = FanCurve.MinTemp; t <= FanCurve.MaxTemp; t += 0.5)
                g.LineTo(ToScreen(t, curve.Evaluate(t)), false, false);
            g.LineTo(ToScreen(FanCurve.MaxTemp, 0), false, false);
        }
        fill.Freeze();
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(36, Accent.R, Accent.G, Accent.B)), null, fill);
        dc.DrawGeometry(null, new Pen(accent, 2.5) { LineJoin = PenLineJoin.Round }, effective);

        if (CurrentTemp is { } ct && ct > 0)
        {
            var temp = Math.Clamp(ct, FanCurve.MinTemp, FanCurve.MaxTemp);
            var top = ToScreen(temp, 100);
            var bottom = ToScreen(temp, 0);
            dc.DrawLine(new Pen(Brushes.White, 1) { DashStyle = DashStyles.Dash }, top, bottom);
            var at = ToScreen(temp, curve.Evaluate(ct));
            dc.DrawEllipse(Brushes.White, null, at, 4, 4);
            DrawText(dc, $"now {ct:0}°C → {curve.Evaluate(ct)}%", Brushes.White, new Point(top.X + 6, plot.Top + 2), dpi);
        }

        for (int i = 0; i < curve.Points.Count; i++)
        {
            var p = curve.Points[i];
            var s = ToScreen(p.TempC, p.Duty);
            bool active = i == _drag || i == _hover;
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(22, 24, 30)), new Pen(accent, 2.5), s, active ? 8 : 6, active ? 8 : 6);
            if (active)
                DrawText(dc, $"{p.TempC}°C · {p.Duty}%", Brushes.White, new Point(s.X, s.Y - 28), dpi, center: true);
        }
    }

    private static void DrawText(DrawingContext dc, string text, Brush brush, Point at, double dpi, bool center = false, bool rightAlign = false)
    {
        var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 11, brush, dpi);
        var x = center ? at.X - ft.Width / 2 : rightAlign ? at.X - ft.Width : at.X;
        dc.DrawText(ft, new Point(x, at.Y));
    }
}
