// SPDX-License-Identifier: GPL-3.0-or-later

namespace HardwareDashboard.Application;

/// <summary>
/// Keeps dashboard labels tied to the sensor identity reported by firmware.
/// A generic motherboard or chassis fan must never be displayed as a CPU fan.
/// </summary>
internal static class FanTelemetryIdentity
{
    public static bool IsVerifiedCpuFan(string? sensorName)
    {
        if (string.IsNullOrWhiteSpace(sensorName))
        {
            return false;
        }

        var normalized = string.Concat(sensorName.Where(char.IsLetterOrDigit)).ToUpperInvariant();
        return normalized.Contains("CPUFAN", StringComparison.Ordinal) ||
               normalized.Contains("CPUOPT", StringComparison.Ordinal);
    }
}
