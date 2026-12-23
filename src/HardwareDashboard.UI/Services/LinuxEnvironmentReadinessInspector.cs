// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using HardwareDashboard.Application.Linux;
using HardwareDashboard.Contracts;
using Microsoft.Data.Sqlite;

namespace HardwareDashboard.UI.Services;

/// <summary>
/// Native Linux environment and driver readiness inspection replacing Windows-specific
/// PawnIO / PresentMon / WMI checks with real kernel, hwmon, DRM/NVML, storage,
/// desktop session, and Polkit PWM readiness diagnostics.
/// </summary>
internal static class LinuxEnvironmentReadinessInspector
{
    public static EnvironmentReadinessReport Inspect(
        EnvironmentRuntimeContext context,
        string baseDirectory,
        string sysRoot = "/sys",
        string procRoot = "/proc")
    {
        var entries = new EnvironmentCheckEntry[]
        {
            InspectOsAndRuntime(context.HistoryDatabasePath),
            InspectHwmonAndRapl(sysRoot),
            InspectGpuTelemetry(sysRoot),
            InspectStorageAndSmart(sysRoot, procRoot),
            InspectDesktopSessionAndTray(),
            InspectPwmFanControl(baseDirectory, sysRoot),
        };

        return EnvironmentReadinessService.BuildReport(DateTimeOffset.Now, entries);
    }

    private static EnvironmentCheckEntry InspectOsAndRuntime(string historyDbPath)
    {
        var osDesc = LinuxSystemInventoryReader.ReadOperatingSystemDescription() ?? RuntimeInformation.OSDescription;
        var arch = RuntimeInformation.OSArchitecture;
        var clrVer = Environment.Version;
        var sqliteOk = false;
        try
        {
            using var conn = new SqliteConnection("Data Source=:memory:");
            conn.Open();
            sqliteOk = true;
        }
        catch
        {
            sqliteOk = false;
        }

        var health = sqliteOk ? EnvironmentItemHealth.Ready : EnvironmentItemHealth.ActionRequired;
        return new EnvironmentCheckEntry(
            "linux-os-runtime",
            EnvironmentCheckCategory.Companion,
            health,
            "Linux 内核、.NET 运行时与 SQLite",
            "Linux Kernel, .NET Runtime & SQLite",
            sqliteOk
                ? $"已就绪 · {osDesc} ({arch}) · .NET {clrVer} · 历史库 {Path.GetFileName(historyDbPath)}"
                : $"SQLite 原生库初始化失败 · {osDesc} ({arch})",
            sqliteOk
                ? $"Ready · {osDesc} ({arch}) · .NET {clrVer} · history DB {Path.GetFileName(historyDbPath)}"
                : $"SQLite native library failed · {osDesc} ({arch})",
            "应用主界面、数据采集引擎与 30 天历史记录持久化",
            "Dashboard UI, telemetry engine, and 30-day history persistence",
            EnvironmentActionKind.None);
    }

    private static EnvironmentCheckEntry InspectHwmonAndRapl(string sysRoot)
    {
        var hwmonDirs = LinuxTelemetryFiles.EnumerateDirectoriesSafe(Path.Combine(sysRoot, "class", "hwmon"));
        var drivers = hwmonDirs
            .Select(d => LinuxTelemetryFiles.ReadTrimmed(Path.Combine(d, "name")))
            .Where(static n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var hasCpuSensor = drivers.Any(d => d is "coretemp" or "k10temp" or "zenpower" or "cpu_thermal" or "soc_thermal");
        var raplReadable = LinuxTelemetryFiles.EnumerateDirectoriesSafe(Path.Combine(sysRoot, "class", "powercap"))
            .Any(d => LinuxTelemetryFiles.ReadUInt64(Path.Combine(d, "energy_uj")).HasValue);

        var health = hasCpuSensor ? EnvironmentItemHealth.Ready : EnvironmentItemHealth.OptionalInactive;
        var driverSummary = drivers.Length > 0 ? string.Join(", ", drivers.Take(8)) : "none";
        return new EnvironmentCheckEntry(
            "linux-hwmon-rapl",
            EnvironmentCheckCategory.Drivers,
            health,
            "CPU 与主板 hwmon / RAPL 传感器",
            "CPU & Motherboard hwmon / RAPL Sensors",
            hasCpuSensor
                ? $"已就绪 · 模块: {driverSummary} · RAPL 功耗: {(raplReadable ? "可读" : "受限(0400)")}"
                : $"未发现专用 CPU hwmon 模块（已检测到: {driverSummary}）· 可执行 sudo modprobe coretemp / k10temp / nct6775",
            hasCpuSensor
                ? $"Ready · drivers: {driverSummary} · RAPL power: {(raplReadable ? "readable" : "restricted (0400)")}"
                : $"No dedicated CPU hwmon driver found (seen: {driverSummary}) · run sudo modprobe coretemp / k10temp / nct6775",
            "CPU 封装温度、主板温度、风扇转速与封装功耗 (W)",
            "CPU package temperature, motherboard thermals, fan RPM, and package power (W)",
            EnvironmentActionKind.None);
    }

    private static EnvironmentCheckEntry InspectGpuTelemetry(string sysRoot)
    {
        var drmCards = LinuxTelemetryFiles.EnumerateDirectoriesSafe(Path.Combine(sysRoot, "class", "drm"))
            .Where(static d => Path.GetFileName(d).StartsWith("card", StringComparison.Ordinal) &&
                               Path.GetFileName(d).Length > 4 &&
                               char.IsDigit(Path.GetFileName(d)[4]))
            .ToArray();
        var hasNvml = OperatingSystem.IsLinux() &&
            (NativeLibrary.TryLoad("libnvidia-ml.so.1", out var h1) && FreeHandle(h1) ||
             NativeLibrary.TryLoad("libnvidia-ml.so", out var h2) && FreeHandle(h2));

        var ready = drmCards.Length > 0 || hasNvml;
        return new EnvironmentCheckEntry(
            "linux-gpu-telemetry",
            EnvironmentCheckCategory.Drivers,
            ready ? EnvironmentItemHealth.Ready : EnvironmentItemHealth.OptionalInactive,
            "GPU 显卡驱动遥测（NVIDIA / AMD / Intel）",
            "GPU Driver Telemetry (NVIDIA / AMD / Intel)",
            ready
                ? $"已就绪 · DRM 适配器 {drmCards.Length} 个 · NVML (libnvidia-ml.so.1): {(hasNvml ? "已连接" : "未检测到")}"
                : "未检测到 DRM 显卡节点或 libnvidia-ml.so.1；请安装闭源 NVIDIA 驱动或确保 amdgpu/i915 已加载",
            ready
                ? $"Ready · {drmCards.Length} DRM adapter(s) · NVML (libnvidia-ml.so.1): {(hasNvml ? "loaded" : "absent")}"
                : "No DRM GPU adapter or libnvidia-ml.so.1 found; install NVIDIA driver or load amdgpu/i915",
            "GPU 温度、占用率、显存、功耗、频率与显卡风扇转速",
            "GPU temp, utilization, VRAM, power, clock, and fan speed",
            EnvironmentActionKind.None);
    }

    private static EnvironmentCheckEntry InspectStorageAndSmart(string sysRoot, string procRoot)
    {
        var hasDiskstats = File.Exists(Path.Combine(procRoot, "diskstats"));
        var hasDriveTemp = LinuxTelemetryFiles.EnumerateDirectoriesSafe(Path.Combine(sysRoot, "class", "hwmon"))
            .Any(d => LinuxTelemetryFiles.ReadTrimmed(Path.Combine(d, "name")) is "nvme" or "drivetemp");
        var hasSmartctl = File.Exists("/usr/sbin/smartctl") || File.Exists("/usr/bin/smartctl");

        return new EnvironmentCheckEntry(
            "linux-storage-smart",
            EnvironmentCheckCategory.Optional,
            hasDiskstats ? EnvironmentItemHealth.Ready : EnvironmentItemHealth.ActionRequired,
            "磁盘吞吐（diskstats）与 SMART 健康",
            "Storage I/O (diskstats) & SMART Health",
            $"diskstats: {(hasDiskstats ? "正常" : "不可读")} · 硬盘温度模块(nvme/drivetemp): {(hasDriveTemp ? "已加载" : "未加载")} · smartctl: {(hasSmartctl ? "已安装" : "可选未装")}",
            $"diskstats: {(hasDiskstats ? "ok" : "missing")} · nvme/drivetemp: {(hasDriveTemp ? "loaded" : "absent")} · smartctl: {(hasSmartctl ? "installed" : "optional")}",
            "物理磁盘读写速度、活动率、响应延迟、温度与寿命磨损度",
            "Physical disk throughput, activity %, latency, temperature, and SMART wear%",
            EnvironmentActionKind.None);
    }

    private static EnvironmentCheckEntry InspectDesktopSessionAndTray()
    {
        var info = LinuxWindowingInfo.Detect();
        var hasNotifySend = File.Exists("/usr/bin/notify-send");
        var hasGdbus = File.Exists("/usr/bin/gdbus");
        var modeZh = info.IsWayland
            ? "Wayland（自动启用置顶悬浮胶囊 + 托盘/--toggle-quick-overview）"
            : info.IsX11
                ? "X11（支持边缘光缝吸附与原生穿透 HUD）"
                : $"会话类型: {info.SessionType}";
        var modeEn = info.IsWayland
            ? "Wayland (floating capsule + tray / --toggle-quick-overview)"
            : info.IsX11
                ? "X11 (edge-docked handle & input-passthrough HUD)"
                : $"Session: {info.SessionType}";

        return new EnvironmentCheckEntry(
            "linux-desktop-session",
            EnvironmentCheckCategory.Optional,
            EnvironmentItemHealth.Ready,
            "Linux 桌面会话、托盘通知与唤醒监听",
            "Linux Desktop Session, Tray & Resume Monitor",
            $"{info.DesktopName} · {modeZh} · notify-send: {(hasNotifySend ? "就绪" : "未装")} · gdbus: {(hasGdbus ? "就绪" : "未装")}",
            $"{info.DesktopName} · {modeEn} · notify-send: {(hasNotifySend ? "ok" : "missing")} · gdbus: {(hasGdbus ? "ok" : "missing")}",
            "快捷总览吸附/悬浮模式、系统托盘图标、告警通知与休眠唤醒重连",
            "Quick Overview docking/capsule mode, system tray, alert notifications, and sleep resume",
            EnvironmentActionKind.None);
    }

    private static EnvironmentCheckEntry InspectPwmFanControl(string baseDirectory, string sysRoot)
    {
        var agentPath = Path.Combine(baseDirectory, ProductBrand.AgentEnglishName);
        var hasAgent = File.Exists(agentPath);
        var hasPkexec = File.Exists("/usr/bin/pkexec");
        var pwmCount = 0;
        foreach (var dir in LinuxTelemetryFiles.EnumerateDirectoriesSafe(Path.Combine(sysRoot, "class", "hwmon")))
        {
            pwmCount += LinuxTelemetryFiles.EnumerateFilesSafe(dir, "pwm*")
                .Count(static f =>
                {
                    var name = Path.GetFileName(f);
                    return name.Length > 3 && name[3..].All(char.IsDigit);
                });
        }

        var health = hasAgent && pwmCount > 0 ? EnvironmentItemHealth.Ready : EnvironmentItemHealth.OptionalInactive;
        return new EnvironmentCheckEntry(
            "linux-pwm-fancontrol",
            EnvironmentCheckCategory.Optional,
            health,
            "Linux hwmon PWM 风扇控制与 Polkit 授权",
            "Linux hwmon PWM Fan Control & Polkit",
            $"Agent: {(hasAgent ? "已就绪" : "缺失")} · PWM 通道: {pwmCount} 个 · pkexec: {(hasPkexec ? "可用" : "未装")}（退出或高温自动恢复固件控制）",
            $"Agent: {(hasAgent ? "ready" : "missing")} · PWM channels: {pwmCount} · pkexec: {(hasPkexec ? "available" : "missing")} (auto-restores firmware control)",
            "散热页三步式安全风扇调速与独立看门狗保护",
            "Thermal page 3-step guarded fan control and watchdog recovery",
            EnvironmentActionKind.None);
    }

    private static bool FreeHandle(nint handle)
    {
        NativeLibrary.Free(handle);
        return true;
    }
}
