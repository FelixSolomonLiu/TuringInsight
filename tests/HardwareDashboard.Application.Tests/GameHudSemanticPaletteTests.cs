// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Overlay.Controls;

namespace HardwareDashboard.Application.Tests;

public sealed class GameHudSemanticPaletteTests
{
    [Theory]
    [InlineData(74.9, "Normal")]
    [InlineData(75, "Warning")]
    [InlineData(84.9, "Warning")]
    [InlineData(85, "Critical")]
    public void Temperature_UsesSemanticThresholds(double value, string expected)
    {
        var brush = GameHudSemanticPalette.ForTemperature(value);

        Assert.Same(BrushByName(expected), brush);
    }

    [Theory]
    [InlineData(74.9, "Normal")]
    [InlineData(75, "Warning")]
    [InlineData(89.9, "Warning")]
    [InlineData(90, "Critical")]
    public void MemoryUtilization_UsesSemanticThresholds(double value, string expected)
    {
        var brush = GameHudSemanticPalette.ForMemoryUtilization(value);

        Assert.Same(BrushByName(expected), brush);
    }

    [Fact]
    public void MissingReading_IsMutedInsteadOfReportingAnAlert()
    {
        Assert.Same(GameHudSemanticPalette.Muted, GameHudSemanticPalette.ForTemperature(null));
        Assert.Same(GameHudSemanticPalette.Muted, GameHudSemanticPalette.ForMemoryUtilization(null));
    }

    private static object BrushByName(string name) => name switch
    {
        "Warning" => GameHudSemanticPalette.Warning,
        "Critical" => GameHudSemanticPalette.Critical,
        _ => GameHudSemanticPalette.Normal,
    };
}
