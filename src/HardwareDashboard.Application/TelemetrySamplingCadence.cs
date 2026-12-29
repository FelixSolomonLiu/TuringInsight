// SPDX-License-Identifier: GPL-3.0-or-later

namespace HardwareDashboard.Application;

/// <summary>
/// Separates the dashboard's requested update cadence from the minimum safe
/// collection cadence of Windows performance counters and native hardware
/// providers. A short UI interval must never turn into repeated PDH or driver
/// reads that make rate counters noisy or incomplete.
/// </summary>
public static class TelemetrySamplingCadence
{
    public static TimeSpan MinimumRealHardwareCollectionInterval { get; } = TimeSpan.FromSeconds(1);

    public static TimeSpan MinimumStorageHealthCollectionInterval { get; } = TimeSpan.FromSeconds(15);

    public static TimeSpan GetMinimumCollectionInterval(string providerId, TimeSpan requestedInterval)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        if (requestedInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(requestedInterval),
                requestedInterval,
                "Requested sampling interval must be positive.");
        }

        if (providerId == RuntimeStorageHealthTelemetryProvider.ProviderId)
        {
            return Max(requestedInterval, MinimumStorageHealthCollectionInterval);
        }

        return IsRealHardwareProvider(providerId)
            ? Max(requestedInterval, MinimumRealHardwareCollectionInterval)
            : requestedInterval;
    }

    public static TimeSpan GetEffectiveRealHardwareInterval(TimeSpan requestedInterval) =>
        GetMinimumCollectionInterval(RuntimeSystemTelemetryProvider.ProviderId, requestedInterval);

    private static bool IsRealHardwareProvider(string providerId) =>
        providerId is RuntimeSystemTelemetryProvider.ProviderId
            or RuntimeProcessorClockTelemetryProvider.ProviderId
            or RuntimeGpuTelemetryProvider.ProviderId
            or RuntimeMemoryModuleTelemetryProvider.ProviderId
            or RuntimeStorageTelemetryProvider.ProviderId
            or RuntimeStorageHealthTelemetryProvider.ProviderId
            or RuntimeLenovoLegionTelemetryProvider.ProviderId
            or RuntimeLibreHardwareMonitorProvider.ProviderId
            or LibreHardwareMonitorLoopbackProvider.ProviderId
            or LiquidctlExternalProvider.ProviderId
            or Linux.LinuxHwmonTelemetryProvider.ProviderId;

    private static TimeSpan Max(TimeSpan first, TimeSpan second) =>
        first >= second ? first : second;
}
