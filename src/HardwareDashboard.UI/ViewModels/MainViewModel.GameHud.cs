// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HardwareDashboard.Overlay.Controls;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.UI.ViewModels;

public sealed record GameHudHardwareSample(
    double? CpuUtilizationPercent,
    double? CpuTemperatureCelsius,
    double? CpuClockMegahertz,
    double? CpuPowerWatts,
    double? CpuFanRpm,
    double? GpuUtilizationPercent,
    double? GpuTemperatureCelsius,
    double? GpuClockMegahertz,
    double? GpuPowerWatts,
    double? GpuFanRpm,
    double? MemoryUtilizationPercent,
    double? MemoryUsedBytes,
    double? MemoryTotalBytes,
    double? MemoryConfiguredDataRateMegaTransfersPerSecond,
    double? GpuMemoryUsedBytes = null,
    double? GpuMemoryCapacityBytes = null);

public sealed class GameHudVisibilityRequestEventArgs(bool visible) : EventArgs
{
    public bool Visible { get; } = visible;
}

public partial class MainViewModel
{
    private readonly PresentMonAccessService _presentMonAccessService = new();
    private bool _initializingGameHud;

    [ObservableProperty] private bool _gameHudEnabled;
    [ObservableProperty] private bool _gameHudAutoStartWithGame = true;
    [ObservableProperty] private bool _gameHudSetupCompleted;
    [ObservableProperty] private string _selectedGameHudLayout = "Horizontal";
    [ObservableProperty] private string _selectedGameHudSize = "Standard";
    [ObservableProperty] private string _selectedGameHudPosition = "TopLeft";
    [ObservableProperty] private int _gameHudOpacityPercent = 78;
    [ObservableProperty] private bool _showGameHudFps = true;
    [ObservableProperty] private bool _showGameHudOnePercentLow = true;
    [ObservableProperty] private bool _showGameHudFrameTime;
    [ObservableProperty] private bool _showGameHudCpu = true;
    [ObservableProperty] private bool _showGameHudGpu = true;
    [ObservableProperty] private bool _showGameHudMemory = true;
    [ObservableProperty] private bool _showGameHudPower;
    [ObservableProperty] private bool _showGameHudFans;
    [ObservableProperty] private bool _showGameHudClock = true;
    [ObservableProperty] private bool _gameHudAutoHideUnavailable = true;
    [ObservableProperty] private bool _gameHudAutoAdjust = true;
    [ObservableProperty] private bool _showGameHudUtilization = true;
    [ObservableProperty] private bool _showGameHudTemperature = true;
    [ObservableProperty] private bool _showGameHudFrequency = true;
    [ObservableProperty] private bool _showGameHudMemoryDetails = true;
    [ObservableProperty] private bool _showGameHudMemoryDataRate = true;
    [ObservableProperty] private bool _showGameHudVram;
    [ObservableProperty] private bool _showGameHudFrameTimeGraph;
    [ObservableProperty] private bool _gameHudExcludeFromCapture;
    [ObservableProperty] private bool _showGameHudPresentMode = true;
    [ObservableProperty] private string _gameHudModuleOrder = "Frame,Cpu,Gpu,Memory";
    [ObservableProperty] private bool _gameHudEnableRtssBridge;
    [ObservableProperty] private string _gameHudIncludedProcesses = string.Empty;
    [ObservableProperty] private string _gameHudExcludedProcesses = string.Empty;
    [ObservableProperty] private string _gameHudRuntimeState = "OFF";
    [ObservableProperty] private string _gameHudProcessName = string.Empty;
    [ObservableProperty] private double? _gameHudFps;
    [ObservableProperty] private double? _gameHudOnePercentLowFps;
    [ObservableProperty] private double? _gameHudFrameTimeMilliseconds;
    [ObservableProperty] private double? _gameHudP99FrameTimeMilliseconds;
    [ObservableProperty] private double? _gameHudPointOnePercentLowFps;
    [ObservableProperty] private string? _gameHudPresentMode;
    [ObservableProperty] private double? _gameHudGpuBusyMilliseconds;
    [ObservableProperty] private IReadOnlyList<Avalonia.Point> _hudFrameTimeSparklinePoints = Array.Empty<Avalonia.Point>();

    public event EventHandler? GameHudPreviewRequested;
    public event EventHandler<GameHudVisibilityRequestEventArgs>? GameHudVisibilityRequested;

    public bool IsGameHudHorizontal => SelectedGameHudLayout == "Horizontal";
    public bool IsGameHudVertical => SelectedGameHudLayout == "Vertical";
    public bool IsGameHudDiagnostic => SelectedGameHudLayout == "Diagnostic";
    public string SelectedGameHudLayoutDescriptionText => SelectedGameHudLayout switch
    {
        "Vertical" => IsEnglishLanguage
            ? "Two-column vertical card · suited for secondary monitors or 4:3 corners"
            : "双列紧凑竖卡 · 适合副屏或屏幕边角常驻",
        "Diagnostic" => IsEnglishLanguage
            ? "Full frame-pacing diagnostic card · includes 0.1% Low, P99 frame time & VRAM"
            : "完整逐帧诊断面板 · 额外展示 0.1% Low、P99 帧时间与显存",
        _ => IsEnglishLanguage
            ? "Single-row esports bar · suited for 16:9 / 21:9 top display edge"
            : "单行紧凑电竞横条 · 适合 16:9 / 21:9 显示器顶部边缘",
    };
    public bool IsGameHudPresetMinimal =>
        ShowGameHudFps && ShowGameHudOnePercentLow && !ShowGameHudFrameTime && !ShowGameHudClock &&
        ShowGameHudCpu && ShowGameHudGpu && !ShowGameHudMemory &&
        ShowGameHudUtilization && ShowGameHudTemperature && !ShowGameHudFrequency &&
        !ShowGameHudPower && !ShowGameHudFans && !ShowGameHudVram &&
        !ShowGameHudMemoryDetails && !ShowGameHudMemoryDataRate;
    public bool IsGameHudPresetCore =>
        ShowGameHudFps && ShowGameHudOnePercentLow && ShowGameHudFrameTime && !ShowGameHudClock &&
        ShowGameHudCpu && ShowGameHudGpu && ShowGameHudMemory &&
        ShowGameHudUtilization && ShowGameHudTemperature && ShowGameHudFrequency &&
        ShowGameHudPower && !ShowGameHudFans && ShowGameHudVram &&
        !ShowGameHudMemoryDetails && !ShowGameHudMemoryDataRate;
    public bool IsGameHudPresetFull =>
        ShowGameHudFps && ShowGameHudOnePercentLow && ShowGameHudFrameTime && ShowGameHudClock &&
        ShowGameHudCpu && ShowGameHudGpu && ShowGameHudMemory &&
        ShowGameHudUtilization && ShowGameHudTemperature && ShowGameHudFrequency &&
        ShowGameHudPower && ShowGameHudFans && ShowGameHudVram &&
        ShowGameHudMemoryDetails && ShowGameHudMemoryDataRate;
    public bool IsGameHudSmall => SelectedGameHudSize == "Small";
    public bool IsGameHudStandard => SelectedGameHudSize == "Standard";
    public bool IsGameHudLarge => SelectedGameHudSize == "Large";
    public bool IsGameHudTopLeft => SelectedGameHudPosition == "TopLeft";
    public bool IsGameHudTopCenter => SelectedGameHudPosition == "TopCenter";
    public bool IsGameHudTopRight => SelectedGameHudPosition == "TopRight";
    public bool IsGameHudManuallyHidden => !GameHudEnabled;
    public string GameHudMode => GameHudEnabled
        ? "AlwaysOn"
        : GameHudAutoStartWithGame
            ? "AutoGame"
            : "Off";
    public bool IsGameHudModeOff => GameHudMode == "Off";
    public bool IsGameHudModeAutoGame => GameHudMode == "AutoGame";
    public bool IsGameHudModeAlwaysOn => GameHudMode == "AlwaysOn";
    public double HudOpacity => GameHudOpacityPercent / 100d;
    public double HudBackdropOpacity => HudOpacity * 0.35d;
    public double HudPreviewDesignWidth => SelectedGameHudLayout switch
    {
        "Vertical" => 430,
        "Diagnostic" => 470,
        _ => GameHudLayoutSizing.CalculateHorizontalWidth(
            ShowGameHudClock,
            ShowGameHudFps,
            ShowGameHudOnePercentLow,
            ShowGameHudFrameTime,
            ShowGameHudCpu,
            ShowGameHudGpu,
            ShowGameHudMemory,
            ShowGameHudUtilization,
            ShowGameHudTemperature,
            ShowGameHudFrequency,
            ShowGameHudPower,
            ShowGameHudFans,
            ShowGameHudMemoryDetails,
            ShowGameHudMemoryDataRate,
            ShowGameHudVram,
            ShowGameHudFrameTimeGraph),
    };
    public double HudPreviewDesignHeight => SelectedGameHudLayout switch
    {
        "Vertical" => 132,
        "Diagnostic" => 174,
        _ => 40,
    };
    public string GameHudEnabledText => GameHudEnabled ? Text.Get("Enabled") : Text.Get("Disabled");
    public string GameHudAutoStartText => GameHudAutoStartWithGame ? Text.Get("Enabled") : Text.Get("Disabled");
    public string GameHudProcessFilterStatusText => string.IsNullOrWhiteSpace(GameHudIncludedProcesses)
        ? (IsEnglishLanguage ? "ALL CONFIRMED GAMES · EXCLUSIONS APPLY" : "全部确认游戏 · 排除名单优先")
        : (IsEnglishLanguage ? "ONLY LISTED PROCESSES · EXCLUSIONS APPLY" : "仅列出进程 · 排除名单优先");
    public string HudClockText => DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture);
    public string HudFpsText => FormatNullable(GameHudFps, "0");
    public string HudOnePercentLowText => FormatNullable(GameHudOnePercentLowFps, "0");
    public string HudFrameTimeText => GameHudFrameTimeMilliseconds is double frameTime
        ? $"{frameTime:0.0}ms"
        : "--ms";
    public string HudFrameSummaryText =>
        $"FPS {HudFpsText}   1%L {HudOnePercentLowText}   {HudFrameTimeText}";
    public string HudCpuText => JoinHudParts(
        ShowGameHudUtilization ? (IsCurrentReading(CpuUtilizationSensorId) ? $"{ReadoutCpuUsage:0}%" : "--%") : null,
        ShowGameHudTemperature ? (IsCurrentReading(_activeCpuTemperatureSensorId) ? $"{ReadoutCpuTemperature:0}°C" : "--°C") : null,
        ShowGameHudFrequency ? (IsCurrentReading(_activeCpuClockSensorId) ? FormatHudClock(ReadoutCpuClockMegahertz) : "--GHz") : null,
        ShowGameHudPower ? (IsCurrentReading(_activeCpuPowerSensorId) ? FormatMeasuredPower(ReadoutCpuPower, "W") : "--W") : null,
        ShowGameHudFans ? (IsCurrentReading(_activeCpuFanSensorId) ? $"{CpuFanRpm:0}RPM" : "--RPM") : null);
    public string HudGpuText => JoinHudParts(
        ShowGameHudUtilization ? (IsCurrentReading(GpuUtilizationSensorId) ? $"{ReadoutGpuUsage:0}%" : "--%") : null,
        ShowGameHudTemperature ? (IsCurrentReading(_activeGpuTemperatureSensorId) ? $"{ReadoutGpuTemperature:0}°C" : "--°C") : null,
        ShowGameHudFrequency ? (IsCurrentReading(GpuClockSensorId) ? FormatHudClock(ReadoutGpuClockMegahertz) : "--GHz") : null,
        ShowGameHudPower ? (IsCurrentReading(_activeGpuPowerSensorId) ? FormatMeasuredPower(ReadoutGpuPower, "W") : "--W") : null,
        ShowGameHudFans ? (IsCurrentReading(_activeGpuFanRpmSensorId) ? $"{ReadoutGpuFanRpm:0}RPM" : "--RPM") : null);
    public string HudMemoryText => JoinHudParts(
        ShowGameHudUtilization ? (IsCurrentReading(MemoryUtilizationSensorId) ? $"{ReadoutMemoryUsage:0}%" : "--%") : null,
        ShowGameHudMemoryDetails
            ? $"{FormatHudBytes(ReadoutMemoryUsedBytes, MemoryUsedBytesSensorId)}/{FormatHudBytes(MemoryTotalBytes, MemoryTotalBytesSensorId)}"
            : null,
        ShowGameHudMemoryDataRate ? MemoryConfiguredDataRateText.Replace(" ", string.Empty, StringComparison.Ordinal) : null);
    public string HudCpuUtilizationPartText => HudPart(
        ShowGameHudUtilization,
        IsCurrentReading(CpuUtilizationSensorId) ? $"{ReadoutCpuUsage:0}%" : "--%",
        hasPrevious: false);
    public string HudCpuTemperaturePartText => HudPart(
        ShowGameHudTemperature,
        IsCurrentReading(_activeCpuTemperatureSensorId) ? $"{ReadoutCpuTemperature:0}°C" : "--°C",
        ShowGameHudUtilization);
    public string HudCpuFrequencyPartText => HudPart(
        ShowGameHudFrequency,
        IsCurrentReading(_activeCpuClockSensorId) ? FormatHudClock(ReadoutCpuClockMegahertz) : "--GHz",
        ShowGameHudUtilization || ShowGameHudTemperature);
    public string HudCpuPowerPartText => HudPart(
        ShowGameHudPower,
        IsCurrentReading(_activeCpuPowerSensorId) ? FormatMeasuredPower(ReadoutCpuPower, "W") : "--W",
        ShowGameHudUtilization || ShowGameHudTemperature || ShowGameHudFrequency);
    public string HudCpuFanPartText => HudPart(
        ShowGameHudFans,
        IsCurrentReading(_activeCpuFanSensorId) ? $"{CpuFanRpm:0}RPM" : "--RPM",
        ShowGameHudUtilization || ShowGameHudTemperature || ShowGameHudFrequency || ShowGameHudPower);
    public string HudGpuUtilizationPartText => HudPart(
        ShowGameHudUtilization,
        IsCurrentReading(GpuUtilizationSensorId) ? $"{ReadoutGpuUsage:0}%" : "--%",
        hasPrevious: false);
    public string HudGpuTemperaturePartText => HudPart(
        ShowGameHudTemperature,
        IsCurrentReading(_activeGpuTemperatureSensorId) ? $"{ReadoutGpuTemperature:0}°C" : "--°C",
        ShowGameHudUtilization);
    public string HudGpuFrequencyPartText => HudPart(
        ShowGameHudFrequency,
        IsCurrentReading(GpuClockSensorId) ? FormatHudClock(ReadoutGpuClockMegahertz) : "--GHz",
        ShowGameHudUtilization || ShowGameHudTemperature);
    public string HudGpuPowerPartText => HudPart(
        ShowGameHudPower,
        IsCurrentReading(_activeGpuPowerSensorId) ? FormatMeasuredPower(ReadoutGpuPower, "W") : "--W",
        ShowGameHudUtilization || ShowGameHudTemperature || ShowGameHudFrequency);
    public string HudGpuFanPartText => HudPart(
        ShowGameHudFans,
        IsCurrentReading(_activeGpuFanRpmSensorId) ? $"{ReadoutGpuFanRpm:0}RPM" : "--RPM",
        ShowGameHudUtilization || ShowGameHudTemperature || ShowGameHudFrequency || ShowGameHudPower);
    public string HudGpuVramPartText => HudPart(
        ShowGameHudVram,
        $"{FormatHudBytes(ReadoutGpuDedicatedMemoryUsageBytes, GpuDedicatedMemoryUsageSensorId)}/{FormatHudBytes(GpuDedicatedMemoryCapacityBytes, GpuDedicatedMemoryCapacitySensorId)}",
        ShowGameHudUtilization || ShowGameHudTemperature || ShowGameHudFrequency || ShowGameHudPower || ShowGameHudFans);
    public string HudDiagnosticExtraText =>
        $"VRAM {FormatHudBytes(ReadoutGpuDedicatedMemoryUsageBytes, GpuDedicatedMemoryUsageSensorId)}/{FormatHudBytes(GpuDedicatedMemoryCapacityBytes, GpuDedicatedMemoryCapacitySensorId)}   " +
        $"0.1%L {FormatNullable(GameHudPointOnePercentLowFps, "0")}   " +
        $"P99 {(GameHudP99FrameTimeMilliseconds is double p99 ? $"{p99:0.0}ms" : "--ms")}";
    public string HudMemoryUtilizationPartText => HudPart(
        ShowGameHudUtilization,
        IsCurrentReading(MemoryUtilizationSensorId) ? $"{ReadoutMemoryUsage:0}%" : "--%",
        hasPrevious: false);
    public string HudMemoryDetailsPartText => HudPart(
        ShowGameHudMemoryDetails,
        $"{FormatHudBytes(ReadoutMemoryUsedBytes, MemoryUsedBytesSensorId)}/{FormatHudBytes(MemoryTotalBytes, MemoryTotalBytesSensorId)}",
        ShowGameHudUtilization);
    public string HudMemoryDataRatePartText => HudPart(
        ShowGameHudMemoryDataRate,
        MemoryConfiguredDataRateText.Replace(" ", string.Empty, StringComparison.Ordinal),
        ShowGameHudUtilization || ShowGameHudMemoryDetails);
    public IBrush HudCpuTemperatureBrush => GameHudSemanticPalette.ForTemperature(
        IsCurrentReading(_activeCpuTemperatureSensorId) ? ReadoutCpuTemperature : null);
    public IBrush HudGpuTemperatureBrush => GameHudSemanticPalette.ForTemperature(
        IsCurrentReading(_activeGpuTemperatureSensorId) ? ReadoutGpuTemperature : null);
    public IBrush HudMemoryUtilizationBrush => GameHudSemanticPalette.ForMemoryUtilization(
        IsCurrentReading(MemoryUtilizationSensorId) ? ReadoutMemoryUsage : null);
    public string HudCpuDiagnosticText => $"CPU {HudCpuText}";
    public string HudGpuDiagnosticText => $"GPU {HudGpuText}";
    public string HudMemoryDiagnosticText =>
        $"RAM {HudMemoryText}   {FormatHudBytes(ReadoutMemoryUsedBytes, MemoryUsedBytesSensorId)} / {FormatHudBytes(MemoryTotalBytes, MemoryTotalBytesSensorId)}";
    public string HudProcessText
    {
        get
        {
            var baseName = string.IsNullOrWhiteSpace(GameHudProcessName)
                ? Text.Get("GameHudWaitingForGame")
                : GameHudProcessName.ToUpperInvariant();
            return ShowGameHudPresentMode && !string.IsNullOrWhiteSpace(GameHudPresentMode)
                ? $"{baseName} · {GameHudPresentMode}"
                : baseName;
        }
    }

    public string GameHudModuleOrderDisplayText
    {
        get
        {
            var norm = GameOverlayPreferences.NormalizeModuleOrder(GameHudModuleOrder);
            var parts = norm.Split(',').Select(p => p switch
            {
                "Frame" => IsEnglishLanguage ? "FPS" : "帧率",
                "Cpu" => "CPU",
                "Gpu" => "GPU",
                "Memory" => IsEnglishLanguage ? "RAM" : "内存",
                _ => p,
            });
            return string.Join(" → ", parts);
        }
    }
    public string HudRuntimeStateText => GameHudRuntimeState;
    public string GameHudRuntimeStatusText => GameHudRuntimeState switch
    {
        "CONNECTED" => IsEnglishLanguage
            ? $"CONNECTED · {GameHudProcessName} · PRESENTMON REAL FRAMES"
            : $"已连接 · {GameHudProcessName} · PresentMon 真实帧数据",
        "PREVIEW" => IsEnglishLanguage ? "DESKTOP PREVIEW · 8 SECONDS" : "桌面预览 · 8 秒",
        "PERMISSION_REQUIRED" => IsEnglishLanguage
            ? "PRESENTMON ACCESS DENIED · CHECK PERFORMANCE LOG USERS"
            : "PresentMon 访问被拒绝 · 请检查 Performance Log Users 权限",
        "SIGN_OUT_REQUIRED" => IsEnglishLanguage
            ? "ACCESS UPDATED · SIGN OUT AND SIGN IN AGAIN"
            : "权限已更新 · 请注销并重新登录 Windows",
        "DEPENDENCY_MISSING" => IsEnglishLanguage
            ? "PRESENTMON BINARY MISSING"
            : "缺少 PresentMon 组件",
        "TRACE_SESSION_CONFLICT" => IsEnglishLanguage
            ? "FRAME TRACE RESOURCE CONFLICT · RETRYING AUTOMATICALLY"
            : "帧跟踪资源冲突 · 正在自动重试",
        "WAITING_FOR_FRAMES" => IsEnglishLanguage
            ? $"WAITING FOR FRAME EVENTS · {GameHudProcessName}"
            : $"正在等待帧事件 · {GameHudProcessName}",
        "FRAME_STREAM_STALE" => IsEnglishLanguage
            ? $"NO RECENT FRAME EVENTS · {GameHudProcessName}"
            : $"近期没有帧事件 · {GameHudProcessName}",
        "CAPTURE_STOPPED" => IsEnglishLanguage
            ? "FRAME CAPTURE STOPPED · RETRYING WHEN THE GAME IS IN FOREGROUND"
            : "帧采集已退出 · 游戏在前台时自动重试",
        "STARTING" => IsEnglishLanguage ? "STARTING ISOLATED HUD..." : "正在启动独立 HUD…",
        "MANUAL" => IsEnglishLanguage
            ? "MANUALLY VISIBLE · WAITING FOR A REAL GAME"
            : "已手动显示 · 正在等待真实游戏帧",
        "MANUAL_HIDDEN" => IsEnglishLanguage
            ? "HIDDEN FOR THIS GAME · AUTO-SHOW RESUMES FOR THE NEXT GAME"
            : "本局已手动关闭 · 下一款游戏将恢复自动显示",
        "DETECTING" => IsEnglishLanguage
            ? "DETECTING A FOREGROUND GAME · NO FAKE FPS"
            : "正在检测前台游戏 · 不显示假 FPS",
        "UNSUPPORTED" => IsEnglishLanguage ? "WINDOWS 10/11 ONLY" : "仅支持 Windows 10/11",
        _ => IsEnglishLanguage ? "HUD OFF" : "游戏 HUD 已关闭",
    };

    private void InitializeGameHud(GameOverlayPreferences? preferences)
    {
        ApplyGameHudPreferences((preferences ?? GameOverlayPreferences.Default).Normalize());
    }

    private void ApplyGameHudPreferences(GameOverlayPreferences preferences)
    {
        _initializingGameHud = true;
        try
        {
            GameHudEnabled = preferences.Enabled;
            GameHudAutoStartWithGame = preferences.AutoStartWithGame;
            GameHudSetupCompleted = preferences.SetupCompleted;
            SelectedGameHudLayout = preferences.Layout;
            SelectedGameHudSize = preferences.Size;
            SelectedGameHudPosition = preferences.Position;
            GameHudOpacityPercent = preferences.OpacityPercent;
            ShowGameHudFps = preferences.ShowFps;
            ShowGameHudOnePercentLow = preferences.ShowOnePercentLow;
            ShowGameHudFrameTime = preferences.ShowFrameTime;
            ShowGameHudCpu = preferences.ShowCpu;
            ShowGameHudGpu = preferences.ShowGpu;
            ShowGameHudMemory = preferences.ShowMemory;
            ShowGameHudPower = preferences.ShowPower;
            ShowGameHudFans = preferences.ShowFans;
            ShowGameHudClock = preferences.ShowClock;
            GameHudAutoHideUnavailable = preferences.AutoHideUnavailable;
            GameHudAutoAdjust = preferences.AutoAdjust;
            ShowGameHudUtilization = preferences.ShowUtilization;
            ShowGameHudTemperature = preferences.ShowTemperature;
            ShowGameHudFrequency = preferences.ShowFrequency;
            ShowGameHudMemoryDetails = preferences.ShowMemoryDetails;
            ShowGameHudMemoryDataRate = preferences.ShowMemoryDataRate;
            ShowGameHudVram = preferences.ShowVram;
            ShowGameHudFrameTimeGraph = preferences.ShowFrameTimeGraph;
            GameHudExcludeFromCapture = preferences.ExcludeFromCapture;
            ShowGameHudPresentMode = preferences.ShowPresentMode;
            GameHudModuleOrder = preferences.ModuleOrder;
            GameHudEnableRtssBridge = preferences.EnableRtssBridge;
            GameHudIncludedProcesses = preferences.IncludedProcesses;
            GameHudExcludedProcesses = preferences.ExcludedProcesses;
        }
        finally
        {
            _initializingGameHud = false;
        }
    }

    internal GameOverlayPreferences CaptureGameHudPreferences() => new GameOverlayPreferences(
        GameHudEnabled,
        GameHudSetupCompleted,
        SelectedGameHudLayout,
        SelectedGameHudSize,
        SelectedGameHudPosition,
        GameHudOpacityPercent,
        ShowGameHudFps,
        ShowGameHudOnePercentLow,
        ShowGameHudFrameTime,
        ShowGameHudCpu,
        ShowGameHudGpu,
        ShowGameHudMemory,
        ShowGameHudPower,
        ShowGameHudFans,
        ShowGameHudClock,
        GameHudAutoHideUnavailable,
        GameHudAutoStartWithGame,
        GameHudAutoAdjust,
        ShowGameHudUtilization,
        ShowGameHudTemperature,
        ShowGameHudFrequency,
        ShowGameHudMemoryDetails,
        ShowGameHudMemoryDataRate,
        GameHudIncludedProcesses,
        GameHudExcludedProcesses,
        ShowGameHudVram,
        ShowGameHudFrameTimeGraph,
        GameHudExcludeFromCapture,
        ShowGameHudPresentMode,
        GameHudModuleOrder,
        GameHudEnableRtssBridge).Normalize();

    public bool IsGameHudProcessEligible(string processName) =>
        CaptureGameHudPreferences().IsProcessEligible(processName);

    public GameHudHardwareSample CaptureGameHudHardwareSample() => new(
        IsCurrentReading(CpuUtilizationSensorId) ? CpuUsage : null,
        IsCurrentReading(_activeCpuTemperatureSensorId) ? CpuTemperature : null,
        IsCurrentReading(_activeCpuClockSensorId) ? CpuClockMegahertz : null,
        IsCurrentReading(_activeCpuPowerSensorId) ? CpuPower : null,
        IsCurrentReading(_activeCpuFanSensorId) ? CpuFanRpm : null,
        IsCurrentReading(GpuUtilizationSensorId) ? GpuUsage : null,
        IsCurrentReading(_activeGpuTemperatureSensorId) ? GpuTemperature : null,
        IsCurrentReading(GpuClockSensorId) ? GpuClockMegahertz : null,
        IsCurrentReading(_activeGpuPowerSensorId) ? GpuPower : null,
        IsCurrentReading(_activeGpuFanRpmSensorId) ? GpuFanRpm : null,
        IsCurrentReading(MemoryUtilizationSensorId) ? MemoryUsage : null,
        IsCurrentReading(MemoryUsedBytesSensorId) ? MemoryUsedBytes : null,
        IsCurrentReading(MemoryTotalBytesSensorId) ? MemoryTotalBytes : null,
        IsCurrentReading(MemoryConfiguredDataRateSensorId) ? MemoryConfiguredDataRate : null,
        IsCurrentReading(GpuDedicatedMemoryUsageSensorId) ? GpuDedicatedMemoryUsageBytes : null,
        IsCurrentReading(GpuDedicatedMemoryCapacitySensorId) ? GpuDedicatedMemoryCapacityBytes : null);

    public void UpdateGameHudRuntime(
        string state,
        string processName,
        double? fps,
        double? onePercentLowFps,
        double? frameTimeMilliseconds,
        double? p99FrameTimeMilliseconds = null,
        double? pointOnePercentLowFps = null,
        float[]? recentFrameTimesMilliseconds = null,
        string? presentMode = null,
        double? gpuBusyMilliseconds = null)
    {
        GameHudRuntimeState = state;
        GameHudProcessName = processName;
        GameHudFps = fps;
        GameHudOnePercentLowFps = onePercentLowFps;
        GameHudFrameTimeMilliseconds = frameTimeMilliseconds;
        GameHudP99FrameTimeMilliseconds = p99FrameTimeMilliseconds;
        GameHudPointOnePercentLowFps = pointOnePercentLowFps;
        GameHudPresentMode = presentMode;
        GameHudGpuBusyMilliseconds = gpuBusyMilliseconds;
        HudFrameTimeSparklinePoints = BuildSparklinePreviewPoints(recentFrameTimesMilliseconds);
        NotifyGameHudPresentation();
    }

    private static IReadOnlyList<Avalonia.Point> BuildSparklinePreviewPoints(float[]? samples)
    {
        if (samples is not { Length: >= 2 })
        {
            return Array.Empty<Avalonia.Point>();
        }

        var count = Math.Min(60, samples.Length);
        var maxMs = 36f;
        for (var i = 0; i < count; i++)
        {
            if (float.IsFinite(samples[i]) && samples[i] > maxMs)
            {
                maxMs = Math.Min(100f, samples[i]);
            }
        }

        var pts = new Avalonia.Point[count];
        var stepX = 82d / (count - 1);
        for (var i = 0; i < count; i++)
        {
            var ft = float.IsFinite(samples[i]) ? Math.Clamp(samples[i], 0f, maxMs) : 0f;
            var y = 14d - (ft / maxMs) * 12d;
            pts[i] = new Avalonia.Point(2d + i * stepX, y);
        }
        return pts;
    }

    [RelayCommand]
    private void ToggleGameHud()
    {
        GameHudSetupCompleted = true;
        GameHudEnabled = !GameHudEnabled;
        GameHudVisibilityRequested?.Invoke(this, new GameHudVisibilityRequestEventArgs(GameHudEnabled));
    }

    [RelayCommand]
    private void ShowGameHud()
    {
        GameHudSetupCompleted = true;
        GameHudEnabled = true;
        GameHudVisibilityRequested?.Invoke(this, new GameHudVisibilityRequestEventArgs(true));
    }

    [RelayCommand]
    private void HideGameHud()
    {
        GameHudSetupCompleted = true;
        GameHudEnabled = false;
        GameHudVisibilityRequested?.Invoke(this, new GameHudVisibilityRequestEventArgs(false));
    }

    [RelayCommand]
    private void SelectGameHudMode(string? mode)
    {
        GameHudSetupCompleted = true;
        switch (mode)
        {
            case "Off":
                GameHudAutoStartWithGame = false;
                GameHudEnabled = false;
                GameHudVisibilityRequested?.Invoke(this, new GameHudVisibilityRequestEventArgs(false));
                break;
            case "AlwaysOn":
                GameHudAutoStartWithGame = true;
                GameHudEnabled = true;
                GameHudVisibilityRequested?.Invoke(this, new GameHudVisibilityRequestEventArgs(true));
                break;
            default: // "AutoGame"
                GameHudAutoStartWithGame = true;
                GameHudEnabled = false;
                GameHudVisibilityRequested?.Invoke(this, new GameHudVisibilityRequestEventArgs(false));
                break;
        }

        NotifyGameHudModeChanged();
    }

    private void NotifyGameHudModeChanged()
    {
        OnPropertyChanged(nameof(GameHudMode));
        OnPropertyChanged(nameof(IsGameHudModeOff));
        OnPropertyChanged(nameof(IsGameHudModeAutoGame));
        OnPropertyChanged(nameof(IsGameHudModeAlwaysOn));
    }

    [RelayCommand]
    private void ToggleGameHudAutoStart()
    {
        GameHudSetupCompleted = true;
        GameHudAutoStartWithGame = !GameHudAutoStartWithGame;
    }

    [RelayCommand]
    private void SelectGameHudLayout(string? layout) =>
        SelectedGameHudLayout = layout is "Vertical" or "Diagnostic" ? layout : "Horizontal";

    [RelayCommand]
    private void SelectGameHudSize(string? size) =>
        SelectedGameHudSize = size is "Small" or "Large" ? size : "Standard";

    [RelayCommand]
    private void SelectGameHudPosition(string? position) =>
        SelectedGameHudPosition = position is "TopCenter" or "TopRight"
            ? position
            : "TopLeft";

    [RelayCommand]
    public void CycleGameHudPosition() =>
        SelectedGameHudPosition = SelectedGameHudPosition switch
        {
            "TopLeft" => "TopCenter",
            "TopCenter" => "TopRight",
            _ => "TopLeft",
        };

    [RelayCommand]
    public void CycleGameHudModuleOrder()
    {
        var current = GameOverlayPreferences.NormalizeModuleOrder(GameHudModuleOrder);
        GameHudModuleOrder = current switch
        {
            "Frame,Cpu,Gpu,Memory" => "Gpu,Cpu,Frame,Memory",
            "Gpu,Cpu,Frame,Memory" => "Cpu,Gpu,Memory,Frame",
            "Cpu,Gpu,Memory,Frame" => "Frame,Gpu,Cpu,Memory",
            _ => "Frame,Cpu,Gpu,Memory",
        };
    }

    public bool IsGameHudOpacity55 => GameHudOpacityPercent == 55;
    public bool IsGameHudOpacity78 => GameHudOpacityPercent == 78;
    public bool IsGameHudOpacity90 => GameHudOpacityPercent == 90;
    public bool HasAnyGameHudDevice => ShowGameHudCpu || ShowGameHudGpu || ShowGameHudMemory;

    [RelayCommand]
    private void ApplyGameHudMetricsPreset(string? preset)
    {
        switch (preset)
        {
            case "Minimal":
                ShowGameHudFps = true;
                ShowGameHudOnePercentLow = true;
                ShowGameHudFrameTime = false;
                ShowGameHudClock = false;
                ShowGameHudCpu = true;
                ShowGameHudGpu = true;
                ShowGameHudMemory = false;
                ShowGameHudUtilization = true;
                ShowGameHudTemperature = true;
                ShowGameHudFrequency = false;
                ShowGameHudPower = false;
                ShowGameHudFans = false;
                ShowGameHudVram = false;
                ShowGameHudMemoryDetails = false;
                ShowGameHudMemoryDataRate = false;
                break;
            case "Full":
                ShowGameHudFps = true;
                ShowGameHudOnePercentLow = true;
                ShowGameHudFrameTime = true;
                ShowGameHudClock = true;
                ShowGameHudCpu = true;
                ShowGameHudGpu = true;
                ShowGameHudMemory = true;
                ShowGameHudUtilization = true;
                ShowGameHudTemperature = true;
                ShowGameHudFrequency = true;
                ShowGameHudPower = true;
                ShowGameHudFans = true;
                ShowGameHudVram = true;
                ShowGameHudMemoryDetails = true;
                ShowGameHudMemoryDataRate = true;
                break;
            default: // "Core"
                ShowGameHudFps = true;
                ShowGameHudOnePercentLow = true;
                ShowGameHudFrameTime = true;
                ShowGameHudClock = false;
                ShowGameHudCpu = true;
                ShowGameHudGpu = true;
                ShowGameHudMemory = true;
                ShowGameHudUtilization = true;
                ShowGameHudTemperature = true;
                ShowGameHudFrequency = true;
                ShowGameHudPower = true;
                ShowGameHudFans = false;
                ShowGameHudVram = true;
                ShowGameHudMemoryDetails = false;
                ShowGameHudMemoryDataRate = false;
                break;
        }
    }

    [RelayCommand]
    private void SetGameHudOpacity(string? value)
    {
        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var opacity))
        {
            GameHudOpacityPercent = Math.Clamp(opacity, 45, 95);
        }
    }

    [RelayCommand]
    private void PreviewGameHud()
    {
        GameHudSetupCompleted = true;
        GameHudPreviewRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task RequestPresentMonAccessAsync()
    {
        var result = await _presentMonAccessService.RequestGrantAsync().ConfigureAwait(true);
        GameHudRuntimeState = result.State;
    }

    private void PersistGameHudChange()
    {
        if (!_initializingGameHud)
        {
            SavePreferences();
        }
    }

    partial void OnGameHudEnabledChanged(bool value)
    {
        OnPropertyChanged(nameof(GameHudEnabledText));
        OnPropertyChanged(nameof(IsGameHudManuallyHidden));
        NotifyGameHudModeChanged();
        PersistGameHudChange();
    }

    partial void OnGameHudAutoStartWithGameChanged(bool value)
    {
        OnPropertyChanged(nameof(GameHudAutoStartText));
        NotifyGameHudModeChanged();
        PersistGameHudChange();
    }

    partial void OnGameHudSetupCompletedChanged(bool value) => PersistGameHudChange();

    partial void OnSelectedGameHudLayoutChanged(string value)
    {
        OnPropertyChanged(nameof(IsGameHudHorizontal));
        OnPropertyChanged(nameof(IsGameHudVertical));
        OnPropertyChanged(nameof(IsGameHudDiagnostic));
        OnPropertyChanged(nameof(SelectedGameHudLayoutDescriptionText));
        NotifyGameHudSizing();
        PersistGameHudChange();
    }

    partial void OnSelectedGameHudSizeChanged(string value)
    {
        OnPropertyChanged(nameof(IsGameHudSmall));
        OnPropertyChanged(nameof(IsGameHudStandard));
        OnPropertyChanged(nameof(IsGameHudLarge));
        PersistGameHudChange();
    }

    partial void OnSelectedGameHudPositionChanged(string value)
    {
        OnPropertyChanged(nameof(IsGameHudTopLeft));
        OnPropertyChanged(nameof(IsGameHudTopCenter));
        OnPropertyChanged(nameof(IsGameHudTopRight));
        PersistGameHudChange();
    }

    partial void OnGameHudOpacityPercentChanged(int value)
    {
        OnPropertyChanged(nameof(HudOpacity));
        OnPropertyChanged(nameof(HudBackdropOpacity));
        OnPropertyChanged(nameof(IsGameHudOpacity55));
        OnPropertyChanged(nameof(IsGameHudOpacity78));
        OnPropertyChanged(nameof(IsGameHudOpacity90));
        PersistGameHudChange();
    }

    partial void OnShowGameHudPowerChanged(bool value)
    {
        NotifyGameHudHardwareValues();
        NotifyGameHudPresetStates();
        NotifyGameHudSizing();
        PersistGameHudChange();
    }

    partial void OnShowGameHudFansChanged(bool value)
    {
        NotifyGameHudHardwareValues();
        NotifyGameHudPresetStates();
        NotifyGameHudSizing();
        PersistGameHudChange();
    }

    partial void OnShowGameHudFpsChanged(bool value) => PersistGameHudSizingChange();
    partial void OnShowGameHudOnePercentLowChanged(bool value) => PersistGameHudSizingChange();
    partial void OnShowGameHudFrameTimeChanged(bool value) => PersistGameHudSizingChange();
    partial void OnShowGameHudCpuChanged(bool value) { OnPropertyChanged(nameof(HasAnyGameHudDevice)); PersistGameHudSizingChange(); }
    partial void OnShowGameHudGpuChanged(bool value) { OnPropertyChanged(nameof(HasAnyGameHudDevice)); PersistGameHudSizingChange(); }
    partial void OnShowGameHudMemoryChanged(bool value) { OnPropertyChanged(nameof(HasAnyGameHudDevice)); PersistGameHudSizingChange(); }
    partial void OnShowGameHudClockChanged(bool value) => PersistGameHudSizingChange();
    partial void OnGameHudAutoHideUnavailableChanged(bool value) => PersistGameHudChange();
    partial void OnGameHudAutoAdjustChanged(bool value) => PersistGameHudChange();
    partial void OnShowGameHudUtilizationChanged(bool value)
    {
        NotifyGameHudHardwareValues();
        NotifyGameHudPresetStates();
        NotifyGameHudSizing();
        PersistGameHudChange();
    }
    partial void OnShowGameHudTemperatureChanged(bool value)
    {
        NotifyGameHudHardwareValues();
        NotifyGameHudPresetStates();
        NotifyGameHudSizing();
        PersistGameHudChange();
    }
    partial void OnShowGameHudFrequencyChanged(bool value)
    {
        NotifyGameHudHardwareValues();
        NotifyGameHudPresetStates();
        NotifyGameHudSizing();
        PersistGameHudChange();
    }
    partial void OnShowGameHudMemoryDetailsChanged(bool value)
    {
        NotifyGameHudHardwareValues();
        NotifyGameHudPresetStates();
        NotifyGameHudSizing();
        PersistGameHudChange();
    }
    partial void OnShowGameHudMemoryDataRateChanged(bool value)
    {
        NotifyGameHudHardwareValues();
        NotifyGameHudPresetStates();
        NotifyGameHudSizing();
        PersistGameHudChange();
    }
    partial void OnGameHudIncludedProcessesChanged(string value)
    {
        OnPropertyChanged(nameof(GameHudProcessFilterStatusText));
        PersistGameHudChange();
    }
    partial void OnGameHudExcludedProcessesChanged(string value)
    {
        OnPropertyChanged(nameof(GameHudProcessFilterStatusText));
        PersistGameHudChange();
    }

    partial void OnGameHudRuntimeStateChanged(string value)
    {
        OnPropertyChanged(nameof(GameHudRuntimeStatusText));
        OnPropertyChanged(nameof(GameHudProcessFilterStatusText));
        OnPropertyChanged(nameof(HudRuntimeStateText));
    }

    partial void OnGameHudProcessNameChanged(string value)
    {
        OnPropertyChanged(nameof(GameHudRuntimeStatusText));
        OnPropertyChanged(nameof(HudProcessText));
    }

    partial void OnGameHudFpsChanged(double? value) => NotifyGameHudFrameValues();
    partial void OnGameHudOnePercentLowFpsChanged(double? value) => NotifyGameHudFrameValues();
    partial void OnGameHudFrameTimeMillisecondsChanged(double? value) => NotifyGameHudFrameValues();
    partial void OnGameHudP99FrameTimeMillisecondsChanged(double? value) => NotifyGameHudFrameValues();
    partial void OnGameHudPointOnePercentLowFpsChanged(double? value) => NotifyGameHudFrameValues();
    partial void OnShowGameHudVramChanged(bool value)
    {
        NotifyGameHudHardwareValues();
        PersistGameHudSizingChange();
    }

    partial void OnShowGameHudFrameTimeGraphChanged(bool value) => PersistGameHudSizingChange();
    partial void OnGameHudExcludeFromCaptureChanged(bool value) => PersistGameHudChange();
    partial void OnShowGameHudPresentModeChanged(bool value)
    {
        OnPropertyChanged(nameof(HudProcessText));
        PersistGameHudChange();
    }
    partial void OnGameHudModuleOrderChanged(string value)
    {
        OnPropertyChanged(nameof(GameHudModuleOrderDisplayText));
        PersistGameHudChange();
    }
    partial void OnGameHudEnableRtssBridgeChanged(bool value) => PersistGameHudChange();

    private void NotifyGameHudFrameValues()
    {
        OnPropertyChanged(nameof(HudClockText));
        OnPropertyChanged(nameof(HudFpsText));
        OnPropertyChanged(nameof(HudOnePercentLowText));
        OnPropertyChanged(nameof(HudFrameTimeText));
        OnPropertyChanged(nameof(HudFrameSummaryText));
        OnPropertyChanged(nameof(HudDiagnosticExtraText));
    }

    private void NotifyGameHudHardwareValues()
    {
        OnPropertyChanged(nameof(HudCpuText));
        OnPropertyChanged(nameof(HudGpuText));
        OnPropertyChanged(nameof(HudMemoryText));
        OnPropertyChanged(nameof(HudCpuDiagnosticText));
        OnPropertyChanged(nameof(HudGpuDiagnosticText));
        OnPropertyChanged(nameof(HudMemoryDiagnosticText));
        OnPropertyChanged(nameof(HudCpuUtilizationPartText));
        OnPropertyChanged(nameof(HudCpuTemperaturePartText));
        OnPropertyChanged(nameof(HudCpuFrequencyPartText));
        OnPropertyChanged(nameof(HudCpuPowerPartText));
        OnPropertyChanged(nameof(HudCpuFanPartText));
        OnPropertyChanged(nameof(HudGpuUtilizationPartText));
        OnPropertyChanged(nameof(HudGpuTemperaturePartText));
        OnPropertyChanged(nameof(HudGpuFrequencyPartText));
        OnPropertyChanged(nameof(HudGpuPowerPartText));
        OnPropertyChanged(nameof(HudGpuFanPartText));
        OnPropertyChanged(nameof(HudGpuVramPartText));
        OnPropertyChanged(nameof(HudDiagnosticExtraText));
        OnPropertyChanged(nameof(HudMemoryUtilizationPartText));
        OnPropertyChanged(nameof(HudMemoryDetailsPartText));
        OnPropertyChanged(nameof(HudMemoryDataRatePartText));
        OnPropertyChanged(nameof(HudCpuTemperatureBrush));
        OnPropertyChanged(nameof(HudGpuTemperatureBrush));
        OnPropertyChanged(nameof(HudMemoryUtilizationBrush));
        OnPropertyChanged(nameof(QuickOverviewMemoryRingBrush));
    }

    private static string HudPart(bool enabled, string value, bool hasPrevious) =>
        enabled ? $"{(hasPrevious ? "/" : string.Empty)}{value}" : string.Empty;

    private void NotifyGameHudPresentation()
    {
        NotifyGameHudFrameValues();
        NotifyGameHudHardwareValues();
        OnPropertyChanged(nameof(GameHudEnabledText));
        OnPropertyChanged(nameof(GameHudAutoStartText));
        OnPropertyChanged(nameof(HudProcessText));
        OnPropertyChanged(nameof(HudRuntimeStateText));
        OnPropertyChanged(nameof(GameHudRuntimeStatusText));
        OnPropertyChanged(nameof(SelectedGameHudLayoutDescriptionText));
        NotifyGameHudPresetStates();
    }

    private void NotifyGameHudPresetStates()
    {
        OnPropertyChanged(nameof(IsGameHudPresetMinimal));
        OnPropertyChanged(nameof(IsGameHudPresetCore));
        OnPropertyChanged(nameof(IsGameHudPresetFull));
    }

    private void PersistGameHudSizingChange()
    {
        NotifyGameHudPresetStates();
        NotifyGameHudSizing();
        PersistGameHudChange();
    }

    private void NotifyGameHudSizing()
    {
        OnPropertyChanged(nameof(HudPreviewDesignWidth));
        OnPropertyChanged(nameof(HudPreviewDesignHeight));
    }

    private static string FormatNullable(double? value, string format) =>
        value is double number && double.IsFinite(number)
            ? number.ToString(format, CultureInfo.InvariantCulture)
            : "--";

    private static string FormatHudClock(double megahertz) => megahertz >= 1000
        ? $"{megahertz / 1000:0.00}GHz"
        : $"{megahertz:0}MHz";

    private string FormatHudBytes(double bytes, string sensorId) => IsCurrentReading(sensorId)
        ? $"{bytes / 1024d / 1024d / 1024d:0.0}GB"
        : "--GB";

    private static string JoinHudParts(params string?[] values) =>
        string.Join(" / ", values.Where(static value => !string.IsNullOrWhiteSpace(value)));
}
