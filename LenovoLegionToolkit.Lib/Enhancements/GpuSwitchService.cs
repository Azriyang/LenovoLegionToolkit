using System;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Threading.Tasks;

namespace LenovoLegionToolkit.Lib.Enhancements;

public sealed record GpuSwitchStatus(
    bool IsPresent,
    bool IsEnabled,
    string? DeviceName,
    string? InstanceId,
    string? Error = null);

/// <summary>
/// 独显开关：在混合模式下用 PnP 禁用 dGPU，使其进入 D3cold 停止供电（约省 10W）。
/// 前提是内屏由核显驱动；若是"独显直连"，禁用会导致黑屏，因此所有路径都带检查。
/// 禁用状态会持久化到重启之后。
/// </summary>
public sealed class GpuSwitchService
{
    private const string DiscreteVendorPrefix = @"PCI\VEN_10DE";
    private const string IntegratedVendorPrefix = @"PCI\VEN_1002";

    public Task<GpuSwitchStatus> GetStatusAsync() => Task.Run(() =>
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, PNPDeviceID, Status, ConfigManagerErrorCode FROM Win32_PnPEntity " +
                $"WHERE PNPDeviceID LIKE '{DiscreteVendorPrefix.Replace("\\", "\\\\")}%'");

            foreach (ManagementObject obj in searcher.Get())
            {
                var instanceId = obj["PNPDeviceID"]?.ToString();
                var name = obj["Name"]?.ToString();
                var code = ToInt(obj["ConfigManagerErrorCode"]);

                // 22 = 设备已禁用，28 = 缺驱动，0 = 正常
                var enabled = code == 0;
                return new GpuSwitchStatus(true, enabled, name, instanceId);
            }

            return new GpuSwitchStatus(false, false, null, null, "未找到 NVIDIA 独显");
        }
        catch (Exception ex)
        {
            return new GpuSwitchStatus(false, false, null, null, ex.Message);
        }
    });

    public async Task<GpuSwitchStatus> DisableAsync()
    {
        var status = await GetStatusAsync().ConfigureAwait(false);
        if (!status.IsPresent || status.InstanceId is null)
            return status with { Error = "未找到 NVIDIA 独显" };

        if (!status.IsEnabled)
            return status with { Error = "独显已经是禁用状态" };

        if (!await IsInternalPanelOnIgpuAsync().ConfigureAwait(false))
            return status with { Error = "内屏不是由核显驱动（可能是独显直连），禁用会黑屏，已中止" };

        var (ok, output) = RunPnP("/disable-device", status.InstanceId);
        await Task.Delay(3000).ConfigureAwait(false);

        if (!await IsInternalPanelOnIgpuAsync().ConfigureAwait(false))
        {
            RunPnP("/enable-device", status.InstanceId);
            return status with { Error = "禁用后内屏失联，已自动回滚" };
        }

        var after = await GetStatusAsync().ConfigureAwait(false);
        return ok ? after : after with { Error = output };
    }

    public async Task<GpuSwitchStatus> EnableAsync()
    {
        var status = await GetStatusAsync().ConfigureAwait(false);
        if (!status.IsPresent || status.InstanceId is null)
            return status with { Error = "未找到 NVIDIA 独显" };

        if (status.IsEnabled)
            return status;

        var (ok, output) = RunPnP("/enable-device", status.InstanceId);
        await Task.Delay(2000).ConfigureAwait(false);

        var after = await GetStatusAsync().ConfigureAwait(false);
        return ok ? after : after with { Error = output };
    }

    private static Task<bool> IsInternalPanelOnIgpuAsync() => Task.Run(() =>
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, CurrentHorizontalResolution FROM Win32_VideoController " +
                $"WHERE Name LIKE '%Radeon%' OR PNPDeviceID LIKE '{IntegratedVendorPrefix.Replace("\\", "\\\\")}%'");

            foreach (ManagementObject obj in searcher.Get())
            {
                var resolution = ToInt(obj["CurrentHorizontalResolution"]);
                if (resolution > 0)
                    return true;
            }
        }
        catch
        {
            // 查询失败按不安全处理
        }

        return false;
    });

    private static (bool Ok, string Output) RunPnP(string verb, string instanceId)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "pnputil.exe",
                Arguments = $"{verb} \"{instanceId}\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            });

            if (process is null)
                return (false, "无法启动 pnputil");

            var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            process.WaitForExit(15000);
            return (process.ExitCode == 0, output.Trim());
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private static int ToInt(object? value)
    {
        if (value is null)
            return 0;

        return int.TryParse(value.ToString(), out var result) ? result : 0;
    }
}
