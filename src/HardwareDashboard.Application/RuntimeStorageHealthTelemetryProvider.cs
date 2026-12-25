// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application;

/// <summary>
/// Reads physical-drive reliability temperatures exposed by Windows Storage Management.
/// This is a read-only WMI query; unsupported or permission-blocked drives remain unavailable.
/// </summary>
public sealed class RuntimeStorageHealthTelemetryProvider : IHardwareProvider
{
    public const string ProviderId = "runtime-storage-health";
    public const string StorageDeviceId = "runtime-storage-health/physical/aggregate";
    public const string TemperatureSensorId = "runtime-storage-health/physical/aggregate/temperature/max";
    public const string WearPercentSensorId = "runtime-storage-health/physical/aggregate/wear/max";
    public const string PowerOnHoursSensorId = "runtime-storage-health/physical/aggregate/hours/max";

    private static readonly HardwareDevice Device = new(
        StorageDeviceId,
        ProviderId,
        "Physical Storage Health",
        HardwareDeviceKind.Storage,
        HardwareCapability.Inventory | HardwareCapability.Telemetry | HardwareCapability.Temperature,
        properties: new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["source"] = "MSFT_StorageReliabilityCounter read-only",
            ["aggregation"] = "Highest current temperature across physical drives",
        });

    private static readonly SensorDescriptor[] Sensors =
    [
        new(
            TemperatureSensorId,
            StorageDeviceId,
            "Storage Maximum Current Temperature",
            SensorKind.Temperature,
            SensorUnit.Celsius,
            -20,
            100),
        new(
            WearPercentSensorId,
            StorageDeviceId,
            "Storage Maximum Wear",
            SensorKind.Utilization,
            SensorUnit.Percent,
            0,
            100),
        new(
            PowerOnHoursSensorId,
            StorageDeviceId,
            "Storage Maximum Power-On Hours",
            SensorKind.Unknown,
            SensorUnit.None,
            0,
            1_000_000),
    ];

    private readonly IStorageHealthTelemetryProbe _probe;
    private readonly TimeProvider _timeProvider;
    private long _sequence = -1;

    public RuntimeStorageHealthTelemetryProvider(TimeProvider? timeProvider = null)
        : this(new WindowsStorageHealthTelemetryProbe(), timeProvider)
    {
    }

    internal RuntimeStorageHealthTelemetryProvider(
        IStorageHealthTelemetryProbe probe,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(probe);
        _probe = probe;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public string Id => ProviderId;

    public string DisplayName => "Windows storage health telemetry";

    public ValueTask<HardwareSnapshot> CaptureAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var capturedAt = _timeProvider.GetUtcNow();
        StorageHealthProbeResult result;
        try
        {
            result = _probe.Capture();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            result = new StorageHealthProbeResult(
                null,
                0,
                $"Storage health query failed ({exception.GetType().Name}).");
        }

        var validTemp = result.TemperatureCelsius is > 0 and <= 100 &&
                        double.IsFinite(result.TemperatureCelsius.Value);
        var tempReading = validTemp
            ? new SensorReading(
                TemperatureSensorId,
                result.TemperatureCelsius,
                SensorQuality.Good,
                capturedAt,
                result.Diagnostic)
            : new SensorReading(
                TemperatureSensorId,
                null,
                SensorQuality.Unavailable,
                capturedAt,
                result.Diagnostic ?? "Windows did not expose a physical-drive temperature.");

        var validWear = result.WearPercent is >= 0 and <= 100 &&
                        double.IsFinite(result.WearPercent.Value);
        var wearReading = validWear
            ? new SensorReading(
                WearPercentSensorId,
                result.WearPercent,
                SensorQuality.Good,
                capturedAt)
            : new SensorReading(
                WearPercentSensorId,
                null,
                SensorQuality.Unavailable,
                capturedAt,
                result.Diagnostic ?? "Windows did not expose a physical-drive wear counter.");

        var validHours = result.PowerOnHours is >= 0 and <= 1_000_000 &&
                         double.IsFinite(result.PowerOnHours.Value);
        var hoursReading = validHours
            ? new SensorReading(
                PowerOnHoursSensorId,
                result.PowerOnHours,
                SensorQuality.Good,
                capturedAt)
            : new SensorReading(
                PowerOnHoursSensorId,
                null,
                SensorQuality.Unavailable,
                capturedAt,
                result.Diagnostic ?? "Windows did not expose physical-drive power-on hours.");

        var anyValid = validTemp || validWear || validHours;
        return ValueTask.FromResult(new HardwareSnapshot(
            Interlocked.Increment(ref _sequence),
            capturedAt,
            [Device],
            Sensors,
            [tempReading, wearReading, hoursReading],
            [new ProviderStatus(
                ProviderId,
                DisplayName,
                anyValid ? ProviderHealth.Healthy : ProviderHealth.Unavailable,
                result.Diagnostic)]));
    }
}

internal interface IStorageHealthTelemetryProbe
{
    StorageHealthProbeResult Capture();
}

internal readonly record struct StorageHealthProbeResult(
    double? TemperatureCelsius,
    int DriveCount,
    string? Diagnostic = null,
    double? WearPercent = null,
    double? PowerOnHours = null);

internal sealed class WindowsStorageHealthTelemetryProbe : IStorageHealthTelemetryProbe
{
    public StorageHealthProbeResult Capture()
    {
        if (!OperatingSystem.IsWindows())
        {
            return new StorageHealthProbeResult(
                null,
                0,
                "Storage reliability telemetry is available only on Windows.");
        }

        // Prefer zero-WMI native DeviceIoControl (NVMe Health Log / SATA SMART) first.
        var nativeDisks = Native.TuringNativeInterop.TryReadDisksSmart(16);
        if (nativeDisks is { Length: > 0 })
        {
            var nTemps = new List<double>();
            var nHours = new List<double>();
            var nWears = new List<double>();
            foreach (var d in nativeDisks)
            {
                if (d.TempCelsius is > 0 and <= 100) nTemps.Add(d.TempCelsius);
                if (d.PowerOnHours is > 0 and <= 1_000_000) nHours.Add(d.PowerOnHours);
                if (d.HealthPct is >= 0 and <= 100) nWears.Add(100 - d.HealthPct);
            }

            if (nTemps.Count > 0 || nWears.Count > 0 || nHours.Count > 0)
            {
                var diag = nTemps.Count > 0
                    ? $"{nTemps.Count.ToString(CultureInfo.InvariantCulture)} of {nativeDisks.Length.ToString(CultureInfo.InvariantCulture)} drive(s) exposed temperature via native IOCTL; highest shown."
                    : $"{nativeDisks.Length.ToString(CultureInfo.InvariantCulture)} drive(s) read via native IOCTL.";
                return new StorageHealthProbeResult(
                    nTemps.Count > 0 ? nTemps.Max() : null,
                    nativeDisks.Length,
                    diag,
                    nWears.Count > 0 ? nWears.Max() : null,
                    nHours.Count > 0 ? nHours.Max() : null);
            }
        }

        var (status, rows) = Native.NativeWmiClient.Query(
            @"root\Microsoft\Windows\Storage",
            "SELECT Temperature, Wear, PowerOnHours FROM MSFT_StorageReliabilityCounter");
        if (status == Native.TiNativeConstants.ErrAccess)
        {
            return new StorageHealthProbeResult(
                null,
                nativeDisks?.Length ?? 0,
                "Windows storage reliability access was denied; enable and approve the read-only elevated Agent.");
        }

        if (status != Native.TiNativeConstants.Ok || rows.Count == 0)
        {
            var (tempStatus, tempRows) = Native.NativeWmiClient.Query(
                @"root\Microsoft\Windows\Storage",
                "SELECT Temperature FROM MSFT_StorageReliabilityCounter");
            if (tempStatus == Native.TiNativeConstants.ErrAccess)
            {
                return new StorageHealthProbeResult(
                    null,
                    nativeDisks?.Length ?? 0,
                    "Windows storage reliability access was denied; enable and approve the read-only elevated Agent.");
            }

            if (tempStatus != Native.TiNativeConstants.Ok)
            {
                return new StorageHealthProbeResult(
                    null,
                    nativeDisks?.Length ?? 0,
                    $"Windows storage reliability query failed (native status {tempStatus}).");
            }

            rows = tempRows;
        }

        var temperatures = new List<double>();
        var wears = new List<double>();
        var hoursList = new List<double>();
        foreach (var item in rows)
        {
            if (item.GetDouble("Temperature") is double temperature && temperature is > 0 and <= 100)
            {
                temperatures.Add(temperature);
            }

            if (item.GetDouble("Wear") is double wear && wear is >= 0 and <= 100)
            {
                wears.Add(wear);
            }

            if (item.GetDouble("PowerOnHours") is double hours && hours is >= 0 and <= 1_000_000)
            {
                hoursList.Add(hours);
            }
        }

        var driveCount = Math.Max(rows.Count, nativeDisks?.Length ?? 0);
        var diagnostic = temperatures.Count > 0
            ? $"{temperatures.Count.ToString(CultureInfo.InvariantCulture)} of {driveCount.ToString(CultureInfo.InvariantCulture)} drive(s) exposed current temperature; highest shown."
            : driveCount == 0
                ? "Windows returned no storage reliability counters."
                : "The physical drives did not expose a valid current temperature.";

        return new StorageHealthProbeResult(
            temperatures.Count > 0 ? temperatures.Max() : null,
            driveCount,
            diagnostic,
            wears.Count > 0 ? wears.Max() : null,
            hoursList.Count > 0 ? hoursList.Max() : null);
    }
}
