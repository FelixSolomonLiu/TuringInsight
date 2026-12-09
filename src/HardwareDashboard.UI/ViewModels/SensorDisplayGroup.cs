using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.UI.ViewModels;

public sealed partial class SensorDisplayGroup : ObservableObject
{
    [ObservableProperty] private bool _isExpanded = true;
    [ObservableProperty] private string _displayName;
    [ObservableProperty] private IReadOnlyList<SensorReadingItemViewModel> _items;

    public SensorDisplayGroup(string name, IReadOnlyList<SensorReadingItemViewModel> items)
    {
        Name = name;
        _displayName = name;
        _items = items;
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
    partial void OnItemsChanged(IReadOnlyList<SensorReadingItemViewModel> value) => OnPropertyChanged(nameof(Heading));
}
