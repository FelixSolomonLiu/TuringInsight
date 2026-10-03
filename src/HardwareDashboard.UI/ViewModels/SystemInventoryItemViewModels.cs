namespace HardwareDashboard.UI.ViewModels;

public sealed record SystemDriveItemViewModel(
    string Name,
    string CapacityText,
    string AvailableText);

public sealed record SystemNetworkItemViewModel(
    string Name,
    string StateText,
    string SpeedText);
