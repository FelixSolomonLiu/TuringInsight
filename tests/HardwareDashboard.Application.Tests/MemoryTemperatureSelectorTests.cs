using HardwareDashboard.Domain;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class MemoryTemperatureSelectorTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 4, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Select_PrefersHottestDirectMemoryTemperature()
    {
        var snapshot = Snapshot(
            ("memory-0", HardwareDeviceKind.Memory, "DIMM A", "DIMM A Temperature", 45d, SensorQuality.Good),
            ("memory-1", HardwareDeviceKind.Memory, "DIMM B", "DIMM B Temperature", 51d, SensorQuality.Good));

        var result = MemoryTemperatureSelector.Select(snapshot);

        Assert.NotNull(result);
        Assert.Equal("provider/sensor/memory-1", result.SensorId);
        Assert.Equal(51d, result.Value);
        Assert.Contains("DIMM B", result.SourceText, StringComparison.Ordinal);
    }

    [Fact]
    public void Select_AcceptsNamedMotherboardMemorySensor()
    {
        var snapshot = Snapshot(
            ("spd-0", HardwareDeviceKind.Motherboard, "Embedded Controller", "SPD Hub Temperature", 47d, SensorQuality.Good));

        var result = MemoryTemperatureSelector.Select(snapshot);

        Assert.NotNull(result);
        Assert.Equal("provider/sensor/spd-0", result.SensorId);
    }

    [Fact]
    public void Select_RejectsGpuMemoryJunctionAndUnavailableValues()
    {
        var snapshot = Snapshot(
            ("gpu-junction", HardwareDeviceKind.Gpu, "GPU", "Memory Junction", 86d, SensorQuality.Good),
            ("dimm-offline", HardwareDeviceKind.Memory, "DIMM", "Temperature", null, SensorQuality.Unavailable));

        Assert.Null(MemoryTemperatureSelector.Select(snapshot));
    }

    private static HardwareSnapshot Snapshot(params SensorCase[] cases)
    {
        const string providerId = "provider";
        var devices = cases.Select((item, index) => new HardwareDevice(
            $"provider/device/{index}",
            providerId,
            item.DeviceName,
            item.DeviceKind,
            HardwareCapability.Telemetry | HardwareCapability.Temperature)).ToArray();
        var sensors = cases.Select((item, index) => new SensorDescriptor(
            $"provider/sensor/{item.Id}",
            devices[index].Id,
            item.SensorName,
            SensorKind.Temperature,
            SensorUnit.Celsius)).ToArray();
        var readings = cases.Select((item, index) => new SensorReading(
            sensors[index].Id,
            item.Value,
            item.Quality,
            Now)).ToArray();

        return new HardwareSnapshot(
            1,
            Now,
            devices,
            sensors,
            readings,
            [new ProviderStatus(providerId, "Provider", ProviderHealth.Healthy)]);
    }

    private sealed record SensorCase(
        string Id,
        HardwareDeviceKind DeviceKind,
        string DeviceName,
        string SensorName,
        double? Value,
        SensorQuality Quality)
    {
        public static implicit operator SensorCase(
            (string Id, HardwareDeviceKind DeviceKind, string DeviceName, string SensorName, double? Value, SensorQuality Quality) value) =>
            new(value.Id, value.DeviceKind, value.DeviceName, value.SensorName, value.Value, value.Quality);
    }
}
