// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.CompilerServices;
using LibreHardwareMonitor.PawnIo;

namespace HardwareDashboard.Application;

/// <summary>
/// Read-only prerequisite check for optional low-level local sensors. The check only consults
/// LibreHardwareMonitor's installed-driver marker; it never installs, loads, or configures a
/// driver and never requests elevation.
/// </summary>
public sealed record LocalSensorAccessReadiness(
    bool IsSupportedPlatform,
    bool IsHardwareAccessDriverDetected,
    string Status,
    string Diagnostic);

public static class LocalSensorAccessReadinessProbe
{
    public static LocalSensorAccessReadiness Inspect()
    {
        if (!OperatingSystem.IsWindows())
        {
            return new LocalSensorAccessReadiness(
                false,
                false,
                "NOT APPLICABLE",
                "Direct LibreHardwareMonitor sensors are available only on Windows.");
        }

        try
        {
            if (IsPawnIoInstalledWindows())
            {
                return new LocalSensorAccessReadiness(
                    true,
                    true,
                    "DRIVER DETECTED",
                    "The optional hardware-access driver is detected. A CPU temperature still requires a sensor exposed by the firmware and an allowed read path.");
            }

            return new LocalSensorAccessReadiness(
                true,
                false,
                "DRIVER NOT DETECTED",
                "The optional PawnIO hardware-access driver is not detected. CPU package temperature may remain unavailable until a compatible driver is user-approved and the read-only Agent is authorized.");
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or System.Security.SecurityException
            or TypeInitializationException)
        {
            return new LocalSensorAccessReadiness(
                true,
                false,
                "DRIVER CHECK FAILED",
                $"The optional hardware-access driver could not be checked ({exception.GetType().Name}).");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsPawnIoInstalledWindows() => PawnIo.IsInstalled;
}
