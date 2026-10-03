namespace HardwareDashboard.Contracts;

public enum DeviceKindDto
{
    Unknown = 0,
    Computer = 1,
    Motherboard = 2,
    Cpu = 3,
    Gpu = 4,
    Memory = 5,
    Storage = 6,
    Network = 7,
    Battery = 8,
    CoolingDevice = 9,
    FanController = 10,
    PowerSupply = 11,
}

[Flags]
public enum HardwareCapabilityDto
{
    None = 0,
    Inventory = 1 << 0,
    Telemetry = 1 << 1,
    Temperature = 1 << 2,
    Utilization = 1 << 3,
    Clock = 1 << 4,
    Power = 1 << 5,
    Voltage = 1 << 6,
    FanSpeed = 1 << 7,
    FanControl = 1 << 8,
}

public enum SensorKindDto
{
    Unknown = 0,
    Temperature = 1,
    Utilization = 2,
    Clock = 3,
    Power = 4,
    Voltage = 5,
    Current = 6,
    FanSpeed = 7,
    DataSize = 8,
    DataRate = 9,
    Frequency = 10,
}

public enum SensorUnitDto
{
    None = 0,
    Celsius = 1,
    Percent = 2,
    Hertz = 3,
    Megahertz = 4,
    Watt = 5,
    Volt = 6,
    Ampere = 7,
    RevolutionsPerMinute = 8,
    Byte = 9,
    BytePerSecond = 10,
    MegaTransfersPerSecond = 11,
}

public enum SensorQualityDto
{
    Good = 0,
    Estimated = 1,
    Stale = 2,
    Unavailable = 3,
    Error = 4,
}

public enum ProviderHealthDto
{
    Healthy = 0,
    Degraded = 1,
    Unavailable = 2,
}

public sealed record HardwareDeviceDto(
    string Id,
    string ProviderId,
    string Name,
    DeviceKindDto Kind,
    HardwareCapabilityDto Capabilities,
    string? Manufacturer,
    string? Model,
    Dictionary<string, string> Properties);

public sealed record SensorDescriptorDto(
    string Id,
    string DeviceId,
    string Name,
    SensorKindDto Kind,
    SensorUnitDto Unit,
    double? Minimum,
    double? Maximum);

public sealed record SensorReadingDto(
    string SensorId,
    double? Value,
    SensorQualityDto Quality,
    DateTimeOffset SampledAtUtc,
    string? Diagnostic);

public sealed record ProviderStatusDto(
    string ProviderId,
    string DisplayName,
    ProviderHealthDto Health,
    string? Diagnostic);

public sealed record HardwareSnapshotDto(
    ProtocolVersion ProtocolVersion,
    long Sequence,
    DateTimeOffset CapturedAtUtc,
    HardwareDeviceDto[] Devices,
    SensorDescriptorDto[] Sensors,
    SensorReadingDto[] Readings,
    ProviderStatusDto[] Providers);
