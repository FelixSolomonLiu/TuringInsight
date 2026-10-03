using HardwareDashboard.Application;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application.Tests;

public sealed class RuntimeLenovoLegionTelemetryProviderTests
{
    private static readonly DateTimeOffset FixedNow =
        new(2026, 10, 2, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Capture_ExposesFirmwareTemperaturesAndBothFanSpeeds()
    {
        var provider = new RuntimeLenovoLegionTelemetryProvider(
            new FixedProbe(new LenovoLegionTelemetryProbeResult(71, 59, 2_200, 2_100, "Read-only getters.")),
            new FixedTimeProvider(FixedNow));

        var snapshot = await provider.CaptureAsync();

        AssertReading(snapshot, RuntimeLenovoLegionTelemetryProvider.CpuTemperatureSensorId, 71);
        AssertReading(snapshot, RuntimeLenovoLegionTelemetryProvider.GpuTemperatureSensorId, 59);
        AssertReading(snapshot, RuntimeLenovoLegionTelemetryProvider.CpuFanRpmSensorId, 2_200);
        AssertReading(snapshot, RuntimeLenovoLegionTelemetryProvider.GpuFanRpmSensorId, 2_100);
        Assert.Equal(ProviderHealth.Healthy, Assert.Single(snapshot.Providers).Health);
        Assert.All(snapshot.Devices, static device =>
            Assert.False(device.Capabilities.HasFlag(HardwareCapability.FanControl)));
    }

    [Fact]
    public async Task PartialFirmwareResponse_DoesNotInventMissingReadings()
    {
        var provider = new RuntimeLenovoLegionTelemetryProvider(
            new FixedProbe(new LenovoLegionTelemetryProbeResult(68, null, 0, null, "Partial firmware response.")),
            new FixedTimeProvider(FixedNow));

        var snapshot = await provider.CaptureAsync();

        AssertReading(snapshot, RuntimeLenovoLegionTelemetryProvider.CpuTemperatureSensorId, 68);
        AssertReading(snapshot, RuntimeLenovoLegionTelemetryProvider.CpuFanRpmSensorId, 0);
        AssertUnavailable(snapshot, RuntimeLenovoLegionTelemetryProvider.GpuTemperatureSensorId);
        AssertUnavailable(snapshot, RuntimeLenovoLegionTelemetryProvider.GpuFanRpmSensorId);
        Assert.Equal(ProviderHealth.Degraded, Assert.Single(snapshot.Providers).Health);
    }

    [Fact]
    public async Task AccessDenied_AllReadingsRemainUnavailable()
    {
        var provider = new RuntimeLenovoLegionTelemetryProvider(
            new FixedProbe(LenovoLegionTelemetryProbeResult.Unavailable("Elevation required.")),
            new FixedTimeProvider(FixedNow));

        var snapshot = await provider.CaptureAsync();

        Assert.All(snapshot.Readings, static reading =>
        {
            Assert.Null(reading.Value);
            Assert.Equal(SensorQuality.Unavailable, reading.Quality);
        });
        Assert.Equal(ProviderHealth.Unavailable, Assert.Single(snapshot.Providers).Health);
    }

    private static void AssertReading(HardwareSnapshot snapshot, string id, double expected)
    {
        var reading = Assert.Single(snapshot.Readings, reading => reading.SensorId == id);
        Assert.Equal(expected, reading.Value);
        Assert.Equal(SensorQuality.Good, reading.Quality);
    }

    private static void AssertUnavailable(HardwareSnapshot snapshot, string id)
    {
        var reading = Assert.Single(snapshot.Readings, reading => reading.SensorId == id);
        Assert.Null(reading.Value);
        Assert.Equal(SensorQuality.Unavailable, reading.Quality);
    }

    private sealed class FixedProbe(LenovoLegionTelemetryProbeResult result) : ILenovoLegionTelemetryProbe
    {
        public LenovoLegionTelemetryProbeResult Capture() => result;
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
