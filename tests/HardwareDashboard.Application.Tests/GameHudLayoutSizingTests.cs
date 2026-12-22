// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Overlay.Controls;
using Avalonia.Layout;

namespace HardwareDashboard.Application.Tests;

public sealed class GameHudLayoutSizingTests
{
    [Theory]
    [InlineData("TopLeft", HorizontalAlignment.Left)]
    [InlineData("TopCenter", HorizontalAlignment.Center)]
    [InlineData("TopRight", HorizontalAlignment.Right)]
    [InlineData("unknown", HorizontalAlignment.Left)]
    public void ContentAlignment_MatchesTheSelectedScreenAnchor(
        string position,
        HorizontalAlignment expected)
    {
        Assert.Equal(expected, GameHudLayoutSizing.ResolveContentAlignment(position));
    }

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
        Assert.InRange(compact, 650, 730);
        Assert.InRange(detailed, compact, 1320);

        var withVram = GameHudLayoutSizing.CalculateHorizontalWidth(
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
            showMemoryDataRate: true,
            showVram: true);
        Assert.True(withVram >= detailed + 120);
        Assert.InRange(withVram, detailed, 1560);
    }
}
