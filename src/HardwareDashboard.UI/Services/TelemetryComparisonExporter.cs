// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text;
using System.Text.Json;
using HardwareDashboard.Contracts;
using HardwareDashboard.Domain;

namespace HardwareDashboard.UI.Services;

/// <summary>
/// Exports one local telemetry snapshot in a stable, privacy-bounded shape for a
/// same-window comparison with Task Manager or HWiNFO. The export deliberately
/// contains no values from those external applications: a user must capture them
/// independently in the same time window.
/// </summary>
public sealed record TelemetryComparisonCaptureResult(
    string CsvPath,
    string JsonPath,
    string ReferenceTemplatePath,
    int ReadingCount,
    int AvailableReadingCount);

public sealed record TelemetryComparisonCaptureRow(
    long SnapshotSequence,
    DateTimeOffset CapturedAtUtc,
    string SensorId,
    string SensorName,
    string DeviceId,
    string DeviceName,
    string DeviceKind,
    string SensorKind,
    string Unit,
    string Quality,
    double? Value,
    DateTimeOffset SampledAtUtc,
    string ProviderId,
    string ProviderHealth,
    string DataSource,
    string ExternalReference,
    string ComparisonNote);

public sealed class TelemetryComparisonExporter
{
    private static readonly JsonSerializerOptions JsonOptions = new(HardwareJsonCodec.Options)
    {
        WriteIndented = true,
    };

    private readonly string _exportDirectory;
    private readonly TimeProvider _timeProvider;

    public TelemetryComparisonExporter(
        string? exportDirectory = null,
        TimeProvider? timeProvider = null)
    {
        _exportDirectory = exportDirectory ?? ProductDataPaths.DocumentsExportDirectory();
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<TelemetryComparisonCaptureResult> ExportAsync(
        HardwareSnapshot snapshot,
        TimeSpan samplingInterval,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (samplingInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(samplingInterval));
        }

        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(_exportDirectory);

        var capturedAt = _timeProvider.GetUtcNow();
        var stamp = _timeProvider.GetLocalNow().ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        var baseName = $"{ProductBrand.EnglishName}-comparison-capture-{stamp}";
        var csvPath = Path.Combine(_exportDirectory, baseName + ".csv");
        var jsonPath = Path.Combine(_exportDirectory, baseName + ".json");
        var referenceTemplatePath = Path.Combine(_exportDirectory, baseName + "-reference-template.csv");
        var rows = BuildRows(snapshot);

        var payload = new
        {
            schemaVersion = 1,
            generatedAtUtc = capturedAt,
            privacy = "No user name, host name, serial number, MAC address, IP address, or provider diagnostic is included.",
            purpose = "Local telemetry only. Capture Task Manager or HWiNFO separately in the same 10-second window; this file does not contain external-app values.",
            comparisonWindowSeconds = 10,
            samplingIntervalSeconds = samplingInterval.TotalSeconds,
            snapshot = new
            {
                sequence = snapshot.Sequence,
                capturedAtUtc = snapshot.CapturedAt,
            },
            rows,
        };

        await WriteAtomicallyAsync(csvPath, BuildCsv(rows), cancellationToken).ConfigureAwait(false);
        await WriteAtomicallyAsync(
            referenceTemplatePath,
            BuildReferenceTemplateCsv(rows),
            cancellationToken).ConfigureAwait(false);
        await WriteAtomicallyAsync(
            jsonPath,
            JsonSerializer.Serialize(payload, JsonOptions),
            cancellationToken).ConfigureAwait(false);

        return new TelemetryComparisonCaptureResult(
            csvPath,
            jsonPath,
            referenceTemplatePath,
            rows.Count,
            rows.Count(static row => row.Value is not null));
    }

    public static IReadOnlyList<TelemetryComparisonCaptureRow> BuildRows(HardwareSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var devices = snapshot.Devices.ToDictionary(static device => device.Id, StringComparer.Ordinal);
        var providers = snapshot.Providers.ToDictionary(static provider => provider.ProviderId, StringComparer.Ordinal);

        return snapshot.Sensors
            .OrderBy(static sensor => sensor.Id, StringComparer.Ordinal)
            .Select(sensor =>
            {
                var reading = snapshot.Readings.Single(item =>
                    string.Equals(item.SensorId, sensor.Id, StringComparison.Ordinal));
                var device = devices[sensor.DeviceId];
                providers.TryGetValue(device.ProviderId, out var provider);
                var dataSource = DescribeDataSource(device.ProviderId, provider?.DisplayName);
                return new TelemetryComparisonCaptureRow(
                    snapshot.Sequence,
                    snapshot.CapturedAt,
                    sensor.Id,
                    sensor.Name,
                    device.Id,
                    device.Name,
                    device.Kind.ToString(),
                    sensor.Kind.ToString(),
                    sensor.Unit.ToString(),
                    reading.Quality.ToString(),
                    reading.Value,
                    reading.SampledAt,
                    device.ProviderId,
                    provider?.Health.ToString() ?? "Unknown",
                    dataSource,
                    DescribeExternalReference(device.Kind, sensor),
                    DescribeComparisonNote(reading, device.ProviderId));
            })
            .ToArray();
    }

    public static string BuildCsv(IEnumerable<TelemetryComparisonCaptureRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var builder = new StringBuilder(
            "snapshot_sequence,captured_at_utc,sensor_id,sensor_name,device_id,device_name,device_kind,sensor_kind,unit,quality,value,sampled_at_utc,provider_id,provider_health,data_source,external_reference,comparison_note\r\n");

        foreach (var row in rows)
        {
            AppendCsvRow(
                builder,
                row.SnapshotSequence.ToString(CultureInfo.InvariantCulture),
                row.CapturedAtUtc.ToString("O", CultureInfo.InvariantCulture),
                row.SensorId,
                row.SensorName,
                row.DeviceId,
                row.DeviceName,
                row.DeviceKind,
                row.SensorKind,
                row.Unit,
                row.Quality,
                row.Value?.ToString("R", CultureInfo.InvariantCulture),
                row.SampledAtUtc.ToString("O", CultureInfo.InvariantCulture),
                row.ProviderId,
                row.ProviderHealth,
                row.DataSource,
                row.ExternalReference,
                row.ComparisonNote);
        }

        return builder.ToString();
    }

    public static string BuildReferenceTemplateCsv(IEnumerable<TelemetryComparisonCaptureRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var builder = new StringBuilder(
            "local_sensor_id,local_sensor_name,external_sensor_name,external_value,external_unit,external_sampled_at_utc\r\n");
        foreach (var row in rows.Where(static row =>
                     row.Value is not null &&
                     !row.DataSource.StartsWith("SIMULATED", StringComparison.Ordinal)))
        {
            AppendCsvRow(
                builder,
                row.SensorId,
                row.SensorName,
                string.Empty,
                string.Empty,
                ExternalUnitSymbol(row.Unit),
                string.Empty);
        }

        return builder.ToString();
    }

    private static string ExternalUnitSymbol(string unit) => unit switch
    {
        nameof(SensorUnit.Celsius) => "°C",
        nameof(SensorUnit.Percent) => "%",
        nameof(SensorUnit.Hertz) => "Hz",
        nameof(SensorUnit.Megahertz) => "MHz",
        nameof(SensorUnit.Watt) => "W",
        nameof(SensorUnit.Volt) => "V",
        nameof(SensorUnit.Ampere) => "A",
        nameof(SensorUnit.RevolutionsPerMinute) => "RPM",
        nameof(SensorUnit.Byte) => "B",
        nameof(SensorUnit.BytePerSecond) => "B/s",
        nameof(SensorUnit.MegaTransfersPerSecond) => "MT/s",
        _ => string.Empty,
    };

    private static string DescribeDataSource(string providerId, string? providerDisplayName) => providerId switch
    {
        "runtime-system" => "Windows runtime system counters",
        "runtime-storage" => "Windows runtime storage counters",
        "runtime-gpu" => "Windows WDDM / NVIDIA NVML read-only counters",
        "lhm-runtime" or "lhm-loopback" => "LibreHardwareMonitor read-only sensor",
        "simulated" => "SIMULATED: not eligible for a real-hardware comparison",
        _ when !string.IsNullOrWhiteSpace(providerDisplayName) => providerDisplayName,
        _ => "Provider source not classified",
    };

    private static string DescribeExternalReference(HardwareDeviceKind deviceKind, SensorDescriptor sensor)
    {
        if (sensor.Kind is SensorKind.Temperature or SensorKind.Power or SensorKind.FanSpeed)
        {
            return $"HWiNFO: match sensor name and {sensor.Unit}";
        }

        return deviceKind switch
        {
            HardwareDeviceKind.Cpu => "Task Manager: Performance > CPU; HWiNFO: CPU Total",
            HardwareDeviceKind.Gpu => "Task Manager: Performance > GPU; HWiNFO: matching GPU sensor",
            HardwareDeviceKind.Memory => "Task Manager: Performance > Memory",
            HardwareDeviceKind.Storage => "Task Manager: Performance > Disk; HWiNFO: matching drive sensor",
            HardwareDeviceKind.Network => "Task Manager: Performance > Ethernet/Wi-Fi",
            _ => $"HWiNFO: match sensor name and {sensor.Unit}",
        };
    }

    private static string DescribeComparisonNote(SensorReading reading, string providerId)
    {
        if (string.Equals(providerId, "simulated", StringComparison.Ordinal))
        {
            return "SIMULATED: exclude this row from any real-hardware comparison.";
        }

        return reading.Quality switch
        {
            SensorQuality.Good => "Compare only inside the same 10-second window; equivalent labels can still use different definitions.",
            SensorQuality.Estimated => "Estimated aggregation: compare trend and definition, then record any variance; do not treat it as a direct sensor value.",
            SensorQuality.Stale => "Stale local value: recapture before drawing a conclusion.",
            SensorQuality.Unavailable => "No local value was exposed. Do not substitute or infer a value.",
            SensorQuality.Error => "Local provider error. Resolve the provider state before comparison.",
            _ => "Unknown local quality. Do not treat this row as verified.",
        };
    }

    private static async Task WriteAtomicallyAsync(
        string path,
        string contents,
        CancellationToken cancellationToken)
    {
        var temporaryPath = path + ".tmp";
        try
        {
            await File.WriteAllTextAsync(
                temporaryPath,
                contents,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                cancellationToken).ConfigureAwait(false);
            File.Move(temporaryPath, path, overwrite: true);
        }
        catch
        {
            TryDeleteTemporaryFile(temporaryPath);
            throw;
        }
    }

    private static void AppendCsvRow(StringBuilder builder, params string?[] values)
    {
        for (var index = 0; index < values.Length; index++)
        {
            if (index > 0)
            {
                builder.Append(',');
            }

            AppendEscapedCsvValue(builder, values[index]);
        }

        builder.Append("\r\n");
    }

    private static void AppendEscapedCsvValue(StringBuilder builder, string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return;
        }

        if (value.IndexOfAny([',', '"', '\r', '\n']) < 0)
        {
            builder.Append(value);
            return;
        }

        builder.Append('"');
        builder.Append(value.Replace("\"", "\"\"", StringComparison.Ordinal));
        builder.Append('"');
    }

    private static void TryDeleteTemporaryFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Preserve the original export failure.
        }
    }
}
