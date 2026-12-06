// SPDX-License-Identifier: GPL-3.0-or-later

namespace HardwareDashboard.UI.Services;

/// <summary>
/// Detects acquisition discontinuities without guessing their cause. A long gap
/// can be caused by sleep, a debugger pause, a provider restart, or a busy host;
/// callers must label it as a telemetry gap rather than claiming a sleep event.
/// </summary>
public sealed class TelemetryContinuityTracker
{
    private DateTimeOffset? _previousCapturedAt;

    /// <summary>
    /// Starts a fresh acquisition baseline after an observed platform resume or a
    /// deliberate provider restart. This avoids drawing a false trend segment
    /// across a period in which the machine was suspended.
    /// </summary>
    public void Reset() => _previousCapturedAt = null;

    public TelemetryContinuityObservation Observe(
        DateTimeOffset capturedAt,
        TimeSpan expectedInterval)
    {
        if (capturedAt == DateTimeOffset.MinValue || expectedInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                capturedAt == DateTimeOffset.MinValue ? nameof(capturedAt) : nameof(expectedInterval));
        }

        var previous = _previousCapturedAt;
        _previousCapturedAt = capturedAt;
        if (!previous.HasValue)
        {
            return TelemetryContinuityObservation.Initial;
        }

        var gap = capturedAt - previous.Value;
        if (gap <= TimeSpan.Zero)
        {
            return new TelemetryContinuityObservation(
                TelemetryContinuityKind.ClockReset,
                gap,
                TimeSpan.Zero);
        }

        var threshold = TimeSpan.FromTicks(Math.Max(
            TimeSpan.FromSeconds(15).Ticks,
            expectedInterval.Ticks * 12));
        return gap > threshold
            ? new TelemetryContinuityObservation(TelemetryContinuityKind.Gap, gap, threshold)
            : new TelemetryContinuityObservation(TelemetryContinuityKind.Continuous, gap, threshold);
    }
}

public enum TelemetryContinuityKind
{
    Initial = 0,
    Continuous = 1,
    Gap = 2,
    ClockReset = 3,
}

public sealed record TelemetryContinuityObservation(
    TelemetryContinuityKind Kind,
    TimeSpan Gap,
    TimeSpan Threshold)
{
    public static TelemetryContinuityObservation Initial { get; } = new(
        TelemetryContinuityKind.Initial,
        TimeSpan.Zero,
        TimeSpan.Zero);
}
