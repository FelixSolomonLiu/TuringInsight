using System.Collections.ObjectModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using HardwareDashboard.Domain;
using HardwareDashboard.UI.Services;
using HardwareDashboard.UI.ViewModels;

namespace HardwareDashboard.TestSupport;

internal static class PresentationViewModelFixture
{
    // Initialize only the presentation state used by these tests. Never run the
    // production constructor: it starts providers, inventory, and user settings.
    public static MainViewModel Create()
    {
        var vm = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
        Set(vm, "<Text>k__BackingField", new UiTextCatalog());
        Set(vm, "_readingQualities", new Dictionary<string, SensorQuality>());
        Set(vm, "_sensorItemsById", new Dictionary<string, SensorReadingItemViewModel>());
        Set(vm, "_sensorDisplayGroups", new Dictionary<string, SensorDisplayGroup>());
        Set(vm, "_visibleSensorDisplayGroups", new ObservableCollection<SensorDisplayGroup>());
        Set(vm, "_favoriteSensorIds", new HashSet<string>());
        Set(vm, "_sensorAliases", new Dictionary<string, string>());
        Set(vm, "_allSensorReadings", Array.Empty<SensorReadingItemViewModel>());
        Set(vm, "_visibleSensorReadings", Array.Empty<SensorReadingItemViewModel>());
        Set(vm, "_sensorProviderOptions", Array.Empty<string>());
        foreach (var name in new[] { "_activeCpuTemperatureSensorId", "_activeGpuTemperatureSensorId", "_activeMemoryTemperatureSensorId", "_activeStorageTemperatureSensorId", "_sensorSearchText" })
            Set(vm, name, string.Empty);
        Set(vm, "_selectedSensorTypeFilter", "All");
        Set(vm, "_selectedSensorDeviceFilter", "All");
        Set(vm, "_sensorAliasTargetId", string.Empty);
        Set(vm, "_sensorAliasTargetText", string.Empty);
        Set(vm, "_sensorAliasDraft", string.Empty);
        Set(vm, "_sensorCatalogPersistenceState", "LOADED");
        return vm;
    }

    public static void Set(MainViewModel vm, string name, object value) =>
        typeof(MainViewModel).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(vm, value);
    public static object? Invoke(MainViewModel vm, string name, params object[] args) =>
        typeof(MainViewModel).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
            .Single(method => method.Name == name && method.GetParameters().Length == args.Length).Invoke(vm, args);
}
