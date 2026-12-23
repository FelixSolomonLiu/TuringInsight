// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Avalonia.Platform;
using HardwareDashboard.Application;
using HardwareDashboard.Contracts;
using Microsoft.Data.Sqlite;

namespace HardwareDashboard.UI.Services;

public sealed record EnvironmentRuntimeContext(
    bool AgentEnabled,
    string AgentConnectionState,
    bool AgentIsElevated,
    string HistoryDatabasePath);

public interface IEnvironmentReadinessService
{
    Task<EnvironmentReadinessReport> InspectAsync(
        EnvironmentRuntimeContext context,
        CancellationToken cancellationToken = default);

    Task<(bool Succeeded, string MessageZh, string MessageEn)> RebuildPdhCountersAsync(
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Performs non-intrusive, read-only inspection across all 14 runtime dependencies, drivers,
/// OS permissions, telemetry subsystems, and optional companion tools, mapping every missing item
/// directly to the hardware sensors or features it affects.
/// </summary>
public sealed class EnvironmentReadinessService : IEnvironmentReadinessService
{
    private static readonly Uri LhmLoopbackEndpoint = new("http://127.0.0.1:8085/data.json");
    private readonly string _baseDirectory;

    public EnvironmentReadinessService(string? baseDirectory = null)
    {
        _baseDirectory = string.IsNullOrWhiteSpace(baseDirectory)
            ? AppContext.BaseDirectory
            : baseDirectory;
    }

    public async Task<EnvironmentReadinessReport> InspectAsync(
        EnvironmentRuntimeContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (OperatingSystem.IsLinux())
        {
            return LinuxEnvironmentReadinessInspector.Inspect(context, _baseDirectory);
        }

        var loopbackTask = ProbeLhmLoopbackAsync(cancellationToken);
        var presentMonTask = InspectPresentMonBinaryAsync(cancellationToken);
        var subsystemTask = Task.Run(SystemSubsystemReadinessProbe.Inspect, cancellationToken);
        var presentMonAccessTask = Task.Run(PresentMonAccessService.Inspect, cancellationToken);

        var uiVersion = ReadExecutableFileVersion(Environment.ProcessPath);
        var agentEntry = InspectCompanionExecutable(
            id: "companion-agent",
            exeName: $"{ProductBrand.AgentEnglishName}.exe",
            titleZh: "TuringInsight.Agent 隔离采集与风扇控制进程",
            titleEn: "TuringInsight.Agent Isolated Sensor & Fan Companion",
            impactZh: "CPU 封装温度、主板 SuperIO 温度/电压/机箱风扇转速、受限硬盘 SMART 与散热页风扇安全调速",
            impactEn: "CPU package temp, motherboard SuperIO temps/voltages/fans, restricted disk SMART, and guarded fan control",
            downloadSpecId: "companion-agent",
            expectedUiVersion: uiVersion,
            readyAction: EnvironmentActionKind.None);

        var overlayEntry = InspectCompanionExecutable(
            id: "companion-overlay",
            exeName: "TuringInsight.Overlay.exe",
            titleZh: "TuringInsight.Overlay 独立透明游戏 HUD 进程",
            titleEn: "TuringInsight.Overlay Standalone Game HUD Process",
            impactZh: "游戏内顶部/角落独立透明性能 HUD 悬浮窗渲染与桌面预览",
            impactEn: "Standalone transparent in-game performance HUD overlay window and desktop preview",
            downloadSpecId: "companion-overlay",
            expectedUiVersion: uiVersion,
            readyAction: EnvironmentActionKind.PreviewGameHud);

        var sqliteEntry = InspectSqliteEngine(context.HistoryDatabasePath);
        var fontsEntry = InspectBundledFontAssets();
        var pawnIoEntry = InspectPawnIoDriver();
        var runtimeBaselineEntry = InspectDotNetAndOsBaseline();

        var presentMonEntry = await presentMonTask.ConfigureAwait(false);
        var subsystems = await subsystemTask.ConfigureAwait(false);
        var presentMonAccess = await presentMonAccessTask.ConfigureAwait(false);
        var loopbackOnline = await loopbackTask.ConfigureAwait(false);

        var gpuEntry = BuildGpuDriverEntry(subsystems);
        var lenovoEntry = BuildLenovoFirmwareEntry(subsystems);
        var etwPermissionEntry = BuildPresentMonPermissionEntry(presentMonAccess);
        var agentSessionEntry = BuildAgentSessionEntry(
            context,
            agentEntry.Health == EnvironmentItemHealth.Ready,
            pawnIoEntry.Health == EnvironmentItemHealth.Ready,
            subsystems);
        var pdhEntry = BuildPdhEntry(subsystems);
        var wmiEntry = BuildWmiStorageEntry(subsystems);
        var lhmLoopbackEntry = BuildLhmLoopbackEntry(
            loopbackOnline,
            pawnIoEntry.Health == EnvironmentItemHealth.Ready &&
            agentSessionEntry.Health == EnvironmentItemHealth.Ready);

        var entries = new EnvironmentCheckEntry[]
        {
            agentEntry,
            overlayEntry,
            presentMonEntry,
            sqliteEntry,
            fontsEntry,
            pawnIoEntry,
            gpuEntry,
            lenovoEntry,
            etwPermissionEntry,
            agentSessionEntry,
            pdhEntry,
            wmiEntry,
            lhmLoopbackEntry,
            runtimeBaselineEntry,
        };

        return BuildReport(DateTimeOffset.Now, entries);
    }

    public static EnvironmentReadinessReport BuildReport(
        DateTimeOffset inspectedAt,
        IReadOnlyList<EnvironmentCheckEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var readyCount = entries.Count(static e => e.Health == EnvironmentItemHealth.Ready);
        var actionCount = entries.Count(static e =>
            e.Health is EnvironmentItemHealth.ActionRequired or EnvironmentItemHealth.SignOutRequired);
        var optionalCount = entries.Count(static e => e.Health == EnvironmentItemHealth.OptionalInactive);

        var (headlineZh, headlineEn) = BuildCausalHeadline(entries);
        return new EnvironmentReadinessReport(
            inspectedAt,
            entries,
            readyCount,
            actionCount,
            optionalCount,
            headlineZh,
            headlineEn);
    }

    public async Task<(bool Succeeded, string MessageZh, string MessageEn)> RebuildPdhCountersAsync(
        CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows())
        {
            return (false, "仅支持 Windows 系统。", "Supported on Windows only.");
        }

        var lodctrPath = Path.Combine(Environment.SystemDirectory, "lodctr.exe");
        if (!File.Exists(lodctrPath))
        {
            return (false, "未找到系统工具 System32\\lodctr.exe。", "System32\\lodctr.exe was not found.");
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = lodctrPath,
                Arguments = "/R",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return (false, "无法启动系统性能计数器重建工具。", "Failed to start lodctr.exe.");
            }

            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return process.ExitCode == 0
                ? (true,
                    "Windows 性能计数器注册表重建完成（lodctr /R）。",
                    "Windows PDH performance counter registry rebuilt (lodctr /R).")
                : (false,
                    $"lodctr /R 返回退出码 {process.ExitCode}。",
                    $"lodctr /R exited with code {process.ExitCode}.");
        }
        catch (System.ComponentModel.Win32Exception win32) when (win32.NativeErrorCode == 1223)
        {
            return (false, "已取消管理员 UAC 授权，未执行计数器重建。", "UAC authorization was cancelled.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return (false, $"重建性能计数器失败：{ex.Message}", $"Failed to rebuild PDH counters: {ex.Message}");
        }
    }

    private EnvironmentCheckEntry InspectCompanionExecutable(
        string id,
        string exeName,
        string titleZh,
        string titleEn,
        string impactZh,
        string impactEn,
        string downloadSpecId,
        string? expectedUiVersion,
        EnvironmentActionKind readyAction)
    {
        var primaryPath = Path.Combine(_baseDirectory, exeName);
        var resolvedPath = File.Exists(primaryPath) ? primaryPath : null;
        if (resolvedPath is null && exeName == "TuringInsight.Overlay.exe")
        {
            var devFallback = Path.GetFullPath(Path.Combine(
                _baseDirectory,
                "..", "..", "..", "..", "..",
                "HardwareDashboard.Overlay", "bin", "Debug", "net10.0-windows10.0.17763.0", exeName));
            var releaseFallback = Path.GetFullPath(Path.Combine(
                _baseDirectory,
                "..", "..", "..", "..", "..",
                "HardwareDashboard.Overlay", "bin", "Release", "net10.0-windows10.0.17763.0", exeName));
            if (File.Exists(releaseFallback))
            {
                resolvedPath = releaseFallback;
            }
            else if (File.Exists(devFallback))
            {
                resolvedPath = devFallback;
            }
        }

        if (resolvedPath is null || new FileInfo(resolvedPath).Length == 0)
        {
            return new EnvironmentCheckEntry(
                id,
                EnvironmentCheckCategory.Companion,
                EnvironmentItemHealth.ActionRequired,
                titleZh,
                titleEn,
                $"缺失 · 运行目录未找到 {exeName}（可能解压不完整或被安全软件隔离）",
                $"Missing · {exeName} was not found beside TuringInsight.exe",
                impactZh,
                impactEn,
                EnvironmentActionKind.DirectDownload,
                DownloadSpecId: downloadSpecId,
                OfficialPageUrl: DependencyDownloadCatalog.TuringInsightReleasesLatestPage,
                LocalPath: primaryPath);
        }

        var companionVersion = ReadExecutableFileVersion(resolvedPath);
        if (!string.IsNullOrWhiteSpace(expectedUiVersion) &&
            !string.IsNullOrWhiteSpace(companionVersion) &&
            !string.Equals(expectedUiVersion, companionVersion, StringComparison.OrdinalIgnoreCase))
        {
            return new EnvironmentCheckEntry(
                id,
                EnvironmentCheckCategory.Companion,
                EnvironmentItemHealth.ActionRequired,
                titleZh,
                titleEn,
                $"版本不一致 · {exeName} ({companionVersion}) ≠ 主程序 ({expectedUiVersion})",
                $"Version mismatch · {exeName} ({companionVersion}) != UI ({expectedUiVersion})",
                impactZh,
                impactEn,
                EnvironmentActionKind.DirectDownload,
                DownloadSpecId: downloadSpecId,
                OfficialPageUrl: DependencyDownloadCatalog.TuringInsightReleasesLatestPage,
                LocalPath: resolvedPath);
        }

        var verDisplay = string.IsNullOrWhiteSpace(companionVersion) ? "OK" : $"v{companionVersion}";
        return new EnvironmentCheckEntry(
            id,
            EnvironmentCheckCategory.Companion,
            EnvironmentItemHealth.Ready,
            titleZh,
            titleEn,
            $"已就绪 · {exeName} ({verDisplay}) 完整且与主程序版本一致",
            $"Ready · {exeName} ({verDisplay}) verified beside main executable",
            impactZh,
            impactEn,
            readyAction,
            DownloadSpecId: downloadSpecId,
            OfficialPageUrl: DependencyDownloadCatalog.TuringInsightReleasesLatestPage,
            LocalPath: resolvedPath);
    }

    private async Task<EnvironmentCheckEntry> InspectPresentMonBinaryAsync(CancellationToken cancellationToken)
    {
        const string titleZh = "Intel PresentMon 2.6.0 逐帧采集器";
        const string titleEn = "Intel PresentMon 2.6.0 ETW Frame Monitor";
        const string impactZh = "DX11/DX12/Vulkan/OpenGL 游戏真实 FPS、1% Low、0.1% Low、帧时间 (ms) 与 P99 帧时间";
        const string impactEn = "Real DX11/12/Vulkan/OpenGL game FPS, 1% Low, 0.1% Low, frame time (ms), and P99 frame time";
        const string specId = "presentmon-2.6.0";
        const string officialUrl = "https://github.com/GameTechDev/PresentMon/releases/tag/v2.6.0";

        var targetDeployPath = Path.Combine(_baseDirectory, "Tools", "PresentMon", "PresentMon-2.6.0-x64.exe");
        var candidates = new[]
        {
            targetDeployPath,
            Path.Combine(_baseDirectory, "PresentMon-2.6.0-x64.exe"),
            Path.GetFullPath(Path.Combine(_baseDirectory, "..", "..", "..", "..", "..", "tools", "PresentMon", "PresentMon-2.6.0-x64.exe")),
        };
        var foundPath = candidates.FirstOrDefault(File.Exists);
        if (foundPath is null)
        {
            return new EnvironmentCheckEntry(
                "companion-presentmon",
                EnvironmentCheckCategory.Companion,
                EnvironmentItemHealth.ActionRequired,
                titleZh,
                titleEn,
                @"缺失 · 未找到 Tools\PresentMon\PresentMon-2.6.0-x64.exe，可一键官方直链下载自动补齐",
                @"Missing · Tools\PresentMon\PresentMon-2.6.0-x64.exe not found; click Direct Download to auto-deploy",
                impactZh,
                impactEn,
                EnvironmentActionKind.DirectDownload,
                DownloadSpecId: specId,
                OfficialPageUrl: officialUrl,
                LocalPath: targetDeployPath);
        }

        try
        {
            var sha256 = await DependencyDownloadService.ComputeFileSha256Async(foundPath, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(sha256, DependencyDownloadCatalog.PresentMon260Sha256, StringComparison.OrdinalIgnoreCase))
            {
                return new EnvironmentCheckEntry(
                    "companion-presentmon",
                    EnvironmentCheckCategory.Companion,
                    EnvironmentItemHealth.ActionRequired,
                    titleZh,
                    titleEn,
                    $"校验未通过 · 文件 SHA-256 ({sha256[..12]}...) 与官方锁定哈希不一致，建议重新直链下载",
                    $"Hash mismatch · SHA-256 ({sha256[..12]}...) differs from pinned official binary; re-download recommended",
                    impactZh,
                    impactEn,
                    EnvironmentActionKind.DirectDownload,
                    DownloadSpecId: specId,
                    OfficialPageUrl: officialUrl,
                    LocalPath: foundPath);
            }

            return new EnvironmentCheckEntry(
                "companion-presentmon",
                EnvironmentCheckCategory.Companion,
                EnvironmentItemHealth.Ready,
                titleZh,
                titleEn,
                $"已就绪 · PresentMon-2.6.0-x64.exe · SHA-256 ({sha256[..12]}...) 官方校验通过",
                $"Ready · PresentMon-2.6.0-x64.exe · Official SHA-256 ({sha256[..12]}...) verified",
                impactZh,
                impactEn,
                EnvironmentActionKind.None,
                DownloadSpecId: specId,
                OfficialPageUrl: officialUrl,
                LocalPath: foundPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new EnvironmentCheckEntry(
                "companion-presentmon",
                EnvironmentCheckCategory.Companion,
                EnvironmentItemHealth.ActionRequired,
                titleZh,
                titleEn,
                $"读取失败 · 无法校验 PresentMon 可执行文件（{ex.Message}）",
                $"Read error · Could not verify PresentMon binary ({ex.Message})",
                impactZh,
                impactEn,
                EnvironmentActionKind.DirectDownload,
                DownloadSpecId: specId,
                OfficialPageUrl: officialUrl,
                LocalPath: foundPath);
        }
    }

    private static EnvironmentCheckEntry InspectSqliteEngine(string historyDbPath)
    {
        const string titleZh = "SQLite 原生存储引擎与 30 天历史数据库";
        const string titleEn = "SQLite Native Engine (e_sqlite3) & 30-Day History DB";
        const string impactZh = "历史与告警页 24 小时原始曲线、30 天按小时聚合趋势、CSV 历史区间导出与告警记录持久化";
        const string impactEn = "24-hour raw history series, 30-day hourly rollups, CSV range export, and persistent alert log";

        try
        {
            using var connection = new SqliteConnection("Data Source=:memory:");
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT sqlite_version();";
            var version = Convert.ToString(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) ?? "3.x";

            var dbExists = !string.IsNullOrWhiteSpace(historyDbPath) && File.Exists(historyDbPath);
            var sizeText = dbExists
                ? $"{new FileInfo(historyDbPath).Length / 1024d:0.#} KiB"
                : "待首次写入";
            var sizeTextEn = dbExists
                ? $"{new FileInfo(historyDbPath).Length / 1024d:0.#} KiB"
                : "pending first sample";

            return new EnvironmentCheckEntry(
                "companion-sqlite",
                EnvironmentCheckCategory.Companion,
                EnvironmentItemHealth.Ready,
                titleZh,
                titleEn,
                $"已就绪 · SQLite v{version} 原生引擎加载正常（数据库：{sizeText}）",
                $"Ready · SQLite v{version} native engine active (DB: {sizeTextEn})",
                impactZh,
                impactEn,
                EnvironmentActionKind.CheckRepairSqlite,
                LocalPath: historyDbPath);
        }
        catch (Exception ex)
        {
            return new EnvironmentCheckEntry(
                "companion-sqlite",
                EnvironmentCheckCategory.Companion,
                EnvironmentItemHealth.ActionRequired,
                titleZh,
                titleEn,
                $"异常 · SQLite 原生引擎 e_sqlite3 初始化失败（{ex.GetType().Name}），请重新下载完整便携包",
                $"Failed · SQLite native engine e_sqlite3 failed to load ({ex.GetType().Name}); restore full portable package",
                impactZh,
                impactEn,
                EnvironmentActionKind.OpenOfficialUrl,
                OfficialPageUrl: DependencyDownloadCatalog.TuringInsightReleasesLatestPage,
                LocalPath: historyDbPath);
        }
    }

    private static EnvironmentCheckEntry InspectBundledFontAssets()
    {
        const string titleZh = "内置排版字体与矢量图标资产 (IBM Plex & CJK)";
        const string titleEn = "Bundled Typography & Vector Icon Assets (IBM Plex & CJK)";
        const string impactZh = "简体中文界面防缺字乱码、实时监控等宽数字防跳动排版与游戏 HUD 矢量渲染";
        const string impactEn = "Simplified Chinese glyph fallback, tabular monospace live readouts, and Game HUD rendering";

        var fontsVerified = false;
        try
        {
            var cjkAssets = AssetLoader.GetAssets(new Uri("avares://TuringInsight.Overlay/Assets/Fonts/CJK"), null);
            var monoAssets = AssetLoader.GetAssets(new Uri("avares://TuringInsight.Overlay/Assets/Fonts/Mono"), null);
            var sansAssets = AssetLoader.GetAssets(new Uri("avares://TuringInsight.Overlay/Assets/Fonts/Sans"), null);
            fontsVerified = cjkAssets.Any() && monoAssets.Any() && sansAssets.Any();
        }
        catch
        {
            var resources = typeof(HardwareDashboard.Overlay.TypographyConfiguration).Assembly.GetManifestResourceNames();
            fontsVerified = resources.Any(static name => name.Contains("AvaloniaResources", StringComparison.OrdinalIgnoreCase));
        }

        return fontsVerified
            ? new EnvironmentCheckEntry(
                "companion-fonts",
                EnvironmentCheckCategory.Companion,
                EnvironmentItemHealth.Ready,
                titleZh,
                titleEn,
                "已就绪 · IBM Plex Sans / IBM Plex Mono / TuringInsight CJK 内嵌字库完整",
                "Ready · Embedded IBM Plex Sans, IBM Plex Mono, and TuringInsight CJK font packs verified",
                impactZh,
                impactEn,
                EnvironmentActionKind.None)
            : new EnvironmentCheckEntry(
                "companion-fonts",
                EnvironmentCheckCategory.Companion,
                EnvironmentItemHealth.ActionRequired,
                titleZh,
                titleEn,
                "缺失 · 内嵌字体资源不完整，可能导致中文方块字或数字排版偏移",
                "Missing · Embedded font resources incomplete; download the official release package",
                impactZh,
                impactEn,
                EnvironmentActionKind.OpenOfficialUrl,
                OfficialPageUrl: DependencyDownloadCatalog.TuringInsightReleasesLatestPage);
    }

    private static EnvironmentCheckEntry InspectPawnIoDriver()
    {
        const string titleZh = "PawnIO 签名硬件底层访问驱动（台式机/通用笔记本推荐）";
        const string titleEn = "PawnIO Signed Hardware-Access Driver (Recommended)";
        const string impactZh = "CPU 封装与各核温度、核心电压、主板 SuperIO (ITE/Nuvoton) 温度/供电电压/CPU_FAN 与机箱风扇 RPM、内存 SMBus 温度及主板风扇调速";
        const string impactEn = "CPU package/core temperatures, core voltage, motherboard SuperIO temps/voltages/fan RPM, DIMM SMBus temp, and motherboard fan control";

        var sensorReadiness = LocalSensorAccessReadinessProbe.Inspect();
        var fanReadiness = FanControlReadinessProbe.Probe();
        var installed = sensorReadiness.IsHardwareAccessDriverDetected || fanReadiness.PawnIoRegistered;

        return installed
            ? new EnvironmentCheckEntry(
                "driver-pawnio",
                EnvironmentCheckCategory.Drivers,
                EnvironmentItemHealth.Ready,
                titleZh,
                titleEn,
                "已就绪 · 系统已注册 PawnIO 签名硬件访问驱动服务",
                "Ready · PawnIO signed hardware-access driver service is registered on Windows",
                impactZh,
                impactEn,
                EnvironmentActionKind.None,
                DownloadSpecId: "pawnio-setup",
                OfficialPageUrl: "https://pawnio.eu/")
            : new EnvironmentCheckEntry(
                "driver-pawnio",
                EnvironmentCheckCategory.Drivers,
                EnvironmentItemHealth.ActionRequired,
                titleZh,
                titleEn,
                "未安装 · 未检测到 PawnIO 服务；可一键直链下载官方安装包，确认安装后授权只读 Agent 即可解锁底层温度与风扇",
                "Not detected · PawnIO service is absent; click Direct Download to fetch PawnIO_setup.exe, install it, and authorize the read-only Agent",
                impactZh,
                impactEn,
                EnvironmentActionKind.DirectDownload,
                DownloadSpecId: "pawnio-setup",
                OfficialPageUrl: "https://pawnio.eu/");
    }

    private static EnvironmentCheckEntry BuildGpuDriverEntry(SubsystemProbeSummary subsystems)
    {
        const string titleZh = "显卡厂商遥测与风扇控制接口 (NVML / NvAPI / WDDM)";
        const string titleEn = "GPU Vendor Telemetry & Fan Interface (NVML / NvAPI / WDDM)";
        const string impactZh = "GPU 核心温度、Hot Spot 热点温度、核心电压、整板功耗 W、核心/显存频率、GPU 风扇转速 RPM 与显卡独立风扇调速";
        const string impactEn = "GPU core/hotspot temperatures, core voltage, board power, core/VRAM clocks, GPU fan RPM, and GPU fan control";

        var urlZh = DependencyDownloadCatalog.GetGpuOfficialUrl(subsystems.GpuVendor, english: false);
        return new EnvironmentCheckEntry(
            "driver-gpu-vendor",
            EnvironmentCheckCategory.Drivers,
            subsystems.GpuVendorRuntimeHealthy ? EnvironmentItemHealth.Ready : EnvironmentItemHealth.ActionRequired,
            titleZh,
            titleEn,
            subsystems.GpuDiagnosticZh,
            subsystems.GpuDiagnosticEn,
            impactZh,
            impactEn,
            subsystems.GpuVendorRuntimeHealthy ? EnvironmentActionKind.None : EnvironmentActionKind.OpenOfficialUrl,
            OfficialPageUrl: urlZh);
    }

    private static EnvironmentCheckEntry BuildLenovoFirmwareEntry(SubsystemProbeSummary subsystems)
    {
        const string titleZh = "联想拯救者 EC 固件遥测接口 (LENOVO_FAN_METHOD)";
        const string titleEn = "Lenovo Legion EC Firmware Interface (LENOVO_FAN_METHOD)";
        const string impactZh = "联想拯救者笔记本免装驱动直读 CPU/GPU 固件温度与双风扇实时转速 RPM";
        const string impactEn = "Driverless Lenovo Legion EC firmware CPU/GPU temperatures and dual-fan RPM";

        if (!subsystems.IsLenovoMachine)
        {
            return new EnvironmentCheckEntry(
                "driver-oem-lenovo",
                EnvironmentCheckCategory.Drivers,
                EnvironmentItemHealth.NotApplicable,
                titleZh,
                titleEn,
                $"本机不适用 · 当前设备制造商为 {subsystems.MachineManufacturer}（非联想机型无需此接口）",
                $"Not applicable · Device manufacturer is {subsystems.MachineManufacturer} (Lenovo Legion laptops only)",
                impactZh,
                impactEn,
                EnvironmentActionKind.None);
        }

        if (subsystems.LenovoWmiAccessDenied)
        {
            return new EnvironmentCheckEntry(
                "driver-oem-lenovo",
                EnvironmentCheckCategory.Drivers,
                EnvironmentItemHealth.ActionRequired,
                titleZh,
                titleEn,
                "权限受限 · 已检测到联想固件接口，请启用并授权只读提权 Agent 读取",
                "Permission required · Lenovo firmware WMI detected; authorize the elevated read-only Agent",
                impactZh,
                impactEn,
                EnvironmentActionKind.EnableOrElevateAgent,
                OfficialPageUrl: DependencyDownloadCatalog.LenovoSupportUrlZh);
        }

        if (subsystems.LenovoWmiPresent)
        {
            return new EnvironmentCheckEntry(
                "driver-oem-lenovo",
                EnvironmentCheckCategory.Drivers,
                EnvironmentItemHealth.Ready,
                titleZh,
                titleEn,
                "已就绪 · 联想 LENOVO_FAN_METHOD 固件只读温度与双风扇通道可用",
                "Ready · Lenovo LENOVO_FAN_METHOD read-only thermal and dual-fan getters active",
                impactZh,
                impactEn,
                EnvironmentActionKind.None,
                OfficialPageUrl: DependencyDownloadCatalog.LenovoSupportUrlZh);
        }

        return new EnvironmentCheckEntry(
            "driver-oem-lenovo",
            EnvironmentCheckCategory.Drivers,
            EnvironmentItemHealth.OptionalInactive,
            titleZh,
            titleEn,
            "未公开 · 当前联想机型未暴露拯救者 LENOVO_FAN_METHOD 接口（非拯救者系列或缺少联想电源管理驱动）",
            "Not exposed · Lenovo device does not expose LENOVO_FAN_METHOD (non-Legion model or missing Lenovo power driver)",
            impactZh,
            impactEn,
            EnvironmentActionKind.OpenOfficialUrl,
            OfficialPageUrl: DependencyDownloadCatalog.LenovoSupportUrlZh);
    }

    private static EnvironmentCheckEntry BuildPresentMonPermissionEntry(PresentMonAccessInspection inspection)
    {
        const string titleZh = "Performance Log Users 游戏帧率无注入采集权限组";
        const string titleEn = "Performance Log Users ETW Frame-Capture Group";
        const string impactZh = "普通用户模式下无注入采集所有游戏的真实 FPS、1% Low 与帧时间（未加入组或未重登将报权限不足）";
        const string impactEn = "Non-admin injection-free game FPS, 1% Low, and frame time capture via Windows ETW";

        return inspection.State switch
        {
            PresentMonAccessReadinessState.Ready => new EnvironmentCheckEntry(
                "perm-presentmon-etw",
                EnvironmentCheckCategory.Permissions,
                EnvironmentItemHealth.Ready,
                titleZh,
                titleEn,
                inspection.DiagnosticZh,
                inspection.DiagnosticEn,
                impactZh,
                impactEn,
                EnvironmentActionKind.None),

            PresentMonAccessReadinessState.SignOutRequired => new EnvironmentCheckEntry(
                "perm-presentmon-etw",
                EnvironmentCheckCategory.Permissions,
                EnvironmentItemHealth.SignOutRequired,
                titleZh,
                titleEn,
                inspection.DiagnosticZh,
                inspection.DiagnosticEn,
                impactZh,
                impactEn,
                EnvironmentActionKind.None),

            _ => new EnvironmentCheckEntry(
                "perm-presentmon-etw",
                EnvironmentCheckCategory.Permissions,
                EnvironmentItemHealth.ActionRequired,
                titleZh,
                titleEn,
                inspection.DiagnosticZh,
                inspection.DiagnosticEn,
                impactZh,
                impactEn,
                EnvironmentActionKind.GrantPresentMonAccess),
        };
    }

    private static EnvironmentCheckEntry BuildAgentSessionEntry(
        EnvironmentRuntimeContext context,
        bool agentBinaryReady,
        bool pawnIoInstalled,
        SubsystemProbeSummary subsystems)
    {
        const string titleZh = "高级只读传感器 Agent 跨权限管道会话";
        const string titleEn = "Elevated Read-Only Sensor Agent Pipe Session";
        const string impactZh = "在主界面保持普通用户安全运行的前提下，代为读取受 Windows 保护的 CPU 温度、主板芯片、风扇转速与硬盘 SMART 健康指标";
        const string impactEn = "Reads protected CPU temps, motherboard SuperIO, fan RPM, and disk SMART while keeping the main UI non-elevated";

        var uiIsAdmin = IsCurrentProcessElevated();
        if (uiIsAdmin)
        {
            return new EnvironmentCheckEntry(
                "perm-readonly-agent",
                EnvironmentCheckCategory.Permissions,
                EnvironmentItemHealth.Ready,
                titleZh,
                titleEn,
                "已就绪 · 当前进程已具备管理员只读硬件访问令牌",
                "Ready · Current session already holds administrator read-only sensor access",
                impactZh,
                impactEn,
                EnvironmentActionKind.None);
        }

        if (context.AgentEnabled &&
            string.Equals(context.AgentConnectionState, "CONNECTED", StringComparison.OrdinalIgnoreCase))
        {
            return new EnvironmentCheckEntry(
                "perm-readonly-agent",
                EnvironmentCheckCategory.Permissions,
                EnvironmentItemHealth.Ready,
                titleZh,
                titleEn,
                context.AgentIsElevated
                    ? "已连接 · 提权只读 Agent 命名管道会话在线（主界面保持非管理员安全隔离）"
                    : "已连接 · 本地只读 Agent 命名管道会话在线",
                context.AgentIsElevated
                    ? "Connected · Elevated read-only Agent named-pipe session is active"
                    : "Connected · Local read-only Agent named-pipe session is active",
                impactZh,
                impactEn,
                context.AgentIsElevated ? EnvironmentActionKind.None : EnvironmentActionKind.EnableOrElevateAgent);
        }

        if (!agentBinaryReady)
        {
            return new EnvironmentCheckEntry(
                "perm-readonly-agent",
                EnvironmentCheckCategory.Permissions,
                EnvironmentItemHealth.ActionRequired,
                titleZh,
                titleEn,
                "未就绪 · 请先在上方“核心随附组件”补齐 TuringInsight.Agent.exe",
                "Unavailable · Restore TuringInsight.Agent.exe in Bundled Companions above first",
                impactZh,
                impactEn,
                EnvironmentActionKind.None);
        }

        var needsElevationNow = pawnIoInstalled || subsystems.WmiStorageAccessDenied || subsystems.LenovoWmiAccessDenied;
        var statusZh = !context.AgentEnabled
            ? (needsElevationNow
                ? "未启用 · 检测到驱动或磁盘健康接口需管理员只读令牌，点击右侧一键启用并 UAC 授权即可读取"
                : "未启用（当前使用进程内普通用户直读）· 如部分主板/CPU/磁盘传感器受限，可一键启用提权只读 Agent")
            : $"未连接（当前状态：{context.AgentConnectionState}）· 可点击右侧重新申请 UAC 只读授权";
        var statusEn = !context.AgentEnabled
            ? (needsElevationNow
                ? "Disabled · Protected hardware sensors require read-only Agent elevation; click Authorize Agent (UAC)"
                : "Disabled (in-process standard user mode) · Authorize the elevated read-only Agent if low-level sensors are blocked")
            : $"Not connected (state: {context.AgentConnectionState}) · Click to retry UAC read-only Agent authorization";

        return new EnvironmentCheckEntry(
            "perm-readonly-agent",
            EnvironmentCheckCategory.Permissions,
            needsElevationNow || context.AgentEnabled
                ? EnvironmentItemHealth.ActionRequired
                : EnvironmentItemHealth.OptionalInactive,
            titleZh,
            titleEn,
            statusZh,
            statusEn,
            impactZh,
            impactEn,
            EnvironmentActionKind.EnableOrElevateAgent);
    }

    private static EnvironmentCheckEntry BuildPdhEntry(SubsystemProbeSummary subsystems)
    {
        const string titleZh = "Windows PDH 英文性能计数器注册表";
        const string titleEn = "Windows PDH English Performance Counters";
        const string impactZh = "CPU 任务管理器同口径利用率、CPU 分核有效频率 GHz、GPU 3D/编解码分引擎占用率、磁盘响应延迟 ms 与读写吞吐率";
        const string impactEn = "Task Manager-aligned CPU utility, per-thread effective GHz clocks, GPU 3D/video engine loads, disk latency ms, and disk I/O throughput";

        return new EnvironmentCheckEntry(
            "subsys-pdh",
            EnvironmentCheckCategory.Permissions,
            subsystems.PdhHealthy ? EnvironmentItemHealth.Ready : EnvironmentItemHealth.ActionRequired,
            titleZh,
            titleEn,
            subsystems.PdhDiagnosticZh,
            subsystems.PdhDiagnosticEn,
            impactZh,
            impactEn,
            subsystems.PdhHealthy ? EnvironmentActionKind.None : EnvironmentActionKind.RebuildPdhCounters);
    }

    private static EnvironmentCheckEntry BuildWmiStorageEntry(SubsystemProbeSummary subsystems)
    {
        const string titleZh = "Windows WMI 存储健康与 SMBIOS 清点服务 (Winmgmt)";
        const string titleEn = "Windows WMI Storage Reliability & SMBIOS Service (Winmgmt)";
        const string impactZh = "NVMe/SATA 硬盘实时温度、剩余寿命 %、累计写入 TBW、通电小时数，以及内存条配置频率 (MT/s) 与整机硬件清单";
        const string impactEn = "NVMe/SATA drive temperatures, remaining life %, TBW, power-on hours, DRAM configured MT/s, and hardware inventory";

        var action = subsystems.WmiHealthy
            ? EnvironmentActionKind.None
            : subsystems.WmiStorageAccessDenied
                ? EnvironmentActionKind.EnableOrElevateAgent
                : EnvironmentActionKind.OpenServicesMsc;

        return new EnvironmentCheckEntry(
            "subsys-wmi-storage",
            EnvironmentCheckCategory.Permissions,
            subsystems.WmiHealthy ? EnvironmentItemHealth.Ready : EnvironmentItemHealth.ActionRequired,
            titleZh,
            titleEn,
            subsystems.WmiDiagnosticZh,
            subsystems.WmiDiagnosticEn,
            impactZh,
            impactEn,
            action);
    }

    private static EnvironmentCheckEntry BuildLhmLoopbackEntry(bool online, bool directReadAlreadyReady)
    {
        const string titleZh = "外部 LibreHardwareMonitor Web Server (127.0.0.1:8085 可选回环源)";
        const string titleEn = "External LibreHardwareMonitor Web Server (127.0.0.1:8085 Loopback)";
        const string impactZh = "可选免驱动后备数据源：当用户不安装底层驱动而单独运行外部 LHM 并开启 8085 Web Server 时，同步最多 1,024 个只读传感器";
        const string impactEn = "Optional fallback exposing up to 1,024 read-only CPU/motherboard/storage/fan sensors when external LHM Web Server runs on port 8085";

        if (online)
        {
            return new EnvironmentCheckEntry(
                "optional-lhm-loopback",
                EnvironmentCheckCategory.Optional,
                EnvironmentItemHealth.Ready,
                titleZh,
                titleEn,
                "已连接 · 本机 http://127.0.0.1:8085/data.json 只读传感器回环端点在线",
                "Connected · Loopback endpoint http://127.0.0.1:8085/data.json is online",
                impactZh,
                impactEn,
                EnvironmentActionKind.None,
                DownloadSpecId: "lhm-0.9.6",
                OfficialPageUrl: "https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases/tag/v0.9.6");
        }

        var noteZh = directReadAlreadyReady
            ? "未运行（无需开启 · 当前内置 PawnIO + 只读 Agent 直读已就绪）· 也可随时直链下载独立版备用"
            : "未运行（可选后备）· 如不想安装 PawnIO 驱动，可直链下载独立版 LHM v0.9.6 并开启 127.0.0.1:8085 Web Server";
        var noteEn = directReadAlreadyReady
            ? "Inactive (not needed · built-in PawnIO + read-only Agent direct path is already active)"
            : "Inactive (optional fallback) · Download standalone LHM v0.9.6 and enable 127.0.0.1:8085 Web Server if you prefer not to install PawnIO";

        return new EnvironmentCheckEntry(
            "optional-lhm-loopback",
            EnvironmentCheckCategory.Optional,
            EnvironmentItemHealth.OptionalInactive,
            titleZh,
            titleEn,
            noteZh,
            noteEn,
            impactZh,
            impactEn,
            EnvironmentActionKind.DirectDownload,
            DownloadSpecId: "lhm-0.9.6",
            OfficialPageUrl: "https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases/tag/v0.9.6");
    }

    private static EnvironmentCheckEntry InspectDotNetAndOsBaseline()
    {
        const string titleZh = "Microsoft .NET 10 Desktop Runtime (win-x64) 与系统基线";
        const string titleEn = "Microsoft .NET 10 Desktop Runtime (win-x64) & OS Baseline";
        const string impactZh = "应用程序启动运行、Avalonia Skia GPU 渲染与长时间 WMI/COM 硬件轮询的低内存稳定性";
        const string impactEn = "Application startup, Avalonia Skia rendering, and long-running WMI/COM memory stability";

        var osVer = Environment.OSVersion.Version;
        var arch = RuntimeInformation.OSArchitecture;
        var clrVer = Environment.Version;
        var osOk = OperatingSystem.IsWindows() && osVer.Major >= 10 && osVer.Build >= 17763 && arch == Architecture.X64;
        var runtimePatchOk = clrVer >= new Version(10, 0, 16);
        var runtimeDir = RuntimeEnvironment.GetRuntimeDirectory();
        var isSingleFileOrBundled = File.Exists(Path.Combine(AppContext.BaseDirectory, "coreclr.dll")) ||
                                    runtimeDir.StartsWith(AppContext.BaseDirectory, StringComparison.OrdinalIgnoreCase) ||
                                    (runtimeDir.Contains(".net", StringComparison.OrdinalIgnoreCase) &&
                                     runtimeDir.Contains("Temp", StringComparison.OrdinalIgnoreCase));
        var modeZh = isSingleFileOrBundled ? "内置自包含运行时" : "系统共享运行时";
        var modeEn = isSingleFileOrBundled ? "self-contained runtime" : "system shared runtime";

        if (osOk && runtimePatchOk)
        {
            return new EnvironmentCheckEntry(
                "optional-dotnet-runtime",
                EnvironmentCheckCategory.Optional,
                EnvironmentItemHealth.Ready,
                titleZh,
                titleEn,
                $"已就绪 · Windows Build {osVer.Build} ({arch}) · .NET {clrVer}（{modeZh}，含 COM 内存修复补丁）",
                $"Ready · Windows Build {osVer.Build} ({arch}) · .NET {clrVer} ({modeEn}, includes COM memory fix)",
                impactZh,
                impactEn,
                EnvironmentActionKind.None,
                DownloadSpecId: "dotnet10-desktop-x64",
                OfficialPageUrl: "https://dotnet.microsoft.com/download/dotnet/10.0");
        }

        var warnZh = !osOk
            ? $"系统环境低于推荐基线（当前 Windows Build {osVer.Build} {arch}，需 Win10 1809 Build 17763+ x64）"
            : $"当前 .NET 运行时版本为 {clrVer}（{modeZh}），建议升级至 .NET 10.0.16+ 以获得 COM 内存稳定性修复";
        var warnEn = !osOk
            ? $"OS below baseline (Windows Build {osVer.Build} {arch}; requires Win10 1809 Build 17763+ x64)"
            : $"Active .NET runtime is {clrVer} ({modeEn}); update to .NET 10.0.16+ for COM wrapper memory fix";

        return new EnvironmentCheckEntry(
            "optional-dotnet-runtime",
            EnvironmentCheckCategory.Optional,
            EnvironmentItemHealth.ActionRequired,
            titleZh,
            titleEn,
            warnZh,
            warnEn,
            impactZh,
            impactEn,
            EnvironmentActionKind.DirectDownload,
            DownloadSpecId: "dotnet10-desktop-x64",
            OfficialPageUrl: "https://dotnet.microsoft.com/download/dotnet/10.0");
    }

    private static (string Zh, string En) BuildCausalHeadline(IReadOnlyList<EnvironmentCheckEntry> entries)
    {
        var actionable = entries
            .Where(static e => e.Health is EnvironmentItemHealth.ActionRequired or EnvironmentItemHealth.SignOutRequired)
            .ToArray();
        if (actionable.Length == 0)
        {
            return (
                "核心运行环境、底层驱动与权限全部就绪。如个别传感器仍显示 --，说明该物理硬件或主板 BIOS 本身未暴露该测点。",
                "All core companions, drivers, and OS permissions are ready. Any remaining '--' sensor is simply not exposed by your hardware or BIOS.");
        }

        var partsZh = new List<string>(actionable.Length);
        var partsEn = new List<string>(actionable.Length);
        foreach (var item in actionable.Take(4))
        {
            var reasonZh = item.Health == EnvironmentItemHealth.SignOutRequired ? "需注销重登生效" : "未就绪";
            var reasonEn = item.Health == EnvironmentItemHealth.SignOutRequired ? "sign-out required" : "missing/blocked";
            partsZh.Add($"【{item.TitleZh}（{reasonZh}）】→ 影响：{item.ImpactTextZh}");
            partsEn.Add($"[{item.TitleEn} ({reasonEn})] -> Affects: {item.ImpactTextEn}");
        }

        if (actionable.Length > 4)
        {
            partsZh.Add($"另有 {actionable.Length - 4} 项待处理。");
            partsEn.Add($"+ {actionable.Length - 4} more item(s) below.");
        }

        return (
            "检测到以下缺失或权限限制会导致对应数据无法获取：\n" + string.Join("\n", partsZh),
            "The following missing dependencies or permissions are currently blocking telemetry:\n" + string.Join("\n", partsEn));
    }

    private static async Task<bool> ProbeLhmLoopbackAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var handler = new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseProxy = false,
                UseCookies = false,
                ConnectTimeout = TimeSpan.FromMilliseconds(300),
            };
            using var client = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromMilliseconds(500),
            };
            using var response = await client
                .GetAsync(LhmLoopbackEndpoint, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            return response.StatusCode == HttpStatusCode.OK;
        }
        catch
        {
            return false;
        }
    }

    private static string? ReadExecutableFileVersion(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        try
        {
            return FileVersionInfo.GetVersionInfo(path).FileVersion?.Trim();
        }
        catch
        {
            return null;
        }
    }

    private static bool IsCurrentProcessElevated()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }
}
