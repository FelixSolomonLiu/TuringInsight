// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Contracts;

namespace HardwareDashboard.UI.Services;

public sealed record GameSessionSummary(
    string ProcessName,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    int SampleCount,
    double? MeanFpsSample,
    double? LowestRollingOnePercentLow,
    double? PeakCpuUtilizationPercent,
    double? PeakGpuUtilizationPercent,
    double? PeakCpuTemperatureCelsius,
    double? PeakGpuTemperatureCelsius);

internal sealed class GameSessionTracker
{
    private static readonly TimeSpan InactivityGrace = TimeSpan.FromSeconds(15);
    private Run? _active;

    public GameSessionSummary? Observe(GameOverlaySnapshot snapshot, bool confirmed, int foregroundProcessId)
    {
        var active = _active;
        GameSessionSummary? finished = null;
        if (active is not null &&
            ((confirmed && active.ProcessId != snapshot.ProcessId) ||
             (active.ProcessId != foregroundProcessId && snapshot.CapturedAt - active.LastForegroundAt >= InactivityGrace)))
        {
            finished = Finish();
        }

        if (confirmed && snapshot.ProcessId > 0)
        {
            _active ??= new Run(snapshot.ProcessId, snapshot.ProcessName, snapshot.CapturedAt);
            _active.Add(snapshot);
        }
        if (_active is { } run && run.ProcessId == foregroundProcessId)
        {
            run.LastForegroundAt = snapshot.CapturedAt;
        }
        return finished;
    }

    public GameSessionSummary? Finish()
    {
        var active = _active;
        _active = null;
        return active is { SampleCount: > 0 } ? active.Summarize() : null;
    }

    private sealed class Run(int processId, string name, DateTimeOffset startedAt)
    {
        private DateTimeOffset _lastSampleAt = DateTimeOffset.MinValue;
        private double _fpsSum;
        private double? _lowestOnePercentLow;
        private double? _cpuLoad;
        private double? _gpuLoad;
        private double? _cpuTemperature;
        private double? _gpuTemperature;

        public int ProcessId { get; } = processId;
        private DateTimeOffset StartedAt { get; } = startedAt;
        public DateTimeOffset LastForegroundAt { get; set; } = startedAt;
        public int SampleCount { get; private set; }

        public void Add(GameOverlaySnapshot snapshot)
        {
            if (snapshot.CapturedAt - _lastSampleAt < TimeSpan.FromSeconds(1) ||
                snapshot.Fps is not double fps || !double.IsFinite(fps) || fps <= 0)
            {
                return;
            }

            _lastSampleAt = snapshot.CapturedAt;
            SampleCount++;
            _fpsSum += fps;
            if (snapshot.OnePercentLowFps is double low && double.IsFinite(low) && low > 0)
            {
                _lowestOnePercentLow = Math.Min(_lowestOnePercentLow ?? low, low);
            }
            _cpuLoad = Peak(_cpuLoad, snapshot.CpuUtilizationPercent);
            _gpuLoad = Peak(_gpuLoad, snapshot.GpuUtilizationPercent);
            _cpuTemperature = Peak(_cpuTemperature, snapshot.CpuTemperatureCelsius);
            _gpuTemperature = Peak(_gpuTemperature, snapshot.GpuTemperatureCelsius);
        }

        public GameSessionSummary Summarize() => new(name, StartedAt, LastForegroundAt, SampleCount,
            SampleCount > 0 ? _fpsSum / SampleCount : null, _lowestOnePercentLow,
            _cpuLoad, _gpuLoad, _cpuTemperature, _gpuTemperature);

        private static double? Peak(double? previous, double? current) =>
            current is double value && double.IsFinite(value) ? Math.Max(previous ?? value, value) : previous;
    }
}
