using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CircuitSim.App.Services;

namespace CircuitSim.App.Controls;

/// <summary>探针测量窗口。标准窗口标题栏支持拖动；一般仿真显示数值，瞬态仿真显示波形。</summary>
public sealed class ProbeWindow : Window
{
    private ProbeWindow(string title, FrameworkElement content)
    {
        Title = title;
        Owner = Application.Current?.MainWindow;
        Icon = Application.Current?.MainWindow?.Icon;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Background = Brushes.White;
        Content = content;
    }

    public static ProbeWindow CreateValueWindow(string title, string description, string value)
    {
        var panel = new StackPanel { Margin = new Thickness(18), MinWidth = 260 };
        panel.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x1F, 0x29, 0x37)),
        });
        panel.Children.Add(new TextBlock
        {
            Text = description,
            Margin = new Thickness(0, 8, 0, 10),
            Foreground = Brushes.DimGray,
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(new TextBlock
        {
            Text = value,
            FontSize = 26,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x0F, 0x76, 0x6E)),
        });
        panel.Children.Add(new TextBlock
        {
            Text = "拖动标题栏可移动窗口。",
            Margin = new Thickness(0, 12, 0, 0),
            Foreground = Brushes.Gray,
            FontSize = 11,
        });
        return new ProbeWindow(title, panel)
        {
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
        };
    }

    public static ProbeWindow CreateChartWindow(
        string title,
        string description,
        double[] time,
        double[] values,
        string seriesName)
    {
        var root = new Grid { Margin = new Thickness(12) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var header = new StackPanel { Margin = new Thickness(4, 0, 4, 8) };
        header.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
        });
        header.Children.Add(new TextBlock
        {
            Text = description,
            Foreground = Brushes.DimGray,
            TextWrapping = TextWrapping.Wrap,
        });
        root.Children.Add(header);
        var chart = new WaveformChart { Margin = new Thickness(0, 4, 0, 0), MinHeight = 260, MinWidth = 420 };
        chart.SetSeries(new[]
        {
            new ChartSeries
            {
                Name = seriesName,
                X = time,
                Y = values,
                Color = ChartPalette.Brushes[0],
            },
        });
        Grid.SetRow(chart, 1);
        root.Children.Add(chart);
        return new ProbeWindow(title, root)
        {
            Width = 620,
            Height = 420,
            MinWidth = 360,
            MinHeight = 280,
            ResizeMode = ResizeMode.CanResize,
        };
    }
}
