// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class LiveLoadChartProjectorTests
{
    [Fact]
    public void SelectRenderIndices_CapsColumnsWhilePreservingBothEndpoints()
    {
        var indices = LiveLoadChartProjector.SelectRenderIndices(1_000);

        Assert.Equal(LiveLoadChartProjector.MaximumRenderedPoints, indices.Count);
        Assert.Equal(0, indices[0]);
        Assert.Equal(999, indices[^1]);
        Assert.All(indices.Zip(indices.Skip(1)), pair => Assert.True(pair.Second > pair.First));
    }

    [Fact]
    public void ToPercentPoints_UsesActualValuesAndDoesNotTurnMissingReadingIntoZero()
    {
        double?[] values = [0d, null, 125d];
        var points = LiveLoadChartProjector.ToPercentPoints(values, [0, 1, 2]);

        Assert.Equal(2, points.Count);
        Assert.Equal(0d, points[0].X);
        Assert.Equal(210d, points[0].Y);
        Assert.Equal(1_000d, points[1].X);
        Assert.Equal(10d, points[1].Y);
    }

    [Theory]
    [InlineData(-1d, 0)]
    [InlineData(0d, 0)]
    [InlineData(0.5d, 2)]
    [InlineData(1d, 4)]
    [InlineData(2d, 4)]
    public void SelectRenderColumn_ClampsAndSnapsToAStableColumn(double normalizedX, int expected)
    {
        Assert.Equal(expected, LiveLoadChartProjector.SelectRenderColumn(normalizedX, 5));
    }
}
