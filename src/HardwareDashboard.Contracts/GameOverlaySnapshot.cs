// SPDX-License-Identifier: GPL-3.0-or-later

namespace HardwareDashboard.Contracts;

/// <summary>
/// Versioned, display-only snapshot sent from the dashboard process to the
/// isolated game HUD. Nullable readings mean "not exposed"; zero is always a
/// real zero and is never used as a missing-data sentinel.
/// </summary>
public sealed record GameOverlaySnapshot(
    int ProtocolVersion,
    DateTimeOffset CapturedAt,
    bool Visible,
    string RuntimeState,
    string ProcessName,
    int ProcessId,
    int TargetLeft,
    int TargetTop,
    int TargetWidth,
    int TargetHeight,
    string Layout,
    string Size,
    string Position,
    double Opacity,
    bool ShowFps,
    bool ShowOnePercentLow,
    bool ShowFrameTime,
    bool ShowCpu,
    bool ShowGpu,
    bool ShowMemory,
    bool ShowPower,
    bool ShowFans,
    bool ShowClock,
    bool AutoAdjust,
    string MotionProfile,
    bool ShowUtilization,
    bool ShowTemperature,
    bool ShowFrequency,
    bool ShowMemoryDetails,
    bool ShowMemoryDataRate,
    double? Fps,
    double? OnePercentLowFps,
    double? FrameTimeMilliseconds,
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
    bool ShowVram = false,
    double? GpuMemoryUsedBytes = null,
    double? GpuMemoryCapacityBytes = null,
    double? P99FrameTimeMilliseconds = null,
    double? PointOnePercentLowFps = null,
    int? SessionDurationSeconds = null,
    bool ShowFrameTimeGraph = false,
    bool ExcludeFromCapture = false,
    bool ShowPresentMode = true,
    string ModuleOrder = "Frame,Cpu,Gpu,Memory",
    float[]? FrameTimeHistoryMs = null,
    string? PresentMode = null,
    double? GpuBusyMilliseconds = null)
{
    public const int CurrentProtocolVersion = 4;
}
