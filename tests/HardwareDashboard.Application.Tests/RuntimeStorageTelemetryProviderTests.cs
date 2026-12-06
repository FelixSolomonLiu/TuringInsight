// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Application;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application.Tests;

public sealed class RuntimeStorageTelemetryProviderTests
{
    private static readonly DateTimeOffset FixedNow =
        new(2026, 8, 27, 1, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Capture_ExposesReadOnlyStorageActivityAndThroughput()
    {
        using var provider = new RuntimeStorageTelemetryProvider(
            new FixedStorageProbe(new StorageTelemetryProbeResult(
                37.5,
                12_000,
                3_000,
                AverageResponseMilliseconds: 2.5,
                CurrentQueueLength: 0.25,
                ScopeName: "_Total physical disks")),
            new FixedTimeProvider(FixedNow));

        var snapshot = await provider.CaptureAsync();

        Assert.Equal(RuntimeStorageTelemetryProvider.ProviderId, provider.Id);
        Assert.Equal(FixedNow, snapshot.CapturedAt);
        var device = Assert.Single(snapshot.Devices);
        Assert.Equal(HardwareDeviceKind.Storage, device.Kind);
        Assert.True(device.Capabilities.HasFlag(HardwareCapability.Utilization));
        Assert.False(device.Capabilities.HasFlag(HardwareCapability.FanControl));
        AssertReading(snapshot, RuntimeStorageTelemetryProvider.ActivitySensorId, 37.5, SensorQuality.Good);
        AssertReading(snapshot, RuntimeStorageTelemetryProvider.ReadRateSensorId, 12_000, SensorQuality.Good);
        AssertReading(snapshot, RuntimeStorageTelemetryProvider.WriteRateSensorId, 3_000, SensorQuality.Good);
        AssertReading(snapshot, RuntimeStorageTelemetryProvider.ResponseTimeSensorId, 2.5, SensorQuality.Good);
        AssertReading(snapshot, RuntimeStorageTelemetryProvider.QueueLengthSensorId, 0.25, SensorQuality.Good);
        Assert.Equal(ProviderHealth.Healthy, Assert.Single(snapshot.Providers).Health);
    }

    [Fact]
    public async Task MissingAndOutOfRangeValues_AreSafelyRepresented()
    {
        using var provider = new RuntimeStorageTelemetryProvider(
            new FixedStorageProbe(new StorageTelemetryProbeResult(180, null, -5, "Partial counter failure.")),
            new FixedTimeProvider(FixedNow));

        var snapshot = await provider.CaptureAsync();

        AssertReading(snapshot, RuntimeStorageTelemetryProvider.ActivitySensorId, 100, SensorQuality.Good);
        AssertReading(snapshot, RuntimeStorageTelemetryProvider.ReadRateSensorId, null, SensorQuality.Unavailable);
        AssertReading(snapshot, RuntimeStorageTelemetryProvider.WriteRateSensorId, null, SensorQuality.Unavailable);
        Assert.Equal(ProviderHealth.Degraded, Assert.Single(snapshot.Providers).Health);
    }

    [Fact]
    public async Task ThrowingProbe_IsContainedAndCancellationIsObserved()
    {
        using var provider = new RuntimeStorageTelemetryProvider(
            new ThrowingStorageProbe(),
            new FixedTimeProvider(FixedNow));

        var snapshot = await provider.CaptureAsync();
        Assert.All(snapshot.Readings, static reading =>
            Assert.Equal(SensorQuality.Unavailable, reading.Quality));
        Assert.Equal(ProviderHealth.Unavailable, Assert.Single(snapshot.Providers).Health);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await provider.CaptureAsync(cancellation.Token));
    }

    private static void AssertReading(
        HardwareSnapshot snapshot,
        string sensorId,
        double? expectedValue,
        SensorQuality expectedQuality)
    {
        var reading = snapshot.Readings.Single(reading => reading.SensorId == sensorId);
        Assert.Equal(expectedValue, reading.Value);
        Assert.Equal(expectedQuality, reading.Quality);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FixedStorageProbe(StorageTelemetryProbeResult result) : IStorageTelemetryProbe
    {
        public StorageTelemetryProbeResult Capture() => result;
    }

    private sealed class ThrowingStorageProbe : IStorageTelemetryProbe
    {
        public StorageTelemetryProbeResult Capture() =>
            throw new InvalidOperationException("Storage failed.");
    }
}
