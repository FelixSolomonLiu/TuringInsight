using HardwareDashboard.Application;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application.Tests;

public sealed class RuntimeMemoryModuleTelemetryProviderTests
{
    private static readonly DateTimeOffset FixedNow =
        new(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Capture_ExposesConfiguredDataRateWithoutConvertingItToClockFrequency()
    {
        var probe = new FixedProbe(new MemoryModuleProbeResult(
            3_200,
            2,
            false,
            "2 modules, SMBIOS configured rate."));
        var provider = new RuntimeMemoryModuleTelemetryProvider(probe, new FixedTimeProvider(FixedNow));

        var first = await provider.CaptureAsync();
        var second = await provider.CaptureAsync();

        var sensor = Assert.Single(first.Sensors);
        Assert.Equal(SensorKind.Frequency, sensor.Kind);
        Assert.Equal(SensorUnit.MegaTransfersPerSecond, sensor.Unit);
        var reading = Assert.Single(first.Readings);
        Assert.Equal(3_200, reading.Value);
        Assert.Equal(SensorQuality.Good, reading.Quality);
        Assert.Equal(ProviderHealth.Healthy, Assert.Single(first.Providers).Health);
        Assert.Equal(1, probe.CaptureCount);
        Assert.Equal(1, second.Sequence);
    }

    [Fact]
    public async Task MissingRate_IsUnavailableRatherThanInventedAsZero()
    {
        var provider = new RuntimeMemoryModuleTelemetryProvider(
            new FixedProbe(new MemoryModuleProbeResult(null, 0, false, "No SMBIOS rate.")),
            new FixedTimeProvider(FixedNow));

        var snapshot = await provider.CaptureAsync();

        var reading = Assert.Single(snapshot.Readings);
        Assert.Null(reading.Value);
        Assert.Equal(SensorQuality.Unavailable, reading.Quality);
        Assert.Equal(ProviderHealth.Unavailable, Assert.Single(snapshot.Providers).Health);
    }

    private sealed class FixedProbe(MemoryModuleProbeResult result) : IMemoryModuleTelemetryProbe
    {
        public int CaptureCount { get; private set; }

        public MemoryModuleProbeResult Capture()
        {
            CaptureCount++;
            return result;
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
