using System.Reflection;
using HardwareDashboard.Domain;
using HardwareDashboard.UI.ViewModels;

namespace HardwareDashboard.Application.Tests;

public sealed class ThermalPresentationRegressionTests
{
    [Theory]
    [InlineData(79.9, false, false)]
    [InlineData(80, true, false)]
    [InlineData(85, true, false)]
    [InlineData(94.9, true, false)]
    [InlineData(95, false, true)]
    public void HardwareWarningAndCritical_AreSeparateBoundaries(double temperature, bool warning, bool critical)
    {
        var vm = PresentationOnly();
        var zone = (ThermalZoneItemViewModel)Invoke(vm, "BuildThermalZone", "test/temp", "Test", "Fixture", temperature, 80d, 95d, true, "storage")!;
        Assert.Equal(warning, zone.IsElevated);
        Assert.Equal(critical, zone.IsCritical);
    }

    [Theory]
    [InlineData("CPU Core #1 Distance to TjMax", false)]
    [InlineData("TjMax", false)]
    [InlineData("CPU Core #1", true)]
    public void CatalogCpuTemperature_IsNotAStorageTemperatureOrAnAbsoluteMargin(string name, bool include)
    {
        var vm = PresentationOnly();
        var device = new HardwareDevice("test/cpu", "test", "Test CPU", HardwareDeviceKind.Cpu, HardwareCapability.Temperature);
        var sensor = new SensorDescriptor("test/catalog/core", device.Id, name, SensorKind.Temperature, SensorUnit.Celsius);
        var snapshot = new HardwareSnapshot(0, DateTimeOffset.UtcNow, [device], [sensor],
            [new SensorReading(sensor.Id, 42, SensorQuality.Good, DateTimeOffset.UtcNow)],
            [new ProviderStatus("test", "Test", ProviderHealth.Healthy)]);
        Invoke(vm, "UpdateLiveThermalZones", snapshot);
        if (include) Assert.Equal("cpu", Assert.Single(vm.LiveThermalZones).AccentKey);
        else Assert.Empty(vm.LiveThermalZones);
    }

    [Theory]
    [InlineData(0, 95)]
    [InlineData(90, 80)]
    [InlineData(-5, 95)]
    public void InvalidHardwareLimitPair_UsesExplicitReferenceLimits(double warning, double critical)
    {
        var vm = PresentationOnly();
        var device = new HardwareDevice("test/disk", "test", "Test disk", HardwareDeviceKind.Storage, HardwareCapability.Temperature);
        SensorDescriptor[] sensors = [
            new("test/catalog/temp", device.Id, "Composite Temperature", SensorKind.Temperature, SensorUnit.Celsius),
            new("test/catalog/warn", device.Id, "Warning Temperature", SensorKind.Temperature, SensorUnit.Celsius),
            new("test/catalog/crit", device.Id, "Critical Temperature", SensorKind.Temperature, SensorUnit.Celsius)];
        var at = DateTimeOffset.UtcNow;
        var snapshot = new HardwareSnapshot(0, at, [device], sensors,
            [new(sensors[0].Id, 75, SensorQuality.Good, at), new(sensors[1].Id, warning, SensorQuality.Good, at), new(sensors[2].Id, critical, SensorQuality.Good, at)],
            [new ProviderStatus("test", "Test", ProviderHealth.Healthy)]);
        Invoke(vm, "UpdateLiveThermalZones", snapshot);
        var zone = Assert.Single(vm.LiveThermalZones);
        Assert.True(zone.IsElevated);
        Assert.False(zone.IsCritical);
        Assert.Contains("参考", zone.LimitText);
    }

    private static MainViewModel PresentationOnly() => HardwareDashboard.TestSupport.PresentationViewModelFixture.Create();
    private static object? Invoke(MainViewModel vm, string name, params object[] args) =>
        typeof(MainViewModel).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(vm, args);
}
