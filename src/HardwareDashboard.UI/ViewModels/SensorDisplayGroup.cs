using CommunityToolkit.Mvvm.ComponentModel;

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
    public string Heading => $"{DisplayName}  ({Items.Count})";
    partial void OnDisplayNameChanged(string value) => OnPropertyChanged(nameof(Heading));
    partial void OnItemsChanged(IReadOnlyList<SensorReadingItemViewModel> value) => OnPropertyChanged(nameof(Heading));
}
