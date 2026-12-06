// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class TelemetryContinuityTrackerTests
{
    private static readonly DateTimeOffset Start =
        new(2026, 9, 22, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Observe_UsesExpectedIntervalWithoutTreatingNormalJitterAsGap()
    {
        var tracker = new TelemetryContinuityTracker();

        var initial = tracker.Observe(Start, TimeSpan.FromSeconds(1));
        var normal = tracker.Observe(Start.AddSeconds(4), TimeSpan.FromSeconds(1));

        Assert.Equal(TelemetryContinuityKind.Initial, initial.Kind);
        Assert.Equal(TelemetryContinuityKind.Continuous, normal.Kind);
        Assert.Equal(TimeSpan.FromSeconds(4), normal.Gap);
        Assert.Equal(TimeSpan.FromSeconds(15), normal.Threshold);
    }

    [Fact]
    public void Observe_ReportsGapButDoesNotClaimItsCause()
    {
        var tracker = new TelemetryContinuityTracker();
        tracker.Observe(Start, TimeSpan.FromSeconds(1));

        var gap = tracker.Observe(Start.AddMinutes(3), TimeSpan.FromSeconds(1));

        Assert.Equal(TelemetryContinuityKind.Gap, gap.Kind);
        Assert.Equal(TimeSpan.FromMinutes(3), gap.Gap);
    }

    [Fact]
    public void Observe_ReportsClockResetAndStartsNewBaseline()
    {
        var tracker = new TelemetryContinuityTracker();
        tracker.Observe(Start.AddMinutes(1), TimeSpan.FromSeconds(1));

        var reset = tracker.Observe(Start, TimeSpan.FromSeconds(1));
        var next = tracker.Observe(Start.AddSeconds(1), TimeSpan.FromSeconds(1));

        Assert.Equal(TelemetryContinuityKind.ClockReset, reset.Kind);
        Assert.Equal(TelemetryContinuityKind.Continuous, next.Kind);
    }

    [Fact]
    public void Reset_MakesTheNextSampleANewBaseline()
    {
        var tracker = new TelemetryContinuityTracker();
        tracker.Observe(Start, TimeSpan.FromSeconds(1));

        tracker.Reset();
        var afterResume = tracker.Observe(Start.AddHours(3), TimeSpan.FromSeconds(1));

        Assert.Equal(TelemetryContinuityKind.Initial, afterResume.Kind);
    }

    [Fact]
    public void Observe_RejectsMissingTimestampOrInvalidInterval()
    {
        var tracker = new TelemetryContinuityTracker();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            tracker.Observe(DateTimeOffset.MinValue, TimeSpan.FromSeconds(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            tracker.Observe(Start, TimeSpan.Zero));
    }
}
