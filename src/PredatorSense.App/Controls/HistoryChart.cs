using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace PredatorSense.App.Controls;

/// <summary>Rolling CPU/GPU temperature chart (last N samples).</summary>
public sealed class HistoryChart : FrameworkElement
{
    private const double PadL = 40, PadR = 12, PadT = 12, PadB = 22;
    private const double MinT = 20, MaxT = 100;

    public static readonly Color CpuColor = Color.FromRgb(0, 200, 255);
    public static readonly Color GpuColor = Color.FromRgb(120, 230, 90);

    private readonly Queue<(double Cpu, double Gpu)> _samples = new();
    public int Capacity { get; set; } = 300;

    public void Add(double cpu, double gpu)
    {
        _samples.Enqueue((cpu, gpu));
        while (_samples.Count > Capacity) _samples.Dequeue();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var plot = new Rect(PadL, PadT, Math.Max(1, ActualWidth - PadL - PadR), Math.Max(1, ActualHeight - PadT - PadB));
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(22, 24, 30)), null, new Rect(0, 0, ActualWidth, ActualHeight));

        var grid = new Pen(new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), 1);
        var label = new SolidColorBrush(Color.FromRgb(140, 146, 160));
        for (double t = MinT; t <= MaxT; t += 20)
        {
            var y = plot.Bottom - (t - MinT) / (MaxT - MinT) * plot.Height;
            dc.DrawLine(grid, new Point(plot.Left, y), new Point(plot.Right, y));
            Text(dc, $"{t:0}°", label, new Point(plot.Left - 32, y - 8), dpi);
        }
        Text(dc, $"last {Capacity / 60} min", label, new Point(plot.Left, plot.Bottom + 4), dpi);
        Text(dc, "● CPU", new SolidColorBrush(CpuColor), new Point(plot.Right - 100, plot.Bottom + 4), dpi);
        Text(dc, "● GPU", new SolidColorBrush(GpuColor), new Point(plot.Right - 50, plot.Bottom + 4), dpi);

        if (_samples.Count < 2) return;
        var arr = _samples.ToArray();
        Line(dc, arr.Select(s => s.Cpu).ToArray(), plot, CpuColor);
        Line(dc, arr.Select(s => s.Gpu).ToArray(), plot, GpuColor);
    }

    private void Line(DrawingContext dc, double[] values, Rect plot, Color color)
    {
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            for (int i = 0; i < values.Length; i++)
            {
                var x = plot.Right - (values.Length - 1 - i) * plot.Width / (Capacity - 1);
                var y = plot.Bottom - (Math.Clamp(values[i], MinT, MaxT) - MinT) / (MaxT - MinT) * plot.Height;
                if (i == 0) g.BeginFigure(new Point(x, y), false, false);
                else g.LineTo(new Point(x, y), true, false);
            }
        }
        geo.Freeze();
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(color), 2) { LineJoin = PenLineJoin.Round }, geo);
    }

    private static void Text(DrawingContext dc, string s, Brush b, Point at, double dpi) =>
        dc.DrawText(new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, b, dpi), at);
}
