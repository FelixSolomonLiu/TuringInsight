using HardwareDashboard.Application;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application.Tests;

public sealed class RuntimeProcessorClockTelemetryProviderTests
{
    private static readonly DateTimeOffset FixedNow =
        new(2026, 10, 2, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Capture_ExposesEffectiveClockAsRealMegahertz()
    {
        using var provider = new RuntimeProcessorClockTelemetryProvider(
            new FixedProbe(new ProcessorClockProbeResult(3_514.25, "PDH test sample.")),
            new FixedTimeProvider(FixedNow));

        var snapshot = await provider.CaptureAsync();

        var sensor = Assert.Single(snapshot.Sensors);
        Assert.Equal(SensorKind.Clock, sensor.Kind);
        Assert.Equal(SensorUnit.Megahertz, sensor.Unit);
        var reading = Assert.Single(snapshot.Readings);
        Assert.Equal(3_514.25, reading.Value);
        Assert.Equal(SensorQuality.Good, reading.Quality);
        Assert.Equal(ProviderHealth.Healthy, Assert.Single(snapshot.Providers).Health);
    }

    [Fact]
    public async Task MissingClock_IsUnavailableRatherThanInventedAsZero()
    {
        using var provider = new RuntimeProcessorClockTelemetryProvider(
            new FixedProbe(new ProcessorClockProbeResult(null, "Counter unavailable.")),
            new FixedTimeProvider(FixedNow));

        var snapshot = await provider.CaptureAsync();

        var reading = Assert.Single(snapshot.Readings);
        Assert.Null(reading.Value);
        Assert.Equal(SensorQuality.Unavailable, reading.Quality);
        Assert.Equal(ProviderHealth.Unavailable, Assert.Single(snapshot.Providers).Health);
    }

    [Fact]
    public async Task Capture_ExposesRaplPackageAndCorePowerAndPerThreadClocks()
    {
        using var provider = new RuntimeProcessorClockTelemetryProvider(
            new FixedProbe(new ProcessorClockProbeResult(
                3_980.5,
                "PDH + Energy Meter test sample.",
                PackagePowerWatts: 44.6,
                CorePowerWatts: 38.2,
                PerLogicalClocks:
                [
                    new LogicalProcessorClockSample("0,0", 0, 3_990.0, 137.4),
                    new LogicalProcessorClockSample("0,1", 1, 3_971.0, 136.7),
                ])),
            new FixedTimeProvider(FixedNow));

        var snapshot = await provider.CaptureAsync();

        Assert.Equal(5, snapshot.Sensors.Count);
        Assert.Equal(44.6, snapshot.Readings.Single(r => r.SensorId == RuntimeProcessorClockTelemetryProvider.CpuPackagePowerSensorId).Value);
        Assert.Equal(38.2, snapshot.Readings.Single(r => r.SensorId == RuntimeProcessorClockTelemetryProvider.CpuCoresPowerSensorId).Value);
        Assert.Equal(3_990.0, snapshot.Readings.Single(r => r.SensorId == RuntimeProcessorClockTelemetryProvider.ThreadClockSensorId(0)).Value);
        Assert.Equal(3_971.0, snapshot.Readings.Single(r => r.SensorId == RuntimeProcessorClockTelemetryProvider.ThreadClockSensorId(1)).Value);
    }

    private sealed class FixedProbe(ProcessorClockProbeResult result) : IProcessorClockTelemetryProbe
    {
        public ProcessorClockProbeResult Capture() => result;
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
