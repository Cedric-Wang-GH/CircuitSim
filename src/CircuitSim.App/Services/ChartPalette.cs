using System.Windows.Media;

namespace CircuitSim.App.Services;

/// <summary>波形与信号列表共用的曲线颜色。</summary>
public static class ChartPalette
{
    public static readonly Brush[] Brushes = Create();

    private static Brush[] Create()
    {
        Color[] colors =
        {
            Color.FromRgb(0x1D, 0x4E, 0xD8),
            Color.FromRgb(0xDC, 0x26, 0x26),
            Color.FromRgb(0x05, 0x96, 0x69),
            Color.FromRgb(0xD9, 0x77, 0x06),
            Color.FromRgb(0x7C, 0x3A, 0xED),
            Color.FromRgb(0x0E, 0x74, 0x90),
            Color.FromRgb(0xBE, 0x18, 0x5D),
            Color.FromRgb(0x65, 0xA3, 0x0D),
        };
        return colors.Select(color =>
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return (Brush)brush;
        }).ToArray();
    }
}
