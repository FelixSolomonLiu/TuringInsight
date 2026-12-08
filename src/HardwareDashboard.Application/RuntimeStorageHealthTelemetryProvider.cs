// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Management;
using System.Runtime.Versioning;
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

        try
        {
            var associated = QueryReliabilityViaPhysicalDisks();
            if (associated.DriveCount > 0)
            {
                return associated;
            }

            return QueryReliabilityCounters("SELECT Temperature, Wear, PowerOnHours FROM MSFT_StorageReliabilityCounter");
        }
        catch (ManagementException exception) when (exception.ErrorCode != ManagementStatus.AccessDenied)
        {
            try
            {
                return QueryReliabilityCounters("SELECT Temperature FROM MSFT_StorageReliabilityCounter");
            }
            catch (ManagementException fallbackException)
            {
                var detail = fallbackException.ErrorCode == ManagementStatus.AccessDenied
                    ? "Windows storage reliability access was denied; enable and approve the read-only elevated Agent."
                    : $"Windows storage reliability query failed ({fallbackException.ErrorCode}).";
                return new StorageHealthProbeResult(null, 0, detail);
            }
        }
        catch (UnauthorizedAccessException)
        {
            return new StorageHealthProbeResult(
                null,
                0,
                "Windows storage reliability access was denied; enable and approve the read-only elevated Agent.");
        }
        catch (ManagementException exception)
        {
            var detail = exception.ErrorCode == ManagementStatus.AccessDenied
                ? "Windows storage reliability access was denied; enable and approve the read-only elevated Agent."
                : $"Windows storage reliability query failed ({exception.ErrorCode}).";
            return new StorageHealthProbeResult(null, 0, detail);
        }
    }

    [SupportedOSPlatform("windows")]
    private static StorageHealthProbeResult QueryReliabilityViaPhysicalDisks()
    {
        using var searcher = new ManagementObjectSearcher(
            @"root\Microsoft\Windows\Storage",
            "SELECT * FROM MSFT_PhysicalDisk");
        using var disks = searcher.Get();
        var temperatures = new List<double>();
        var wears = new List<double>();
        var hoursList = new List<double>();
        var driveCount = 0;

        foreach (ManagementObject disk in disks)
        {
            using (disk)
            {
                driveCount++;
                try
                {
                    using var related = disk.GetRelated("MSFT_StorageReliabilityCounter");
                    if (related is null)
                    {
                        continue;
                    }

                    foreach (ManagementBaseObject counterObj in related)
                    {
                        using (counterObj)
                        {
                            if (counterObj is not ManagementObject item)
                            {
                                continue;
                            }

                            if (TryReadDouble(item, "Temperature", out var temperature) &&
                                temperature is > 0 and <= 100)
                            {
                                temperatures.Add(temperature);
                            }

                            if (TryReadDouble(item, "Wear", out var wear) &&
                                wear is >= 0 and <= 100)
                            {
                                wears.Add(wear);
                            }

                            if (TryReadDouble(item, "PowerOnHours", out var hours) &&
                                hours is >= 0 and <= 1_000_000)
                            {
                                hoursList.Add(hours);
                            }
                        }
                    }
                }
                catch (ManagementException)
                {
                    // Individual disk without reliability association must not abort remaining disks.
                }
            }
        }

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

    [SupportedOSPlatform("windows")]
    private static StorageHealthProbeResult QueryReliabilityCounters(string query)
    {
        using var searcher = new ManagementObjectSearcher(
            @"root\Microsoft\Windows\Storage",
            query);
        using var results = searcher.Get();
        var temperatures = new List<double>();
        var wears = new List<double>();
        var hoursList = new List<double>();
        var driveCount = 0;
        foreach (ManagementObject item in results)
        {
            using (item)
            {
                driveCount++;
                if (TryReadDouble(item, "Temperature", out var temperature) &&
                    temperature is > 0 and <= 100)
                {
                    temperatures.Add(temperature);
                }

                if (TryReadDouble(item, "Wear", out var wear) &&
                    wear is >= 0 and <= 100)
                {
                    wears.Add(wear);
                }

                if (TryReadDouble(item, "PowerOnHours", out var hours) &&
                    hours is >= 0 and <= 1_000_000)
                {
                    hoursList.Add(hours);
                }
            }
        }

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

    [SupportedOSPlatform("windows")]
    private static bool TryReadDouble(ManagementObject item, string propertyName, out double value)
    {
        value = 0;
        try
        {
            var raw = item[propertyName];
            return raw is not null &&
                   double.TryParse(
                       Convert.ToString(raw, CultureInfo.InvariantCulture),
                       NumberStyles.Float,
                       CultureInfo.InvariantCulture,
                       out value) &&
                   double.IsFinite(value);
        }
        catch (ManagementException)
        {
            return false;
        }
    }
}
