# Enhancements 模块（本仓库新增）

> 本项目在原版 LLT 基础上增加了「增强调优」能力，用于解决**便携电源（100W PD）或电池供电时 CPU 性能被固件锁死**的问题。
> 原版 LLT 的所有功能保持不变。

## 解决什么问题

联想把性能档位锁在 EC/固件层。当 EC 判定电源是"小电源"时，会同时做三件事：

| 项目 | 插 300W 原厂 | 插 100W PD |
| --- | --- | --- |
| 狂暴模式 | 可用 | 灰掉，不可用 |
| STAPM 持续功率 | 45W+ | 35W |
| PPT FAST | 80W 级 | 40W |
| TDC 持续电流 | 60A 级 | 33A（约 36W，隐形瓶颈） |
| 风扇上限 | 4400 RPM | 3800 RPM |

官方 WMI 接口改不了这些值（`SetPowerMode` 会被 EC 拒绝），风扇相关的 WMI 接口在本机 BIOS 上更是空壳
（`IsSupportFanCooling = 0`、`Fan_Get_Table` 返回空数组）。

本模块绕开这些限制：

1. **CPU 功率墙** —— 通过随包分发的 `ryzenadj` 直接写 AMD SMU 的 STAPM / PPT / TDC / EDC / Tctl，
   不经过 EC 的档位判断，所以"狂暴模式"灰着也能改。
2. **风扇曲线** —— 直接读写 EC 风扇表（ITE 间接访问，端口 `0x4E/0x4F`，表起始 `0xC551`/`0xC541`）。
3. **Boost 修正** —— 检测并修正 Windows 电源方案里"处理器最大状态 99%"这个会关掉 Turbo 的设置。

## 模块结构

```
LenovoLegionToolkit.Lib/Enhancements/
├─ CpuPowerPreset.cs      预设定义 + 状态记录
├─ CpuPowerService.cs     ryzenadj 调用与 SMU 读数解析
├─ FanCurvePreset.cs      风扇曲线预设 + 状态记录
├─ EcFanController.cs     EC 风扇表读写（WinRing0 I/O）
├─ EnhancementService.cs  总入口：应用/还原/状态
└─ Binaries/              ryzenadj.exe、WinRing0 等随包二进制（见下方许可）
```

`EnhancementService` 是唯一对外入口：

```csharp
var service = new EnhancementService();

await service.ApplyAsync(EnhancementMode.Daily);   // 40W + 风扇 4400
await service.ApplyAsync(EnhancementMode.Heavy);   // 45W + 风扇 5000
await service.ApplyAsync(EnhancementMode.Restore); // 还原原厂

var status = await service.GetStatusAsync();       // 读功率墙、实时功耗、风扇表、转速
```

## 预设

**CPU**（必须 STAPM < SLOW < FAST，否则 FAST 永远用不上）

| 预设 | STAPM | SLOW | FAST | TDC | EDC | Tctl |
| --- | --- | --- | --- | --- | --- | --- |
| conservative | 35W | 42W | 48W | 42A | 110A | 90°C |
| **daily** | **40W** | **48W** | **55W** | **45A** | **110A** | **92°C** |
| **heavy** | **45W** | **55W** | **65W** | **52A** | **130A** | **95°C** |
| aggressive | 54W | 62W | 76W | 62A | 150A | 97°C |

**风扇**（8 个温度断点：48/54/58/62/71/76/81/90°C）

| 预设 | FAN1 转速 | 说明 |
| --- | --- | --- |
| stock | 1900 … 3500 **3800** | 原厂曲线 |
| standard | 1900 … 4000 **4400** | 日常 |
| max | 2600 … 4700 **5000** | 全段激进，实测可达约 5100 RPM |

## 实测（Legion R9000P 2021H / 82JQ / BIOS GKCN65WW）

| 场景 | 原厂 PD 供电 | 增强后 |
| --- | --- | --- |
| 16 线程满载功耗 | 35–40W | 40W（daily）/ 55W 峰值（heavy） |
| 峰值转速 | 3800 RPM | 4436（standard）/ 5109（max） |
| 满载温度 | 89–92°C | 82–89°C（standard） |

## 安全与回滚

- **全部是运行时改动**：功率墙写在 SMU 寄存器、风扇表写在 EC RAM，重启即恢复原厂。
- 首次应用前会把当前 CPU 限制记录到 `%LOCALAPPDATA%\LenovoLegionToolkit\Enhancements\stock-cpu.json`，
  `Restore` 会用这份记录还原。
- `EcFanController` 只在官方 WMI 接口不可用时使用；如果机型支持原生风扇曲线，应优先走原生接口。
- **仅验证过 82JQ（R9000P 2021H，BIOS GKCN65WW）**。其他机型 EC 寄存器地址不同，务必先只读验证：
  整段读出全 `0xFF`/`0x00` 说明映射对不上，此时绝不能写入。

## 二进制与许可

| 组件 | 来源 | 许可 |
| --- | --- | --- |
| `ryzenadj.exe` v0.16.0 等 | [FlyGoat/RyzenAdj](https://github.com/FlyGoat/RyzenAdj) | LGPL-3.0 |
| `WinRing0x64.sys/.dll` | Noriyuki MIYATA (OpenLibSys) | 随 RyzenAdj 分发 |
| EC 风扇寄存器映射 | 参考 [Z4ndyz/LegionGen5-6FanControl](https://github.com/Z4ndyz/LegionGen5-6FanControl_WinRing_Smokeless_I-OPortsMethod) 与 [rango886/LegionFanEmbeddedController](https://github.com/rango886/LegionFanEmbeddedController) | — |

> `ryzenadj` 固定在 **v0.16.0**：v0.19.0 在本机每次写参数都会以 `0xC0000005` 崩溃（值虽写入，但会刷 WER 记录）。

## 待办（后续阶段）

- [x] WPF 设置页接入：新增「增强调优」面板（预设按钮 + 实时读数）
- [x] 桌面悬浮窗（圆环：负载 / 频率 / 温度 / 转速）
- [x] 独显开关（混合模式下 PnP 禁用 dGPU，省约 10W）
- [ ] 自动模式：AC/电池切换时自动套用不同预设

## 构建

```powershell
dotnet build LenovoLegionToolkit.sln -c Release
```

依赖 .NET 8 SDK + Windows Desktop 运行时。`Enhancements/Binaries` 下的文件会自动复制到输出目录的 `Enhancements/`。
