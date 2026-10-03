// SPDX-License-Identifier: GPL-3.0-or-later

namespace HardwareDashboard.Application;

/// <summary>
/// Thread-safe session settings shared by the UI thread and the sampling loop.
/// This type has no persistence, hardware, process or network side effects.
/// </summary>
public sealed class InMemoryTelemetrySettings
{
    private const int MaximumHistorySamples = 10_000;
    private long _samplingIntervalTicks;
    private long _historyWindowTicks;

    public InMemoryTelemetrySettings(
        TimeSpan? samplingInterval = null,
        TimeSpan? historyWindow = null)
    {
        var validatedSamplingInterval = ValidateSamplingInterval(
            samplingInterval ?? TimeSpan.FromSeconds(1));
        var validatedHistoryWindow = ValidateHistoryWindow(
            historyWindow ?? TimeSpan.FromMinutes(5));

        _samplingIntervalTicks = validatedSamplingInterval.Ticks;
        _historyWindowTicks = validatedHistoryWindow.Ticks;
    }

    public TimeSpan SamplingInterval =>
        TimeSpan.FromTicks(Interlocked.Read(ref _samplingIntervalTicks));

    public TimeSpan HistoryWindow =>
        TimeSpan.FromTicks(Interlocked.Read(ref _historyWindowTicks));

    public int HistoryCapacity
    {
        get
        {
            var sampleCount = Math.Ceiling(
                HistoryWindow.TotalSeconds / SamplingInterval.TotalSeconds);
            return Math.Clamp((int)sampleCount, 1, MaximumHistorySamples);
        }
    }

    public void SetSamplingInterval(TimeSpan samplingInterval)
    {
        var validated = ValidateSamplingInterval(samplingInterval);
        Interlocked.Exchange(ref _samplingIntervalTicks, validated.Ticks);
    }

    public void SetHistoryWindow(TimeSpan historyWindow)
    {
        var validated = ValidateHistoryWindow(historyWindow);
        Interlocked.Exchange(ref _historyWindowTicks, validated.Ticks);
    }

    private static TimeSpan ValidateSamplingInterval(TimeSpan value)
    {
        if (value < TimeSpan.FromMilliseconds(200) || value > TimeSpan.FromMinutes(1))
        {
            throw new ArgumentOutOfRangeException(
                nameof(value),
                value,
                "Sampling interval must be between 200 milliseconds and 1 minute.");
        }

        return value;
    }

    private static TimeSpan ValidateHistoryWindow(TimeSpan value)
    {
        if (value < TimeSpan.FromMinutes(1) || value > TimeSpan.FromDays(1))
        {
            throw new ArgumentOutOfRangeException(
                nameof(value),
                value,
                "History window must be between 1 minute and 1 day.");
        }

        return value;
    }
}
