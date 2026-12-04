using System;

namespace LenovoLegionToolkit.Lib.Enhancements;

/// <summary>
/// 风扇曲线预设。数组为 8 个温度断点（48/54/58/62/71/76/81/90°C）对应的转速，
/// 单位 RPM，写入 EC 前会除以 100 转成字节。
/// </summary>
public sealed record FanCurvePreset(string Name, int[] Fan1Rpm, int[] Fan2Rpm)
{
    /// <summary>原厂曲线：90°C 封顶 3800 RPM，这是 EC 的策略上限</summary>
    public static readonly FanCurvePreset Stock = new("stock",
        [1900, 2000, 2100, 2400, 2700, 3000, 3500, 3800],
        [1700, 1900, 2200, 2300, 2600, 2900, 3500, 3800]);

    /// <summary>标准：日常用，只在高温段发力，上限 4400</summary>
    public static readonly FanCurvePreset Standard = new("standard",
        [1900, 2000, 2100, 2400, 2700, 3200, 4000, 4400],
        [1700, 1900, 2200, 2300, 2600, 3100, 4000, 4400]);

    /// <summary>最大：全段激进，上限 5000（实测可达 5100 左右）</summary>
    public static readonly FanCurvePreset Max = new("max",
        [2600, 2800, 3000, 3300, 3800, 4300, 4700, 5000],
        [2500, 2700, 2900, 3200, 3700, 4200, 4600, 5000]);

    public static readonly FanCurvePreset[] All = [Stock, Standard, Max];

    public static FanCurvePreset? FromName(string name) =>
        Array.Find(All, p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>风扇表当前状态</summary>
public sealed record EcFanStatus(int[] Fan1Table, int[] Fan2Table, int Fan1Rpm, int Fan2Rpm)
{
    public int MaxRpm => Math.Max(Fan1Rpm, Fan2Rpm);
}
