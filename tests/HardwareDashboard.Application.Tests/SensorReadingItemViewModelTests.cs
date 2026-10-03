// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Domain;
using HardwareDashboard.UI.ViewModels;

namespace HardwareDashboard.Application.Tests;

public sealed class SensorReadingItemViewModelTests
{
    [Theory]
    [InlineData(SensorUnit.Byte, "GB")]
    [InlineData(SensorUnit.BytePerSecond, "GB/s")]
    public void ScaledByteValues_ContainExactlyOneUnit(SensorUnit unit, string suffix)
    {
        var device = new HardwareDevice("fixture/device", "fixture", "Device", HardwareDeviceKind.Storage, HardwareCapability.Telemetry);
        var sensor = new SensorDescriptor("fixture/sensor", device.Id, "Bytes", SensorKind.Utilization, unit);
        var reading = new SensorReading(sensor.Id, 1_500_000_000, SensorQuality.Good, DateTimeOffset.UtcNow);
        var item = SensorReadingItemViewModel.From(sensor, reading, device);

        Assert.EndsWith(" " + suffix, item.ValueText, StringComparison.Ordinal);
        Assert.Empty(item.UnitText);
    }

    [Fact]
    public void StaleReading_IsExplicitlyMarkedAsProblem()
    {
        var device = new HardwareDevice("fixture/device", "fixture", "Device", HardwareDeviceKind.Cpu, HardwareCapability.Telemetry);
        var sensor = new SensorDescriptor("fixture/sensor", device.Id, "Load", SensorKind.Utilization, SensorUnit.Percent);
        var item = SensorReadingItemViewModel.From(sensor, new SensorReading(sensor.Id, 42, SensorQuality.Stale, DateTimeOffset.UtcNow), device);
        Assert.Equal("STALE", item.Quality);
        Assert.True(item.IsProblem);
        Assert.False(item.IsGood);
    }

    [Fact]
    public void EstimatedReading_IsNotStyledAsGood()
    {
        var device = new HardwareDevice("fixture/device", "fixture", "Device", HardwareDeviceKind.Gpu, HardwareCapability.Telemetry);
        var sensor = new SensorDescriptor("fixture/sensor", device.Id, "Load", SensorKind.Utilization, SensorUnit.Percent);
        var item = SensorReadingItemViewModel.From(sensor, new SensorReading(sensor.Id, 42, SensorQuality.Estimated, DateTimeOffset.UtcNow), device);
        Assert.True(item.IsEstimated);
        Assert.False(item.IsGood);
        Assert.False(item.IsProblem);
    }
    [Fact]
    public void From_PreservesProviderUnitQualityAndSearchableSource()
    {
        var device = new HardwareDevice(
            "lhm-loopback/catalog/device/abc",
            "lhm-loopback",
            "Mainboard",
            HardwareDeviceKind.Motherboard,
            HardwareCapability.Inventory |
            HardwareCapability.Telemetry |
            HardwareCapability.FanSpeed);
        var sensor = new SensorDescriptor(
            "lhm-loopback/catalog/sensor/def",
            device.Id,
            "Chassis Fan #1",
            SensorKind.FanSpeed,
            SensorUnit.RevolutionsPerMinute,
            0,
            100_000);
        var reading = new SensorReading(
            sensor.Id,
            1_234,
            SensorQuality.Good,
            new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero),
            "LibreHardwareMonitor raw sensor /lpc/fan/0 (Fan).");

        var item = SensorReadingItemViewModel.From(sensor, reading, device);

        Assert.Equal("1234", item.ValueText);
        Assert.Equal("RPM", item.UnitText);
        Assert.Equal("GOOD", item.Quality);
        Assert.Equal("LHM-LOOPBACK", item.Provider);
        Assert.True(item.IsGood);
        Assert.False(item.IsProblem);
        Assert.Contains("/lpc/fan/0", item.SearchIndex, StringComparison.Ordinal);
    }

    [Fact]
    public void From_UnavailableReadingDisplaysMissingInsteadOfZero()
    {
        var device = new HardwareDevice(
            "runtime/device/0",
            "runtime",
            "Device",
            HardwareDeviceKind.Cpu,
            HardwareCapability.Telemetry);
        var sensor = new SensorDescriptor(
            "runtime/device/0/temperature/0",
            device.Id,
            "Temperature",
            SensorKind.Temperature,
            SensorUnit.Celsius);
        var reading = new SensorReading(
            sensor.Id,
            null,
            SensorQuality.Unavailable,
            DateTimeOffset.UtcNow,
            "Not exposed.");

        var item = SensorReadingItemViewModel.From(sensor, reading, device);

        Assert.Equal("--", item.ValueText);
        Assert.True(item.IsProblem);
        Assert.False(item.IsGood);
    }

    [Fact]
    public void From_AppliesFavoriteAndAliasToDisplayAndSearch()
    {
        var device = new HardwareDevice(
            "runtime/device/0",
            "runtime",
            "Processor",
            HardwareDeviceKind.Cpu,
            HardwareCapability.Telemetry);
        var sensor = new SensorDescriptor(
            "runtime/device/0/load/0",
            device.Id,
            "Total load",
            SensorKind.Utilization,
            SensorUnit.Percent);
        var reading = new SensorReading(
            sensor.Id,
            42,
            SensorQuality.Good,
            DateTimeOffset.UtcNow);

        var item = SensorReadingItemViewModel.From(sensor, reading, device, true, "CPU 总负载");

        Assert.True(item.IsFavorite);
        Assert.Equal("CPU 总负载", item.DisplayName);
        Assert.Equal("Utilization", item.SensorKind);
        Assert.Contains("CPU 总负载", item.SearchIndex, StringComparison.Ordinal);
    }
}
