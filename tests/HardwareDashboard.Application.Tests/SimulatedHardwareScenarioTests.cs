using HardwareDashboard.Application;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application.Tests;

public sealed class SimulatedHardwareScenarioTests
{
    private static readonly DateTimeOffset FixedNow =
        new(2026, 8, 26, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task SensorStale_PreservesLastFiniteValueAndOldSampleTime()
    {
        var snapshot = await Provider(SimulatedHardwareScenario.SensorStale).CaptureAsync();

        var stale = Assert.Single(snapshot.Readings, reading =>
            reading.Quality == SensorQuality.Stale);
        Assert.NotNull(stale.Value);
        Assert.True(double.IsFinite(stale.Value.Value));
        Assert.Equal(FixedNow - TimeSpan.FromSeconds(30), stale.SampledAt);
        Assert.Equal(ProviderHealth.Degraded, Assert.Single(snapshot.Providers).Health);
    }

    [Fact]
    public async Task FanDisconnected_UsesUnavailableWithNullValue()
    {
        var snapshot = await Provider(SimulatedHardwareScenario.FanDisconnected).CaptureAsync();

        var fan = Assert.Single(snapshot.Readings, reading =>
            reading.SensorId == "simulated/cooling/0/fan/0");
        Assert.Equal(SensorQuality.Unavailable, fan.Quality);
        Assert.Null(fan.Value);
        Assert.Contains("disconnected", fan.Diagnostic, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(ProviderHealth.Degraded, Assert.Single(snapshot.Providers).Health);
    }

    [Fact]
    public async Task InvalidReading_IsContainedAsErrorAndNeverLeaksNonFiniteValue()
    {
        var snapshot = await Provider(SimulatedHardwareScenario.InvalidReading).CaptureAsync();

        var invalid = Assert.Single(snapshot.Readings, reading =>
            reading.Quality == SensorQuality.Error);
        Assert.Null(invalid.Value);
        Assert.Contains("rejected", invalid.Diagnostic, StringComparison.OrdinalIgnoreCase);
        Assert.All(snapshot.Readings.Where(reading => reading.Value is not null), reading =>
            Assert.True(double.IsFinite(reading.Value!.Value)));
        Assert.Equal(ProviderHealth.Degraded, Assert.Single(snapshot.Providers).Health);
    }

    [Fact]
    public async Task Hotplug_RemovesAndReintroducesCompleteDeviceGraph()
    {
        var provider = Provider(SimulatedHardwareScenario.Hotplug);

        var present = await provider.CaptureAsync();
        var removed = await provider.CaptureAsync();
        var returned = await provider.CaptureAsync();

        Assert.Equal(6, present.Devices.Count);
        Assert.Equal(13, present.Sensors.Count);
        Assert.Equal(5, removed.Devices.Count);
        Assert.Equal(12, removed.Sensors.Count);
        Assert.Equal(12, removed.Readings.Count);
        Assert.DoesNotContain(removed.Devices, device => device.Id == "simulated/cooling/0");
        Assert.DoesNotContain(removed.Sensors, sensor => sensor.DeviceId == "simulated/cooling/0");
        Assert.DoesNotContain(removed.Readings, reading =>
            reading.SensorId == "simulated/cooling/0/fan/0");
        Assert.Equal(ProviderHealth.Degraded, Assert.Single(removed.Providers).Health);
        Assert.Equal(6, returned.Devices.Count);
        Assert.Equal(13, returned.Readings.Count);
    }

    [Fact]
    public void Constructor_RejectsUnknownScenario()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SimulatedHardwareProvider(
            (SimulatedHardwareScenario)999,
            timeProvider: new FixedTimeProvider(FixedNow)));
    }

    [Fact]
    public async Task SetScenario_ChangesOnlyTheInMemoryFixtureAndCanReturnToNormal()
    {
        var provider = Provider(SimulatedHardwareScenario.Normal);

        provider.SetScenario(SimulatedHardwareScenario.FanDisconnected);
        var disconnected = await provider.CaptureAsync();
        provider.SetScenario(SimulatedHardwareScenario.Normal);
        var recovered = await provider.CaptureAsync();

        Assert.Equal(SimulatedHardwareScenario.Normal, provider.Scenario);
        Assert.Equal(
            SensorQuality.Unavailable,
            disconnected.Readings.Single(reading =>
                reading.SensorId == "simulated/cooling/0/fan/0").Quality);
        Assert.Equal(
            SensorQuality.Good,
            recovered.Readings.Single(reading =>
                reading.SensorId == "simulated/cooling/0/fan/0").Quality);
    }

    [Fact]
    public void SetScenario_RejectsUnknownScenario()
    {
        var provider = Provider(SimulatedHardwareScenario.Normal);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            provider.SetScenario((SimulatedHardwareScenario)999));
    }

    private static SimulatedHardwareProvider Provider(SimulatedHardwareScenario scenario) =>
        new(scenario, 42, new FixedTimeProvider(FixedNow));

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
