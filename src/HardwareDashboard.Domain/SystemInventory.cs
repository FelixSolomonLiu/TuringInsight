using System.Collections.ObjectModel;

namespace HardwareDashboard.Domain;

/// <summary>
/// Describes whether a read-only inventory value or section could be collected.
/// </summary>
public enum InventoryReadState
{
    Available = 0,
    Unavailable = 1,
    AccessDenied = 2,
    Failed = 3,
}

public sealed record InventoryReadStatus
{
    public InventoryReadStatus(InventoryReadState state, string? diagnostic = null)
    {
        State = ModelGuard.DefinedEnum(state, nameof(state));

        if (state == InventoryReadState.Available && !string.IsNullOrWhiteSpace(diagnostic))
        {
            throw new ArgumentException(
                "An available inventory value cannot have a diagnostic.",
                nameof(diagnostic));
        }

        if (state != InventoryReadState.Available && string.IsNullOrWhiteSpace(diagnostic))
        {
            throw new ArgumentException(
                "An unavailable inventory value must explain why it is unavailable.",
                nameof(diagnostic));
        }

        Diagnostic = string.IsNullOrWhiteSpace(diagnostic)
            ? null
            : ModelGuard.DisplayText(diagnostic, nameof(diagnostic), 512);
    }

    public InventoryReadState State { get; }

    public string? Diagnostic { get; }

    public bool IsAvailable => State == InventoryReadState.Available;

    public static InventoryReadStatus Available { get; } = new(InventoryReadState.Available);
}

public sealed record OperatingSystemInventory
{
    public OperatingSystemInventory(
        string description,
        string version,
        string operatingSystemArchitecture,
        string processArchitecture)
    {
        Description = ModelGuard.DisplayText(description, nameof(description));
        Version = ModelGuard.DisplayText(version, nameof(version));
        OperatingSystemArchitecture = ModelGuard.DisplayText(
            operatingSystemArchitecture,
            nameof(operatingSystemArchitecture));
        ProcessArchitecture = ModelGuard.DisplayText(processArchitecture, nameof(processArchitecture));
    }

    public string Description { get; }

    public string Version { get; }

    public string OperatingSystemArchitecture { get; }

    public string ProcessArchitecture { get; }
}

public sealed record MachineInventory
{
    public MachineInventory(
        string? manufacturer,
        InventoryReadStatus manufacturerStatus,
        string? model,
        InventoryReadStatus modelStatus)
    {
        ArgumentNullException.ThrowIfNull(manufacturerStatus);
        ArgumentNullException.ThrowIfNull(modelStatus);

        Manufacturer = ValidateOptionalValue(
            manufacturer,
            manufacturerStatus,
            nameof(manufacturer));
        Model = ValidateOptionalValue(model, modelStatus, nameof(model));
        ManufacturerStatus = manufacturerStatus;
        ModelStatus = modelStatus;
    }

    public string? Manufacturer { get; }

    public InventoryReadStatus ManufacturerStatus { get; }

    public string? Model { get; }

    public InventoryReadStatus ModelStatus { get; }

    private static string? ValidateOptionalValue(
        string? value,
        InventoryReadStatus status,
        string parameterName)
    {
        if (status.IsAvailable)
        {
            return ModelGuard.DisplayText(value!, parameterName);
        }

        if (value is not null)
        {
            throw new ArgumentException(
                "An unavailable inventory field cannot contain a value.",
                parameterName);
        }

        return null;
    }
}

public sealed record ProcessorInventory
{
    public ProcessorInventory(
        string? model,
        InventoryReadStatus modelStatus,
        int logicalProcessorCount)
    {
        ArgumentNullException.ThrowIfNull(modelStatus);

        if (logicalProcessorCount <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(logicalProcessorCount),
                logicalProcessorCount,
                "The logical processor count must be positive.");
        }

        if (modelStatus.IsAvailable)
        {
            Model = ModelGuard.DisplayText(model!, nameof(model));
        }
        else if (model is not null)
        {
            throw new ArgumentException(
                "An unavailable CPU model cannot contain a value.",
                nameof(model));
        }

        ModelStatus = modelStatus;
        LogicalProcessorCount = logicalProcessorCount;
    }

    public string? Model { get; }

    public InventoryReadStatus ModelStatus { get; }

    public int LogicalProcessorCount { get; }
}

public sealed record MemoryInventory
{
    public MemoryInventory(ulong? totalPhysicalBytes, InventoryReadStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);

        if (status.IsAvailable && totalPhysicalBytes is null or 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(totalPhysicalBytes),
                totalPhysicalBytes,
                "Available physical memory must be greater than zero.");
        }

        if (!status.IsAvailable && totalPhysicalBytes is not null)
        {
            throw new ArgumentException(
                "Unavailable physical memory cannot contain a value.",
                nameof(totalPhysicalBytes));
        }

        TotalPhysicalBytes = totalPhysicalBytes;
        Status = status;
    }

    public ulong? TotalPhysicalBytes { get; }

    public InventoryReadStatus Status { get; }
}

public sealed record FixedDriveInventory
{
    public FixedDriveInventory(string name, long totalBytes, long availableBytes)
    {
        Name = ModelGuard.DisplayText(name, nameof(name));

        if (totalBytes < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(totalBytes), totalBytes, "Capacity cannot be negative.");
        }

        if (availableBytes < 0 || availableBytes > totalBytes)
        {
            throw new ArgumentOutOfRangeException(
                nameof(availableBytes),
                availableBytes,
                "Available capacity must be between zero and total capacity.");
        }

        TotalBytes = totalBytes;
        AvailableBytes = availableBytes;
    }

    public string Name { get; }

    public long TotalBytes { get; }

    public long AvailableBytes { get; }
}

public enum NetworkAdapterState
{
    Unknown = 0,
    Up = 1,
    Down = 2,
    Testing = 3,
    Dormant = 4,
    NotPresent = 5,
    LowerLayerDown = 6,
}

public sealed record NetworkAdapterInventory
{
    public NetworkAdapterInventory(
        string name,
        NetworkAdapterState state,
        long? speedBitsPerSecond)
    {
        Name = ModelGuard.DisplayText(name, nameof(name));
        State = ModelGuard.DefinedEnum(state, nameof(state));

        if (speedBitsPerSecond is <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(speedBitsPerSecond),
                speedBitsPerSecond,
                "A reported link speed must be positive.");
        }

        SpeedBitsPerSecond = speedBitsPerSecond;
    }

    public string Name { get; }

    public NetworkAdapterState State { get; }

    public long? SpeedBitsPerSecond { get; }
}

public enum HardwareInventoryCategory
{
    Processor = 0,
    Motherboard = 1,
    Memory = 2,
    Graphics = 3,
    Display = 4,
    Storage = 5,
    Audio = 6,
    Network = 7,
    Battery = 8,
    Keyboard = 9,
    PointingDevice = 10,
    Bluetooth = 11,
    UsbController = 12,
}

/// <summary>
/// One privacy-safe hardware identity row. Serial numbers, addresses and user or
/// machine identifiers are deliberately not represented by this model.
/// </summary>
public sealed record HardwareInventoryEntry
{
    public HardwareInventoryEntry(
        HardwareInventoryCategory category,
        string name,
        string? detail = null)
    {
        Category = ModelGuard.DefinedEnum(category, nameof(category));
        Name = ModelGuard.DisplayText(name, nameof(name));
        Detail = string.IsNullOrWhiteSpace(detail)
            ? null
            : ModelGuard.DisplayText(detail, nameof(detail), 512);
    }

    public HardwareInventoryCategory Category { get; }

    public string Name { get; }

    public string? Detail { get; }
}

/// <summary>
/// A privacy-minimized, read-only view of the local machine. It intentionally excludes
/// host names, user names, serial numbers, MAC addresses and IP addresses.
/// </summary>
public sealed class SystemInventorySnapshot
{
    public SystemInventorySnapshot(
        DateTimeOffset capturedAt,
        OperatingSystemInventory operatingSystem,
        MachineInventory machine,
        ProcessorInventory processor,
        MemoryInventory memory,
        IEnumerable<FixedDriveInventory> fixedDrives,
        InventoryReadStatus fixedDrivesStatus,
        IEnumerable<NetworkAdapterInventory> activeNetworkAdapters,
        InventoryReadStatus networkAdaptersStatus,
        IEnumerable<HardwareInventoryEntry>? detailedHardware = null,
        InventoryReadStatus? detailedHardwareStatus = null)
    {
        ArgumentNullException.ThrowIfNull(operatingSystem);
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(processor);
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(fixedDrives);
        ArgumentNullException.ThrowIfNull(fixedDrivesStatus);
        ArgumentNullException.ThrowIfNull(activeNetworkAdapters);
        ArgumentNullException.ThrowIfNull(networkAdaptersStatus);

        var driveArray = fixedDrives.ToArray();
        var networkArray = activeNetworkAdapters.ToArray();
        var detailedHardwareArray = detailedHardware?.ToArray() ?? [];
        detailedHardwareStatus ??= InventoryReadStatus.Available;

        if (driveArray.Any(static drive => drive is null))
        {
            throw new ArgumentException("Drive collections cannot contain null elements.", nameof(fixedDrives));
        }

        if (networkArray.Any(static adapter => adapter is null))
        {
            throw new ArgumentException(
                "Network adapter collections cannot contain null elements.",
                nameof(activeNetworkAdapters));
        }

        if (detailedHardwareArray.Any(static entry => entry is null))
        {
            throw new ArgumentException(
                "Detailed hardware collections cannot contain null elements.",
                nameof(detailedHardware));
        }

        if (!fixedDrivesStatus.IsAvailable && driveArray.Length != 0)
        {
            throw new ArgumentException(
                "An unavailable drive section cannot contain values.",
                nameof(fixedDrives));
        }

        if (!networkAdaptersStatus.IsAvailable && networkArray.Length != 0)
        {
            throw new ArgumentException(
                "An unavailable network section cannot contain values.",
                nameof(activeNetworkAdapters));
        }


        if (!detailedHardwareStatus.IsAvailable && detailedHardwareArray.Length != 0)
        {
            throw new ArgumentException(
                "An unavailable detailed hardware section cannot contain values.",
                nameof(detailedHardware));
        }

        CapturedAt = ModelGuard.Timestamp(capturedAt, nameof(capturedAt));
        OperatingSystem = operatingSystem;
        Machine = machine;
        Processor = processor;
        Memory = memory;
        FixedDrives = Array.AsReadOnly(driveArray);
        FixedDrivesStatus = fixedDrivesStatus;
        ActiveNetworkAdapters = Array.AsReadOnly(networkArray);
        NetworkAdaptersStatus = networkAdaptersStatus;
        DetailedHardware = Array.AsReadOnly(detailedHardwareArray);
        DetailedHardwareStatus = detailedHardwareStatus;
    }

    public DateTimeOffset CapturedAt { get; }

    public OperatingSystemInventory OperatingSystem { get; }

    public MachineInventory Machine { get; }

    public ProcessorInventory Processor { get; }

    public MemoryInventory Memory { get; }

    public ReadOnlyCollection<FixedDriveInventory> FixedDrives { get; }

    public InventoryReadStatus FixedDrivesStatus { get; }

    public ReadOnlyCollection<NetworkAdapterInventory> ActiveNetworkAdapters { get; }

    public InventoryReadStatus NetworkAdaptersStatus { get; }

    public ReadOnlyCollection<HardwareInventoryEntry> DetailedHardware { get; }

    public InventoryReadStatus DetailedHardwareStatus { get; }
}
