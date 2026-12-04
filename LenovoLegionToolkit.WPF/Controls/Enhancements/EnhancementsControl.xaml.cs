using System;
using System.Threading.Tasks;
using System.Windows;
using LenovoLegionToolkit.Lib.Enhancements;
using LenovoLegionToolkit.WPF.Windows.Enhancements;

namespace LenovoLegionToolkit.WPF.Controls.Enhancements;

public partial class EnhancementsControl
{
    private readonly EnhancementService _enhancementService = new();
    private readonly GpuSwitchService _gpuSwitchService = new();

    private OverlayWindow? _overlayWindow;

    public EnhancementsControl()
    {
        InitializeComponent();
    }

    private async void Daily_Click(object sender, RoutedEventArgs e) => await ApplyAsync(EnhancementMode.Daily);

    private async void Heavy_Click(object sender, RoutedEventArgs e) => await ApplyAsync(EnhancementMode.Heavy);

    private async void Extreme_Click(object sender, RoutedEventArgs e) => await ApplyAsync(EnhancementMode.Extreme);

    private async void Restore_Click(object sender, RoutedEventArgs e) => await ApplyAsync(EnhancementMode.Restore);

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await UpdateStatusAsync();

    private async Task ApplyAsync(EnhancementMode mode)
    {
        SetButtonsEnabled(false);
        try
        {
            await _enhancementService.ApplyAsync(mode);
            _statusText.Text = mode switch
            {
                EnhancementMode.Daily => "已应用：日常模式（40W / 风扇 4400）",
                EnhancementMode.Heavy => "已应用：重载模式（45W / 风扇 5000）",
                EnhancementMode.Extreme => "已应用：狂飙模式（50W，注意温度）",
                _ => "已还原为原厂设置",
            };
            await UpdateStatusAsync();
        }
        catch (Exception ex)
        {
            _statusText.Text = $"操作失败：{ex.Message}";
        }
        finally
        {
            SetButtonsEnabled(true);
        }
    }

    private async void Gpu_Click(object sender, RoutedEventArgs e)
    {
        SetButtonsEnabled(false);
        try
        {
            var status = await _gpuSwitchService.GetStatusAsync();
            if (!status.IsPresent)
            {
                _statusText.Text = $"独显：{status.Error ?? "未找到设备"}";
                return;
            }

            if (status.IsEnabled)
            {
                var result = await _gpuSwitchService.DisableAsync();
                _statusText.Text = result.Error is null
                    ? "独显已禁用（约省 10W）。注意：外接 HDMI/DP 失效，CUDA/NVENC 不可用。"
                    : $"禁用失败：{result.Error}";
            }
            else
            {
                var result = await _gpuSwitchService.EnableAsync();
                _statusText.Text = result.Error is null
                    ? "独显已恢复启用"
                    : $"启用失败：{result.Error}";
            }

            await UpdateStatusAsync();
        }
        finally
        {
            SetButtonsEnabled(true);
        }
    }

    private void Overlay_Click(object sender, RoutedEventArgs e)
    {
        if (_overlayWindow is { IsLoaded: true })
        {
            _overlayWindow.Activate();
            return;
        }

        _overlayWindow = new OverlayWindow();
        _overlayWindow.Closed += (_, _) => _overlayWindow = null;
        _overlayWindow.Show();
    }

    private async Task UpdateStatusAsync()
    {
        var status = await _enhancementService.GetStatusAsync();

        var cpu = status.Cpu.HasLimits
            ? $"CPU {status.Cpu.StapmLimitMw / 1000.0:0.#}W / {status.Cpu.SlowLimitMw / 1000.0:0.#}W / {status.Cpu.FastLimitMw / 1000.0:0.#}W" +
              $"（STAPM/SLOW/FAST）· TDC {status.Cpu.TdcLimitMa / 1000.0:0.#}A · 温度墙 {status.Cpu.TctlTempC}°C"
            : "CPU：读取失败";

        var live = status.Cpu.PackagePowerW.HasValue
            ? $" · 当前 {status.Cpu.PackagePowerW:0.#}W / {status.Cpu.TemperatureC:0.#}°C"
            : string.Empty;

        var fan = status.Fan is not null
            ? $" · 风扇 {status.Fan.Fan1Rpm}/{status.Fan.Fan2Rpm} RPM"
            : " · 风扇：读取失败（需管理员权限）";

        var gpu = await _gpuSwitchService.GetStatusAsync();
        var gpuText = gpu.IsPresent ? (gpu.IsEnabled ? " · 独显 启用" : " · 独显 已禁用") : " · 独显 未知";

        _statusText.Text = $"{cpu}{live}{fan}{gpuText}" +
            (status.Error is null ? string.Empty : $"  ⚠ {status.Error}");
    }

    private void SetButtonsEnabled(bool enabled)
    {
        _dailyButton.IsEnabled = enabled;
        _heavyButton.IsEnabled = enabled;
        _extremeButton.IsEnabled = enabled;
        _restoreButton.IsEnabled = enabled;
        _refreshButton.IsEnabled = enabled;
        _gpuButton.IsEnabled = enabled;
        _overlayButton.IsEnabled = enabled;
    }
}
