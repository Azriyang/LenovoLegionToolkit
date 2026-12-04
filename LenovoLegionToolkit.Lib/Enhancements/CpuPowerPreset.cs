using System;

namespace LenovoLegionToolkit.Lib.Enhancements;

/// <summary>
/// CPU 功率墙预设。数值单位：功率 mW、电流 mA、温度 °C。
/// 层级必须满足 STAPM &lt; SLOW &lt; FAST，否则 FAST 永远用不上。
/// </summary>
public sealed record CpuPowerPreset(
    string Name,
    int StapmLimitMw,
    int SlowLimitMw,
    int FastLimitMw,
    int TdcLimitMa,
    int EdcLimitMa,
    int TctlTempC)
{
    /// <summary>保守：接近原厂均衡档</summary>
    public static readonly CpuPowerPreset Conservative = new("conservative", 35_000, 42_000, 48_000, 42_000, 110_000, 90);

    /// <summary>日常：默认推荐值，100W PD 供电下的平衡点</summary>
    public static readonly CpuPowerPreset Daily = new("daily", 40_000, 48_000, 55_000, 45_000, 110_000, 92);

    /// <summary>重载：全核持续负载用，接近本机散热极限</summary>
    public static readonly CpuPowerPreset Heavy = new("heavy", 45_000, 55_000, 65_000, 52_000, 130_000, 95);

    /// <summary>激进：需要更强散热，本机不建议</summary>
    public static readonly CpuPowerPreset Aggressive = new("aggressive", 54_000, 62_000, 76_000, 62_000, 150_000, 97);

    /// <summary>狂飙：50W，仅在温度有余量时使用（实测 45W 下 82°C，仍有 ~13°C 余量）</summary>
    public static readonly CpuPowerPreset Extreme = new("extreme", 50_000, 60_000, 70_000, 56_000, 125_000, 95);

    public static readonly CpuPowerPreset[] All = [Conservative, Daily, Heavy, Extreme, Aggressive];

    public static CpuPowerPreset? FromName(string name) =>
        Array.Find(All, p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>CPU 功率墙当前读数（毫瓦 / 毫安 / 摄氏度）</summary>
public sealed record CpuPowerStatus(
    int? StapmLimitMw,
    int? SlowLimitMw,
    int? FastLimitMw,
    int? TdcLimitMa,
    int? EdcLimitMa,
    int? TctlTempC,
    double? PackagePowerW,
    double? TemperatureC)
{
    public bool HasLimits => StapmLimitMw.HasValue && FastLimitMw.HasValue;
}
