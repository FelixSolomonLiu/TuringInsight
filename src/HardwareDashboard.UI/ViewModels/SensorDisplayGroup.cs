using Avalonia.Media;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.UI.ViewModels;

public sealed partial class SensorDisplayGroup : ObservableObject
{
    [ObservableProperty] private bool _isExpanded = true;
    [ObservableProperty] private string _displayName;
    private readonly ObservableCollection<SensorReadingItemViewModel> _items = new();
    public IReadOnlyList<SensorReadingItemViewModel> Items
    {
        get => _items;
        set
        {
            StableCollection.Update(_items, value);
            OnPropertyChanged(nameof(Heading));
        }
    }

    public SensorDisplayGroup(string name, IReadOnlyList<SensorReadingItemViewModel> items)
    {
        Name = name;
        _displayName = name;
        Items = items;
    }

    public string Name { get; }
    public Geometry IconGeometry => UiIconCatalog.ForDeviceKind(Name);
    public bool IsCpu => Name == "CPU";
    public bool IsGpu => Name == "GPU";
    public bool IsMemory => Name == "MEMORY";
    public bool IsStorage => Name == "STORAGE";
    public bool IsNetwork => Name == "NETWORK";
    public bool IsCooling => Name is "COOLINGDEVICE" or "FANCONTROLLER";
    public string Heading => $"{DisplayName}  ({Items.Count})";
    partial void OnDisplayNameChanged(string value) => OnPropertyChanged(nameof(Heading));
}

internal static class StableCollection
{
    public static void Update<T>(ObservableCollection<T> collection, IReadOnlyList<T> desired) where T : class
    {
        var retained = new HashSet<T>(desired, ReferenceEqualityComparer.Instance);
        for (var i = collection.Count - 1; i >= 0; i--)
            if (!retained.Contains(collection[i])) collection.RemoveAt(i);
        for (var i = 0; i < desired.Count; i++)
        {
            if (i < collection.Count && ReferenceEquals(collection[i], desired[i])) continue;
            var existing = collection.IndexOf(desired[i]);
            if (existing >= 0) collection.Move(existing, i);
            else collection.Insert(i, desired[i]);
        }
    }
}
