using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;

namespace LenovoLegionToolkit.Lib.Enhancements;

public enum EnhancementMode
{
    Daily,
    Heavy,
    Extreme,
    Restore,
}

public sealed record EnhancementStatus(
    CpuPowerStatus Cpu,
    EcFanStatus? Fan,
    string? Error = null);

/// <summary>
/// 增强调优总入口：CPU 功率墙（SMU）+ 风扇曲线（EC）+ Windows Boost 修正。
/// 全部为运行时改动，重启或还原即恢复原厂。
/// </summary>
public sealed class EnhancementService
{
    private static readonly string DataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LenovoLegionToolkit", "Enhancements");

    private static string StockPath => Path.Combine(DataDir, "stock-cpu.json");

    // Windows 电源方案里的“处理器最大状态”，99% 会关掉 Boost 把频率锁在基频
    private const string ProcessorThrottleMaxGuid = "bc5038f7-23e0-4960-96da-33abaf5935ec";

    public async Task<EnhancementStatus> GetStatusAsync()
    {
        try
        {
            var cpu = await CpuPowerService.GetStatusAsync().ConfigureAwait(false);
            EcFanStatus? fan = null;
            try
            {
                using var ec = new EcFanController();
                fan = ec.ReadStatus();
            }
            catch (Exception ex)
            {
                return new EnhancementStatus(cpu, null, ex.Message);
            }

            return new EnhancementStatus(cpu, fan);
        }
        catch (Exception ex)
        {
            return new EnhancementStatus(
                new CpuPowerStatus(null, null, null, null, null, null, null, null), null, ex.Message);
        }
    }

    public async Task ApplyAsync(EnhancementMode mode)
    {
        if (mode == EnhancementMode.Restore)
        {
            await RestoreAsync().ConfigureAwait(false);
            return;
        }

        await EnsureBoostEnabledAsync().ConfigureAwait(false);
        await CaptureStockIfNeededAsync().ConfigureAwait(false);

        var cpuPreset = mode switch
        {
            EnhancementMode.Heavy => CpuPowerPreset.Heavy,
            EnhancementMode.Extreme => CpuPowerPreset.Extreme,
            _ => CpuPowerPreset.Daily,
        };
        var fanPreset = mode == EnhancementMode.Heavy ? FanCurvePreset.Max : FanCurvePreset.Standard;

        await CpuPowerService.ApplyAsync(cpuPreset).ConfigureAwait(false);

        using var ec = new EcFanController();
        ec.WriteCurve(fanPreset);
    }

    private async Task RestoreAsync()
    {
        using (var ec = new EcFanController())
            ec.WriteCurve(FanCurvePreset.Stock);

        if (!File.Exists(StockPath))
            return;

        var json = await File.ReadAllTextAsync(StockPath).ConfigureAwait(false);
        var stock = JsonSerializer.Deserialize<CpuPowerPreset>(json);
        if (stock is not null)
            await CpuPowerService.ApplyAsync(stock).ConfigureAwait(false);
    }

    private static async Task CaptureStockIfNeededAsync()
    {
        if (File.Exists(StockPath))
            return;

        var status = await CpuPowerService.GetStatusAsync().ConfigureAwait(false);
        if (!status.HasLimits)
            return;

        var stock = new CpuPowerPreset(
            "stock",
            status.StapmLimitMw ?? 35_000,
            status.SlowLimitMw ?? 40_000,
            status.FastLimitMw ?? 40_000,
            status.TdcLimitMa ?? 33_000,
            status.EdcLimitMa ?? 90_000,
            status.TctlTempC ?? 90);

        Directory.CreateDirectory(DataDir);
        await File.WriteAllTextAsync(StockPath,
            JsonSerializer.Serialize(stock)).ConfigureAwait(false);
    }

    /// <summary>把“处理器最大状态”从 99% 修正到 100%，否则 Boost 不生效。</summary>
    public static Task EnsureBoostEnabledAsync()
    {
        return Task.Run(() =>
        {
            try
            {
                var query = RunPowerCfg($"/query SCHEME_CURRENT SUB_PROCESSOR {ProcessorThrottleMaxGuid}");
                if (query.Contains("0x00000064", StringComparison.OrdinalIgnoreCase))
                    return;

                RunPowerCfg($"/setacvalueindex SCHEME_CURRENT SUB_PROCESSOR {ProcessorThrottleMaxGuid} 100");
                RunPowerCfg($"/setdcvalueindex SCHEME_CURRENT SUB_PROCESSOR {ProcessorThrottleMaxGuid} 100");
                RunPowerCfg("/setactive SCHEME_CURRENT");
            }
            catch
            {
                // 电源方案不可写时忽略：不影响功率墙与风扇
            }
        });
    }

    private static string RunPowerCfg(string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = "powercfg.exe",
            Arguments = arguments,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        });

        if (process is null)
            return string.Empty;

        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit(5000);
        return output;
    }
}
