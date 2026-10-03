using System.Collections.ObjectModel;

namespace HardwareDashboard.Domain;

public enum HardwareDeviceKind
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
public enum HardwareCapability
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

public sealed record HardwareDevice
{
    private const HardwareCapability AllCapabilities =
        HardwareCapability.Inventory |
        HardwareCapability.Telemetry |
        HardwareCapability.Temperature |
        HardwareCapability.Utilization |
        HardwareCapability.Clock |
        HardwareCapability.Power |
        HardwareCapability.Voltage |
        HardwareCapability.FanSpeed |
        HardwareCapability.FanControl;

    public HardwareDevice(
        string id,
        string providerId,
        string name,
        HardwareDeviceKind kind,
        HardwareCapability capabilities,
        string? manufacturer = null,
        string? model = null,
        IReadOnlyDictionary<string, string>? properties = null)
    {
        Id = ModelGuard.Identifier(id, nameof(id));
        ProviderId = ModelGuard.Identifier(providerId, nameof(providerId));
        Name = ModelGuard.DisplayText(name, nameof(name));
        Kind = ModelGuard.DefinedEnum(kind, nameof(kind));
        if ((capabilities & ~AllCapabilities) != 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(capabilities),
                capabilities,
                "Capabilities contain undefined flags.");
        }

        Capabilities = capabilities;
        Manufacturer = NormalizeOptionalText(manufacturer, nameof(manufacturer));
        Model = NormalizeOptionalText(model, nameof(model));

        var copiedProperties = new Dictionary<string, string>(StringComparer.Ordinal);
        if (properties is not null)
        {
            foreach (var (key, value) in properties)
            {
                var validKey = ModelGuard.Identifier(key, nameof(properties));
                var validValue = ModelGuard.DisplayText(value, nameof(properties), 1_024);
                if (!copiedProperties.TryAdd(validKey, validValue))
                {
                    throw new ArgumentException($"Duplicate property '{validKey}'.", nameof(properties));
                }
            }
        }

        Properties = new ReadOnlyDictionary<string, string>(copiedProperties);
    }

    public string Id { get; }

    public string ProviderId { get; }

    public string Name { get; }

    public HardwareDeviceKind Kind { get; }

    public HardwareCapability Capabilities { get; }

    public string? Manufacturer { get; }

    public string? Model { get; }

    public IReadOnlyDictionary<string, string> Properties { get; }

    private static string? NormalizeOptionalText(string? value, string parameterName)
    {
        return string.IsNullOrWhiteSpace(value)
            ? null
            : ModelGuard.DisplayText(value, parameterName);
    }
}

public enum SensorKind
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

public enum SensorUnit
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

public sealed record SensorDescriptor
{
    public SensorDescriptor(
        string id,
        string deviceId,
        string name,
        SensorKind kind,
        SensorUnit unit,
        double? minimum = null,
        double? maximum = null)
    {
        Id = ModelGuard.Identifier(id, nameof(id));
        DeviceId = ModelGuard.Identifier(deviceId, nameof(deviceId));
        Name = ModelGuard.DisplayText(name, nameof(name));
        Kind = ModelGuard.DefinedEnum(kind, nameof(kind));
        Unit = ModelGuard.DefinedEnum(unit, nameof(unit));

        if (minimum is not null)
        {
            ModelGuard.Finite(minimum.Value, nameof(minimum));
        }

        if (maximum is not null)
        {
            ModelGuard.Finite(maximum.Value, nameof(maximum));
        }

        if (minimum > maximum)
        {
            throw new ArgumentException("The minimum cannot be greater than the maximum.", nameof(minimum));
        }

        Minimum = minimum;
        Maximum = maximum;
    }

    public string Id { get; }

    public string DeviceId { get; }

    public string Name { get; }

    public SensorKind Kind { get; }

    public SensorUnit Unit { get; }

    public double? Minimum { get; }

    public double? Maximum { get; }
}
