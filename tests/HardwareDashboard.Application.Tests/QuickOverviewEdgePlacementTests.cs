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

    [Theory]
    [InlineData(1366, 768, 1.0, 136, 144)]
    [InlineData(1920, 1080, 1.25, 136, 180)]
    [InlineData(2560, 1440, 1.5, 152, 216)]
    [InlineData(3840, 2160, 2.0, 152, 288)]
    public void RightHandle_KeepsOsEnforcedMinWidthStrictlyInsideWorkingArea(
        int width, int height, double scale, int osMinWidth, int handleHeight)
    {
        var area = new PixelRect(0, 0, width, height - 40);
        var expectedWidth = (int)Math.Ceiling(22d * scale);
        Assert.True(QuickOverviewEdgePlacement.ShouldAdoptCollapsedSize(osMinWidth, expectedWidth, area.Width));

        var position = QuickOverviewEdgePlacement.Calculate(
            area, new PixelSize(osMinWidth, handleHeight), "Right", 0.5d, 0);

        Assert.True(position.X >= area.X);
        Assert.True(position.X + osMinWidth <= area.Right);
        Assert.True(position.Y >= area.Y);
        Assert.True(position.Y + handleHeight <= area.Bottom);
    }

    [Fact]
    public void ClampToWorkingArea_RecoversOffscreenPositionAfterMonitorDisconnect()
    {
        var primary = new PixelRect(0, 0, 1920, 1040);
        var size = new PixelSize(136, 144);

        var clampedFromDisconnectedRight = QuickOverviewEdgePlacement.ClampToWorkingArea(
            primary, size, new PixelPoint(3800, 200));
        var clampedFromDisconnectedLeft = QuickOverviewEdgePlacement.ClampToWorkingArea(
            primary, size, new PixelPoint(-2500, -400));

        Assert.Equal(new PixelPoint(1784, 200), clampedFromDisconnectedRight);
        Assert.Equal(new PixelPoint(0, 0), clampedFromDisconnectedLeft);
    }

    [Fact]
    public void ShouldAdoptCollapsedSize_RejectsExpandedPanelSizes()
    {
        Assert.False(QuickOverviewEdgePlacement.ShouldAdoptCollapsedSize(640, 22, 1920));
        Assert.False(QuickOverviewEdgePlacement.ShouldAdoptCollapsedSize(0, 22, 1920));
        Assert.False(QuickOverviewEdgePlacement.ShouldAdoptCollapsedSize(1000, 22, 1920));
    }
}
