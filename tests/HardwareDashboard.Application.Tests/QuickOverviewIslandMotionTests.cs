// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class QuickOverviewIslandMotionTests
{
    [Fact]
    public void Opening_WaitsUntilTheShellCanShowWholeCards()
    {
        var hidden = QuickOverviewIslandMotion.Hidden(480d, 630d, -125d);
        var start = QuickOverviewIslandMotion.Opening(0d, hidden);
        var middle = QuickOverviewIslandMotion.Opening(0.50d, hidden);
        var nearEnd = QuickOverviewIslandMotion.Opening(0.80d, hidden);
        var end = QuickOverviewIslandMotion.Opening(1d, hidden);

        Assert.Equal(hidden, start);
        Assert.InRange(middle.NormalScale, hidden.NormalScale, 1d);
        var normalProgress = (middle.NormalScale - hidden.NormalScale) / (1d - hidden.NormalScale);
        var crossProgress = (middle.CrossScale - hidden.CrossScale) / (1d - hidden.CrossScale);
        Assert.True(crossProgress < normalProgress * 0.7d,
            "The island should grow inward before it becomes a tall empty panel.");
        Assert.InRange(crossProgress, 0d, 0.05d);
        Assert.InRange(QuickOverviewIslandMotion.PreviewOpacity(middle, hidden), 0.85d, 1d);
        Assert.Equal(0d, QuickOverviewIslandMotion.PreviewOpacity(end, hidden));
        Assert.Equal(0d, middle.ContentOpacity);
        Assert.InRange(nearEnd.ContentOpacity, 0d, 0.25d);
        Assert.True(nearEnd.NormalScale < 1d);
        Assert.Equal(QuickOverviewIslandMotion.Shown, end);
    }

    [Fact]
    public void Closing_IsTheExactReverseOfTheFullOpening()
    {
        var hidden = QuickOverviewIslandMotion.Hidden(480d, 630d, 125d);
        for (var step = 0; step <= 100; step++)
        {
            var fraction = step / 100d;
            Assert.Equal(QuickOverviewIslandMotion.Opening(1d - fraction, hidden),
                QuickOverviewIslandMotion.Closing(fraction, QuickOverviewIslandMotion.Shown, hidden));
        }
    }

    [Fact]
    public void ReversingMidClose_StartsFromCurrentFrameWithoutJump()
    {
        var hidden = QuickOverviewIslandMotion.Hidden(630d, 480d, -80d);
        var interrupted = QuickOverviewIslandMotion.Closing(
            0.46d, QuickOverviewIslandMotion.Shown, hidden);
        Assert.Equal(interrupted, QuickOverviewIslandMotion.Opening(0d, interrupted));

        for (var index = 0; index <= 100; index++)
        {
            var frame = QuickOverviewIslandMotion.Opening(index / 100d, interrupted);
            Assert.InRange(frame.NormalScale, hidden.NormalScale, 1d);
            Assert.InRange(frame.CrossScale, hidden.CrossScale, 1d);
            Assert.InRange(frame.ContentOpacity, 0d, 1d);
        }
    }

    [Fact]
    public void RoundedCapsule_GraduallyBecomesSheetCorner()
    {
        var hidden = QuickOverviewIslandMotion.Hidden(480d, 630d, 0d);
        var middle = QuickOverviewIslandMotion.Opening(0.45d, hidden);
        Assert.Equal(240d, QuickOverviewIslandMotion.CornerRadius(hidden, hidden));
        Assert.InRange(QuickOverviewIslandMotion.CornerRadius(middle, hidden), 200d, 240d);
        Assert.InRange(QuickOverviewIslandMotion.CornerRadius(
            QuickOverviewIslandMotion.Opening(0.80d, hidden), hidden), 15d, 100d);
        Assert.Equal(12d, QuickOverviewIslandMotion.CornerRadius(
            QuickOverviewIslandMotion.Shown, hidden));
    }

    [Theory]
    [InlineData(22d, 144d)]
    [InlineData(26d, 80d)]
    public void Hidden_UsesSelectedEdgeHandleDimensions(double normal, double cross)
    {
        var hidden = QuickOverviewIslandMotion.Hidden(580d, 752d, 0d, normal, cross);

        Assert.Equal(normal / 580d, hidden.NormalScale, 6);
        Assert.Equal(cross / 752d, hidden.CrossScale, 6);
    }
}
