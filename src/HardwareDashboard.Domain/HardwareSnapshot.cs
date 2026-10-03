using System.Collections.ObjectModel;

namespace HardwareDashboard.Domain;

public sealed class HardwareSnapshot
{
    public HardwareSnapshot(
        long sequence,
        DateTimeOffset capturedAt,
        IEnumerable<HardwareDevice> devices,
        IEnumerable<SensorDescriptor> sensors,
        IEnumerable<SensorReading> readings,
        IEnumerable<ProviderStatus> providers)
    {
        if (sequence < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sequence), sequence, "Sequence cannot be negative.");
        }

        ArgumentNullException.ThrowIfNull(devices);
        ArgumentNullException.ThrowIfNull(sensors);
        ArgumentNullException.ThrowIfNull(readings);
        ArgumentNullException.ThrowIfNull(providers);

        var deviceArray = devices.ToArray();
        var sensorArray = sensors.ToArray();
        var readingArray = readings.ToArray();
        var providerArray = providers.ToArray();

        EnsureNoNullElements(deviceArray, nameof(devices));
        EnsureNoNullElements(sensorArray, nameof(sensors));
        EnsureNoNullElements(readingArray, nameof(readings));
        EnsureNoNullElements(providerArray, nameof(providers));

        var providerIds = UniqueIds(providerArray, provider => provider.ProviderId, nameof(providers));
        var deviceIds = UniqueIds(deviceArray, device => device.Id, nameof(devices));
        var sensorIds = UniqueIds(sensorArray, sensor => sensor.Id, nameof(sensors));
        var readingIds = UniqueIds(readingArray, reading => reading.SensorId, nameof(readings));

        foreach (var device in deviceArray)
        {
            if (!providerIds.Contains(device.ProviderId))
            {
                throw new ArgumentException(
                    $"Device '{device.Id}' references unknown provider '{device.ProviderId}'.",
                    nameof(devices));
            }
        }

        foreach (var sensor in sensorArray)
        {
            if (!deviceIds.Contains(sensor.DeviceId))
            {
                throw new ArgumentException(
                    $"Sensor '{sensor.Id}' references unknown device '{sensor.DeviceId}'.",
                    nameof(sensors));
            }
        }

        if (!sensorIds.SetEquals(readingIds))
        {
            throw new ArgumentException(
                "Every sensor must have exactly one reading, including unavailable sensors.",
                nameof(readings));
        }

        Sequence = sequence;
        CapturedAt = ModelGuard.Timestamp(capturedAt, nameof(capturedAt));
        Devices = Array.AsReadOnly(deviceArray);
        Sensors = Array.AsReadOnly(sensorArray);
        Readings = Array.AsReadOnly(readingArray);
        Providers = Array.AsReadOnly(providerArray);
    }

    public long Sequence { get; }

    public DateTimeOffset CapturedAt { get; }

    public ReadOnlyCollection<HardwareDevice> Devices { get; }

    public ReadOnlyCollection<SensorDescriptor> Sensors { get; }

    public ReadOnlyCollection<SensorReading> Readings { get; }

    public ReadOnlyCollection<ProviderStatus> Providers { get; }

    private static HashSet<string> UniqueIds<T>(
        IEnumerable<T> items,
        Func<T, string> idSelector,
        string parameterName)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            var id = idSelector(item);
            if (!ids.Add(id))
            {
                throw new ArgumentException($"Duplicate identifier '{id}'.", parameterName);
            }
        }

        return ids;
    }

    private static void EnsureNoNullElements<T>(IEnumerable<T> items, string parameterName)
        where T : class
    {
        if (items.Any(static item => item is null))
        {
            throw new ArgumentException("Collections cannot contain null elements.", parameterName);
        }
    }
}
