// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Contracts;

namespace HardwareDashboard.Application.Tests;

public sealed class TelemetryColorTokensTests
{
    [Fact]
    public void HardwareIdentityColors_AreUniqueAndVisiblySeparated()
    {
        var colors = new[]
        {
            TelemetryColorTokens.Cpu,
            TelemetryColorTokens.Gpu,
            TelemetryColorTokens.Memory,
            TelemetryColorTokens.Disk,
            TelemetryColorTokens.Network,
            TelemetryColorTokens.Fan,
            TelemetryColorTokens.Power,
        };

        Assert.Equal(colors.Length, colors.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        for (var first = 0; first < colors.Length; first++)
        {
            for (var second = first + 1; second < colors.Length; second++)
            {
                Assert.True(
                    RgbDistance(colors[first], colors[second]) >= 90d,
                    $"Telemetry colors are too similar: {colors[first]} / {colors[second]}");
            }
        }
    }

    [Fact]
    public void StateColors_DoNotReuseHardwareIdentityColors()
    {
        var hardware = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            TelemetryColorTokens.Cpu,
            TelemetryColorTokens.Gpu,
            TelemetryColorTokens.Memory,
            TelemetryColorTokens.Disk,
            TelemetryColorTokens.Network,
            TelemetryColorTokens.Fan,
            TelemetryColorTokens.Power,
        };

        Assert.DoesNotContain(TelemetryColorTokens.Healthy, hardware);
        Assert.DoesNotContain(TelemetryColorTokens.Warning, hardware);
        Assert.DoesNotContain(TelemetryColorTokens.Critical, hardware);
        Assert.DoesNotContain(TelemetryColorTokens.Unavailable, hardware);
    }

    private static double RgbDistance(string first, string second)
    {
        var left = Parse(first);
        var right = Parse(second);
        return Math.Sqrt(
            Math.Pow(left.R - right.R, 2) +
            Math.Pow(left.G - right.G, 2) +
            Math.Pow(left.B - right.B, 2));
    }

    private static (int R, int G, int B) Parse(string color) =>
        (Convert.ToInt32(color[1..3], 16), Convert.ToInt32(color[3..5], 16), Convert.ToInt32(color[5..7], 16));
}
