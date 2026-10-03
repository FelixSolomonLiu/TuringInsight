using HardwareDashboard.Domain;

namespace HardwareDashboard.Contracts;

public static class HardwareSnapshotMapper
{
    private const HardwareCapability AllDomainCapabilities =
        HardwareCapability.Inventory |
        HardwareCapability.Telemetry |
        HardwareCapability.Temperature |
        HardwareCapability.Utilization |
        HardwareCapability.Clock |
        HardwareCapability.Power |
        HardwareCapability.Voltage |
        HardwareCapability.FanSpeed |
        HardwareCapability.FanControl;

    public static HardwareSnapshotDto ToDto(this HardwareSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        return new HardwareSnapshotDto(
            HardwareProtocol.Current,
            snapshot.Sequence,
            snapshot.CapturedAt,
            snapshot.Devices.Select(device => new HardwareDeviceDto(
                device.Id,
                device.ProviderId,
                device.Name,
                (DeviceKindDto)device.Kind,
                (HardwareCapabilityDto)device.Capabilities,
                device.Manufacturer,
                device.Model,
                new Dictionary<string, string>(device.Properties, StringComparer.Ordinal))).ToArray(),
            snapshot.Sensors.Select(sensor => new SensorDescriptorDto(
                sensor.Id,
                sensor.DeviceId,
                sensor.Name,
                (SensorKindDto)sensor.Kind,
                (SensorUnitDto)sensor.Unit,
                sensor.Minimum,
                sensor.Maximum)).ToArray(),
            snapshot.Readings.Select(reading => new SensorReadingDto(
                reading.SensorId,
                reading.Value,
                (SensorQualityDto)reading.Quality,
                reading.SampledAt,
                reading.Diagnostic)).ToArray(),
            snapshot.Providers.Select(provider => new ProviderStatusDto(
                provider.ProviderId,
                provider.DisplayName,
                (ProviderHealthDto)provider.Health,
                provider.Diagnostic)).ToArray());
    }

    public static HardwareSnapshot ToDomain(this HardwareSnapshotDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);
        HardwareProtocol.EnsureCanRead(dto.ProtocolVersion);

        ArgumentNullException.ThrowIfNull(dto.Devices);
        ArgumentNullException.ThrowIfNull(dto.Sensors);
        ArgumentNullException.ThrowIfNull(dto.Readings);
        ArgumentNullException.ThrowIfNull(dto.Providers);

        var devices = dto.Devices.Select(device =>
        {
            ArgumentNullException.ThrowIfNull(device);
            EnsureDefined(device.Kind, nameof(device.Kind));

            var capabilities = (HardwareCapability)device.Capabilities;
            if ((capabilities & ~AllDomainCapabilities) != 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(device.Capabilities),
                    device.Capabilities,
                    "The contract contains an unknown hardware capability.");
            }

            return new HardwareDevice(
                device.Id,
                device.ProviderId,
                device.Name,
                (HardwareDeviceKind)device.Kind,
                capabilities,
                device.Manufacturer,
                device.Model,
                device.Properties);
        });

        var sensors = dto.Sensors.Select(sensor =>
        {
            ArgumentNullException.ThrowIfNull(sensor);
            EnsureDefined(sensor.Kind, nameof(sensor.Kind));
            EnsureDefined(sensor.Unit, nameof(sensor.Unit));

            return new SensorDescriptor(
                sensor.Id,
                sensor.DeviceId,
                sensor.Name,
                (SensorKind)sensor.Kind,
                (SensorUnit)sensor.Unit,
                sensor.Minimum,
                sensor.Maximum);
        });

        var readings = dto.Readings.Select(reading =>
        {
            ArgumentNullException.ThrowIfNull(reading);
            EnsureDefined(reading.Quality, nameof(reading.Quality));

            return new SensorReading(
                reading.SensorId,
                reading.Value,
                (SensorQuality)reading.Quality,
                reading.SampledAtUtc,
                reading.Diagnostic);
        });

        var providers = dto.Providers.Select(provider =>
        {
            ArgumentNullException.ThrowIfNull(provider);
            EnsureDefined(provider.Health, nameof(provider.Health));

            return new ProviderStatus(
                provider.ProviderId,
                provider.DisplayName,
                (ProviderHealth)provider.Health,
                provider.Diagnostic);
        });

        return new HardwareSnapshot(
            dto.Sequence,
            dto.CapturedAtUtc,
            devices,
            sensors,
            readings,
            providers);
    }

    private static void EnsureDefined<TEnum>(TEnum value, string parameterName)
        where TEnum : struct, Enum
    {
        if (!Enum.IsDefined(value))
        {
            throw new ArgumentOutOfRangeException(parameterName, value, "Unknown contract enum value.");
        }
    }
}
