using System.Collections.Specialized;
using HardwareDashboard.Domain;
using HardwareDashboard.TestSupport;

namespace HardwareDashboard.Application.Tests;

public sealed class SensorRefreshRegressionTests
{
    [Fact]
    public void ReadingUpdates_KeepTheSameRowsGroupsAndCollections()
    {
        var vm = PresentationViewModelFixture.Create();
        PresentationViewModelFixture.Invoke(vm, "UpdateSensorReadings", Snapshot(1, 42));
        var rows = vm.AllSensorReadings;
        var groups = vm.SensorDisplayGroups;
        var group = Assert.Single(groups);
        var items = group.Items;
        var row = Assert.Single(rows);
        group.IsExpanded = false;
        row.IsInspected = true;
        var collectionEvents = 0;
        ((INotifyCollectionChanged)items).CollectionChanged += (_, _) => collectionEvents++;

        PresentationViewModelFixture.Invoke(vm, "UpdateSensorReadings", Snapshot(2, 65));
        Assert.Same(rows, vm.AllSensorReadings);
        Assert.Same(groups, vm.SensorDisplayGroups);
        Assert.Same(group, Assert.Single(vm.SensorDisplayGroups));
        Assert.Same(items, group.Items);
        Assert.Equal("65.0", row.ValueText);
        Assert.True(row.IsInspected);
        Assert.False(group.IsExpanded);
        Assert.Equal(0, collectionEvents);
    }

    [Fact]
    public void RemovedInspectorSensor_IsUnavailableAndReconnectsByIdentity()
    {
        var vm = PresentationViewModelFixture.Create();
        PresentationViewModelFixture.Invoke(vm, "UpdateSensorReadings", Snapshot(1, 42));
        vm.InspectedSensor = Assert.Single(vm.AllSensorReadings);
        var group = Assert.Single(vm.SensorDisplayGroups);
        var removed = vm.InspectedSensor;
        PresentationViewModelFixture.Invoke(vm, "UpdateSensorReadings", Snapshot(2, null));
        PresentationViewModelFixture.Invoke(vm, "RefreshInspectedSensor");
        Assert.Equal("--", vm.InspectedSensorValueText);
        Assert.True(removed.IsUnavailable);
        Assert.False(removed.IsGood);
        Assert.Empty(vm.SensorDisplayGroups);
        Assert.Empty(group.Items);
        PresentationViewModelFixture.Invoke(vm, "UpdateSensorReadings", Snapshot(3, 70));
        PresentationViewModelFixture.Invoke(vm, "RefreshInspectedSensor");
        Assert.NotSame(removed, vm.InspectedSensor);
        Assert.Equal("70.0", vm.InspectedSensorValueText);
        Assert.True(vm.InspectedSensor!.IsGood);
    }

    [Fact]
    public void MetadataChange_ReplacesOnlyTheChangedIdentityAndPreservesAliasAndFavorite()
    {
        var vm = PresentationViewModelFixture.Create();
        PresentationViewModelFixture.Set(vm, "_favoriteSensorIds", new HashSet<string> { "test/load" });
        PresentationViewModelFixture.Set(vm, "_sensorAliases", new Dictionary<string, string> { ["test/load"] = "My CPU" });
        PresentationViewModelFixture.Invoke(vm, "UpdateSensorReadings", Snapshot(1, 42));
        var old = Assert.Single(vm.AllSensorReadings);
        vm.InspectedSensor = old;
        var original = Snapshot(2, 70);
        var changed = new SensorDescriptor("test/load", original.Devices[0].Id, "Renamed Load", SensorKind.Utilization, SensorUnit.Percent);
        var snapshot = new HardwareSnapshot(original.Sequence, original.CapturedAt, original.Devices, [changed], original.Readings, original.Providers);
        PresentationViewModelFixture.Invoke(vm, "UpdateSensorReadings", snapshot);
        PresentationViewModelFixture.Invoke(vm, "RefreshInspectedSensor");
        var row = Assert.Single(vm.AllSensorReadings);
        Assert.NotSame(old, row);
        Assert.Same(row, vm.InspectedSensor);
        Assert.Equal("Renamed Load", row.SensorName);
        Assert.Equal("My CPU", row.AliasText);
        Assert.True(row.IsFavorite);
        Assert.True(row.IsInspected);
    }

    [Fact]
    public void QualityChanges_UpdateDerivedFlagsAndFilteredMembership()
    {
        var vm = PresentationViewModelFixture.Create();
        PresentationViewModelFixture.Invoke(vm, "UpdateSensorReadings", Snapshot(1, 42));
        var row = Assert.Single(vm.AllSensorReadings);
        var notified = new List<string?>();
        row.PropertyChanged += (_, e) => notified.Add(e.PropertyName);
        vm.SensorQualityFilterIndex = 1;
        PresentationViewModelFixture.Invoke(vm, "UpdateSensorReadings", Snapshot(2, 42, SensorQuality.Stale));
        Assert.Same(row, Assert.Single(vm.AllSensorReadings));
        Assert.True(row.IsStale);
        Assert.True(row.IsProblem);
        Assert.False(row.IsGood);
        Assert.Empty(vm.VisibleSensorReadings);
        Assert.Contains(nameof(row.IsStale), notified);
        Assert.Contains(nameof(row.IsGood), notified);
    }

    internal static HardwareSnapshot Snapshot(long sequence, double? value, SensorQuality quality = SensorQuality.Good)
    {
        var at = DateTimeOffset.UnixEpoch.AddDays(1).AddSeconds(sequence);
        var device = new HardwareDevice("test/cpu", "test", "CPU", HardwareDeviceKind.Cpu, HardwareCapability.Telemetry);
        var sensor = new SensorDescriptor("test/load", device.Id, "Load", SensorKind.Utilization, SensorUnit.Percent);
        return new HardwareSnapshot(sequence, at, value is null ? [] : [device], value is null ? [] : [sensor],
            value is null ? [] : [new SensorReading(sensor.Id, value, quality, at)], [new ProviderStatus("test", "Test", ProviderHealth.Healthy)]);
    }
}
