// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia.Media;
using HardwareDashboard.Contracts;

namespace HardwareDashboard.Overlay.Controls;

public static class GameHudSemanticPalette
{
    public static IBrush Normal { get; } = Brush.Parse(TelemetryColorTokens.Frame);

    public static IBrush Muted { get; } = Brush.Parse(TelemetryColorTokens.Unavailable);

    public static IBrush Warning { get; } = Brush.Parse(TelemetryColorTokens.Warning);

    public static IBrush Critical { get; } = Brush.Parse(TelemetryColorTokens.Critical);

    public static IBrush ForTemperature(double? celsius) => celsius switch
    {
        null => Muted,
        >= 85d => Critical,
        >= 75d => Warning,
        _ => Normal,
    };

    public static IBrush ForMemoryUtilization(double? percent) => percent switch
    {
        null => Muted,
        >= 90d => Critical,
        >= 75d => Warning,
        _ => Normal,
    };

    public static IBrush ForMemoryDetails(double? usedBytes, double? totalBytes) =>
        usedBytes is >= 0d && totalBytes is > 0d ? Normal : Muted;

    public static IBrush ForMemoryDataRate(double? megaTransfersPerSecond) =>
        megaTransfersPerSecond is > 0d ? Normal : Muted;

    public static string FormatPowerUnit(double? watts) =>
        watts is double value && double.IsFinite(value)
            ? value > 0 && value < 0.01d
                ? "<0.01W"
                : $"{value.ToString(value > 0 && value < 0.5d ? "0.##" : "0", System.Globalization.CultureInfo.InvariantCulture)}W"
            : "--W";
}
