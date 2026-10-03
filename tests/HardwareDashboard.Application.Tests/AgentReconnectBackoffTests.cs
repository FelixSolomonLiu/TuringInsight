// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class AgentReconnectBackoffTests
{
    [Fact]
    public void RecordFailure_UsesBoundedExponentialSchedule()
    {
        var now = new DateTimeOffset(2026, 9, 29, 1, 2, 3, TimeSpan.Zero);
        var backoff = new AgentReconnectBackoff(
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(4));

        Assert.Equal(TimeSpan.FromSeconds(1), backoff.RecordFailure(now));
        Assert.False(backoff.CanAttempt(now + TimeSpan.FromMilliseconds(999)));
        Assert.True(backoff.CanAttempt(now + TimeSpan.FromSeconds(1)));
        Assert.Equal(TimeSpan.FromSeconds(2), backoff.RecordFailure(now + TimeSpan.FromSeconds(1)));
        Assert.Equal(TimeSpan.FromSeconds(4), backoff.RecordFailure(now + TimeSpan.FromSeconds(3)));
        Assert.Equal(TimeSpan.FromSeconds(4), backoff.RecordFailure(now + TimeSpan.FromSeconds(7)));
    }

    [Fact]
    public void Reset_AllowsImmediateAttemptAndClearsFailureCount()
    {
        var now = new DateTimeOffset(2026, 9, 29, 1, 2, 3, TimeSpan.Zero);
        var backoff = new AgentReconnectBackoff();
        backoff.RecordFailure(now);

        backoff.Reset();

        Assert.Equal(0, backoff.FailureCount);
        Assert.True(backoff.CanAttempt(now));
    }
}
