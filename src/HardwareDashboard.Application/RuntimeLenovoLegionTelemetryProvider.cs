// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Domain;

namespace HardwareDashboard.Application;

/// <summary>
/// Read-only access to Lenovo Legion firmware telemetry. This provider deliberately
/// whitelists only the two getter methods used for temperatures and fan RPM. It never
/// invokes Fan_Set_* or any other hardware-control method.
/// </summary>
public sealed class RuntimeLenovoLegionTelemetryProvider : IHardwareProvider
{
    public const string ProviderId = "runtime-lenovo-legion";
    public const string CpuDeviceId = "runtime-lenovo-legion/cpu/0";
    public const string GpuDeviceId = "runtime-lenovo-legion/gpu/0";
    public const string CoolingDeviceId = "runtime-lenovo-legion/cooling/0";
    public const string CpuTemperatureSensorId = "runtime-lenovo-legion/cpu/0/temperature/socket";
    public const string GpuTemperatureSensorId = "runtime-lenovo-legion/gpu/0/temperature/core";
    public const string CpuFanRpmSensorId = "runtime-lenovo-legion/cooling/0/fan/0/rpm";
    public const string GpuFanRpmSensorId = "runtime-lenovo-legion/cooling/0/fan/1/rpm";
    public const string FirmwareAccessDeniedDiagnostic =
        "Lenovo firmware WMI access was denied; enable and approve the read-only elevated Agent.";

    private static readonly HardwareDevice[] Devices =
    [
        new(
            CpuDeviceId,
            ProviderId,
            "Lenovo CPU Firmware Sensors",
            HardwareDeviceKind.Cpu,
            HardwareCapability.Inventory | HardwareCapability.Telemetry | HardwareCapability.Temperature,
            manufacturer: "Lenovo",
            properties: ReadOnlyProperties("LENOVO_FAN_METHOD SensorID 3")),
        new(
            GpuDeviceId,
            ProviderId,
            "Lenovo GPU Firmware Sensors",
            HardwareDeviceKind.Gpu,
            HardwareCapability.Inventory | HardwareCapability.Telemetry | HardwareCapability.Temperature,
            manufacturer: "Lenovo",
            properties: ReadOnlyProperties("LENOVO_FAN_METHOD SensorID 4")),
        new(
            CoolingDeviceId,
            ProviderId,
            "Lenovo Dual Fan Sensors",
            HardwareDeviceKind.CoolingDevice,
            HardwareCapability.Inventory | HardwareCapability.Telemetry | HardwareCapability.FanSpeed,
            manufacturer: "Lenovo",
            properties: ReadOnlyProperties("LENOVO_FAN_METHOD FanID 0 and 1")),
    ];

    private static readonly SensorDescriptor[] Sensors =
    [
        new(CpuTemperatureSensorId, CpuDeviceId, "CPU Socket Temperature", SensorKind.Temperature, SensorUnit.Celsius, -20, 130),
        new(GpuTemperatureSensorId, GpuDeviceId, "GPU Core Temperature", SensorKind.Temperature, SensorUnit.Celsius, -20, 130),
        new(CpuFanRpmSensorId, CoolingDeviceId, "CPU Fan", SensorKind.FanSpeed, SensorUnit.RevolutionsPerMinute, 0, 50_000),
        new(GpuFanRpmSensorId, CoolingDeviceId, "GPU Fan", SensorKind.FanSpeed, SensorUnit.RevolutionsPerMinute, 0, 50_000),
    ];

    private readonly ILenovoLegionTelemetryProbe _probe;
    private readonly TimeProvider _timeProvider;
    private long _sequence = -1;

    public RuntimeLenovoLegionTelemetryProvider(TimeProvider? timeProvider = null)
        : this(new WindowsLenovoLegionTelemetryProbe(), timeProvider)
    {
    }

    internal RuntimeLenovoLegionTelemetryProvider(
        ILenovoLegionTelemetryProbe probe,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(probe);
        _probe = probe;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public string Id => ProviderId;

    public string DisplayName => "Lenovo Legion firmware telemetry";

    public ValueTask<HardwareSnapshot> CaptureAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var capturedAt = _timeProvider.GetUtcNow();
        LenovoLegionTelemetryProbeResult result;
        try
        {
            result = _probe.Capture();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            result = LenovoLegionTelemetryProbeResult.Unavailable(
                $"Lenovo firmware telemetry query failed ({exception.GetType().Name}).");
        }

        var readings = new[]
        {
            Reading(CpuTemperatureSensorId, result.CpuTemperatureCelsius, -20, 130, capturedAt, result.Diagnostic),
            Reading(GpuTemperatureSensorId, result.GpuTemperatureCelsius, -20, 130, capturedAt, result.Diagnostic),
            Reading(CpuFanRpmSensorId, result.CpuFanRpm, 0, 50_000, capturedAt, result.Diagnostic),
            Reading(GpuFanRpmSensorId, result.GpuFanRpm, 0, 50_000, capturedAt, result.Diagnostic),
        };
        var goodCount = readings.Count(static reading => reading.Quality == SensorQuality.Good);
        var health = goodCount switch
        {
            0 => ProviderHealth.Unavailable,
            4 => ProviderHealth.Healthy,
            _ => ProviderHealth.Degraded,
        };

        return ValueTask.FromResult(new HardwareSnapshot(
            Interlocked.Increment(ref _sequence),
            capturedAt,
            Devices,
            Sensors,
            readings,
            [new ProviderStatus(ProviderId, DisplayName, health, result.Diagnostic)]));
    }

    private static SensorReading Reading(
        string sensorId,
        double? value,
        double minimum,
        double maximum,
        DateTimeOffset capturedAt,
        string? diagnostic)
    {
        if (!value.HasValue || !double.IsFinite(value.Value) || value < minimum || value > maximum)
        {
            return new SensorReading(
                sensorId,
                null,
                SensorQuality.Unavailable,
                capturedAt,
                Truncate(diagnostic ?? "Lenovo firmware did not expose this sensor value.", 1_024));
        }

        return new SensorReading(sensorId, value.Value, SensorQuality.Good, capturedAt, diagnostic);
    }

    private static Dictionary<string, string> ReadOnlyProperties(string method) =>
        new(StringComparer.Ordinal)
        {
            ["source"] = $"root\\WMI {method}",
            ["access"] = "Read-only getter; elevated Agent may be required",
        };

    private static string Truncate(string value, int maximumLength) =>
        value.Length <= maximumLength ? value : value[..maximumLength];
}

internal interface ILenovoLegionTelemetryProbe
{
    LenovoLegionTelemetryProbeResult Capture();
}

internal sealed record LenovoLegionTelemetryProbeResult(
    double? CpuTemperatureCelsius,
    double? GpuTemperatureCelsius,
    double? CpuFanRpm,
    double? GpuFanRpm,
    string? Diagnostic = null)
{
    public static LenovoLegionTelemetryProbeResult Unavailable(string diagnostic) =>
        new(null, null, null, null, diagnostic);
}

internal sealed class WindowsLenovoLegionTelemetryProbe : ILenovoLegionTelemetryProbe
{
    private const string ClassName = "LENOVO_FAN_METHOD";
    private static int _classNotPresent;

    public LenovoLegionTelemetryProbeResult Capture()
    {
        if (!OperatingSystem.IsWindows())
        {
            return LenovoLegionTelemetryProbeResult.Unavailable(
                "Lenovo Legion firmware telemetry is available only on Windows.");
        }

        if (Volatile.Read(ref _classNotPresent) != 0)
        {
            return LenovoLegionTelemetryProbeResult.Unavailable(
                $"{ClassName} is not present on this firmware.");
        }

        var rc = Native.TuringNativeInterop.LenovoReadSensors(
            out var cpuTemp,
            out var gpuTemp,
            out var cpuFan,
            out var gpuFan,
            out var accessDenied);
        if (accessDenied)
        {
            return LenovoLegionTelemetryProbeResult.Unavailable(RuntimeLenovoLegionTelemetryProvider.FirmwareAccessDeniedDiagnostic);
        }

        if (rc != Native.TiNativeConstants.Ok)
        {
            Volatile.Write(ref _classNotPresent, 1);
            return LenovoLegionTelemetryProbeResult.Unavailable(
                $"{ClassName} is not present on this firmware.");
        }

        return new LenovoLegionTelemetryProbeResult(
            NormalizeTemperature(cpuTemp),
            NormalizeTemperature(gpuTemp),
            NormalizeFan(cpuFan),
            NormalizeFan(gpuFan),
            "Lenovo firmware getters (native COM); read-only elevated Agent.");
    }

    private static double? NormalizeTemperature(double? value) =>
        value is > 0 and <= 130 ? value : null;

    private static double? NormalizeFan(double? value) =>
        value is >= 0 and <= 50_000 ? value : null;
}
