// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Overlay.Controls;

namespace HardwareDashboard.Application.Tests;

public sealed class GameHudLayoutSizingTests
{
    [Fact]
    public void HorizontalWidth_ShrinksWhenOptionalHardwareFieldsAreDisabled()
    {
        var compact = GameHudLayoutSizing.CalculateHorizontalWidth(
            showClock: true,
            showFps: true,
            showOnePercentLow: true,
            showFrameTime: false,
            showCpu: true,
            showGpu: true,
            showMemory: true,
            showUtilization: true,
            showTemperature: true,
            showFrequency: true,
            showPower: false,
            showFans: false,
            showMemoryDetails: false,
            showMemoryDataRate: false);
        var detailed = GameHudLayoutSizing.CalculateHorizontalWidth(
            showClock: true,
            showFps: true,
            showOnePercentLow: true,
            showFrameTime: true,
            showCpu: true,
            showGpu: true,
            showMemory: true,
            showUtilization: true,
            showTemperature: true,
            showFrequency: true,
            showPower: true,
            showFans: true,
            showMemoryDetails: true,
            showMemoryDataRate: true);

        Assert.True(detailed > compact + 250);
        Assert.InRange(compact, 700, 1050);
        Assert.InRange(detailed, compact, 1320);
    }
}
