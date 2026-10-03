// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Management;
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

    private static readonly SensorDescriptor Sensor = new(
        TemperatureSensorId,
        StorageDeviceId,
        "Storage Maximum Current Temperature",
        SensorKind.Temperature,
        SensorUnit.Celsius,
        -20,
        100);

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

        var valid = result.TemperatureCelsius is > 0 and <= 100 &&
                    double.IsFinite(result.TemperatureCelsius.Value);
        var reading = valid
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

        return ValueTask.FromResult(new HardwareSnapshot(
            Interlocked.Increment(ref _sequence),
            capturedAt,
            [Device],
            [Sensor],
            [reading],
            [new ProviderStatus(
                ProviderId,
                DisplayName,
                valid ? ProviderHealth.Healthy : ProviderHealth.Unavailable,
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
    string? Diagnostic = null);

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
            using var searcher = new ManagementObjectSearcher(
                @"root\Microsoft\Windows\Storage",
                "SELECT Temperature FROM MSFT_StorageReliabilityCounter");
            using var results = searcher.Get();
            var temperatures = new List<double>();
            var driveCount = 0;
            foreach (ManagementObject item in results)
            {
                using (item)
                {
                    driveCount++;
                    if (double.TryParse(
                            Convert.ToString(item["Temperature"], CultureInfo.InvariantCulture),
                            NumberStyles.Float,
                            CultureInfo.InvariantCulture,
                            out var temperature) &&
                        temperature is > 0 and <= 100 &&
                        double.IsFinite(temperature))
                    {
                        temperatures.Add(temperature);
                    }
                }
            }

            return temperatures.Count > 0
                ? new StorageHealthProbeResult(
                    temperatures.Max(),
                    driveCount,
                    $"{temperatures.Count.ToString(CultureInfo.InvariantCulture)} of {driveCount.ToString(CultureInfo.InvariantCulture)} drive(s) exposed current temperature; highest shown.")
                : new StorageHealthProbeResult(
                    null,
                    driveCount,
                    driveCount == 0
                        ? "Windows returned no storage reliability counters."
                        : "The physical drives did not expose a valid current temperature.");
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
}
