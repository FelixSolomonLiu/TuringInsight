using HardwareDashboard.Domain;

namespace HardwareDashboard.Application;

internal interface ISystemInventoryProbe
{
    string OperatingSystemDescription { get; }

    string OperatingSystemVersion { get; }

    string OperatingSystemArchitecture { get; }

    string ProcessArchitecture { get; }

    int LogicalProcessorCount { get; }

    string? ReadMachineManufacturer(CancellationToken cancellationToken);

    string? ReadMachineModel(CancellationToken cancellationToken);

    string? ReadProcessorModel(CancellationToken cancellationToken);

    ulong? ReadTotalPhysicalMemoryBytes(CancellationToken cancellationToken);

    IReadOnlyList<FixedDriveInventory> ReadFixedDrives(CancellationToken cancellationToken);

    IReadOnlyList<NetworkAdapterInventory> ReadActiveNetworkAdapters(CancellationToken cancellationToken);

    IReadOnlyList<HardwareInventoryEntry> ReadDetailedHardware(CancellationToken cancellationToken) => [];
}
