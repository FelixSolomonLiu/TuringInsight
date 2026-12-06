// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class QuickOverviewEdgePlacementTests
{
    private static readonly PixelRect WorkingArea = new(0, 0, 1920, 1080);
    private static readonly PixelSize VerticalHandle = new(10, 72);

    [Fact]
    public void RightHandle_SitsFlushWithTheVisibleWorkingArea()
    {
        var position = QuickOverviewEdgePlacement.Calculate(
            WorkingArea, VerticalHandle, "Right", 0.18d, 0);

        Assert.Equal(1910, position.X);
        Assert.Equal(181, position.Y);
        Assert.Equal(0, WorkingArea.Right - (position.X + VerticalHandle.Width));
    }

    [Fact]
    public void LeftAndTopHandles_SitFlushWithTheVisibleWorkingArea()
    {
        var left = QuickOverviewEdgePlacement.Calculate(
            WorkingArea, VerticalHandle, "Left", 0.5d, 0);
        var top = QuickOverviewEdgePlacement.Calculate(
            WorkingArea, new PixelSize(72, 10), "Top", 0.5d, 0);

        Assert.Equal(0, left.X);
        Assert.Equal(0, top.Y);
        Assert.Equal(924, top.X);
    }

    [Fact]
    public void Placement_SupportsNegativeMultiMonitorCoordinatesAndClampsOffset()
    {
        var area = new PixelRect(-2560, -180, 2560, 1440);
        var position = QuickOverviewEdgePlacement.Calculate(
            area, VerticalHandle, "Right", 2d, 0);

        Assert.Equal(-10, position.X);
        Assert.Equal(1188, position.Y);
    }
}
