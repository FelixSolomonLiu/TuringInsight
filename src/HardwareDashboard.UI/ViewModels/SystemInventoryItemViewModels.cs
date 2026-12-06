namespace HardwareDashboard.UI.ViewModels;

public sealed record SystemDriveItemViewModel(
    string Name,
    string CapacityText,
    string AvailableText);

public sealed record SystemNetworkItemViewModel(
    string Name,
    string StateText,
    string SpeedText);

public sealed record SystemHardwareDetailItemViewModel(
    string Name,
    string? Detail,
    bool IsUnavailable)
{
    public bool HasDetail => !string.IsNullOrWhiteSpace(Detail);
}

public sealed record SystemHardwareGroupViewModel(
    string Label,
    IReadOnlyList<SystemHardwareDetailItemViewModel> Items);
