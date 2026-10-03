using HardwareDashboard.Contracts;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application;

/// <summary>
/// A deterministic telemetry source for UI development, demos and automated tests.
/// Values depend only on the seed and capture sequence; the clock is injectable.
/// </summary>
public sealed class SimulatedHardwareProvider : IHardwareProvider
{
    public const string ProviderId = "simulated";

    private static readonly HardwareDevice[] Devices =
    [
        new(
            "simulated/cpu/0",
            ProviderId,
            "Simulated 16-Core CPU",
            HardwareDeviceKind.Cpu,
            HardwareCapability.Inventory |
            HardwareCapability.Telemetry |
            HardwareCapability.Temperature |
            HardwareCapability.Utilization |
            HardwareCapability.Power,
            ProductBrand.EnglishName,
            "SIM-CPU-16"),
        new(
            "simulated/gpu/0",
            ProviderId,
            "Simulated Graphics Adapter",
            HardwareDeviceKind.Gpu,
            HardwareCapability.Inventory |
            HardwareCapability.Telemetry |
            HardwareCapability.Temperature |
            HardwareCapability.Utilization |
            HardwareCapability.Power |
            HardwareCapability.FanSpeed,
            ProductBrand.EnglishName,
            "SIM-GPU-01"),
        new(
            "simulated/memory/0",
            ProviderId,
            "Simulated 32 GB Memory",
            HardwareDeviceKind.Memory,
            HardwareCapability.Inventory |
            HardwareCapability.Telemetry |
            HardwareCapability.Utilization,
            ProductBrand.EnglishName,
            "SIM-MEM-32",
            new Dictionary<string, string> { ["capacity-gib"] = "32" }),
        new(
            "simulated/storage/0",
            ProviderId,
            "Simulated NVMe SSD",
            HardwareDeviceKind.Storage,
            HardwareCapability.Inventory |
            HardwareCapability.Telemetry |
            HardwareCapability.Temperature |
            HardwareCapability.Utilization,
            ProductBrand.EnglishName,
            "SIM-NVME-1TB",
            new Dictionary<string, string>
            {
                ["capacity-gib"] = "1024",
                ["interface"] = "NVMe",
            }),
        new(
            "simulated/network/0",
            ProviderId,
            "Simulated 2.5 GbE Adapter",
            HardwareDeviceKind.Network,
            HardwareCapability.Inventory |
            HardwareCapability.Telemetry,
            ProductBrand.EnglishName,
            "SIM-NIC-2G5",
            new Dictionary<string, string> { ["link-speed-gbps"] = "2.5" }),
        new(
            "simulated/cooling/0",
            ProviderId,
            "Simulated Chassis Cooling",
            HardwareDeviceKind.CoolingDevice,
            HardwareCapability.Inventory |
            HardwareCapability.Telemetry |
            HardwareCapability.FanSpeed,
            ProductBrand.EnglishName,
            "SIM-CASE-FAN",
            new Dictionary<string, string> { ["location"] = "Front intake" }),
    ];

    private static readonly SensorDescriptor[] Sensors =
    [
        new("simulated/cpu/0/temperature/package", "simulated/cpu/0", "CPU Package", SensorKind.Temperature, SensorUnit.Celsius, -20, 120),
        new("simulated/cpu/0/utilization/total", "simulated/cpu/0", "CPU Total", SensorKind.Utilization, SensorUnit.Percent, 0, 100),
        new("simulated/cpu/0/power/package", "simulated/cpu/0", "CPU Package Power", SensorKind.Power, SensorUnit.Watt, 0, 300),
        new("simulated/gpu/0/temperature/core", "simulated/gpu/0", "GPU Core", SensorKind.Temperature, SensorUnit.Celsius, -20, 120),
        new("simulated/gpu/0/utilization/core", "simulated/gpu/0", "GPU Core", SensorKind.Utilization, SensorUnit.Percent, 0, 100),
        new("simulated/gpu/0/power/board", "simulated/gpu/0", "GPU Board Power", SensorKind.Power, SensorUnit.Watt, 0, 600),
        new("simulated/gpu/0/fan/0", "simulated/gpu/0", "GPU Fan", SensorKind.FanSpeed, SensorUnit.RevolutionsPerMinute, 0, 5_000),
        new("simulated/memory/0/utilization/total", "simulated/memory/0", "Memory Used", SensorKind.Utilization, SensorUnit.Percent, 0, 100),
        new("simulated/storage/0/temperature/controller", "simulated/storage/0", "SSD Controller", SensorKind.Temperature, SensorUnit.Celsius, -20, 100),
        new("simulated/storage/0/utilization/active", "simulated/storage/0", "SSD Active Time", SensorKind.Utilization, SensorUnit.Percent, 0, 100),
        new("simulated/network/0/rate/receive", "simulated/network/0", "Network Receive", SensorKind.DataRate, SensorUnit.BytePerSecond, 0, 1_000_000_000),
        new("simulated/network/0/rate/transmit", "simulated/network/0", "Network Transmit", SensorKind.DataRate, SensorUnit.BytePerSecond, 0, 1_000_000_000),
        new("simulated/cooling/0/fan/0", "simulated/cooling/0", "Front Intake Fan", SensorKind.FanSpeed, SensorUnit.RevolutionsPerMinute, 0, 3_000),
    ];

    private readonly TimeProvider _timeProvider;
    private readonly double _phaseOffset;
    private readonly SimulatedHardwareScope _scope;
    private int _enabledValue = 1;
    private int _scenarioValue;
    private long _sequence = -1;

    public SimulatedHardwareProvider(
        int seed = 0,
        TimeProvider? timeProvider = null,
        SimulatedHardwareScope scope = SimulatedHardwareScope.All)
        : this(SimulatedHardwareScenario.Normal, seed, timeProvider, scope)
    {
    }

    public SimulatedHardwareProvider(
        SimulatedHardwareScenario scenario,
        int seed = 0,
        TimeProvider? timeProvider = null,
        SimulatedHardwareScope scope = SimulatedHardwareScope.All)
    {
        if (!Enum.IsDefined(scenario))
        {
            throw new ArgumentOutOfRangeException(nameof(scenario), scenario, "Unknown simulator scenario.");
        }

        if (!Enum.IsDefined(scope))
        {
            throw new ArgumentOutOfRangeException(nameof(scope), scope, "Unknown simulator scope.");
        }

        _timeProvider = timeProvider ?? TimeProvider.System;
        _phaseOffset = ((uint)seed % 360) * (Math.PI / 180d);
        _scenarioValue = (int)scenario;
        _scope = scope;
    }

    public string Id => ProviderId;

    public string DisplayName => _scope == SimulatedHardwareScope.All
        ? "Deterministic simulator"
        : "Deterministic fallback simulator";

    public SimulatedHardwareScenario Scenario =>
        (SimulatedHardwareScenario)Volatile.Read(ref _scenarioValue);

    public bool IsEnabled => Volatile.Read(ref _enabledValue) != 0;

    /// <summary>
    /// Enables or disables emission of simulated devices and readings at runtime. A disabled
    /// provider remains present as an empty healthy source so the coordinator topology can stay
    /// immutable while the UI switches between real-only and mixed demo modes.
    /// </summary>
    public void SetEnabled(bool enabled) =>
        Volatile.Write(ref _enabledValue, enabled ? 1 : 0);

    /// <summary>
    /// Switches only the deterministic in-memory fixture. This method has no hardware,
    /// persistence, process or network side effects.
    /// </summary>
    public void SetScenario(SimulatedHardwareScenario scenario)
    {
        if (!Enum.IsDefined(scenario))
        {
            throw new ArgumentOutOfRangeException(nameof(scenario), scenario, "Unknown simulator scenario.");
        }

        Volatile.Write(ref _scenarioValue, (int)scenario);
    }

    public ValueTask<HardwareSnapshot> CaptureAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var sequence = Interlocked.Increment(ref _sequence);
        var timestamp = _timeProvider.GetUtcNow();
        if (!IsEnabled)
        {
            return ValueTask.FromResult(new HardwareSnapshot(
                sequence,
                timestamp,
                Array.Empty<HardwareDevice>(),
                Array.Empty<SensorDescriptor>(),
                Array.Empty<SensorReading>(),
                [new ProviderStatus(Id, "Simulation disabled", ProviderHealth.Healthy)]));
        }

        var primaryPhase = _phaseOffset + (sequence * (Math.PI / 30d));
        var secondaryPhase = _phaseOffset + (sequence * (Math.PI / 45d)) + 0.8d;
        var tertiaryPhase = _phaseOffset + (sequence * (Math.PI / 60d)) + 1.7d;

        var cpuUtilization = Clamp(48d + (40d * Math.Sin(primaryPhase)), 2d, 98d);
        var gpuUtilization = Clamp(45d + (43d * Math.Sin(secondaryPhase)), 1d, 99d);
        var cpuTemperature = 39d + (cpuUtilization * 0.42d);
        var gpuTemperature = 37d + (gpuUtilization * 0.48d);
        var memoryUtilization = Clamp(52d + (22d * Math.Sin(tertiaryPhase)), 20d, 88d);
        var storageUtilization = Clamp(
            24d + (22d * Math.Sin((primaryPhase * 0.55d) + 1.4d)),
            1d,
            75d);
        var storageTemperature = 31d + (storageUtilization * 0.14d);
        var receiveRate = 1_500_000d +
            (75_000_000d * ((Math.Sin((secondaryPhase * 1.4d) + 0.3d) + 1d) / 2d));
        var transmitRate = 600_000d +
            (22_000_000d * ((Math.Sin((tertiaryPhase * 1.7d) + 2.1d) + 1d) / 2d));
        var chassisFanSpeed = 500d + (Math.Max(cpuTemperature, gpuTemperature) * 18d);

        SensorReading[] readings =
        [
            SanitizeReading(Sensors[0], cpuTemperature, timestamp),
            SanitizeReading(Sensors[1], cpuUtilization, timestamp),
            SanitizeReading(Sensors[2], 25d + (cpuUtilization * 1.35d), timestamp),
            SanitizeReading(Sensors[3], gpuTemperature, timestamp),
            SanitizeReading(Sensors[4], gpuUtilization, timestamp),
            SanitizeReading(Sensors[5], 28d + (gpuUtilization * 2.7d), timestamp),
            SanitizeReading(Sensors[6], 650d + (gpuUtilization * 20d), timestamp),
            SanitizeReading(Sensors[7], memoryUtilization, timestamp),
            SanitizeReading(Sensors[8], storageTemperature, timestamp),
            SanitizeReading(Sensors[9], storageUtilization, timestamp),
            SanitizeReading(Sensors[10], receiveRate, timestamp),
            SanitizeReading(Sensors[11], transmitRate, timestamp),
            SanitizeReading(Sensors[12], chassisFanSpeed, timestamp),
        ];

        IEnumerable<HardwareDevice> snapshotDevices = Devices;
        IEnumerable<SensorDescriptor> snapshotSensors = Sensors;
        IEnumerable<SensorReading> snapshotReadings = readings;
        var providerStatus = new ProviderStatus(Id, DisplayName, ProviderHealth.Healthy);

        switch (Scenario)
        {
            case SimulatedHardwareScenario.Normal:
                break;

            case SimulatedHardwareScenario.SensorStale:
                readings[0] = new SensorReading(
                    Sensors[0].Id,
                    readings[0].Value,
                    SensorQuality.Stale,
                    timestamp - TimeSpan.FromSeconds(30),
                    "The simulator intentionally stopped refreshing this sensor.");
                providerStatus = Degraded("A simulated sensor is stale.");
                break;

            case SimulatedHardwareScenario.FanDisconnected:
                readings[12] = new SensorReading(
                    Sensors[12].Id,
                    null,
                    SensorQuality.Unavailable,
                    timestamp,
                    "The simulated front intake fan is disconnected.");
                providerStatus = Degraded("A simulated fan is disconnected.");
                break;

            case SimulatedHardwareScenario.InvalidReading:
                readings[8] = SanitizeReading(Sensors[8], double.NaN, timestamp);
                providerStatus = Degraded("A simulated sensor returned an invalid reading.");
                break;

            case SimulatedHardwareScenario.Hotplug when sequence % 2 == 1:
                snapshotDevices = Devices.Where(device => device.Id != "simulated/cooling/0");
                snapshotSensors = Sensors.Where(sensor => sensor.DeviceId != "simulated/cooling/0");
                snapshotReadings = readings.Where(
                    reading => reading.SensorId != "simulated/cooling/0/fan/0");
                providerStatus = Degraded("The simulated cooling device was hot-unplugged.");
                break;

            case SimulatedHardwareScenario.Hotplug:
                break;

            default:
                throw new InvalidOperationException("The validated simulator scenario is unknown.");
        }

        if (_scope == SimulatedHardwareScope.UnsupportedFallbacksOnly)
        {
            var includedDeviceIds = new HashSet<string>(StringComparer.Ordinal)
            {
                "simulated/cpu/0",
                "simulated/storage/0",
                "simulated/cooling/0",
            };
            var includedSensorIds = new HashSet<string>(StringComparer.Ordinal)
            {
                "simulated/cpu/0/temperature/package",
                "simulated/cpu/0/power/package",
                "simulated/storage/0/temperature/controller",
                "simulated/cooling/0/fan/0",
            };
            snapshotDevices = snapshotDevices.Where(device => includedDeviceIds.Contains(device.Id));
            snapshotSensors = snapshotSensors.Where(sensor => includedSensorIds.Contains(sensor.Id));
            snapshotReadings = snapshotReadings.Where(reading => includedSensorIds.Contains(reading.SensorId));
        }

        var snapshot = new HardwareSnapshot(
            sequence,
            timestamp,
            snapshotDevices,
            snapshotSensors,
            snapshotReadings,
            [providerStatus]);

        return ValueTask.FromResult(snapshot);
    }

    private static SensorReading SanitizeReading(
        SensorDescriptor sensor,
        double value,
        DateTimeOffset timestamp)
    {
        return double.IsFinite(value)
            ? new SensorReading(
                sensor.Id,
                Math.Round(value, 2, MidpointRounding.AwayFromZero),
                SensorQuality.Good,
                timestamp)
            : new SensorReading(
                sensor.Id,
                null,
                SensorQuality.Error,
                timestamp,
                "A non-finite provider value was rejected before entering the snapshot.");
    }

    private ProviderStatus Degraded(string diagnostic) =>
        new(Id, DisplayName, ProviderHealth.Degraded, diagnostic);

    private static double Clamp(double value, double minimum, double maximum) =>
        Math.Min(Math.Max(value, minimum), maximum);
}
