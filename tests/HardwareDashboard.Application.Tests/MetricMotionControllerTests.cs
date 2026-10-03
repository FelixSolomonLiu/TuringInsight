// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Overlay.Animation;

namespace HardwareDashboard.Application.Tests;

public sealed class MetricMotionControllerTests
{
    [Theory]
    [InlineData(0, 10, -1, 0)]
    [InlineData(0, 10, 0, 0)]
    [InlineData(0, 10, 0.5, 8.75)]
    [InlineData(0, 10, 1, 10)]
    [InlineData(0, 10, 2, 10)]
    public void Interpolate_UsesClampedEaseOutCubic(
        double start,
        double target,
        double progress,
        double expected)
    {
        Assert.Equal(expected, MetricMotionController.Interpolate(start, target, progress), 6);
    }

    [Fact]
    public void Interpolate_IsMonotonicAndRetargetable()
    {
        var firstLeg = MetricMotionController.Interpolate(20, 80, 0.4);
        var redirected = MetricMotionController.Interpolate(firstLeg, 30, 0.5);

        Assert.InRange(firstLeg, 20, 80);
        Assert.InRange(redirected, 30, firstLeg);
        Assert.True(redirected < firstLeg);
    }

    [Theory]
    [InlineData("Readable", 1000, 1000, 1000)]
    [InlineData("Balanced", 500, 750, 1000)]
    [InlineData("Realtime", 250, 250, 250)]
    [InlineData("unknown", 500, 750, 1000)]
    public void ReadoutProfiles_SeparateFastMediumAndSlowPresentation(
        string name,
        int fastMilliseconds,
        int mediumMilliseconds,
        int slowMilliseconds)
    {
        var profile = MetricReadoutProfile.Resolve(name);

        Assert.Equal(fastMilliseconds, profile.FastInterval.TotalMilliseconds);
        Assert.Equal(mediumMilliseconds, profile.MediumInterval.TotalMilliseconds);
        Assert.Equal(slowMilliseconds, profile.SlowInterval.TotalMilliseconds);
    }

    [Fact]
    public void ReadoutCadence_HoldsUntilIntervalButUrgentValuesBypassIt()
    {
        Assert.False(MetricReadoutController.ShouldPresent(
            TimeSpan.FromMilliseconds(499),
            TimeSpan.FromMilliseconds(500),
            urgent: false));
        Assert.True(MetricReadoutController.ShouldPresent(
            TimeSpan.FromMilliseconds(500),
            TimeSpan.FromMilliseconds(500),
            urgent: false));
        Assert.True(MetricReadoutController.ShouldPresent(
            TimeSpan.Zero,
            TimeSpan.FromSeconds(1),
            urgent: true));
    }
}
