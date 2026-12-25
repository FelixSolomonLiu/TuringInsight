// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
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
    private const string ScopePath = @"root\WMI";
    private const string ClassName = "LENOVO_FAN_METHOD";
    private const string FanGetter = "Fan_GetCurrentFanSpeed";
    private const string TemperatureGetter = "Fan_GetCurrentSensorTemperature";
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

        try
        {
            var scope = new ManagementScope(ScopePath);
            scope.Connect();
            using var searcher = new ManagementObjectSearcher(
                scope,
                new ObjectQuery($"SELECT * FROM {ClassName}"));
            using var instances = searcher.Get();
            using var instance = instances.Cast<ManagementObject>().FirstOrDefault();
            if (instance is null)
            {
                return LenovoLegionTelemetryProbeResult.Unavailable(
                    $"{ClassName} is not present on this firmware.");
            }

            // Strict getter-only whitelist. FanID 0/1 and SensorID 3/4 are the
            // firmware-defined CPU/GPU channels used by Lenovo Legion systems.
            var cpuTemperature = InvokeGetter(instance, TemperatureGetter, "SensorID", (byte)3);
            var gpuTemperature = InvokeGetter(instance, TemperatureGetter, "SensorID", (byte)4);
            var cpuFan = InvokeGetter(instance, FanGetter, "FanID", (byte)0);
            var gpuFan = InvokeGetter(instance, FanGetter, "FanID", (byte)1);

            var values = new[] { cpuTemperature, gpuTemperature, cpuFan, gpuFan };
            var diagnostics = values
                .Select(static value => value.Diagnostic)
                .Where(static value => !string.IsNullOrWhiteSpace(value))
                .Cast<string>()
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            return new LenovoLegionTelemetryProbeResult(
                NormalizeTemperature(cpuTemperature.Value),
                NormalizeTemperature(gpuTemperature.Value),
                NormalizeFan(cpuFan.Value),
                NormalizeFan(gpuFan.Value),
                diagnostics.Length == 0
                    ? "Lenovo firmware getters; read-only elevated Agent."
                    : string.Join("; ", diagnostics));
        }
        catch (UnauthorizedAccessException)
        {
            return LenovoLegionTelemetryProbeResult.Unavailable(RuntimeLenovoLegionTelemetryProvider.FirmwareAccessDeniedDiagnostic);
        }
        catch (ManagementException exception)
        {
            if (exception.ErrorCode is ManagementStatus.InvalidClass or ManagementStatus.InvalidNamespace)
            {
                // Avoid throwing ManagementException every second on non-Lenovo motherboards.
                Volatile.Write(ref _classNotPresent, 1);
                return LenovoLegionTelemetryProbeResult.Unavailable(
                    $"{ClassName} is not present on this firmware.");
            }

            var detail = exception.ErrorCode == ManagementStatus.AccessDenied
                ? RuntimeLenovoLegionTelemetryProvider.FirmwareAccessDeniedDiagnostic
                : $"Lenovo firmware WMI query failed ({exception.ErrorCode}).";
            return LenovoLegionTelemetryProbeResult.Unavailable(detail);
        }
        catch (Exception exception) when (exception is InvalidOperationException
            or COMException
            or FormatException
            or OverflowException)
        {
            return LenovoLegionTelemetryProbeResult.Unavailable(
                $"Lenovo firmware WMI query failed ({exception.GetType().Name}).");
        }
    }

    [SupportedOSPlatform("windows")]
    private static GetterResult InvokeGetter(
        ManagementObject instance,
        string methodName,
        string inputName,
        byte inputValue)
    {
        try
        {
            using var input = instance.GetMethodParameters(methodName);
            input[inputName] = inputValue;
            using var output = instance.InvokeMethod(methodName, input, null);
            if (output is null)
            {
                return new GetterResult(null, $"{methodName} returned no output.");
            }

            foreach (PropertyData property in output.Properties)
            {
                if (string.Equals(property.Name, "ReturnValue", StringComparison.OrdinalIgnoreCase) ||
                    property.Value is null)
                {
                    continue;
                }

                if (double.TryParse(
                        Convert.ToString(property.Value, CultureInfo.InvariantCulture),
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out var value) &&
                    double.IsFinite(value))
                {
                    return new GetterResult(value);
                }
            }

            return new GetterResult(null, $"{methodName} returned no numeric sensor value.");
        }
        catch (ManagementException exception)
        {
            return new GetterResult(null, $"{methodName} failed ({exception.ErrorCode}).");
        }
    }

    private static double? NormalizeTemperature(double? value) =>
        value is > 0 and <= 130 ? value : null;

    private static double? NormalizeFan(double? value) =>
        value is >= 0 and <= 50_000 ? value : null;

    private readonly record struct GetterResult(double? Value, string? Diagnostic = null);
}
