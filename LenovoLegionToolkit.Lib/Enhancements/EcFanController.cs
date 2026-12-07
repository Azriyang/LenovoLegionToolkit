using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace LenovoLegionToolkit.Lib.Enhancements;

/// <summary>
/// 直接读写 EC 风扇表（ITE 间接访问，端口 0x4E/0x4F）。
/// 本机 BIOS 的 LENOVO_FAN_METHOD / FanTable WMI 接口是空壳，只能走这条路。
/// </summary>
public sealed class EcFanController : IDisposable
{
    private const byte EcIndexPort = 0x4E;
    private const byte EcDataPort = 0x4F;

    private const ushort Fan1TableAddr = 0xC551;
    private const ushort Fan2TableAddr = 0xC541;
    private const ushort LiveRpm1Addr = 0xC5E0;
    private const ushort LiveRpm2Addr = 0xC5E2;
    private const int TablePoints = 10;

    // 用 inpoutx64 代替 WinRing0：后者已被 Windows 易受攻击驱动黑名单拦截（错误 225）
    [DllImport("inpoutx64.dll", EntryPoint = "IsInpOutDriverOpen", SetLastError = true)]
    private static extern uint IsInpOutDriverOpen();

    [DllImport("inpoutx64.dll", EntryPoint = "DlPortReadPortUchar", SetLastError = true)]
    private static extern byte DlPortReadPortUchar(ushort port);

    [DllImport("inpoutx64.dll", EntryPoint = "DlPortWritePortUchar", SetLastError = true)]
    private static extern void DlPortWritePortUchar(ushort port, byte value);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetDllDirectory(string lpPathName);

    private bool _initialized;

    public static string BinDir => Path.Combine(AppContext.BaseDirectory, "Enhancements");

    /// <summary>
    /// 初始化驱动。WinRing0x64.sys 必须位于宿主 exe 同级目录，否则初始化失败。
    /// </summary>
    public void EnsureInitialized()
    {
        if (_initialized)
            return;

        if (Directory.Exists(BinDir))
            SetDllDirectory(BinDir);

        // inpoutx64.dll 自带提取驱动的逻辑，首次调用会自动装载 inpoutx64 服务。
        // 相比 WinRing0：它不在 Windows 的易受攻击驱动黑名单里（WinRing0 会被错误 225 拒绝）。
        InstallInpOutDriver();

        if (IsInpOutDriverOpen() == 0)
        {
            // 再触发一次完整安装后重试
            RunExe(Path.Combine(BinDir, "InstallDriver.exe"), "/i");
            if (IsInpOutDriverOpen() == 0)
                throw new InvalidOperationException(
                    "无法加载 inpoutx64 驱动。请以管理员身份运行本应用；"
                    + "若驱动被安全软件拦截，请将该驱动加入白名单后重启应用。");
        }

        _initialized = true;
    }

    /// <summary>首次使用时让 inpoutx64.dll 自行安装并启动驱动服务。</summary>
    private static void InstallInpOutDriver()
    {
        try
        {
            // 调用一次即可触发 dll 内部的驱动装载流程
            _ = DlPortReadPortUchar(0x80);
        }
        catch
        {
            // 装载失败交由调用方通过 IsInpOutDriverOpen 判断
        }
    }

    private static void RunExe(string path, string arguments)
    {
        try
        {
            if (!File.Exists(path))
                return;
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = path,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            process?.WaitForExit(15000);
        }
        catch
        {
            // 忽略：由 IsInpOutDriverOpen 判定最终结果
        }
    }

    private static (int ExitCode, string Output) RunSc(string arguments)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "sc.exe",
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            });

            if (process is null)
                return (-1, string.Empty);

            var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            process.WaitForExit(8000);
            return (process.ExitCode, output);
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }

    public EcFanStatus ReadStatus()
    {
        EnsureInitialized();

        var fan1 = new int[TablePoints];
        var fan2 = new int[TablePoints];
        for (var i = 0; i < TablePoints; i++)
        {
            fan1[i] = ReadEc((ushort)(Fan1TableAddr + i)) * 100;
            fan2[i] = ReadEc((ushort)(Fan2TableAddr + i)) * 100;
        }

        return new EcFanStatus(fan1, fan2, ReadRpm(LiveRpm1Addr), ReadRpm(LiveRpm2Addr));
    }

    /// <summary>写入曲线，只写前 8 个点，剩余保持原样。</summary>
    public void WriteCurve(FanCurvePreset preset)
    {
        EnsureInitialized();

        if (preset.Fan1Rpm.Length < 8 || preset.Fan2Rpm.Length < 8)
            throw new ArgumentException("曲线至少需要 8 个点", nameof(preset));

        for (var i = 0; i < 8; i++)
        {
            WriteEc((ushort)(Fan1TableAddr + i), (byte)(preset.Fan1Rpm[i] / 100));
            WriteEc((ushort)(Fan2TableAddr + i), (byte)(preset.Fan2Rpm[i] / 100));
        }
    }

    private static int ReadRpm(ushort addr)
    {
        var low = ReadEc(addr);
        var high = ReadEc((ushort)(addr + 1));
        return low | (high << 8);
    }

    private static byte ReadEc(ushort addr)
    {
        DlPortWritePortUchar(EcIndexPort, 0x2E);
        DlPortWritePortUchar(EcDataPort, 0x11);
        DlPortWritePortUchar(EcIndexPort, 0x2F);
        DlPortWritePortUchar(EcDataPort, (byte)((addr >> 8) & 0xFF));

        DlPortWritePortUchar(EcIndexPort, 0x2E);
        DlPortWritePortUchar(EcDataPort, 0x10);
        DlPortWritePortUchar(EcIndexPort, 0x2F);
        DlPortWritePortUchar(EcDataPort, (byte)(addr & 0xFF));

        DlPortWritePortUchar(EcIndexPort, 0x2E);
        DlPortWritePortUchar(EcDataPort, 0x12);
        DlPortWritePortUchar(EcIndexPort, 0x2F);
        return DlPortReadPortUchar(EcDataPort);
    }

    private static void WriteEc(ushort addr, byte value)
    {
        DlPortWritePortUchar(EcIndexPort, 0x2E);
        DlPortWritePortUchar(EcDataPort, 0x11);
        DlPortWritePortUchar(EcIndexPort, 0x2F);
        DlPortWritePortUchar(EcDataPort, (byte)((addr >> 8) & 0xFF));

        DlPortWritePortUchar(EcIndexPort, 0x2E);
        DlPortWritePortUchar(EcDataPort, 0x10);
        DlPortWritePortUchar(EcIndexPort, 0x2F);
        DlPortWritePortUchar(EcDataPort, (byte)(addr & 0xFF));

        DlPortWritePortUchar(EcIndexPort, 0x2E);
        DlPortWritePortUchar(EcDataPort, 0x12);
        DlPortWritePortUchar(EcIndexPort, 0x2F);
        DlPortWritePortUchar(EcDataPort, value);
    }

    public void Dispose()
    {
        if (!_initialized)
            return;

        // inpoutx64 的驱动服务保持运行即可，无需显式卸载
        _initialized = false;
    }
}
