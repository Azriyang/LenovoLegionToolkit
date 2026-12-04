using System;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LenovoLegionToolkit.Lib.Enhancements;

namespace LenovoLegionToolkit.WPF.Windows.Enhancements;

public partial class OverlayWindow
{
    private const double Center = 52.0;
    private const double Radius = 43.0;

    private readonly EnhancementService _enhancementService = new();
    private readonly DispatcherTimer _timer;

    private static readonly Brush NormalBrush = new SolidColorBrush(Color.FromRgb(0x7B, 0xD8, 0x8F));
    private static readonly Brush AmberBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xC8, 0x57));
    private static readonly Brush RedBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B));
    private static readonly Brush GreyBrush = new SolidColorBrush(Color.FromRgb(0x9A, 0xA4, 0xB2));

    public OverlayWindow()
    {
        InitializeComponent();

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += (_, _) => _ = RefreshAsync();
        _timer.Start();

        Loaded += (_, _) =>
        {
            PositionToTopRight();
            _ = RefreshAsync();
        };

        Closed += (_, _) => _timer.Stop();

        // 用 Preview 阶段拦截，避免窗口拖动先捕获鼠标导致关闭失效
        _closeButton.PreviewMouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            Close();
        };
    }

    private void PositionToTopRight()
    {
        var workArea = SystemParameters.WorkArea;
        Left = workArea.Right - Width - 24;
        Top = workArea.Top + 24;
    }

    private async System.Threading.Tasks.Task RefreshAsync()
    {
        var telemetry = await CpuTelemetry.GetAsync();
        var status = await _enhancementService.GetStatusAsync();

        _frequencyText.Text = $"{telemetry.FrequencyGhz:0.00} GHz";
        UpdateRing(telemetry.UsagePercent / 100.0, telemetry.UsagePercent);

        if (status.Cpu.TemperatureC is double temp)
        {
            _temperatureText.Text = $"{temp:0}°C";
            _temperatureText.Foreground = temp >= 90 ? RedBrush : temp >= 80 ? AmberBrush : NormalBrush;
        }
        else
        {
            _temperatureText.Text = "--";
            _temperatureText.Foreground = GreyBrush;
        }

        if (status.Fan is not null)
        {
            _fanText.Text = $"{status.Fan.MaxRpm} RPM";
            _fanText.Foreground = status.Fan.MaxRpm >= 4500 ? AmberBrush : GreyBrush;
        }
        else
        {
            _fanText.Text = "--";
            _fanText.Foreground = GreyBrush;
        }
    }

    private void UpdateRing(double fraction, int usagePercent)
    {
        fraction = Math.Clamp(fraction, 0.0, 1.0);

        if (usagePercent >= 85)
            _loadRing.Stroke = RedBrush;
        else if (usagePercent >= 55)
            _loadRing.Stroke = AmberBrush;
        else
            _loadRing.Stroke = NormalBrush;

        if (fraction <= 0.002)
        {
            _loadRing.Data = null;
            return;
        }

        if (fraction >= 0.998)
        {
            _loadRing.Data = new EllipseGeometry(new Point(Center, Center), Radius, Radius);
            return;
        }

        var startAngle = -90.0;
        var endAngle = -90.0 + 360.0 * fraction;
        var startRad = startAngle * Math.PI / 180.0;
        var endRad = endAngle * Math.PI / 180.0;

        var start = new Point(Center + Radius * Math.Cos(startRad), Center + Radius * Math.Sin(startRad));
        var end = new Point(Center + Radius * Math.Cos(endRad), Center + Radius * Math.Sin(endRad));

        var figure = new PathFigure { StartPoint = start, IsClosed = false, IsFilled = false };
        figure.Segments.Add(new ArcSegment
        {
            Point = end,
            Size = new Size(Radius, Radius),
            IsLargeArc = fraction > 0.5,
            SweepDirection = SweepDirection.Clockwise,
        });

        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        _loadRing.Data = geometry;
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        try { DragMove(); }
        catch (InvalidOperationException) { }
    }


}
