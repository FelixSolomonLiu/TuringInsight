using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class QuickOverviewHoverDwellTests
{
    [Fact]
    public void PassingOverEdgeDoesNotExpandBeforeFullDwell()
    {
        var clock = new ManualClock();
        var dwell = new QuickOverviewHoverDwell(clock);
        dwell.Start();
        clock.Milliseconds = 130;
        Assert.False(dwell.IsReady(600));
        clock.Milliseconds = 599;
        Assert.False(dwell.IsReady(600));
        clock.Milliseconds = 600;
        Assert.True(dwell.IsReady(600));
    }

    [Fact]
    public void LeavingCancelsAndReentryRequiresANewFullVisit()
    {
        var clock = new ManualClock();
        var dwell = new QuickOverviewHoverDwell(clock);
        dwell.Start();
        clock.Milliseconds = 500;
        dwell.Cancel();
        clock.Milliseconds = 1000;
        Assert.False(dwell.IsReady(600));
        dwell.Start();
        clock.Milliseconds = 1599;
        Assert.False(dwell.IsReady(600));
        clock.Milliseconds = 1600;
        Assert.True(dwell.IsReady(600));
    }

    [Fact]
    public void RepeatedEnterDoesNotRestartAnUninterruptedVisit()
    {
        var clock = new ManualClock();
        var dwell = new QuickOverviewHoverDwell(clock);
        dwell.Start();
        clock.Milliseconds = 300;
        dwell.Start();
        clock.Milliseconds = 600;
        Assert.True(dwell.IsReady(600));
        Assert.False(dwell.IsReady(1000));
    }

    private sealed class ManualClock : TimeProvider
    {
        public long Milliseconds { get; set; }
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Milliseconds;
    }
}
