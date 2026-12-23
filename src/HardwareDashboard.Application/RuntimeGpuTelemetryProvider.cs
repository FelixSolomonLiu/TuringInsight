// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Domain;

namespace HardwareDashboard.Application;

/// <summary>
/// Provides read-only GPU utilization, memory and optional vendor sensor telemetry. The default
/// Windows implementation consumes WDDM/DXGI and uses only query functions from an installed
/// NVIDIA display driver's NVML when present. It never imports NVML command/set functions.
/// </summary>
public sealed class RuntimeGpuTelemetryProvider : IHardwareProvider, IDisposable
{
    public const string ProviderId = "runtime-gpu";
    public const string GpuDeviceId = "runtime-gpu/aggregate";
    public const string GpuUtilizationSensorId = "runtime-gpu/aggregate/utilization/busiest-engine";
    public const string DedicatedMemoryUsageSensorId = "runtime-gpu/aggregate/memory/dedicated-used";
    public const string DedicatedMemoryCapacitySensorId = "runtime-gpu/aggregate/memory/dedicated-capacity";
    public const string GpuTemperatureSensorId = "runtime-gpu/aggregate/temperature/core";
    public const string GpuPowerSensorId = "runtime-gpu/aggregate/power/board";
    public const string GpuClockSensorId = "runtime-gpu/aggregate/clock/graphics";
    public const string GpuFanPercentSensorId = "runtime-gpu/aggregate/fan/percent";
    public const string GpuFanRpmSensorId = "runtime-gpu/aggregate/fan/rpm";
    public const string SharedMemoryUsageSensorId = "runtime-gpu/aggregate/memory/shared-used";
    public const string GpuEngine3DSensorId = "runtime-gpu/aggregate/utilization/engine-3d";
    public const string GpuEngineCopySensorId = "runtime-gpu/aggregate/utilization/engine-copy";
    public const string GpuEngineVideoDecodeSensorId = "runtime-gpu/aggregate/utilization/engine-video-decode";
    public const string GpuEngineVideoEncodeSensorId = "runtime-gpu/aggregate/utilization/engine-video-encode";
    public const string GpuMemoryClockSensorId = "runtime-gpu/aggregate/clock/memory";
    public const string GpuPowerLimitSensorId = "runtime-gpu/aggregate/power/limit";
    public const string GpuHotSpotTemperatureSensorId = "runtime-gpu/aggregate/temperature/hotspot";
    public const string GpuCoreVoltageSensorId = "runtime-gpu/aggregate/voltage/core";
    public const string GpuMemoryControllerLoadSensorId = "runtime-gpu/aggregate/utilization/memory-controller";
    public const string GpuBusLoadSensorId = "runtime-gpu/aggregate/utilization/bus-interface";

    private static readonly SensorDescriptor[] Sensors =
    [
        new(
            GpuUtilizationSensorId,
            GpuDeviceId,
            "GPU Busiest Engine",
            SensorKind.Utilization,
            SensorUnit.Percent,
            0,
            100),
        new(
            DedicatedMemoryUsageSensorId,
            GpuDeviceId,
            "Dedicated GPU Memory Used",
            SensorKind.DataSize,
            SensorUnit.Byte,
            0),
        new(
            DedicatedMemoryCapacitySensorId,
            GpuDeviceId,
            "Dedicated GPU Memory Capacity",
            SensorKind.DataSize,
            SensorUnit.Byte,
            0),
        new(GpuTemperatureSensorId, GpuDeviceId, "GPU Temperature", SensorKind.Temperature, SensorUnit.Celsius, -20, 125),
        new(GpuPowerSensorId, GpuDeviceId, "GPU Board Power", SensorKind.Power, SensorUnit.Watt, 0, 2_000),
        new(GpuClockSensorId, GpuDeviceId, "GPU Graphics Clock", SensorKind.Clock, SensorUnit.Megahertz, 0, 20_000),
        new(GpuFanPercentSensorId, GpuDeviceId, "GPU Fan Duty", SensorKind.FanSpeed, SensorUnit.Percent, 0, 100),
        new(GpuFanRpmSensorId, GpuDeviceId, "GPU Fan Speed", SensorKind.FanSpeed, SensorUnit.RevolutionsPerMinute, 0, 20_000),
        new(SharedMemoryUsageSensorId, GpuDeviceId, "Shared GPU Memory Used", SensorKind.DataSize, SensorUnit.Byte, 0),
        new(GpuEngine3DSensorId, GpuDeviceId, "GPU 3D Engine", SensorKind.Utilization, SensorUnit.Percent, 0, 100),
        new(GpuEngineCopySensorId, GpuDeviceId, "GPU Copy Engine", SensorKind.Utilization, SensorUnit.Percent, 0, 100),
        new(GpuEngineVideoDecodeSensorId, GpuDeviceId, "GPU Video Decode Engine", SensorKind.Utilization, SensorUnit.Percent, 0, 100),
        new(GpuEngineVideoEncodeSensorId, GpuDeviceId, "GPU Video Encode Engine", SensorKind.Utilization, SensorUnit.Percent, 0, 100),
        new(GpuMemoryClockSensorId, GpuDeviceId, "GPU Memory Clock", SensorKind.Clock, SensorUnit.Megahertz, 0, 40_000),
        new(GpuPowerLimitSensorId, GpuDeviceId, "GPU Power Limit", SensorKind.Power, SensorUnit.Watt, 0, 2_000),
        new(GpuHotSpotTemperatureSensorId, GpuDeviceId, "GPU Hot Spot Temperature", SensorKind.Temperature, SensorUnit.Celsius, -20, 130),
        new(GpuCoreVoltageSensorId, GpuDeviceId, "GPU Core Voltage", SensorKind.Voltage, SensorUnit.Volt, 0, 5),
        new(GpuMemoryControllerLoadSensorId, GpuDeviceId, "GPU Memory Controller", SensorKind.Utilization, SensorUnit.Percent, 0, 100),
        new(GpuBusLoadSensorId, GpuDeviceId, "GPU Bus Interface", SensorKind.Utilization, SensorUnit.Percent, 0, 100),
    ];

    private readonly object _captureLock = new();
    private readonly IGpuTelemetryProbe _probe;
    private readonly TimeProvider _timeProvider;
    private long _sequence = -1;
    private int _disposeState;

    public RuntimeGpuTelemetryProvider(TimeProvider? timeProvider = null)
        : this(GpuTelemetryProbeFactory.Create(), timeProvider)
    {
    }

    internal RuntimeGpuTelemetryProvider(
        IGpuTelemetryProbe probe,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(probe);
        _probe = probe;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public string Id => ProviderId;

    public string DisplayName => "Runtime GPU telemetry";

    public ValueTask<HardwareSnapshot> CaptureAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_captureLock)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);
            cancellationToken.ThrowIfCancellationRequested();
            var capturedAt = _timeProvider.GetUtcNow();
            var result = SafeCapture();
            var aggregate = Aggregate(result, capturedAt);
            var sequence = Interlocked.Increment(ref _sequence);

            return ValueTask.FromResult(new HardwareSnapshot(
                sequence,
                capturedAt,
                [CreateDevice(result)],
                Sensors,
                aggregate.Readings,
                [new ProviderStatus(ProviderId, DisplayName, aggregate.Health, aggregate.Diagnostic)]));
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposeState, 1) != 0)
        {
            return;
        }

        if (_probe is IDisposable disposable)
        {
            disposable.Dispose();
        }

        GC.SuppressFinalize(this);
    }

    private GpuTelemetryProbeResult SafeCapture()
    {
        try
        {
            return _probe.Capture();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new GpuTelemetryProbeResult(
                [],
                $"GPU probe failed ({exception.GetType().Name}).");
        }
    }

    private static HardwareDevice CreateDevice(GpuTelemetryProbeResult result)
    {
        var adapters = result.Adapters;
        var names = adapters
            .Select(static adapter => adapter.Name)
            .Where(static name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var manufacturers = adapters
            .Select(static adapter => adapter.Manufacturer)
            .Where(static manufacturer => !string.IsNullOrWhiteSpace(manufacturer))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var capacity = ResolveTotalCapacity(result);

        var properties = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["adapter-count"] = adapters.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["source"] = OperatingSystem.IsWindows()
                ? "WDDM PDH + DXGI"
                : OperatingSystem.IsLinux()
                    ? "Linux DRM sysfs + NVML"
                    : "Unsupported platform",
            ["utilization-aggregation"] = "Busiest engine across all adapters",
            ["dedicated-memory-bytes"] = capacity.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        if (!string.IsNullOrWhiteSpace(result.Supplemental?.Source))
        {
            properties["supplemental-source"] = result.Supplemental.Source;
        }

        var capabilities = HardwareCapability.Inventory |
                           HardwareCapability.Telemetry |
                           HardwareCapability.Utilization;
        if (result.Supplemental?.TemperatureCelsius.HasValue == true)
        {
            capabilities |= HardwareCapability.Temperature;
        }

        if (result.Supplemental?.PowerWatts is > 0)
        {
            capabilities |= HardwareCapability.Power;
        }

        if (result.Supplemental?.CoreVoltageVolts is > 0)
        {
            capabilities |= HardwareCapability.Voltage;
        }

        if (result.Supplemental?.GraphicsClockMegahertz.HasValue == true)
        {
            capabilities |= HardwareCapability.Clock;
        }

        if (result.Supplemental is { FanPercent: not null } or { FanRpm: not null })
        {
            capabilities |= HardwareCapability.FanSpeed;
        }

        return new HardwareDevice(
            GpuDeviceId,
            ProviderId,
            names.Length == 1 ? names[0] : adapters.Count > 1 ? $"Graphics adapters ({adapters.Count})" : "System GPU",
            HardwareDeviceKind.Gpu,
            capabilities,
            manufacturers.Length == 0 ? null : string.Join(" + ", manufacturers),
            names.Length == 0 ? null : string.Join(" + ", names),
            properties);
    }

    private static AggregatedGpuTelemetry Aggregate(
        GpuTelemetryProbeResult result,
        DateTimeOffset capturedAt)
    {
        if (result.Adapters.Count == 0)
        {
            var diagnostic = Truncate(result.Diagnostic ?? "No supported GPU adapters were discovered.", 1_024);
            return new AggregatedGpuTelemetry(
                [
                    Unavailable(GpuUtilizationSensorId, capturedAt, diagnostic),
                    Unavailable(DedicatedMemoryUsageSensorId, capturedAt, diagnostic),
                    Unavailable(DedicatedMemoryCapacitySensorId, capturedAt, diagnostic),
                    Unavailable(GpuTemperatureSensorId, capturedAt, diagnostic),
                    Unavailable(GpuPowerSensorId, capturedAt, diagnostic),
                    Unavailable(GpuClockSensorId, capturedAt, diagnostic),
                    Unavailable(GpuFanPercentSensorId, capturedAt, diagnostic),
                    Unavailable(GpuFanRpmSensorId, capturedAt, diagnostic),
                    Unavailable(SharedMemoryUsageSensorId, capturedAt, diagnostic),
                    Unavailable(GpuEngine3DSensorId, capturedAt, diagnostic),
                    Unavailable(GpuEngineCopySensorId, capturedAt, diagnostic),
                    Unavailable(GpuEngineVideoDecodeSensorId, capturedAt, diagnostic),
                    Unavailable(GpuEngineVideoEncodeSensorId, capturedAt, diagnostic),
                    Unavailable(GpuMemoryClockSensorId, capturedAt, diagnostic),
                    Unavailable(GpuPowerLimitSensorId, capturedAt, diagnostic),
                    Unavailable(GpuHotSpotTemperatureSensorId, capturedAt, diagnostic),
                    Unavailable(GpuCoreVoltageSensorId, capturedAt, diagnostic),
                    Unavailable(GpuMemoryControllerLoadSensorId, capturedAt, diagnostic),
                    Unavailable(GpuBusLoadSensorId, capturedAt, diagnostic),
                ],
                ProviderHealth.Unavailable,
                diagnostic);
        }

        var diagnostics = new List<string>();
        if (!string.IsNullOrWhiteSpace(result.Diagnostic))
        {
            diagnostics.Add(result.Diagnostic);
        }

        var utilizationValues = result.Adapters
            .Where(static adapter => adapter.UtilizationPercent.HasValue)
            .Select(static adapter => adapter.UtilizationPercent!.Value)
            .ToArray();
        var missingUtilization = result.Adapters.Count - utilizationValues.Length;
        var utilizationDiagnostic = JoinAdapterDiagnostics(
            result.Adapters.Select(static adapter => adapter.UtilizationDiagnostic));
        var utilization = utilizationValues.Length == 0
            ? Unavailable(
                GpuUtilizationSensorId,
                capturedAt,
                utilizationDiagnostic ?? "GPU utilization is unavailable.")
            : new SensorReading(
                GpuUtilizationSensorId,
                Math.Clamp(utilizationValues.Max(), 0, 100),
                missingUtilization == 0 ? SensorQuality.Good : SensorQuality.Estimated,
                capturedAt,
                missingUtilization == 0 ? null : utilizationDiagnostic ?? "Some GPU adapters were unavailable.");

        var memoryValues = result.Adapters
            .Where(static adapter => adapter.DedicatedMemoryUsageBytes.HasValue)
            .Select(static adapter => adapter.DedicatedMemoryUsageBytes!.Value)
            .ToArray();
        var missingMemory = result.Adapters.Count - memoryValues.Length;
        var memoryDiagnostic = JoinAdapterDiagnostics(
            result.Adapters.Select(static adapter => adapter.MemoryDiagnostic));
        var memoryUsage = memoryValues.Length == 0
            ? Unavailable(
                DedicatedMemoryUsageSensorId,
                capturedAt,
                memoryDiagnostic ?? "Dedicated GPU memory usage is unavailable.")
            : new SensorReading(
                DedicatedMemoryUsageSensorId,
                Sum(memoryValues),
                missingMemory == 0 ? SensorQuality.Good : SensorQuality.Estimated,
                capturedAt,
                missingMemory == 0 ? null : memoryDiagnostic ?? "Some GPU adapters were unavailable.");

        var capacity = new SensorReading(
            DedicatedMemoryCapacitySensorId,
            ResolveTotalCapacity(result),
            SensorQuality.Good,
            capturedAt);
        var supplemental = result.Supplemental;
        var temperature = OptionalReading(
            GpuTemperatureSensorId,
            supplemental?.TemperatureCelsius,
            -20,
            125,
            capturedAt,
            supplemental?.TemperatureDiagnostic ?? "No supported GPU temperature query is available.");
        var power = supplemental?.PowerWatts is { } pw && double.IsFinite(pw) && pw is >= 0.5 and <= 2_000
            ? new SensorReading(
                GpuPowerSensorId,
                pw,
                supplemental.IsPowerEstimated ? SensorQuality.Estimated : SensorQuality.Good,
                capturedAt,
                supplemental.PowerDiagnostic)
            : Unavailable(
                GpuPowerSensorId,
                capturedAt,
                supplemental?.PowerDiagnostic ?? (supplemental?.PowerWatts is >= 0 and < 0.5
                    ? "GPU driver returned 0 W; this is not a usable board-power reading."
                    : "No supported GPU power query is available."));
        var graphicsClock = OptionalReading(
            GpuClockSensorId,
            supplemental?.GraphicsClockMegahertz,
            0,
            20_000,
            capturedAt,
            supplemental?.GraphicsClockDiagnostic ?? "No supported GPU graphics-clock query is available.");
        var fanPercent = OptionalReading(
            GpuFanPercentSensorId,
            supplemental?.FanPercent,
            0,
            100,
            capturedAt,
            supplemental?.FanDiagnostic ?? "No supported GPU fan-duty query is available.");
        var fanRpm = OptionalReading(
            GpuFanRpmSensorId,
            supplemental?.FanRpm,
            0,
            20_000,
            capturedAt,
            supplemental?.FanRpmDiagnostic ?? "No supported GPU fan-RPM query is available.");

        var sharedValues = result.Adapters
            .Where(static adapter => adapter.SharedMemoryUsageBytes.HasValue)
            .Select(static adapter => adapter.SharedMemoryUsageBytes!.Value)
            .ToArray();
        var sharedMemory = sharedValues.Length == 0
            ? Unavailable(SharedMemoryUsageSensorId, capturedAt, "Shared GPU memory usage is unavailable.")
            : new SensorReading(SharedMemoryUsageSensorId, Sum(sharedValues), SensorQuality.Good, capturedAt);

        var engine3D = AggregateEngineReading(
            GpuEngine3DSensorId,
            result.Adapters.Select(static adapter => adapter.EngineBreakdown?.Engine3DPercent),
            capturedAt,
            "GPU 3D engine counter is unavailable.");
        var engineCopy = AggregateEngineReading(
            GpuEngineCopySensorId,
            result.Adapters.Select(static adapter => adapter.EngineBreakdown?.EngineCopyPercent),
            capturedAt,
            "GPU Copy engine counter is unavailable.");
        var engineDecode = AggregateEngineReading(
            GpuEngineVideoDecodeSensorId,
            result.Adapters.Select(static adapter => adapter.EngineBreakdown?.EngineVideoDecodePercent),
            capturedAt,
            "GPU Video Decode engine counter is unavailable.");
        var engineEncode = AggregateEngineReading(
            GpuEngineVideoEncodeSensorId,
            result.Adapters.Select(static adapter => adapter.EngineBreakdown?.EngineVideoEncodePercent),
            capturedAt,
            "GPU Video Encode engine counter is unavailable.");
        var memoryClock = OptionalReading(
            GpuMemoryClockSensorId,
            supplemental?.MemoryClockMegahertz,
            0,
            40_000,
            capturedAt,
            supplemental?.MemoryClockDiagnostic ?? "No supported GPU memory-clock query is available.");
        var powerLimit = OptionalReading(
            GpuPowerLimitSensorId,
            supplemental?.PowerLimitWatts,
            1,
            2_000,
            capturedAt,
            supplemental?.PowerLimitDiagnostic ?? "No supported GPU power-limit query is available.");
        var hotSpot = OptionalReading(
            GpuHotSpotTemperatureSensorId,
            supplemental?.HotSpotTemperatureCelsius,
            -20,
            130,
            capturedAt,
            "GPU Hot Spot temperature is not exposed by the installed display driver.");
        var coreVoltage = OptionalReading(
            GpuCoreVoltageSensorId,
            supplemental?.CoreVoltageVolts,
            0.1,
            5.0,
            capturedAt,
            "GPU core voltage is not exposed by the installed display driver.");
        var memoryControllerLoad = OptionalReading(
            GpuMemoryControllerLoadSensorId,
            supplemental?.MemoryControllerLoadPercent,
            0,
            100,
            capturedAt,
            "GPU memory-controller load is not exposed by the installed display driver.");
        var busLoad = OptionalReading(
            GpuBusLoadSensorId,
            supplemental?.BusInterfaceLoadPercent,
            0,
            100,
            capturedAt,
            "GPU bus-interface load is not exposed by the installed display driver.");

        if (utilization.Quality is SensorQuality.Unavailable or SensorQuality.Error)
        {
            diagnostics.Add(utilization.Diagnostic ?? "GPU utilization is unavailable.");
        }

        if (memoryUsage.Quality is SensorQuality.Unavailable or SensorQuality.Error)
        {
            diagnostics.Add(memoryUsage.Diagnostic ?? "Dedicated GPU memory usage is unavailable.");
        }

        var health = utilization.Quality == SensorQuality.Good && memoryUsage.Quality == SensorQuality.Good
            ? ProviderHealth.Healthy
            : ProviderHealth.Degraded;
        var providerDiagnostic = diagnostics.Count == 0
            ? null
            : Truncate(string.Join("; ", diagnostics.Distinct(StringComparer.Ordinal)), 1_024);

        return new AggregatedGpuTelemetry(
            [
                utilization, memoryUsage, capacity, temperature, power, graphicsClock, fanPercent, fanRpm,
                sharedMemory, engine3D, engineCopy, engineDecode, engineEncode, memoryClock, powerLimit,
                hotSpot, coreVoltage, memoryControllerLoad, busLoad,
            ],
            health,
            providerDiagnostic);
    }

    private static ulong ResolveTotalCapacity(GpuTelemetryProbeResult result)
    {
        if (result.Supplemental?.NvmlTotalMemoryBytes is > 0 &&
            result.Adapters.Count == 1 &&
            string.Equals(result.Adapters[0].Manufacturer, "NVIDIA", StringComparison.OrdinalIgnoreCase))
        {
            return result.Supplemental.NvmlTotalMemoryBytes.Value;
        }

        return SumCapacity(result.Adapters);
    }

    private static SensorReading AggregateEngineReading(
        string sensorId,
        IEnumerable<double?> values,
        DateTimeOffset capturedAt,
        string unavailableDiagnostic)
    {
        var valid = values.Where(static value => value.HasValue && double.IsFinite(value.Value))
            .Select(static value => Math.Clamp(value!.Value, 0, 100))
            .ToArray();
        return valid.Length == 0
            ? Unavailable(sensorId, capturedAt, unavailableDiagnostic)
            : new SensorReading(sensorId, valid.Max(), SensorQuality.Good, capturedAt);
    }

    private static ulong SumCapacity(IEnumerable<GpuAdapterTelemetry> adapters) =>
        Sum(adapters.Select(static adapter => adapter.DedicatedMemoryCapacityBytes));

    private static ulong Sum(IEnumerable<ulong> values)
    {
        ulong total = 0;
        foreach (var value in values)
        {
            total = value > ulong.MaxValue - total ? ulong.MaxValue : total + value;
        }

        return total;
    }

    private static string? JoinAdapterDiagnostics(IEnumerable<string?> diagnostics)
    {
        var values = diagnostics
            .Where(static diagnostic => !string.IsNullOrWhiteSpace(diagnostic))
            .Cast<string>()
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return values.Length == 0 ? null : string.Join("; ", values);
    }

    private static SensorReading Unavailable(
        string sensorId,
        DateTimeOffset capturedAt,
        string diagnostic) =>
        new(sensorId, null, SensorQuality.Unavailable, capturedAt, Truncate(diagnostic, 1_024));

    private static SensorReading OptionalReading(
        string sensorId,
        double? value,
        double minimum,
        double maximum,
        DateTimeOffset capturedAt,
        string diagnostic) =>
        value.HasValue && double.IsFinite(value.Value) && value.Value >= minimum && value.Value <= maximum
            ? new SensorReading(sensorId, value.Value, SensorQuality.Good, capturedAt)
            : Unavailable(sensorId, capturedAt, diagnostic);

    private static string Truncate(string value, int maximumLength) =>
        value.Length <= maximumLength ? value : value[..maximumLength];

    private sealed record AggregatedGpuTelemetry(
        SensorReading[] Readings,
        ProviderHealth Health,
        string? Diagnostic);
}
