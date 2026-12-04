using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace LenovoLegionToolkit.Lib.Enhancements;

/// <summary>
/// 通过随包分发的 ryzenadj 直接写 AMD SMU，绕过 EC 的性能档位锁。
/// 注意：ryzenadj v0.19.0 在部分机型上写入后会崩溃（值仍生效），仓库内固定使用 v0.16.0。
/// </summary>
public static partial class CpuPowerService
{
    private static string BinDir => Path.Combine(AppContext.BaseDirectory, "Enhancements");
    private static string ExePath => Path.Combine(BinDir, "ryzenadj.exe");

    public static bool IsAvailable => File.Exists(ExePath);

    [GeneratedRegex(@"\|\s*(?<name>[^|]+?)\s*\|\s*(?<value>[-+]?\d+(?:\.\d+)?)\s*\|")]
    private static partial Regex TableRowRegex();

    public static async Task<CpuPowerStatus> GetStatusAsync()
    {
        var output = await RunAsync("-i").ConfigureAwait(false);

        int? stapm = null, slow = null, fast = null, tdc = null, edc = null, tctl = null;
        double? pkgPower = null, temp = null;

        foreach (var line in output.Split('\n'))
        {
            var match = TableRowRegex().Match(line.TrimEnd('\r'));
            if (!match.Success)
                continue;

            var name = match.Groups["name"].Value.Trim();
            if (!double.TryParse(match.Groups["value"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                continue;

            switch (name)
            {
                case "STAPM LIMIT": stapm = (int)Math.Round(value * 1000); break;
                case "PPT LIMIT SLOW": slow = (int)Math.Round(value * 1000); break;
                case "PPT LIMIT FAST": fast = (int)Math.Round(value * 1000); break;
                case "TDC LIMIT VDD": tdc = (int)Math.Round(value * 1000); break;
                case "EDC LIMIT VDD": edc = (int)Math.Round(value * 1000); break;
                case "THM LIMIT CORE":
                case "Tctl-Temp (C)": tctl = (int)Math.Round(value); break;
                case "PPT VALUE SLOW": pkgPower = value; break;
                case "THM VALUE CORE": temp = value; break;
            }
        }

        return new CpuPowerStatus(stapm, slow, fast, tdc, edc, tctl, pkgPower, temp);
    }

    /// <summary>
    /// 应用预设。默认使用“下限”语义：只抬高、不压低，避免把原厂更高档位降下来。
    /// exact 为 true 时按目标值精确设置（用于在预设之间切换）。
    /// </summary>
    public static async Task<bool> ApplyAsync(CpuPowerPreset preset, bool exact = true)
    {
        if (!IsAvailable)
            throw new FileNotFoundException("找不到 ryzenadj.exe", ExePath);

        if (!exact)
        {
            var current = await GetStatusAsync().ConfigureAwait(false);
            if (current.HasLimits &&
                current.StapmLimitMw >= preset.StapmLimitMw &&
                current.FastLimitMw >= preset.FastLimitMw)
                return false;
        }

        var args = string.Create(CultureInfo.InvariantCulture,
            $"--stapm-limit={preset.StapmLimitMw} --slow-limit={preset.SlowLimitMw} --fast-limit={preset.FastLimitMw} " +
            $"--vrm-current={preset.TdcLimitMa} --vrmmax-current={preset.EdcLimitMa} --tctl-temp={preset.TctlTempC}");

        var output = await RunAsync(args).ConfigureAwait(false);
        // v0.16.0 成功时输出 "Sucessfully set ..."（上游拼写如此）；失败时返回 -1 或无输出
        return output.Contains("Sucessfully set", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<string> RunAsync(string arguments)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ExePath,
            Arguments = arguments,
            WorkingDirectory = BinDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 ryzenadj");
        var sb = new StringBuilder();
        sb.Append(await process.StandardOutput.ReadToEndAsync().ConfigureAwait(false));
        sb.Append(await process.StandardError.ReadToEndAsync().ConfigureAwait(false));
        await process.WaitForExitAsync().ConfigureAwait(false);
        return sb.ToString();
    }
}
