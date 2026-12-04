using System;
using System.Management;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace LenovoLegionToolkit.Lib.Enhancements;

public sealed record CpuTelemetrySnapshot(int UsagePercent, int FrequencyMhz, int BaseFrequencyMhz)
{
    public double FrequencyGhz => FrequencyMhz / 1000.0;
}

/// <summary>
/// CPU 负载与频率遥测。频率 = 性能百分比 × 标称频率，标称频率取自 SMBIOS 注册表项。
/// </summary>
public static class CpuTelemetry
{
    private static int? _baseMhz;

    private static int BaseFrequencyMhz => _baseMhz ??= ReadBaseFrequency();

    private static int ReadBaseFrequency()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            if (key?.GetValue("~MHz") is int mhz && mhz > 0)
                return mhz;
        }
        catch
        {
            // 忽略：退回默认值
        }

        return 3200;
    }

    public static Task<CpuTelemetrySnapshot> GetAsync() => Task.Run(() =>
    {
        var usage = 0;
        var performance = 100;

        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\CIMV2",
                "SELECT Name, PercentProcessorTime, PercentProcessorPerformance " +
                "FROM Win32_PerfFormattedData_Counters_ProcessorInformation WHERE Name = '_Total'");

            foreach (ManagementObject obj in searcher.Get())
            {
                usage = ToInt(obj["PercentProcessorTime"]);
                performance = ToInt(obj["PercentProcessorPerformance"]);
                break;
            }
        }
        catch
        {
            // 查询失败时保持默认值，避免悬浮窗崩溃
        }

        var baseMhz = BaseFrequencyMhz;
        var mhz = (int)Math.Round(performance / 100.0 * baseMhz);
        return new CpuTelemetrySnapshot(usage, mhz, baseMhz);
    });

    private static int ToInt(object? value)
    {
        if (value is null)
            return 0;

        return int.TryParse(value.ToString(), out var result) ? result : 0;
    }
}
