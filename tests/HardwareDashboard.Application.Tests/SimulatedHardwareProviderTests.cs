using HardwareDashboard.Application;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application.Tests;

public sealed class SimulatedHardwareProviderTests
{
    [Fact]
    public async Task UnsupportedFallbackScope_ExposesOnlyExplicitlyUsedSimulationChannels()
    {
        var provider = new SimulatedHardwareProvider(
            seed: 42,
            scope: SimulatedHardwareScope.UnsupportedFallbacksOnly);

        var snapshot = await provider.CaptureAsync();

        Assert.Equal(3, snapshot.Devices.Count);
        Assert.Equal(4, snapshot.Sensors.Count);
        Assert.Equal(4, snapshot.Readings.Count);
        Assert.DoesNotContain(snapshot.Devices, static device => device.Kind == HardwareDeviceKind.Gpu);
        Assert.DoesNotContain(snapshot.Sensors, static sensor => sensor.Kind == SensorKind.Utilization);
        Assert.All(snapshot.Devices, static device =>
            Assert.Contains(device.Kind, new[]
            {
                HardwareDeviceKind.Cpu,
                HardwareDeviceKind.Storage,
                HardwareDeviceKind.CoolingDevice,
            }));
    }

    [Fact]
    public async Task DisabledProvider_EmitsNoSyntheticDevicesSensorsOrReadings()
    {
        var provider = new SimulatedHardwareProvider(
            seed: 42,
            scope: SimulatedHardwareScope.UnsupportedFallbacksOnly);
        provider.SetEnabled(false);

        var snapshot = await provider.CaptureAsync();

        Assert.False(provider.IsEnabled);
        Assert.Empty(snapshot.Devices);
        Assert.Empty(snapshot.Sensors);
        Assert.Empty(snapshot.Readings);
        var status = Assert.Single(snapshot.Providers);
        Assert.Equal(ProviderHealth.Healthy, status.Health);
        Assert.Equal("Simulation disabled", status.DisplayName);
    }

    private static readonly DateTimeOffset FixedNow =
        new(2026, 8, 23, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ProvidersWithSameSeedAndClock_ProduceIdenticalSamples()
    {
        var first = new SimulatedHardwareProvider(42, new FixedTimeProvider(FixedNow));
        var second = new SimulatedHardwareProvider(42, new FixedTimeProvider(FixedNow));

        for (var sequence = 0; sequence < 3; sequence++)
        {
            var firstSnapshot = await first.CaptureAsync();
            var secondSnapshot = await second.CaptureAsync();

            Assert.Equal(sequence, firstSnapshot.Sequence);
            Assert.Equal(firstSnapshot.CapturedAt, secondSnapshot.CapturedAt);
            Assert.Equal(
                firstSnapshot.Readings.Select(reading => reading.Value),
                secondSnapshot.Readings.Select(reading => reading.Value));
        }
    }

    [Fact]
    public async Task Snapshot_IsReadOnlyAndDoesNotAdvertiseFanControl()
    {
        var provider = new SimulatedHardwareProvider(0, new FixedTimeProvider(FixedNow));

        var snapshot = await provider.CaptureAsync();

        Assert.Equal(6, snapshot.Devices.Count);
        Assert.Equal(13, snapshot.Sensors.Count);
        Assert.All(snapshot.Devices, device =>
            Assert.False(device.Capabilities.HasFlag(HardwareCapability.FanControl)));
        Assert.All(snapshot.Readings, reading =>
            Assert.Equal(SensorQuality.Good, reading.Quality));

        Assert.Contains(snapshot.Devices, device => device.Kind == HardwareDeviceKind.Memory);
        Assert.Contains(snapshot.Devices, device => device.Kind == HardwareDeviceKind.Storage);
        Assert.Contains(snapshot.Devices, device => device.Kind == HardwareDeviceKind.Network);
        Assert.Contains(snapshot.Devices, device => device.Kind == HardwareDeviceKind.CoolingDevice);

        Assert.Contains(snapshot.Sensors, sensor =>
            sensor.DeviceId == "simulated/memory/0" &&
            sensor.Kind == SensorKind.Utilization &&
            sensor.Unit == SensorUnit.Percent);
        Assert.Contains(snapshot.Sensors, sensor =>
            sensor.DeviceId == "simulated/storage/0" && sensor.Kind == SensorKind.Temperature);
        Assert.Contains(snapshot.Sensors, sensor =>
            sensor.DeviceId == "simulated/storage/0" && sensor.Kind == SensorKind.Utilization);
        Assert.Equal(2, snapshot.Sensors.Count(sensor =>
            sensor.DeviceId == "simulated/network/0" &&
            sensor.Kind == SensorKind.DataRate &&
            sensor.Unit == SensorUnit.BytePerSecond));
        Assert.Contains(snapshot.Sensors, sensor =>
            sensor.DeviceId == "simulated/cooling/0" &&
            sensor.Kind == SensorKind.FanSpeed &&
            sensor.Unit == SensorUnit.RevolutionsPerMinute);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
