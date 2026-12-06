// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class TaskbarOverviewPlacementTests
{
    [Theory]
    [InlineData(1.0, 640, 558)]
    [InlineData(1.25, 594, 430)]
    [InlineData(1.5, 547, 303)]
    public void BottomTray_KeepsFlyoutAboveTaskbarAtDpiScales(
        double scale, int expectedX, int expectedY)
    {
        var monitor = new PixelRect(0, 0, 1920, 1080);
        var work = new PixelRect(0, 0, 1920, 1076);
        var size = new PixelSize((int)Math.Ceiling(372 * scale), (int)Math.Ceiling(510 * scale));

        var position = TaskbarOverviewPlacement.Calculate(
            monitor, work, new PixelPoint(826, 1078), size);

        Assert.Equal(expectedX, position.X);
        Assert.Equal(expectedY, position.Y);
        Assert.True(position.Y + size.Height <= work.Bottom);
    }

    [Fact]
    public void LeftAndRightTaskbars_PlaceFlyoutOnTheWorkAreaSide()
    {
        var monitor = new PixelRect(0, 0, 1920, 1080);
        var size = new PixelSize(372, 412);

        var left = TaskbarOverviewPlacement.Calculate(
            monitor, new PixelRect(54, 0, 1866, 1080), new PixelPoint(20, 480), size);
        var right = TaskbarOverviewPlacement.Calculate(
            monitor, new PixelRect(0, 0, 1866, 1080), new PixelPoint(1900, 480), size);

        Assert.Equal(62, left.X);
        Assert.Equal(1486, right.X);
        Assert.Equal(274, left.Y);
        Assert.Equal(274, right.Y);
    }

    [Fact]
    public void TopTaskbarAndNegativeMonitorCoordinates_AreHandled()
    {
        var monitor = new PixelRect(-2560, -180, 2560, 1440);
        var work = new PixelRect(-2560, -132, 2560, 1392);
        var size = new PixelSize(558, 618);

        var result = TaskbarOverviewPlacement.Calculate(
            monitor, work, new PixelPoint(-80, -160), size);

        Assert.Equal(-558, result.X);
        Assert.Equal(-124, result.Y);
    }
}
