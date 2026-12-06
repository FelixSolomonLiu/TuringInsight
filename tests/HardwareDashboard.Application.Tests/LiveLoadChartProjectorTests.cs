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
    public void SelectRenderIndices_MultiSeriesRetainsBriefExtremaFromEveryLine()
    {
        var cpu = Enumerable.Repeat<double?>(10d, 1_000).ToArray();
        var gpu = Enumerable.Repeat<double?>(20d, 1_000).ToArray();
        cpu[417] = 99d;
        gpu[733] = 1d;

        var indices = LiveLoadChartProjector.SelectRenderIndices(
            new IReadOnlyList<double?>[] { cpu, gpu }, maximumRenderedPoints: 180);

        Assert.True(indices.Count <= 180);
        Assert.Contains(417, indices);
        Assert.Contains(733, indices);
        Assert.Equal(0, indices[0]);
        Assert.Equal(999, indices[^1]);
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

    [Fact]
    public void TimedPlot_LeavesARealGapAndHoverChoosesTheNearestTimestamp()
    {
        var end = DateTimeOffset.UnixEpoch.AddHours(1);
        DateTimeOffset[] timestamps = [end.AddSeconds(-50), end.AddSeconds(-49), end.AddSeconds(-2), end];
        var window = TimeSpan.FromMinutes(1);
        var points = LiveLoadChartProjector.ToTimedPercentPoints(
            [10, 20, 30, 40], timestamps, [false, false, true, false], [0, 1, 2, 3], window);

        Assert.Equal(5, points.Count);
        Assert.Equal(1_000d / 6d, points[0].X, precision: 8);
        Assert.True(double.IsNaN(points[2].X));
        Assert.Equal(1_000d, points[^1].X);
        Assert.Equal(1, LiveLoadChartProjector.SelectRenderColumn(0.3d, timestamps, [0, 1, 2, 3], window));
        Assert.Equal(2, LiveLoadChartProjector.SelectRenderColumn(0.8d, timestamps, [0, 1, 2, 3], window));
    }

    [Fact]
    public void TimedPlot_BreaksForMissingReadingEvenIfItsColumnWasDownsampled()
    {
        var end = DateTimeOffset.UnixEpoch.AddHours(1);
        var points = LiveLoadChartProjector.ToTimedPercentPoints(
            [10, null, 20], [end.AddSeconds(-2), end.AddSeconds(-1), end],
            [false, false, false], [0, 2], TimeSpan.FromMinutes(1));

        Assert.Equal(3, points.Count);
        Assert.True(double.IsNaN(points[1].X));
    }
}
