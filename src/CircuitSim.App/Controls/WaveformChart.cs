using System.Globalization;
using System.Windows;
using System.Windows.Media;
using CircuitSim.App.Services;

namespace CircuitSim.App.Controls;

public sealed class ChartSeries
{
    public string Name { get; init; } = string.Empty;

    public double[] X { get; init; } = Array.Empty<double>();

    public double[] Y { get; init; } = Array.Empty<double>();

    public Brush Color { get; init; } = Brushes.Black;
}

/// <summary>在 WPF 中直接用 DrawingContext 绘制的多通道波形图。</summary>
public sealed class WaveformChart : FrameworkElement
{
    private List<ChartSeries> _series = new();

    public WaveformChart()
    {
        ClipToBounds = true;
    }

    public void SetSeries(IEnumerable<ChartSeries> series)
    {
        _series = series?.ToList() ?? new List<ChartSeries>();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        if (width < 20 || height < 20)
        {
            return;
        }

        dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
        double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        if (_series.Count == 0)
        {
            var hint = MakeText(
                "在左侧列表中选择要显示的信号（可按住 Ctrl 多选）",
                13,
                Brushes.Gray,
                pixelsPerDip);
            dc.DrawText(hint, new Point(
                Math.Max(0, (width - hint.Width) / 2),
                Math.Max(0, (height - hint.Height) / 2)));
            return;
        }

        double xMin = double.PositiveInfinity;
        double xMax = double.NegativeInfinity;
        double yMin = double.PositiveInfinity;
        double yMax = double.NegativeInfinity;
        bool hasPoint = false;

        foreach (var series in _series)
        {
            int count = Math.Min(series.X.Length, series.Y.Length);
            for (int i = 0; i < count; i++)
            {
                double x = series.X[i];
                double y = series.Y[i];
                if (!double.IsFinite(x) || !double.IsFinite(y))
                {
                    continue;
                }
                hasPoint = true;
                xMin = Math.Min(xMin, x);
                xMax = Math.Max(xMax, x);
                yMin = Math.Min(yMin, y);
                yMax = Math.Max(yMax, y);
            }
        }

        if (!hasPoint)
        {
            return;
        }

        if (xMax - xMin < 1e-15)
        {
            xMax = xMin + 1;
        }

        if (yMax - yMin < 1e-12)
        {
            double padding = Math.Max(1.0, Math.Abs(yMax) * 0.1);
            yMin -= padding;
            yMax += padding;
        }
        else
        {
            double padding = (yMax - yMin) * 0.08;
            yMin -= padding;
            yMax += padding;
        }

        const double left = 68;
        const double right = 18;
        const double top = 14;
        const double bottom = 34;
        double plotWidth = Math.Max(10, width - left - right);
        double plotHeight = Math.Max(10, height - top - bottom);
        var plot = new Rect(left, top, plotWidth, plotHeight);

        var gridPen = new Pen(new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB)), 1);
        gridPen.Freeze();
        var axisPen = new Pen(Brushes.Black, 1);
        axisPen.Freeze();

        for (int i = 0; i <= 5; i++)
        {
            double x = plot.Left + plot.Width * i / 5.0;
            double y = plot.Top + plot.Height * i / 5.0;

            dc.DrawLine(gridPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
            dc.DrawLine(gridPen, new Point(plot.Left, y), new Point(plot.Right, y));

            double xValue = xMin + (xMax - xMin) * i / 5.0;
            var xText = MakeText(EngineeringUnits.Format(xValue, "s"), 11, Brushes.DimGray, pixelsPerDip);
            dc.DrawText(xText, new Point(x - xText.Width / 2, plot.Bottom + 8));

            double yValue = yMax - (yMax - yMin) * i / 5.0;
            var yText = MakeText(EngineeringUnits.Format(yValue, string.Empty), 11, Brushes.DimGray, pixelsPerDip);
            dc.DrawText(yText, new Point(plot.Left - yText.Width - 8, y - yText.Height / 2));
        }
        dc.DrawRectangle(null, axisPen, plot);

        foreach (var series in _series)
        {
            int count = Math.Min(series.X.Length, series.Y.Length);
            if (count == 0)
            {
                continue;
            }

            int step = Math.Max(1, count / 4000);
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                bool started = false;
                for (int i = 0; i < count; i += step)
                {
                    AppendPoint(
                        context, series.X[i], series.Y[i],
                        xMin, xMax, yMin, yMax, plot, ref started);
                }
                int last = count - 1;
                if (last % step != 0)
                {
                    AppendPoint(
                        context, series.X[last], series.Y[last],
                        xMin, xMax, yMin, yMax, plot, ref started);
                }
            }
            geometry.Freeze();

            var pen = new Pen(series.Color, 1.6) { LineJoin = PenLineJoin.Round };
            pen.Freeze();
            dc.DrawGeometry(null, pen, geometry);
        }
    }

    private static void AppendPoint(
        StreamGeometryContext context,
        double x,
        double y,
        double xMin,
        double xMax,
        double yMin,
        double yMax,
        Rect plot,
        ref bool started)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y))
        {
            return;
        }
        var point = new Point(
            plot.Left + (x - xMin) / (xMax - xMin) * plot.Width,
            plot.Bottom - (y - yMin) / (yMax - yMin) * plot.Height);
        if (!started)
        {
            context.BeginFigure(point, false, false);
            started = true;
        }
        else
        {
            context.LineTo(point, true, true);
        }
    }

    private static FormattedText MakeText(string text, double fontSize, Brush brush, double pixelsPerDip)
    {
        return new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Segoe UI"),
            fontSize,
            brush,
            pixelsPerDip);
    }
}
