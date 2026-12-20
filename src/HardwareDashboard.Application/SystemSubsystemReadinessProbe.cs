// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace HardwareDashboard.Application;

public sealed record SubsystemProbeSummary(
    bool PdhHealthy,
    string PdhDiagnosticEn,
    string PdhDiagnosticZh,
    bool WmiHealthy,
    bool WmiStorageAccessDenied,
    int PhysicalDiskCount,
    int MemoryModuleCount,
    string WmiDiagnosticEn,
    string WmiDiagnosticZh,
    string MachineManufacturer,
    bool IsLenovoMachine,
    bool LenovoWmiPresent,
    bool LenovoWmiAccessDenied,
    string GpuVendor,
    string GpuAdapterName,
    string GpuDriverVersion,
    bool GpuVendorRuntimeHealthy,
    string GpuDiagnosticEn,
    string GpuDiagnosticZh);

/// <summary>
/// Fast, strictly read-only inspection of Windows PDH counters, WMI CIMV2/Storage namespaces,
/// Lenovo Legion WMI availability, and GPU vendor telemetry DLLs (nvml.dll / nvapi64.dll / WDDM).
/// Never modifies registry keys, services, counters, or hardware state.
/// </summary>
public static class SystemSubsystemReadinessProbe
{
    private const uint ErrorSuccess = 0;

    public static SubsystemProbeSummary Inspect()
    {
        if (!OperatingSystem.IsWindows())
        {
            return new SubsystemProbeSummary(
                false,
                "Windows PDH is available only on Windows.",
                "Windows PDH 性能计数器仅在 Windows 平台可用。",
                false,
                false,
                0,
                0,
                "Windows WMI is available only on Windows.",
                "Windows WMI 服务仅在 Windows 平台可用。",
                "UNKNOWN",
                false,
                false,
                false,
                "Unknown",
                "Unsupported Platform",
                "--",
                false,
                "GPU vendor runtime checks require Windows.",
                "显卡驱动遥测检测需要 Windows 平台。");
        }

        var (pdhHealthy, pdhEn, pdhZh) = ProbePdhCounters();
        var (wmiHealthy, wmiDenied, diskCount, dimmCount, wmiEn, wmiZh) = ProbeWmiSubsystems();
        var (manufacturer, isLenovo, lenovoPresent, lenovoDenied) = ProbeLenovoFirmware();
        var (gpuVendor, gpuName, gpuDriver, gpuHealthy, gpuEn, gpuZh) = ProbeGpuVendorRuntime();

        return new SubsystemProbeSummary(
            pdhHealthy,
            pdhEn,
            pdhZh,
            wmiHealthy,
            wmiDenied,
            diskCount,
            dimmCount,
            wmiEn,
            wmiZh,
            manufacturer,
            isLenovo,
            lenovoPresent,
            lenovoDenied,
            gpuVendor,
            gpuName,
            gpuDriver,
            gpuHealthy,
            gpuEn,
            gpuZh);
    }

    private static (bool Healthy, string En, string Zh) ProbePdhCounters()
    {
        nint query = nint.Zero;
        try
        {
            var openStatus = NativeMethods.PdhOpenQueryW(null, nint.Zero, out query);
            if (openStatus != ErrorSuccess || query == nint.Zero)
            {
                return (
                    false,
                    $"PdhOpenQuery failed (0x{openStatus:X8}).",
                    $"无法打开 PDH 查询句柄 (0x{openStatus:X8})，系统计数器注册表可能损坏。");
            }

            var failed = new List<string>();
            if (NativeMethods.PdhAddEnglishCounterW(
                    query,
                    @"\Processor Information(_Total)\% Processor Utility",
                    nint.Zero,
                    out _) != ErrorSuccess)
            {
                failed.Add("Processor Information");
            }

            if (NativeMethods.PdhAddEnglishCounterW(
                    query,
                    @"\PhysicalDisk(_Total)\% Disk Time",
                    nint.Zero,
                    out _) != ErrorSuccess)
            {
                failed.Add("PhysicalDisk");
            }

            var gpuCounterOk = NativeMethods.PdhAddEnglishCounterW(
                query,
                @"\GPU Engine(*)\Utilization Percentage",
                nint.Zero,
                out _) == ErrorSuccess;

            if (failed.Count > 0)
            {
                var joined = string.Join(", ", failed);
                return (
                    false,
                    $"Corrupted or missing English PDH counters: {joined}. Rebuild with lodctr /R.",
                    $"核心英文性能计数器缺失或损坏（{joined}），可执行一键重建 (lodctr /R) 修复。");
            }

            return gpuCounterOk
                ? (true,
                    "Processor Information, GPU Engine, and PhysicalDisk counters are responsive.",
                    "已就绪 · Processor Information / GPU Engine / PhysicalDisk 英文计数器全部正常。")
                : (true,
                    "Processor and PhysicalDisk counters are healthy; WDDM GPU Engine counter is not exposed by current display driver.",
                    "CPU 与磁盘计数器正常；当前显卡驱动未公开 WDDM GPU Engine 分引擎计数器。");
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or SEHException)
        {
            return (
                false,
                $"PDH subsystem unavailable ({ex.GetType().Name}).",
                $"系统 pdh.dll 性能计数器接口不可用（{ex.GetType().Name}）。");
        }
        finally
        {
            if (query != nint.Zero)
            {
                _ = NativeMethods.PdhCloseQuery(query);
            }
        }
    }

    private static (bool Healthy, bool StorageAccessDenied, int DiskCount, int DimmCount, string En, string Zh) ProbeWmiSubsystems()
    {
        if (!OperatingSystem.IsWindows())
        {
            return (false, false, 0, 0, "Unsupported", "不支持");
        }

        var dimmCount = 0;
        try
        {
            using var memSearcher = new ManagementObjectSearcher(
                @"root\CIMV2",
                "SELECT ConfiguredClockSpeed, Speed FROM Win32_PhysicalMemory");
            using var memResults = memSearcher.Get();
            foreach (ManagementBaseObject item in memResults)
            {
                using (item)
                {
                    dimmCount++;
                }
            }
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
        {
            return (
                false,
                false,
                0,
                0,
                $"WMI root\\CIMV2 query failed ({ex.GetType().Name}: {ex.Message}). Check Winmgmt service.",
                $"WMI 基础服务 (Winmgmt / root\\CIMV2) 查询异常（{ex.GetType().Name}），请检查系统 Windows Management Instrumentation 服务。");
        }

        var diskCount = 0;
        try
        {
            using var diskSearcher = new ManagementObjectSearcher(
                @"root\Microsoft\Windows\Storage",
                "SELECT FriendlyName FROM MSFT_PhysicalDisk");
            using var diskResults = diskSearcher.Get();
            foreach (ManagementBaseObject item in diskResults)
            {
                using (item)
                {
                    diskCount++;
                }
            }

            // Also verify MSFT_StorageReliabilityCounter access permission
            using var relSearcher = new ManagementObjectSearcher(
                @"root\Microsoft\Windows\Storage",
                "SELECT Temperature FROM MSFT_StorageReliabilityCounter");
            using var relResults = relSearcher.Get();
            foreach (ManagementBaseObject item in relResults)
            {
                using (item)
                {
                    break;
                }
            }

            return (
                true,
                false,
                diskCount,
                dimmCount,
                $"Winmgmt active · {diskCount} physical drive(s) and {dimmCount} memory module(s) readable.",
                $"已就绪 · Winmgmt 正常响应，已识别 {diskCount.ToString(CultureInfo.InvariantCulture)} 块物理磁盘与 {dimmCount.ToString(CultureInfo.InvariantCulture)} 条内存模组。");
        }
        catch (ManagementException mex) when (mex.ErrorCode == ManagementStatus.AccessDenied)
        {
            return (
                false,
                true,
                diskCount,
                dimmCount,
                "WMI is running, but MSFT_StorageReliabilityCounter requires the elevated read-only Agent.",
                "Winmgmt 服务正常，但读取物理磁盘 SMART 温度/寿命/TBW 需要启用并授权只读提权 Agent。");
        }
        catch (UnauthorizedAccessException)
        {
            return (
                false,
                true,
                diskCount,
                dimmCount,
                "WMI is running, but storage reliability counters require the elevated read-only Agent.",
                "Winmgmt 服务正常，但读取物理磁盘 SMART 温度/寿命/TBW 需要启用并授权只读提权 Agent。");
        }
        catch (Exception ex) when (ex is ManagementException or COMException)
        {
            return (
                false,
                false,
                diskCount,
                dimmCount,
                $"Storage WMI namespace query failed ({ex.Message}).",
                $"Windows 存储健康 WMI 命名空间 (MSFT_PhysicalDisk) 异常：{ex.Message}");
        }
    }

    private static (string Manufacturer, bool IsLenovo, bool WmiPresent, bool AccessDenied) ProbeLenovoFirmware()
    {
        if (!OperatingSystem.IsWindows())
        {
            return ("UNKNOWN", false, false, false);
        }

        var manufacturer = "UNKNOWN";
        try
        {
            using var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
            var sysMfg = (bios?.GetValue("SystemManufacturer") as string)?.Trim();
            var boardMfg = (bios?.GetValue("BaseBoardManufacturer") as string)?.Trim();
            manufacturer = !string.IsNullOrWhiteSpace(sysMfg)
                ? sysMfg
                : !string.IsNullOrWhiteSpace(boardMfg)
                    ? boardMfg
                    : "UNKNOWN";
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
        }

        var isLenovo = manufacturer.Contains("LENOVO", StringComparison.OrdinalIgnoreCase);
        if (!isLenovo)
        {
            return (manufacturer, false, false, false);
        }

        try
        {
            var scope = new ManagementScope(@"root\WMI");
            scope.Connect();
            using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM LENOVO_FAN_METHOD"));
            using var instances = searcher.Get();
            var any = instances.Cast<ManagementBaseObject>().Any();
            return (manufacturer, true, any, false);
        }
        catch (UnauthorizedAccessException)
        {
            return (manufacturer, true, true, true);
        }
        catch (ManagementException mex) when (mex.ErrorCode == ManagementStatus.AccessDenied)
        {
            return (manufacturer, true, true, true);
        }
        catch
        {
            return (manufacturer, true, false, false);
        }
    }

    private static (string Vendor, string AdapterName, string DriverVersion, bool Healthy, string En, string Zh) ProbeGpuVendorRuntime()
    {
        if (!OperatingSystem.IsWindows())
        {
            return ("Unknown", "Unknown", "--", false, "Unsupported", "不支持");
        }

        var adapters = ReadDisplayClassAdapters();
        var primary = adapters
            .OrderByDescending(static a => a.Vendor is "NVIDIA" or "AMD" ? 2 : a.Vendor == "Intel" ? 1 : 0)
            .FirstOrDefault();

        if (primary is null)
        {
            return (
                "Unknown",
                "Microsoft Basic Display Adapter",
                "--",
                false,
                "No hardware display driver detected; install the official GPU driver.",
                "未检测到显卡厂商驱动（当前可能为 Windows 基础显示适配器），请安装显卡官方驱动。");
        }

        if (primary.Vendor == "NVIDIA")
        {
            var nvmlOk = TryProbeNativeExport("nvml.dll", "nvmlInit_v2");
            var nvapiOk = TryProbeNativeExport(Path.Combine(Environment.SystemDirectory, "nvapi64.dll"), "nvapi_QueryInterface");
            if (nvmlOk && nvapiOk)
            {
                return (
                    "NVIDIA",
                    primary.Name,
                    primary.DriverVersion,
                    true,
                    $"{primary.Name} (Driver {primary.DriverVersion}) · NVML + NvAPI telemetry and fan interfaces ready.",
                    $"已就绪 · {primary.Name}（驱动 {primary.DriverVersion}）· NVML 与 NvAPI 温度/功耗/电压/风扇接口均可用。");
            }

            var missingParts = new List<string>();
            if (!nvmlOk) missingParts.Add("nvml.dll");
            if (!nvapiOk) missingParts.Add("nvapi64.dll");
            var missingText = string.Join(" / ", missingParts);
            return (
                "NVIDIA",
                primary.Name,
                primary.DriverVersion,
                false,
                $"{primary.Name} detected, but {missingText} could not be loaded. Install full NVIDIA Game Ready / Studio driver.",
                $"检测到 {primary.Name}，但系统缺少 {missingText} 接口（精简驱动或基础驱动），请安装完整 NVIDIA 官方显卡驱动。");
        }

        if (primary.Vendor is "AMD" or "Intel")
        {
            var isBasic = primary.Name.Contains("Microsoft Basic", StringComparison.OrdinalIgnoreCase);
            if (isBasic)
            {
                return (
                    primary.Vendor,
                    primary.Name,
                    primary.DriverVersion,
                    false,
                    $"Microsoft Basic Display Driver active for {primary.Vendor} GPU. Install official {primary.Vendor} graphics driver.",
                    $"当前使用的是微软基础显示驱动，无法读取 {primary.Vendor} 显卡温度、功耗与风扇指标，请下载官方显卡驱动。");
            }

            return (
                primary.Vendor,
                primary.Name,
                primary.DriverVersion,
                true,
                $"{primary.Name} (Driver {primary.DriverVersion}) · WDDM & hardware driver registered.",
                $"已就绪 · {primary.Name}（驱动 {primary.DriverVersion}）· 厂商 WDDM 图形驱动已注册。");
        }

        return (
            "Microsoft",
            primary.Name,
            primary.DriverVersion,
            false,
            $"Basic display driver '{primary.Name}' active; GPU temperatures, clocks, power, and fans are unavailable.",
            $"当前仅启用基础显示驱动（{primary.Name}），GPU 温度、频率、功耗与风扇转速均无法获取，请安装显卡厂商官方驱动。");
    }

    private static bool TryProbeNativeExport(string libraryNameOrPath, string exportName)
    {
        if (!NativeLibrary.TryLoad(libraryNameOrPath, out var handle))
        {
            return false;
        }

        try
        {
            return NativeLibrary.TryGetExport(handle, exportName, out _);
        }
        finally
        {
            NativeLibrary.Free(handle);
        }
    }

    private sealed record DisplayClassEntry(string Vendor, string Name, string DriverVersion);

    private static List<DisplayClassEntry> ReadDisplayClassAdapters()
    {
        var list = new List<DisplayClassEntry>();
        if (!OperatingSystem.IsWindows())
        {
            return list;
        }

        try
        {
            using var displayClass = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (displayClass is null)
            {
                return list;
            }

            foreach (var subKeyName in displayClass.GetSubKeyNames())
            {
                if (subKeyName.Length != 4 || !subKeyName.All(char.IsAsciiDigit))
                {
                    continue;
                }

                using var sub = displayClass.OpenSubKey(subKeyName);
                var desc = (sub?.GetValue("DriverDesc") as string)?.Trim();
                if (string.IsNullOrWhiteSpace(desc))
                {
                    continue;
                }

                // Skip known virtual indirect display drivers (e.g. Oray / Parsec / Virtual Monitor)
                if (desc.Contains("Oray", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("Virtual", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("Indirect", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("Remote", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var provider = (sub?.GetValue("ProviderName") as string)?.Trim() ?? string.Empty;
                var version = (sub?.GetValue("DriverVersion") as string)?.Trim() ?? "--";
                var scope = $"{provider} {desc}";
                var vendor = scope.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ? "NVIDIA"
                    : scope.Contains("AMD", StringComparison.OrdinalIgnoreCase) || scope.Contains("Advanced Micro Devices", StringComparison.OrdinalIgnoreCase) || scope.Contains("Radeon", StringComparison.OrdinalIgnoreCase) ? "AMD"
                    : scope.Contains("Intel", StringComparison.OrdinalIgnoreCase) ? "Intel"
                    : "Microsoft";
                list.Add(new DisplayClassEntry(vendor, desc, version));
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
        }

        return list;
    }

    private static class NativeMethods
    {
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        internal static extern uint PdhOpenQueryW(string? dataSource, nint userData, out nint query);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        internal static extern uint PdhAddEnglishCounterW(
            nint query,
            string fullCounterPath,
            nint userData,
            out nint counter);

        [DllImport("pdh.dll")]
        internal static extern uint PdhCloseQuery(nint query);
    }
}
