// SPDX-License-Identifier: GPL-3.0-or-later

namespace HardwareDashboard.UI.Services;

/// <summary>
/// Prevents a broken or permission-denied Agent from causing a tight restart/UAC
/// loop. A successful snapshot resets the schedule immediately.
/// </summary>
public sealed class AgentReconnectBackoff
{
    private readonly TimeSpan _minimumDelay;
    private readonly TimeSpan _maximumDelay;
    private DateTimeOffset _nextAttemptAt = DateTimeOffset.MinValue;
    private int _failureCount;

    public AgentReconnectBackoff(TimeSpan? minimumDelay = null, TimeSpan? maximumDelay = null)
    {
        _minimumDelay = minimumDelay ?? TimeSpan.FromSeconds(1);
        _maximumDelay = maximumDelay ?? TimeSpan.FromSeconds(30);
        if (_minimumDelay <= TimeSpan.Zero || _maximumDelay < _minimumDelay)
        {
            throw new ArgumentOutOfRangeException(nameof(minimumDelay));
        }
    }

    public int FailureCount => _failureCount;

    public DateTimeOffset NextAttemptAt => _nextAttemptAt;

    public bool CanAttempt(DateTimeOffset now) => now >= _nextAttemptAt;

    public TimeSpan RecordFailure(DateTimeOffset now)
    {
        _failureCount = Math.Min(_failureCount + 1, 30);
        var multiplier = Math.Pow(2d, Math.Min(_failureCount - 1, 20));
        var delayTicks = Math.Min(
            _maximumDelay.Ticks,
            (long)Math.Ceiling(_minimumDelay.Ticks * multiplier));
        var delay = TimeSpan.FromTicks(delayTicks);
        _nextAttemptAt = now + delay;
        return delay;
    }

    public void Reset()
    {
        _failureCount = 0;
        _nextAttemptAt = DateTimeOffset.MinValue;
    }
}
