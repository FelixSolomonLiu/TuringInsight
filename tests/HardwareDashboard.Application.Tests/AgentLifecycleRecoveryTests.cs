// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class AgentLifecycleRecoveryTests
{
    [Fact]
    public void Failure_SchedulesOnlyOneBackedOffRecoveryUntilAttemptBegins()
    {
        var recovery = new AgentLifecycleRecovery(
            new AgentReconnectBackoff(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(8)));
        var now = new DateTimeOffset(2026, 10, 13, 0, 0, 0, TimeSpan.Zero);

        Assert.True(recovery.TryScheduleAfterFailure(now, out var firstDelay));
        Assert.Equal(TimeSpan.FromSeconds(2), firstDelay);
        Assert.False(recovery.TryScheduleAfterFailure(now, out var duplicateDelay));
        Assert.Equal(TimeSpan.Zero, duplicateDelay);

        recovery.BeginRecoveryAttempt();
        Assert.True(recovery.TryScheduleAfterFailure(now, out var secondDelay));
        Assert.Equal(TimeSpan.FromSeconds(4), secondDelay);
    }

    [Fact]
    public void PipeTimeout_AllowsReconnectBeforeReplacingAgent()
    {
        var recovery = new AgentLifecycleRecovery(
            new AgentReconnectBackoff(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(8)));

        Assert.False(recovery.RecordPipeFailure());
        Assert.False(recovery.RecordPipeFailure());
        recovery.RecordHealthyFrame();
        Assert.False(recovery.RecordPipeFailure());
        Assert.False(recovery.RecordPipeFailure());
        Assert.True(recovery.RecordPipeFailure());
        recovery.RecordConnected();
        Assert.False(recovery.RecordPipeFailure());
    }
}
