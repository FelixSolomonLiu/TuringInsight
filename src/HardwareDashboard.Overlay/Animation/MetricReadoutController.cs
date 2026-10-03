// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using Avalonia.Threading;

namespace HardwareDashboard.Overlay.Animation;

public enum MetricReadoutCadence
{
    Fast,
    Medium,
    Slow,
}

public readonly record struct MetricReadoutProfile(
    TimeSpan FastInterval,
    TimeSpan MediumInterval,
    TimeSpan SlowInterval)
{
    public static MetricReadoutProfile Resolve(string? name) => name switch
    {
        "Readable" => new(
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(1)),
        "Realtime" => new(
            TimeSpan.FromMilliseconds(250),
            TimeSpan.FromMilliseconds(250),
            TimeSpan.FromMilliseconds(250)),
        _ => new(
            TimeSpan.FromMilliseconds(500),
            TimeSpan.FromMilliseconds(750),
            TimeSpan.FromSeconds(1)),
    };

    public TimeSpan IntervalFor(MetricReadoutCadence cadence) => cadence switch
    {
        MetricReadoutCadence.Fast => FastInterval,
        MetricReadoutCadence.Medium => MediumInterval,
        _ => SlowInterval,
    };
}

/// <summary>
/// Presents the newest real sample at a readable fixed cadence. Unlike metric
/// motion, it never invents intermediate numeric values. Graphs and gauges can
/// therefore animate independently while text remains stable long enough to read.
/// </summary>
public sealed class MetricReadoutController : IDisposable
{
    private static readonly TimeSpan TimerInterval = TimeSpan.FromMilliseconds(50);
    private readonly Dictionary<string, Channel> _channels = new(StringComparer.Ordinal);
    private readonly DispatcherTimer _timer;
    private MetricReadoutProfile _profile = MetricReadoutProfile.Resolve("Balanced");
    private bool _disposed;

    public MetricReadoutController()
    {
        _timer = new DispatcherTimer { Interval = TimerInterval };
        _timer.Tick += OnTick;
    }

    public event EventHandler? ReadoutsAdvanced;

    public MetricReadoutProfile Profile => _profile;

    public void Configure(string? profile) => _profile = MetricReadoutProfile.Resolve(profile);

    public void Retarget(
        string id,
        double target,
        Action<double> apply,
        MetricReadoutCadence cadence,
        Func<double, double, bool>? shouldPresentImmediately = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(apply);
        if (!double.IsFinite(target))
        {
            return;
        }

        var now = Stopwatch.GetTimestamp();
        if (!_channels.TryGetValue(id, out var channel))
        {
            channel = new Channel(target, apply, cadence, now);
            _channels.Add(id, channel);
            apply(target);
            ReadoutsAdvanced?.Invoke(this, EventArgs.Empty);
            return;
        }

        channel.Apply = apply;
        channel.Cadence = cadence;
        channel.Pending = target;
        channel.HasPending = Math.Abs(channel.Current - target) > 0.0001d;
        if (!channel.HasPending)
        {
            return;
        }

        if (shouldPresentImmediately?.Invoke(channel.Current, target) == true)
        {
            Present(channel, target, now);
            ReadoutsAdvanced?.Invoke(this, EventArgs.Empty);
            return;
        }

        _timer.Start();
    }

    public void Forget(string id) => _channels.Remove(id);

    public static bool ShouldPresent(TimeSpan elapsed, TimeSpan interval, bool urgent) =>
        urgent || interval <= TimeSpan.Zero || elapsed >= interval;

    private void OnTick(object? sender, EventArgs args)
    {
        var now = Stopwatch.GetTimestamp();
        var advanced = false;
        var anyPending = false;
        foreach (var channel in _channels.Values)
        {
            if (!channel.HasPending)
            {
                continue;
            }

            var elapsed = Stopwatch.GetElapsedTime(channel.PresentedAt, now);
            var interval = _profile.IntervalFor(channel.Cadence);
            if (!ShouldPresent(elapsed, interval, urgent: false))
            {
                anyPending = true;
                continue;
            }

            Present(channel, channel.Pending, now);
            advanced = true;
        }

        if (advanced)
        {
            ReadoutsAdvanced?.Invoke(this, EventArgs.Empty);
        }

        if (!anyPending && _channels.Values.All(static channel => !channel.HasPending))
        {
            _timer.Stop();
        }
    }

    private static void Present(Channel channel, double value, long now)
    {
        channel.Current = value;
        channel.Pending = value;
        channel.PresentedAt = now;
        channel.HasPending = false;
        channel.Apply(value);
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

    private sealed class Channel(
        double current,
        Action<double> apply,
        MetricReadoutCadence cadence,
        long presentedAt)
    {
        public double Current { get; set; } = current;
        public double Pending { get; set; } = current;
        public Action<double> Apply { get; set; } = apply;
        public MetricReadoutCadence Cadence { get; set; } = cadence;
        public long PresentedAt { get; set; } = presentedAt;
        public bool HasPending { get; set; }
    }
}
