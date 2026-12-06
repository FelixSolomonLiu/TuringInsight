// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text;
using System.Text.Json;
using HardwareDashboard.Contracts;
using HardwareDashboard.Domain;

namespace HardwareDashboard.UI.Services;

public sealed record TelemetryExportResult(
    string CsvPath,
    string JsonPath,
    int SnapshotCount,
    int ReadingCount);

public sealed class TelemetryHistoryExporter
{
    private static readonly JsonSerializerOptions JsonOptions = new(HardwareJsonCodec.Options)
    {
        WriteIndented = true,
    };

    private readonly string _exportDirectory;
    private readonly TimeProvider _timeProvider;

    public TelemetryHistoryExporter(
        string? exportDirectory = null,
        TimeProvider? timeProvider = null)
    {
        _exportDirectory = exportDirectory ?? GetDefaultExportDirectory();
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<TelemetryExportResult> ExportAsync(
        IReadOnlyCollection<HardwareSnapshot> snapshots,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshots);
        if (snapshots.Count == 0)
        {
            throw new ArgumentException("At least one snapshot is required.", nameof(snapshots));
        }

        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(_exportDirectory);

        var stamp = _timeProvider.GetLocalNow().ToString(
            "yyyyMMdd-HHmmss-fff",
            CultureInfo.InvariantCulture);
        var baseName = $"{ProductBrand.EnglishName}-history-{stamp}";
        var csvPath = Path.Combine(_exportDirectory, baseName + ".csv");
        var jsonPath = Path.Combine(_exportDirectory, baseName + ".json");
        var snapshotArray = snapshots.ToArray();

        await WriteAtomicallyAsync(
            csvPath,
            BuildCsv(snapshotArray),
            cancellationToken).ConfigureAwait(false);
        await WriteAtomicallyAsync(
            jsonPath,
            JsonSerializer.Serialize(
                snapshotArray.Select(static snapshot => snapshot.ToDto()),
                JsonOptions),
            cancellationToken).ConfigureAwait(false);

        return new TelemetryExportResult(
            csvPath,
            jsonPath,
            snapshotArray.Length,
            snapshotArray.Sum(static snapshot => snapshot.Readings.Count));
    }

    public async Task<string> ExportGameSessionAsync(
        GameSessionSummary summary,
        IReadOnlyList<TelemetryAlertEvent> alerts,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(_exportDirectory);
        var stamp = _timeProvider.GetLocalNow().ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        var path = Path.Combine(_exportDirectory, $"{ProductBrand.EnglishName}-game-session-{stamp}.json");
        var document = new
        {
            SchemaVersion = 1,
            FrameStatistics = "Mean of periodically sampled FPS and minimum reported rolling 1% low",
            Summary = summary,
            Alerts = alerts,
            AlertLimitReached = alerts.Count >= 1000,
        };
        await WriteAtomicallyAsync(path, JsonSerializer.Serialize(document, JsonOptions), cancellationToken)
            .ConfigureAwait(false);
        return path;
    }

    public static string BuildCsv(IEnumerable<HardwareSnapshot> snapshots)
    {
        ArgumentNullException.ThrowIfNull(snapshots);
        var builder = new StringBuilder(
            "snapshot_sequence,captured_at,sensor_id,device_id,sensor_name,kind,unit,quality,value,sampled_at,diagnostic\r\n");

        foreach (var snapshot in snapshots)
        {
            var sensors = snapshot.Sensors.ToDictionary(static sensor => sensor.Id, StringComparer.Ordinal);
            foreach (var reading in snapshot.Readings)
            {
                sensors.TryGetValue(reading.SensorId, out var sensor);
                AppendCsvRow(
                    builder,
                    snapshot.Sequence.ToString(CultureInfo.InvariantCulture),
                    snapshot.CapturedAt.ToString("O", CultureInfo.InvariantCulture),
                    reading.SensorId,
                    sensor?.DeviceId,
                    sensor?.Name,
                    sensor?.Kind.ToString(),
                    sensor?.Unit.ToString(),
                    reading.Quality.ToString(),
                    reading.Value?.ToString("R", CultureInfo.InvariantCulture),
                    reading.SampledAt.ToString("O", CultureInfo.InvariantCulture),
                    reading.Diagnostic);
            }
        }

        return builder.ToString();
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

    private static string GetDefaultExportDirectory()
    {
        return ProductDataPaths.DocumentsExportDirectory();
    }

    private static void TryDeleteTemporaryFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Preserve the original export exception.
        }
    }
}
