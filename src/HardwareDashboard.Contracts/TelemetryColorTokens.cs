// SPDX-License-Identifier: GPL-3.0-or-later

namespace HardwareDashboard.Contracts;

/// <summary>
/// Product-wide telemetry and state colors. Theme palettes may change surfaces
/// and interaction accents, but these identities stay stable everywhere.
/// </summary>
public static class TelemetryColorTokens
{
    public const string Cpu = "#00D9FF";
    public const string Gpu = "#B66CFF";
    public const string Memory = "#7CFF6B";
    public const string Disk = "#FF8A34";
    public const string Network = "#66A4FF";
    public const string Fan = "#FF4FA3";
    public const string Power = "#FFE066";
    public const string Frame = "#F4F7FB";

    public const string Healthy = "#45E6A8";
    public const string Warning = "#FFB020";
    public const string Critical = "#FF3B5C";
    public const string Unavailable = "#718590";
}
