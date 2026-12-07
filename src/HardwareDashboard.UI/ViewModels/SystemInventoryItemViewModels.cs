using Avalonia.Media;
using HardwareDashboard.Domain;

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
    IReadOnlyList<SystemHardwareDetailItemViewModel> Items,
    HardwareInventoryCategory Category)
{
    public Geometry Icon => IconGeometries[Category];

    private static readonly IReadOnlyDictionary<HardwareInventoryCategory, Geometry> IconGeometries = new Dictionary<HardwareInventoryCategory, Geometry>
    {
        [HardwareInventoryCategory.Processor] = Geometry.Parse("M12 20v2m0-20v2m5 16v2m0-20v2M2 12h2m-2 5h2M2 7h2m16 5h2m-2 5h2M20 7h2M7 20v2M7 2v2 M6.0 4.0 H18.0 A2.0 2.0 0 0 1 20.0 6.0 V18.0 A2.0 2.0 0 0 1 18.0 20.0 H6.0 A2.0 2.0 0 0 1 4.0 18.0 V6.0 A2.0 2.0 0 0 1 6.0 4.0 Z M9.0 8.0 H15.0 A1.0 1.0 0 0 1 16.0 9.0 V15.0 A1.0 1.0 0 0 1 15.0 16.0 H9.0 A1.0 1.0 0 0 1 8.0 15.0 V9.0 A1.0 1.0 0 0 1 9.0 8.0 Z"),
        [HardwareInventoryCategory.Motherboard] = Geometry.Parse("M5.0 3.0 H19.0 A2.0 2.0 0 0 1 21.0 5.0 V19.0 A2.0 2.0 0 0 1 19.0 21.0 H5.0 A2.0 2.0 0 0 1 3.0 19.0 V5.0 A2.0 2.0 0 0 1 5.0 3.0 Z M11 9h4a2 2 0 0 0 2-2V3 M11.0 9.0 A2.0 2.0 0 1 1 7.0 9.0 A2.0 2.0 0 1 1 11.0 9.0 Z M7 21v-4a2 2 0 0 1 2-2h4 M17.0 15.0 A2.0 2.0 0 1 1 13.0 15.0 A2.0 2.0 0 1 1 17.0 15.0 Z"),
        [HardwareInventoryCategory.Memory] = Geometry.Parse("M12 12v-2m0 8v-2m4-4v-2m0 8v-2M2 11h1.5M20 18v-2m.5-5H22M4 18v-2m4-4v-2m0 8v-2 M4.0 6.0 H20.0 A2.0 2.0 0 0 1 22.0 8.0 V14.0 A2.0 2.0 0 0 1 20.0 16.0 H4.0 A2.0 2.0 0 0 1 2.0 14.0 V8.0 A2.0 2.0 0 0 1 4.0 6.0 Z"),
        [HardwareInventoryCategory.Graphics] = Geometry.Parse("M2 17h18a2 2 0 0 0 2-2V7a2 2 0 0 0-2-2H2m0 16V3m5 14v3a1 1 0 0 0 1 1h5a1 1 0 0 0 1-1v-3 M18.0 11.0 A2.0 2.0 0 1 1 14.0 11.0 A2.0 2.0 0 1 1 18.0 11.0 Z M10.0 11.0 A2.0 2.0 0 1 1 6.0 11.0 A2.0 2.0 0 1 1 10.0 11.0 Z"),
        [HardwareInventoryCategory.Display] = Geometry.Parse("M4.0 3.0 H20.0 A2.0 2.0 0 0 1 22.0 5.0 V15.0 A2.0 2.0 0 0 1 20.0 17.0 H4.0 A2.0 2.0 0 0 1 2.0 15.0 V5.0 A2.0 2.0 0 0 1 4.0 3.0 Z M8 21h8m-4-4v4"),
        [HardwareInventoryCategory.Storage] = Geometry.Parse("M10 16h.01m-7.798-4.423a2 2 0 0 0-.212.896V18a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2v-5.527a2 2 0 0 0-.212-.896L18.55 5.11A2 2 0 0 0 16.76 4H7.24a2 2 0 0 0-1.79 1.11zm19.734.436H2.054M6 16h.01"),
        [HardwareInventoryCategory.Audio] = Geometry.Parse("M6.0 2.0 H18.0 A2.0 2.0 0 0 1 20.0 4.0 V20.0 A2.0 2.0 0 0 1 18.0 22.0 H6.0 A2.0 2.0 0 0 1 4.0 20.0 V4.0 A2.0 2.0 0 0 1 6.0 2.0 Z M12 6h.01 M16.0 14.0 A4.0 4.0 0 1 1 8.0 14.0 A4.0 4.0 0 1 1 16.0 14.0 Z M12 14h.01"),
        [HardwareInventoryCategory.Network] = Geometry.Parse("M17.0 16.0 H21.0 A1.0 1.0 0 0 1 22.0 17.0 V21.0 A1.0 1.0 0 0 1 21.0 22.0 H17.0 A1.0 1.0 0 0 1 16.0 21.0 V17.0 A1.0 1.0 0 0 1 17.0 16.0 Z M3.0 16.0 H7.0 A1.0 1.0 0 0 1 8.0 17.0 V21.0 A1.0 1.0 0 0 1 7.0 22.0 H3.0 A1.0 1.0 0 0 1 2.0 21.0 V17.0 A1.0 1.0 0 0 1 3.0 16.0 Z M10.0 2.0 H14.0 A1.0 1.0 0 0 1 15.0 3.0 V7.0 A1.0 1.0 0 0 1 14.0 8.0 H10.0 A1.0 1.0 0 0 1 9.0 7.0 V3.0 A1.0 1.0 0 0 1 10.0 2.0 Z M5 16v-3a1 1 0 0 1 1-1h12a1 1 0 0 1 1 1v3m-7-4V8"),
    };
}
