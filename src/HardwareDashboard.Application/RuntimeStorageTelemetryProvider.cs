// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Domain;

namespace HardwareDashboard.Application;

/// <summary>
/// Provides aggregate read-only physical-storage activity and throughput.
/// </summary>
public sealed class RuntimeStorageTelemetryProvider : IHardwareProvider, IDisposable
{
    public const string ProviderId = "runtime-storage";
    public const string StorageDeviceId = "runtime-storage/physical/aggregate";
    public const string ActivitySensorId = "runtime-storage/physical/aggregate/utilization/active";
    public const string ReadRateSensorId = "runtime-storage/physical/aggregate/rate/read";
    public const string WriteRateSensorId = "runtime-storage/physical/aggregate/rate/write";
    public const string ResponseTimeSensorId = "runtime-storage/physical/aggregate/latency/average";
    public const string QueueLengthSensorId = "runtime-storage/physical/aggregate/queue/current";

    private static readonly HardwareDevice[] Devices =
    [
        new(
            StorageDeviceId,
            ProviderId,
            "Aggregate Physical Storage",
            HardwareDeviceKind.Storage,
            HardwareCapability.Inventory |
            HardwareCapability.Telemetry |
            HardwareCapability.Utilization,
            properties: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["source"] = "Windows PhysicalDisk performance counters",
                ["scope"] = "_Total physical disks",
            }),
    ];

    private static readonly SensorDescriptor[] Sensors =
    [
        new(ActivitySensorId, StorageDeviceId, "Physical Disk Active", SensorKind.Utilization, SensorUnit.Percent, 0, 100),
        new(ReadRateSensorId, StorageDeviceId, "Physical Disk Read", SensorKind.DataRate, SensorUnit.BytePerSecond, 0),
        new(WriteRateSensorId, StorageDeviceId, "Physical Disk Write", SensorKind.DataRate, SensorUnit.BytePerSecond, 0),
        new(ResponseTimeSensorId, StorageDeviceId, "Average Disk Response Time", SensorKind.Unknown, SensorUnit.None, 0),
        new(QueueLengthSensorId, StorageDeviceId, "Current Disk Queue Length", SensorKind.Unknown, SensorUnit.None, 0),
    ];

    private readonly object _captureLock = new();
    private readonly IStorageTelemetryProbe _probe;
    private readonly TimeProvider _timeProvider;
    private long _sequence = -1;
    private int _disposeState;

    public RuntimeStorageTelemetryProvider(TimeProvider? timeProvider = null)
        : this(StorageTelemetryProbeFactory.Create(), timeProvider)
    {
    }

    internal RuntimeStorageTelemetryProvider(
        IStorageTelemetryProbe probe,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(probe);
        _probe = probe;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public string Id => ProviderId;

    public string DisplayName => "Runtime storage telemetry";

    public ValueTask<HardwareSnapshot> CaptureAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_captureLock)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);
            cancellationToken.ThrowIfCancellationRequested();
            var capturedAt = _timeProvider.GetUtcNow();
            var result = SafeCapture();
            var readings = new[]
            {
                Reading(ActivitySensorId, result.ActivityPercent, 0, 100, capturedAt, result.Diagnostic),
                Reading(ReadRateSensorId, result.ReadBytesPerSecond, 0, null, capturedAt, result.Diagnostic),
                Reading(WriteRateSensorId, result.WriteBytesPerSecond, 0, null, capturedAt, result.Diagnostic),
                Reading(ResponseTimeSensorId, result.AverageResponseMilliseconds, 0, null, capturedAt, result.Diagnostic),
                Reading(QueueLengthSensorId, result.CurrentQueueLength, 0, null, capturedAt, result.Diagnostic),
            };
            var goodCount = readings.Count(static reading => reading.Quality == SensorQuality.Good);
            var health = goodCount switch
            {
                0 => ProviderHealth.Unavailable,
                5 => ProviderHealth.Healthy,
                _ => ProviderHealth.Degraded,
            };

            return ValueTask.FromResult(new HardwareSnapshot(
                Interlocked.Increment(ref _sequence),
                capturedAt,
                Devices,
                Sensors,
                readings,
                [new ProviderStatus(ProviderId, DisplayName, health, health == ProviderHealth.Healthy ? null : result.Diagnostic)]));
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposeState, 1) != 0)
        {
            return;
        }

        if (_probe is IDisposable disposable)
        {
            disposable.Dispose();
        }

        GC.SuppressFinalize(this);
    }

    private StorageTelemetryProbeResult SafeCapture()
    {
        try
        {
            return _probe.Capture();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new StorageTelemetryProbeResult(
                null,
                null,
                null,
                $"Storage probe failed ({exception.GetType().Name}).",
                null,
                null,
                null);
        }
    }

    private static SensorReading Reading(
        string sensorId,
        double? value,
        double minimum,
        double? maximum,
        DateTimeOffset capturedAt,
        string? diagnostic)
    {
        if (!value.HasValue || !double.IsFinite(value.Value))
        {
            return new SensorReading(
                sensorId,
                null,
                SensorQuality.Unavailable,
                capturedAt,
                Truncate(diagnostic ?? "Storage telemetry is unavailable.", 1_024));
        }

        if (value.Value < minimum)
        {
            return new SensorReading(
                sensorId,
                null,
                SensorQuality.Unavailable,
                capturedAt,
                $"Storage counter returned an invalid value below {minimum}.");
        }

        var normalized = value.Value;
        if (maximum.HasValue)
        {
            normalized = Math.Min(maximum.Value, normalized);
        }

        return new SensorReading(sensorId, normalized, SensorQuality.Good, capturedAt);
    }

    private static string Truncate(string value, int maximumLength) =>
        value.Length <= maximumLength ? value : value[..maximumLength];
}
