// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using Avalonia.Threading;

namespace HardwareDashboard.Overlay.Animation;

/// <summary>
/// Runs all visible metric interpolation from one UI-thread timer. Raw telemetry,
/// history and alert evaluation remain untouched; this class only changes the
/// short-lived value presented by controls.
/// </summary>
public sealed class MetricMotionController : IDisposable
{
    public static readonly TimeSpan StandardDuration = TimeSpan.FromMilliseconds(180);
    public static readonly TimeSpan ThroughputDuration = TimeSpan.FromMilliseconds(220);

    // Gauges and rails animate at the display-friendly cadence. Numeric
    // readouts keep their independent readable hold intervals.
    private static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(1000d / 60d);
    private readonly Dictionary<string, Channel> _channels = new(StringComparer.Ordinal);
    private readonly DispatcherTimer _timer;
    private bool _disposed;

    public bool IsEnabled { get; private set; } = true;

    public TimeSpan DefaultDuration { get; private set; } = StandardDuration;

    public TimeSpan DefaultThroughputDuration { get; private set; } = ThroughputDuration;

    public MetricMotionController()
    {
        _timer = new DispatcherTimer(FrameInterval, DispatcherPriority.Render, OnTick);
    }

    public event EventHandler? FrameAdvanced;

    public void Configure(bool enabled, TimeSpan duration, TimeSpan throughputDuration)
    {
        IsEnabled = enabled;
        DefaultDuration = duration;
        DefaultThroughputDuration = throughputDuration;
        if (enabled)
        {
            return;
        }

        var advanced = false;
        foreach (var channel in _channels.Values)
        {
            if (!channel.Active)
            {
                continue;
            }

            channel.Current = channel.Target;
            channel.Active = false;
            channel.Apply(channel.Current);
            advanced = true;
        }

        _timer.Stop();
        if (advanced)
        {
            FrameAdvanced?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Retarget(
        string id,
        double target,
        Action<double> apply,
        TimeSpan? duration = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(apply);
        if (!double.IsFinite(target))
        {
            return;
        }

        if (!_channels.TryGetValue(id, out var channel))
        {
            channel = new Channel(target, apply);
            _channels.Add(id, channel);
            apply(target);
            return;
        }

        channel.Apply = apply;
        if (!IsEnabled)
        {
            channel.Current = target;
            channel.Target = target;
            channel.Active = false;
            apply(target);
            return;
        }

        if (Math.Abs(channel.Current - target) <= 0.0001d)
        {
            channel.Current = target;
            channel.Target = target;
            channel.Active = false;
            apply(target);
            return;
        }

        channel.Start = channel.Current;
        channel.Target = target;
        channel.StartedAt = Stopwatch.GetTimestamp();
        channel.Duration = duration ?? DefaultDuration;
        channel.Active = true;
        _timer.Start();
    }

    public void Forget(string id) => _channels.Remove(id);

    public static double Interpolate(double start, double target, double progress)
    {
        var clamped = Math.Clamp(progress, 0d, 1d);
        var remaining = 1d - clamped;
        var eased = 1d - (remaining * remaining * remaining);
        return start + ((target - start) * eased);
    }

    private void OnTick(object? sender, EventArgs args)
    {
        var now = Stopwatch.GetTimestamp();
        var advanced = false;
        var anyActive = false;
        foreach (var channel in _channels.Values)
        {
            if (!channel.Active)
            {
                continue;
            }

            var elapsed = Stopwatch.GetElapsedTime(channel.StartedAt, now);
            var progress = channel.Duration <= TimeSpan.Zero
                ? 1d
                : elapsed.TotalMilliseconds / channel.Duration.TotalMilliseconds;
            channel.Current = Interpolate(channel.Start, channel.Target, progress);
            if (progress >= 1d)
            {
                channel.Current = channel.Target;
                channel.Active = false;
            }
            else
            {
                anyActive = true;
            }

            channel.Apply(channel.Current);
            advanced = true;
        }

        if (advanced)
        {
            FrameAdvanced?.Invoke(this, EventArgs.Empty);
        }

        if (!anyActive)
        {
            _timer.Stop();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer.Stop();
        _timer.Tick -= OnTick;
        _channels.Clear();
    }

    private sealed class Channel(double current, Action<double> apply)
    {
        public double Current { get; set; } = current;
        public double Start { get; set; } = current;
        public double Target { get; set; } = current;
        public long StartedAt { get; set; }
        public TimeSpan Duration { get; set; } = StandardDuration;
        public Action<double> Apply { get; set; } = apply;
        public bool Active { get; set; }
    }
}
