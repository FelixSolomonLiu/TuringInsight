// SPDX-License-Identifier: GPL-3.0-or-later

using System.Security.Cryptography;
using System.Text;
using HardwareDashboard.Domain;
using LibreHardwareMonitor.Hardware;

namespace HardwareDashboard.Application;

/// <summary>
/// Reads optional Windows thermal, power, storage-temperature, and non-GPU fan telemetry through
/// LibreHardwareMonitorLib. This provider never calls sensor-control APIs, changes a fan curve,
/// installs software, elevates privileges, or writes device state. A sensor that cannot be read is
/// deliberately reported as unavailable instead of receiving a derived or simulated value.
/// </summary>
public sealed class RuntimeLibreHardwareMonitorProvider : IHardwareProvider, IDisposable
{
    public const string ProviderId = "lhm-runtime";
    public const string CpuDeviceId = "lhm-runtime/cpu/aggregate";
    public const string GpuDeviceId = "lhm-runtime/gpu/aggregate";
    public const string StorageDeviceId = "lhm-runtime/storage/aggregate";
    public const string CoolingDeviceId = "lhm-runtime/cooling/aggregate";
    public const string CpuTemperatureSensorId = "lhm-runtime/cpu/aggregate/temperature/package";
    public const string CpuPowerSensorId = "lhm-runtime/cpu/aggregate/power/package";
    public const string CpuClockSensorId = "lhm-runtime/cpu/aggregate/clock/average";
    public const string CpuMaxCoreUsageSensorId = "lhm-runtime/cpu/aggregate/utilization/core-max";
    public const string CpuFanSensorId = "lhm-runtime/cpu/aggregate/fan/cpu";
    public const string GpuPowerSensorId = "lhm-runtime/gpu/aggregate/power/board";
    public const string GpuFanSensorId = "lhm-runtime/gpu/aggregate/fan/fastest";
    public const string StorageTemperatureSensorId = "lhm-runtime/storage/aggregate/temperature/max";
    public const string ChassisFanSensorId = "lhm-runtime/cooling/aggregate/fan/fastest";

    private static readonly HardwareDevice[] Devices =
    [
        new(
            CpuDeviceId,
            ProviderId,
            "Local CPU sensors",
            HardwareDeviceKind.Cpu,
            HardwareCapability.Inventory | HardwareCapability.Telemetry |
            HardwareCapability.Temperature | HardwareCapability.Power | HardwareCapability.Clock | HardwareCapability.FanSpeed,
            properties: ReadOnlyProperties("CPU package temperature, power, average core clock, and verified CPU_FAN selected from direct LibreHardwareMonitor readings.")),
        new(
            GpuDeviceId,
            ProviderId,
            "Local GPU sensors",
            HardwareDeviceKind.Gpu,
            HardwareCapability.Inventory | HardwareCapability.Telemetry |
            HardwareCapability.Power | HardwareCapability.FanSpeed,
            properties: ReadOnlyProperties("GPU board power and fastest GPU fan selected from direct LibreHardwareMonitor readings.")),
        new(
            StorageDeviceId,
            ProviderId,
            "Local storage sensors",
            HardwareDeviceKind.Storage,
            HardwareCapability.Inventory | HardwareCapability.Telemetry | HardwareCapability.Temperature,
            properties: ReadOnlyProperties("Maximum valid storage temperature selected from direct LibreHardwareMonitor readings.")),
        new(
            CoolingDeviceId,
            ProviderId,
            "Local cooling sensors",
            HardwareDeviceKind.CoolingDevice,
            HardwareCapability.Inventory | HardwareCapability.Telemetry | HardwareCapability.FanSpeed,
            properties: ReadOnlyProperties("Fastest non-GPU fan selected from direct LibreHardwareMonitor readings; no control APIs are used.")),
    ];

    private static readonly SensorDescriptor[] Sensors =
    [
        new(CpuTemperatureSensorId, CpuDeviceId, "CPU Package Temperature", SensorKind.Temperature, SensorUnit.Celsius, -20, 125),
        new(CpuPowerSensorId, CpuDeviceId, "CPU Package Power", SensorKind.Power, SensorUnit.Watt, 0, 2_000),
        new(CpuClockSensorId, CpuDeviceId, "CPU Average Core Clock", SensorKind.Clock, SensorUnit.Megahertz, 0, 20_000),
        new(CpuMaxCoreUsageSensorId, CpuDeviceId, "CPU Maximum Core Load", SensorKind.Utilization, SensorUnit.Percent, 0, 100),
        new(CpuFanSensorId, CpuDeviceId, "Verified CPU Fan", SensorKind.FanSpeed, SensorUnit.RevolutionsPerMinute, 0, 20_000),
        new(GpuPowerSensorId, GpuDeviceId, "GPU Board Power", SensorKind.Power, SensorUnit.Watt, 0, 2_000),
        new(GpuFanSensorId, GpuDeviceId, "Fastest GPU Fan", SensorKind.FanSpeed, SensorUnit.RevolutionsPerMinute, 0, 20_000),
        new(StorageTemperatureSensorId, StorageDeviceId, "Storage Maximum Temperature", SensorKind.Temperature, SensorUnit.Celsius, -20, 100),
        new(ChassisFanSensorId, CoolingDeviceId, "Fastest Non-GPU Fan", SensorKind.FanSpeed, SensorUnit.RevolutionsPerMinute, 0, 20_000),
    ];

    private readonly object _captureLock = new();
    private readonly Computer _computer = new()
    {
        IsCpuEnabled = true,
        IsGpuEnabled = true,
        // Native SMBIOS handles DIMM specs; LHM IsMemoryEnabled adds ~2.25s cold-start on Windows.
        IsMemoryEnabled = !OperatingSystem.IsWindows() || !Native.TuringNativeInterop.IsAvailable,
        IsMotherboardEnabled = true,
        IsControllerEnabled = true,
        // Native C++20 IOCTL (turing_native.dll) reads NVMe/SATA SMART in ~3 ms;
        // LHM's IsStorageEnabled stalls Computer.Open() ~36 s and blocks PhysicalDisk PDH.
        IsStorageEnabled = !OperatingSystem.IsWindows() || !Native.TuringNativeInterop.IsAvailable,
        IsBatteryEnabled = !OperatingSystem.IsWindows() || !Native.TuringNativeInterop.IsAvailable,
        IsPsuEnabled = true,
    };
    private readonly TimeProvider _timeProvider;
    private bool _opened;
    private long _sequence = -1;
    private int _disposeState;

    public RuntimeLibreHardwareMonitorProvider(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public string Id => ProviderId;

    public string DisplayName => "LibreHardwareMonitor direct sensors";

    public ValueTask<HardwareSnapshot> CaptureAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_captureLock)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);
            cancellationToken.ThrowIfCancellationRequested();
            var capturedAt = _timeProvider.GetUtcNow();
            var sequence = Interlocked.Increment(ref _sequence);
            if (!OperatingSystem.IsWindows())
            {
                return ValueTask.FromResult(UnavailableSnapshot(sequence, capturedAt, "LibreHardwareMonitor direct sensors are available only on Windows."));
            }

            try
            {
                if (!_opened)
                {
                    _computer.Open();
                    _opened = true;
                }

                var sensors = new List<RuntimeLhmSensor>();
                foreach (var hardware in _computer.Hardware)
                {
                    CollectSensors(hardware, sensors);
                }

                var aggregate = RuntimeLhmSensorSelector.Select(sensors);
                return ValueTask.FromResult(CreateSnapshot(sequence, capturedAt, aggregate, sensors));
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return ValueTask.FromResult(UnavailableSnapshot(
                    sequence,
                    capturedAt,
                    $"LibreHardwareMonitor direct capture failed ({exception.GetType().Name})."));
            }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposeState, 1) != 0)
        {
            return;
        }

        lock (_captureLock)
        {
            if (_opened)
            {
                try
                {
                    _computer.Close();
                }
                catch
                {
                    // Best effort during application shutdown; no writes are attempted.
                }
            }
        }

        GC.SuppressFinalize(this);
    }

    private static void CollectSensors(IHardware hardware, ICollection<RuntimeLhmSensor> destination)
    {
        // LHM's NVIDIA Update() calls NVML in-process. On some driver versions
        // NvmlDeviceGetPowerUsage raises an uncatchable 0xC0000005 and takes the
        // whole elevated Agent (including CPU readings) down. NVIDIA telemetry
        // is collected by the independent GPU provider; retain LHM CPU,
        // motherboard, storage, AMD and Intel GPU fallback sensors here.
        if (!ShouldCollectHardware(hardware.HardwareType))
        {
            return;
        }

        hardware.Update();
        var hardwareType = hardware.HardwareType.ToString();
        var hardwareName = hardware.Name;
        foreach (var sensor in hardware.Sensors)
        {
            if (sensor.Value is not { } value || !float.IsFinite(value))
            {
                continue;
            }

            destination.Add(new RuntimeLhmSensor(
                sensor.Identifier.ToString(),
                sensor.Name,
                sensor.SensorType.ToString(),
                hardwareType,
                hardware.Identifier.ToString(),
                hardwareName,
                value));
        }

        foreach (var child in hardware.SubHardware)
        {
            CollectSensors(child, destination);
        }
    }

    internal static bool ShouldCollectHardware(HardwareType hardwareType) =>
        hardwareType != HardwareType.GpuNvidia;

    internal static HardwareSnapshot CreateSnapshot(
        long sequence,
        DateTimeOffset capturedAt,
        RuntimeLhmAggregate aggregate,
        IReadOnlyCollection<RuntimeLhmSensor> sourceSensors)
    {
        var aggregateReadings = new[]
        {
            Reading(CpuTemperatureSensorId, aggregate.CpuTemperature, 1, 125, capturedAt, CpuTemperatureUnavailableDiagnostic()),
            Reading(CpuPowerSensorId, aggregate.CpuPower, 0.01, 2_000, capturedAt, "CPU package power is not exposed by this system."),
            Reading(CpuClockSensorId, aggregate.CpuClock, 1, 20_000, capturedAt, "CPU average core clock is not exposed by this system."),
            Reading(CpuMaxCoreUsageSensorId, aggregate.CpuMaxCoreUsage, 0, 100, capturedAt, "Per-core CPU utilization is not exposed by this system."),
            Reading(CpuFanSensorId, aggregate.CpuFan, 0, 20_000, capturedAt, "No verified CPU_FAN sensor is exposed by this system."),
            Reading(GpuPowerSensorId, aggregate.GpuPower, 0.01, 2_000, capturedAt, "GPU board power is not exposed by LibreHardwareMonitor on this system."),
            Reading(GpuFanSensorId, aggregate.GpuFan, 0, 20_000, capturedAt, "GPU fan RPM is not exposed by LibreHardwareMonitor on this system."),
            Reading(StorageTemperatureSensorId, aggregate.StorageTemperature, -20, 100, capturedAt, "Storage temperature is not exposed by this system."),
            Reading(ChassisFanSensorId, aggregate.ChassisFan, 0, 20_000, capturedAt, "No non-GPU fan RPM is exposed by this system."),
        };
        var catalog = RuntimeLhmCatalog.Create(sourceSensors, capturedAt);
        var readings = aggregateReadings.Concat(catalog.Readings).ToArray();
        var dashboardReadings = aggregateReadings
            .Where(static reading => reading.SensorId != CpuFanSensorId)
            .ToArray();
        var goodCount = dashboardReadings.Count(static reading => reading.Quality == SensorQuality.Good);
        var cpuFanAvailable = aggregateReadings.Any(static reading =>
            reading.SensorId == CpuFanSensorId && reading.Quality == SensorQuality.Good);
        var catalogGoodCount = catalog.Readings.Count(static reading => reading.Quality == SensorQuality.Good);
        var health = goodCount switch
        {
            8 => ProviderHealth.Healthy,
            _ when goodCount > 0 || catalogGoodCount > 0 => ProviderHealth.Degraded,
            _ => ProviderHealth.Unavailable,
        };
        var diagnostic = health == ProviderHealth.Healthy
            ? null
            : $"{goodCount}/8 dashboard metrics, CPU_FAN {(cpuFanAvailable ? "available" : "not exposed")}, and {catalogGoodCount} direct catalog readings are readable.";
        return new HardwareSnapshot(
            sequence,
            capturedAt,
            Devices.Concat(catalog.Devices),
            Sensors.Concat(catalog.Sensors),
            readings,
            [new ProviderStatus(ProviderId, "LibreHardwareMonitor direct sensors", health, diagnostic)]);
    }

    private static HardwareSnapshot UnavailableSnapshot(long sequence, DateTimeOffset capturedAt, string diagnostic) =>
        new(
            sequence,
            capturedAt,
            Devices,
            Sensors,
            Sensors.Select(sensor => new SensorReading(sensor.Id, null, SensorQuality.Unavailable, capturedAt, diagnostic)),
            [new ProviderStatus(ProviderId, "LibreHardwareMonitor direct sensors", ProviderHealth.Unavailable, diagnostic)]);

    private static SensorReading Reading(
        string sensorId,
        RuntimeLhmSensor? source,
        double minimum,
        double maximum,
        DateTimeOffset capturedAt,
        string missingDiagnostic)
    {
        if (source is null)
        {
            return new SensorReading(sensorId, null, SensorQuality.Unavailable, capturedAt, missingDiagnostic);
        }

        if (source.Value < minimum || source.Value > maximum)
        {
            return new SensorReading(
                sensorId,
                null,
                SensorQuality.Error,
                capturedAt,
                $"LibreHardwareMonitor returned an out-of-range {source.SensorType} value from {source.SensorName}.");
        }

        return new SensorReading(
            sensorId,
            source.Value,
            SensorQuality.Good,
            capturedAt,
            $"Direct LibreHardwareMonitor reading: {source.SensorId} ({source.SensorName}).");
    }

    private static string CpuTemperatureUnavailableDiagnostic()
    {
        var readiness = LocalSensorAccessReadinessProbe.Inspect();
        return readiness.IsHardwareAccessDriverDetected
            ? "CPU package temperature is not exposed by this system. The hardware-access driver is detected, but the current firmware, driver, or permissions did not expose a readable CPU temperature."
            : readiness.Diagnostic;
    }

    private static IReadOnlyDictionary<string, string> ReadOnlyProperties(string aggregation) =>
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["source"] = "LibreHardwareMonitorLib direct read-only",
            ["aggregation"] = aggregation,
            ["control"] = "Not supported; telemetry only",
        };
}

internal sealed record RuntimeLhmSensor(
    string SensorId,
    string SensorName,
    string SensorType,
    string HardwareType,
    string HardwareId,
    string HardwareName,
    double Value);

internal sealed record RuntimeLhmAggregate(
    RuntimeLhmSensor? CpuTemperature,
    RuntimeLhmSensor? CpuPower,
    RuntimeLhmSensor? CpuClock,
    RuntimeLhmSensor? CpuMaxCoreUsage,
    RuntimeLhmSensor? CpuFan,
    RuntimeLhmSensor? GpuPower,
    RuntimeLhmSensor? GpuFan,
    RuntimeLhmSensor? StorageTemperature,
    RuntimeLhmSensor? ChassisFan);

internal static class RuntimeLhmSensorSelector
{
    public static RuntimeLhmAggregate Select(IReadOnlyCollection<RuntimeLhmSensor> sensors)
    {
        var cpuSensors = sensors.Where(static sensor =>
            sensor.HardwareType.Equals("Cpu", StringComparison.OrdinalIgnoreCase)).ToArray();
        var storageSensors = sensors.Where(static sensor =>
            sensor.HardwareType.Equals("Storage", StringComparison.OrdinalIgnoreCase)).ToArray();
        var gpuSensors = sensors.Where(static sensor =>
            sensor.HardwareType.Contains("Gpu", StringComparison.OrdinalIgnoreCase)).ToArray();
        var nonGpuFanSensors = sensors.Where(static sensor =>
            sensor.SensorType.Equals("Fan", StringComparison.OrdinalIgnoreCase) &&
            !sensor.HardwareType.Contains("Gpu", StringComparison.OrdinalIgnoreCase)).ToArray();

        return new RuntimeLhmAggregate(
            SelectCpuTemperature(cpuSensors),
            SelectCpuPower(cpuSensors),
            SelectCpuClock(cpuSensors),
            SelectCpuMaxCoreUsage(cpuSensors),
            nonGpuFanSensors
                .Where(static sensor => FanTelemetryIdentity.IsVerifiedCpuFan(sensor.SensorName))
                .Where(static sensor => IsInRange(sensor.Value, 0, 20_000))
                .MaxBy(static sensor => sensor.Value),
            gpuSensors
                .Where(static sensor => sensor.SensorType.Equals("Power", StringComparison.OrdinalIgnoreCase))
                .Where(static sensor => IsInRange(sensor.Value, 0.01, 2_000))
                .OrderByDescending(static sensor => GpuPowerNameScore(sensor.SensorName))
                .ThenByDescending(static sensor => sensor.Value)
                .FirstOrDefault(),
            gpuSensors
                .Where(static sensor => sensor.SensorType.Equals("Fan", StringComparison.OrdinalIgnoreCase))
                .Where(static sensor => IsInRange(sensor.Value, 0, 20_000))
                .MaxBy(static sensor => sensor.Value),
            storageSensors
                .Where(static sensor => sensor.SensorType.Equals("Temperature", StringComparison.OrdinalIgnoreCase))
                .Where(static sensor => !IsTemperatureThreshold(sensor.SensorName))
                .Where(static sensor => IsInRange(sensor.Value, -20, 100))
                .MaxBy(static sensor => sensor.Value),
            nonGpuFanSensors
                .Where(static sensor => !FanTelemetryIdentity.IsVerifiedCpuFan(sensor.SensorName))
                .Where(static sensor => IsInRange(sensor.Value, 0, 20_000))
                .MaxBy(static sensor => sensor.Value));
    }

    private static RuntimeLhmSensor? SelectCpuTemperature(IEnumerable<RuntimeLhmSensor> sensors) =>
        sensors
            .Where(static sensor => sensor.SensorType.Equals("Temperature", StringComparison.OrdinalIgnoreCase))
            .Where(static sensor => IsInRange(sensor.Value, 1, 125))
            .OrderByDescending(static sensor => TemperatureNameScore(sensor.SensorName))
            .ThenByDescending(static sensor => sensor.Value)
            .FirstOrDefault();

    private static RuntimeLhmSensor? SelectCpuPower(IEnumerable<RuntimeLhmSensor> sensors) =>
        sensors
            .Where(static sensor => sensor.SensorType.Equals("Power", StringComparison.OrdinalIgnoreCase))
            .Where(static sensor => IsInRange(sensor.Value, 0.01, 2_000))
            .OrderByDescending(static sensor => PowerNameScore(sensor.SensorName))
            .ThenByDescending(static sensor => sensor.Value)
            .FirstOrDefault();

    private static RuntimeLhmSensor? SelectCpuClock(IEnumerable<RuntimeLhmSensor> sensors) =>
        sensors
            .Where(static sensor => sensor.SensorType.Equals("Clock", StringComparison.OrdinalIgnoreCase))
            .Where(static sensor => IsInRange(sensor.Value, 1, 20_000))
            .OrderByDescending(static sensor => ClockNameScore(sensor.SensorName))
            .ThenByDescending(static sensor => sensor.Value)
            .FirstOrDefault();

    private static RuntimeLhmSensor? SelectCpuMaxCoreUsage(IEnumerable<RuntimeLhmSensor> sensors)
    {
        var loads = sensors
            .Where(static sensor => sensor.SensorType.Equals("Load", StringComparison.OrdinalIgnoreCase))
            .Where(static sensor => IsInRange(sensor.Value, 0, 100))
            .ToArray();
        return loads
            .Where(static sensor =>
                sensor.SensorName.Equals("CPU Core Max", StringComparison.OrdinalIgnoreCase) ||
                sensor.SensorName.Equals("Core Max", StringComparison.OrdinalIgnoreCase))
            .MaxBy(static sensor => sensor.Value) ??
            loads
                .Where(static sensor => sensor.SensorName.StartsWith("CPU Core #", StringComparison.OrdinalIgnoreCase) ||
                                        sensor.SensorName.StartsWith("Core #", StringComparison.OrdinalIgnoreCase))
                .MaxBy(static sensor => sensor.Value);
    }

    private static int TemperatureNameScore(string name)
    {
        if (name.Contains("tctl", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("tdie", StringComparison.OrdinalIgnoreCase))
        {
            return 300;
        }

        if (name.Contains("package", StringComparison.OrdinalIgnoreCase))
        {
            return 200;
        }

        return name.Contains("core max", StringComparison.OrdinalIgnoreCase) ? 100 : 0;
    }

    private static int PowerNameScore(string name)
    {
        if (name.Contains("package", StringComparison.OrdinalIgnoreCase))
        {
            return 300;
        }

        return name.Contains("ppt", StringComparison.OrdinalIgnoreCase) ? 200 : 0;
    }

    private static int GpuPowerNameScore(string name)
    {
        if (name.Contains("board", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("total", StringComparison.OrdinalIgnoreCase))
        {
            return 300;
        }

        return name.Contains("core", StringComparison.OrdinalIgnoreCase) ? 100 : 0;
    }

    private static int ClockNameScore(string name)
    {
        if (name.Equals("Cores (Average)", StringComparison.OrdinalIgnoreCase))
        {
            return 400;
        }

        if (name.Contains("average", StringComparison.OrdinalIgnoreCase) &&
            !name.Contains("effective", StringComparison.OrdinalIgnoreCase))
        {
            return 300;
        }

        if (name.StartsWith("Core #", StringComparison.OrdinalIgnoreCase) &&
            !name.Contains("effective", StringComparison.OrdinalIgnoreCase))
        {
            return 200;
        }

        return name.Contains("effective", StringComparison.OrdinalIgnoreCase) ? 0 : 100;
    }

    private static bool IsTemperatureThreshold(string name) =>
        name.Contains("warning", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("critical", StringComparison.OrdinalIgnoreCase);

    private static bool IsInRange(double value, double minimum, double maximum) =>
        double.IsFinite(value) && value >= minimum && value <= maximum;
}

internal sealed record RuntimeLhmCatalog(
    IReadOnlyCollection<HardwareDevice> Devices,
    IReadOnlyCollection<SensorDescriptor> Sensors,
    IReadOnlyCollection<SensorReading> Readings)
{
    private const int MaximumSensors = 1_024;

    public static RuntimeLhmCatalog Create(
        IReadOnlyCollection<RuntimeLhmSensor> sourceSensors,
        DateTimeOffset capturedAt)
    {
        var mapped = sourceSensors
            .Select(TryMap)
            .Where(static sensor => sensor is not null)
            .Select(static sensor => sensor!)
            .GroupBy(static sensor => sensor.Source.SensorId, StringComparer.Ordinal)
            .Select(static group => group.First())
            .OrderBy(static sensor => sensor.Source.HardwareId, StringComparer.Ordinal)
            .ThenBy(static sensor => sensor.Source.SensorId, StringComparer.Ordinal)
            .Take(MaximumSensors)
            .ToArray();
        if (mapped.Length == 0)
        {
            return new RuntimeLhmCatalog([], [], []);
        }

        var devices = mapped
            .GroupBy(static sensor => sensor.Source.HardwareId, StringComparer.Ordinal)
            .Select(group =>
            {
                var first = group.First();
                return new HardwareDevice(
                    StableId("device", first.Source.HardwareId),
                    RuntimeLibreHardwareMonitorProvider.ProviderId,
                    DisplayText(first.Source.HardwareName, "LibreHardwareMonitor device"),
                    DeviceKind(first.Source.HardwareType),
                    group.Aggregate(
                        HardwareCapability.Inventory | HardwareCapability.Telemetry,
                        static (capabilities, sensor) => capabilities | sensor.Capability),
                    properties: new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["source"] = "LibreHardwareMonitorLib direct read-only catalog",
                        ["source-hardware-type"] = DisplayText(first.Source.HardwareType, "Unknown"),
                    });
            })
            .OrderBy(static device => device.Id, StringComparer.Ordinal)
            .ToArray();
        var deviceIds = mapped
            .GroupBy(static sensor => sensor.Source.HardwareId, StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => StableId("device", group.Key), StringComparer.Ordinal);
        var sensors = mapped
            .Select(sensor => new SensorDescriptor(
                StableId("sensor", sensor.Source.SensorId),
                deviceIds[sensor.Source.HardwareId],
                DisplayText(sensor.Source.SensorName, "LibreHardwareMonitor sensor"),
                sensor.Kind,
                sensor.Unit,
                sensor.Minimum,
                sensor.Maximum))
            .ToArray();
        var readings = mapped
            .Select(sensor => new SensorReading(
                StableId("sensor", sensor.Source.SensorId),
                sensor.Source.Value,
                SensorQuality.Good,
                capturedAt,
                $"Direct LibreHardwareMonitor reading: {DisplayText(sensor.Source.SensorName, "sensor")}"))
            .ToArray();
        return new RuntimeLhmCatalog(devices, sensors, readings);
    }

    private static RuntimeLhmCatalogSensor? TryMap(RuntimeLhmSensor source)
    {
        if (!double.IsFinite(source.Value) ||
            ((source.HardwareType.Equals("Cpu", StringComparison.OrdinalIgnoreCase) ||
              source.HardwareType.Contains("Gpu", StringComparison.OrdinalIgnoreCase)) &&
             source.SensorType is "Temperature" or "Power" && source.Value <= 0))
        {
            return null;
        }

        var scaledValue = source.SensorType switch
        {
            "Data" => source.Value * 1_000_000_000d,
            "SmallData" => source.Value * 1_000_000d,
            _ => source.Value,
        };
        if (!double.IsFinite(scaledValue))
        {
            return null;
        }

        var mapping = source.SensorType switch
        {
            "Temperature" => new CatalogMapping(SensorKind.Temperature, SensorUnit.Celsius, -50, 200, HardwareCapability.Temperature),
            "Load" => new CatalogMapping(SensorKind.Utilization, SensorUnit.Percent, 0, 100, HardwareCapability.Utilization),
            "Level" => new CatalogMapping(SensorKind.Utilization, SensorUnit.Percent, 0, 100, HardwareCapability.Telemetry),
            "Clock" => new CatalogMapping(SensorKind.Clock, SensorUnit.Megahertz, 0, 1_000_000, HardwareCapability.Clock),
            "Frequency" => new CatalogMapping(SensorKind.Frequency, SensorUnit.Hertz, 0, 1_000_000_000_000d, HardwareCapability.Clock),
            "Power" => new CatalogMapping(SensorKind.Power, SensorUnit.Watt, 0, 5_000, HardwareCapability.Power),
            "Voltage" => new CatalogMapping(SensorKind.Voltage, SensorUnit.Volt, -1_000, 1_000, HardwareCapability.Voltage),
            "Current" => new CatalogMapping(SensorKind.Current, SensorUnit.Ampere, -10_000, 10_000, HardwareCapability.None),
            "Fan" => new CatalogMapping(SensorKind.FanSpeed, SensorUnit.RevolutionsPerMinute, 0, 100_000, HardwareCapability.FanSpeed),
            "Data" => new CatalogMapping(SensorKind.DataSize, SensorUnit.Byte, 0, 1e16, HardwareCapability.Telemetry),
            "SmallData" => new CatalogMapping(SensorKind.DataSize, SensorUnit.Byte, 0, 1e14, HardwareCapability.Telemetry),
            "Throughput" => new CatalogMapping(SensorKind.DataRate, SensorUnit.BytePerSecond, 0, 1e13, HardwareCapability.Telemetry),
            "Factor" => new CatalogMapping(SensorKind.Unknown, SensorUnit.None, 0, 100_000_000, HardwareCapability.Telemetry),
            _ => null,
        };
        if (mapping is null || scaledValue < mapping.Minimum || scaledValue > mapping.Maximum)
        {
            return null;
        }

        var normalizedSource = scaledValue.Equals(source.Value)
            ? source
            : source with { Value = scaledValue };
        return new RuntimeLhmCatalogSensor(
            normalizedSource,
            mapping.Kind,
            mapping.Unit,
            mapping.Minimum,
            mapping.Maximum,
            mapping.Capability);
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> StableIdCache =
        new(StringComparer.Ordinal);

    private static string StableId(string category, string source) =>
        StableIdCache.GetOrAdd($"{category}|{source}", static key =>
        {
            var sep = key.IndexOf('|');
            var cat = key[..sep];
            var src = key[(sep + 1)..];
            return $"{RuntimeLibreHardwareMonitorProvider.ProviderId}/catalog/{cat}/" +
                   Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(src)).AsSpan(0, 10)).ToLowerInvariant();
        });

    private static HardwareDeviceKind DeviceKind(string hardwareType) => hardwareType switch
    {
        "Cpu" => HardwareDeviceKind.Cpu,
        "Storage" => HardwareDeviceKind.Storage,
        "Memory" => HardwareDeviceKind.Memory,
        "Network" => HardwareDeviceKind.Network,
        "Battery" => HardwareDeviceKind.Battery,
        "Controller" => HardwareDeviceKind.FanController,
        "Psu" => HardwareDeviceKind.PowerSupply,
        "Motherboard" or "SuperIO" => HardwareDeviceKind.Motherboard,
        "GpuNvidia" or "GpuAmd" or "GpuIntel" => HardwareDeviceKind.Gpu,
        _ => HardwareDeviceKind.Unknown,
    };

    private static string DisplayText(string? value, string fallback)
    {
        var source = string.IsNullOrWhiteSpace(value) ? fallback : value;
        var text = new string(source.Where(static character => !char.IsControl(character)).Take(256).ToArray()).Trim();
        return text.Length == 0 ? fallback : text;
    }

    private sealed record CatalogMapping(
        SensorKind Kind,
        SensorUnit Unit,
        double Minimum,
        double Maximum,
        HardwareCapability Capability);

    private sealed record RuntimeLhmCatalogSensor(
        RuntimeLhmSensor Source,
        SensorKind Kind,
        SensorUnit Unit,
        double Minimum,
        double Maximum,
        HardwareCapability Capability);
}
