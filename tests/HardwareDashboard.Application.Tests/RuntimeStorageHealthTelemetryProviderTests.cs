using HardwareDashboard.Application;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application.Tests;

public sealed class RuntimeStorageHealthTelemetryProviderTests
{
    private static readonly DateTimeOffset FixedNow =
        new(2026, 10, 2, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Capture_ExposesHighestRealDriveTemperature()
    {
        var provider = new RuntimeStorageHealthTelemetryProvider(
            new FixedProbe(new StorageHealthProbeResult(47, 2, "2 drives sampled.")),
            new FixedTimeProvider(FixedNow));

        var snapshot = await provider.CaptureAsync();

        var reading = snapshot.Readings.Single(r => r.SensorId == RuntimeStorageHealthTelemetryProvider.TemperatureSensorId);
        Assert.Equal(47, reading.Value);
        Assert.Equal(SensorQuality.Good, reading.Quality);
        Assert.Equal(ProviderHealth.Healthy, Assert.Single(snapshot.Providers).Health);
    }

    [Fact]
    public async Task Capture_ExposesWearAndPowerOnHoursWhenAvailable()
    {
        var provider = new RuntimeStorageHealthTelemetryProvider(
            new FixedProbe(new StorageHealthProbeResult(42, 2, "2 drives sampled.", WearPercent: 7, PowerOnHours: 1_240)),
            new FixedTimeProvider(FixedNow));

        var snapshot = await provider.CaptureAsync();

        var wear = snapshot.Readings.Single(r => r.SensorId == RuntimeStorageHealthTelemetryProvider.WearPercentSensorId);
        var hours = snapshot.Readings.Single(r => r.SensorId == RuntimeStorageHealthTelemetryProvider.PowerOnHoursSensorId);
        Assert.Equal(7, wear.Value);
        Assert.Equal(SensorQuality.Good, wear.Quality);
        Assert.Equal(1_240, hours.Value);
        Assert.Equal(SensorQuality.Good, hours.Quality);
    }

    [Fact]
    public async Task MissingTemperature_RemainsUnavailable()
    {
        var provider = new RuntimeStorageHealthTelemetryProvider(
            new FixedProbe(new StorageHealthProbeResult(null, 2, "Drive temperature unsupported.")),
            new FixedTimeProvider(FixedNow));

        var snapshot = await provider.CaptureAsync();

        var reading = snapshot.Readings.Single(r => r.SensorId == RuntimeStorageHealthTelemetryProvider.TemperatureSensorId);
        Assert.Null(reading.Value);
        Assert.Equal(SensorQuality.Unavailable, reading.Quality);
        Assert.Equal(ProviderHealth.Unavailable, Assert.Single(snapshot.Providers).Health);
    }

    private sealed class FixedProbe(StorageHealthProbeResult result) : IStorageHealthTelemetryProbe
    {
        public StorageHealthProbeResult Capture() => result;
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
