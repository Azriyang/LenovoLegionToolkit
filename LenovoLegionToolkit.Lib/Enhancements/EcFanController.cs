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

    [DllImport("WinRing0x64.dll", SetLastError = true)]
    private static extern uint InitializeOls();

    [DllImport("WinRing0x64.dll", SetLastError = true)]
    private static extern void DeinitializeOls();

    [DllImport("WinRing0x64.dll", SetLastError = true)]
    private static extern uint GetDllStatus();

    [DllImport("WinRing0x64.dll", SetLastError = true)]
    private static extern byte ReadIoPortByte(uint port);

    [DllImport("WinRing0x64.dll", SetLastError = true)]
    private static extern void WriteIoPortByte(uint port, byte value);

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

        // 驱动文件放进 ProgramData：安装程序会清空应用目录，若驱动放在应用目录，
        // 每次升级都会出现"服务指向的文件已消失"，导致服务卡在"标记为删除"状态。
        var stableDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "LenovoLegionToolkit", "driver");
        var sysSource = Path.Combine(BinDir, "WinRing0x64.sys");
        var sysStable = Path.Combine(stableDir, "WinRing0x64.sys");

        try
        {
            Directory.CreateDirectory(stableDir);
            if (File.Exists(sysSource))
                File.Copy(sysSource, sysStable, true);
        }
        catch
        {
            // 复制失败时退回应用目录，下方初始化会给出明确结果
            sysStable = Path.Combine(AppContext.BaseDirectory, "WinRing0x64.sys");
            try { if (File.Exists(sysSource)) File.Copy(sysSource, sysStable, true); } catch { }
        }

        // 预注册为按需启动，避免升级后服务指向失效
        EnsureDriverService(sysStable);

        if (InitializeOls() != 1 || GetDllStatus() != 0)
        {
            EnsureDriverService(sysStable, forceRecreate: true);
            if (InitializeOls() != 1 || GetDllStatus() != 0)
                throw new InvalidOperationException(
                    "WinRing0 初始化失败。若刚升级过本应用，请重启一次以清理残留的驱动服务；" +
                    "其余情况请确认以管理员身份运行。");
        }

        _initialized = true;
    }

    /// <summary>确保 WinRing0_1_2_0 服务存在且指向稳定路径的驱动文件。</summary>
    private static void EnsureDriverService(string sysPath, bool forceRecreate = false)
    {
        try
        {
            if (forceRecreate)
                RunSc("delete WinRing0_1_2_0");

            if (RunSc("query WinRing0_1_2_0").ExitCode != 0)
                RunSc($"create WinRing0_1_2_0 type= kernel start= demand binPath= \"\\??\\{sysPath}\" DisplayName= WinRing0_1_2_0");
            else
                RunSc($"config WinRing0_1_2_0 start= demand binPath= \"\\??\\{sysPath}\"");

            RunSc("start WinRing0_1_2_0");
        }
        catch
        {
            // 交给 InitializeOls 做最终判断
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
        WriteIoPortByte(EcIndexPort, 0x2E);
        WriteIoPortByte(EcDataPort, 0x11);
        WriteIoPortByte(EcIndexPort, 0x2F);
        WriteIoPortByte(EcDataPort, (byte)((addr >> 8) & 0xFF));

        WriteIoPortByte(EcIndexPort, 0x2E);
        WriteIoPortByte(EcDataPort, 0x10);
        WriteIoPortByte(EcIndexPort, 0x2F);
        WriteIoPortByte(EcDataPort, (byte)(addr & 0xFF));

        WriteIoPortByte(EcIndexPort, 0x2E);
        WriteIoPortByte(EcDataPort, 0x12);
        WriteIoPortByte(EcIndexPort, 0x2F);
        return ReadIoPortByte(EcDataPort);
    }

    private static void WriteEc(ushort addr, byte value)
    {
        WriteIoPortByte(EcIndexPort, 0x2E);
        WriteIoPortByte(EcDataPort, 0x11);
        WriteIoPortByte(EcIndexPort, 0x2F);
        WriteIoPortByte(EcDataPort, (byte)((addr >> 8) & 0xFF));

        WriteIoPortByte(EcIndexPort, 0x2E);
        WriteIoPortByte(EcDataPort, 0x10);
        WriteIoPortByte(EcIndexPort, 0x2F);
        WriteIoPortByte(EcDataPort, (byte)(addr & 0xFF));

        WriteIoPortByte(EcIndexPort, 0x2E);
        WriteIoPortByte(EcDataPort, 0x12);
        WriteIoPortByte(EcIndexPort, 0x2F);
        WriteIoPortByte(EcDataPort, value);
    }

    public void Dispose()
    {
        if (!_initialized)
            return;

        try { DeinitializeOls(); } catch { }
        _initialized = false;
    }
}
