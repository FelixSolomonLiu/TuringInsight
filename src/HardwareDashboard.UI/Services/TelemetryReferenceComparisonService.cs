// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text;
using System.Text.Json;
using HardwareDashboard.Contracts;
using HardwareDashboard.Domain;

namespace HardwareDashboard.UI.Services;

public enum TelemetryComparisonVerdict
{
    Match = 0,
    Variance = 1,
    NoReference = 2,
    Ineligible = 3,
    UnitMismatch = 4,
    OutOfWindow = 5,
}

public sealed record TelemetryExternalReferenceRow(
    string LocalSensorId,
    string LocalSensorName,
    string ExternalSensorName,
    double? ExternalValue,
    string ExternalUnit,
    DateTimeOffset? ExternalSampledAtUtc);

public sealed record TelemetryComparisonOutcome(
    string LocalSensorId,
    string LocalSensorName,
    string LocalUnit,
    double? LocalValue,
    string ExternalSensorName,
    double? ExternalValue,
    string ExternalUnit,
    double? AbsoluteDifference,
    double? AllowedDifference,
    TelemetryComparisonVerdict Verdict,
    string Detail);

public sealed record TelemetryReferenceComparisonResult(
    string ReportPath,
    int ComparedCount,
    int MatchCount,
    int VarianceCount,
    int SkippedCount);

/// <summary>
/// Compares a local capture with values manually copied from a same-window external
/// monitor into the generated reference template. It does not scrape or automate an
/// external application and never substitutes an absent external value.
/// </summary>
public sealed class TelemetryReferenceComparisonService
{
    public const long MaximumReferenceFileBytes = 4L * 1024 * 1024;
    public const int MaximumReferenceRows = 10_000;
    public static readonly TimeSpan DefaultComparisonWindow = TimeSpan.FromSeconds(5);

    private static readonly JsonSerializerOptions JsonOptions = new(HardwareJsonCodec.Options)
    {
        WriteIndented = true,
    };

    private readonly string _outputDirectory;
    private readonly TimeProvider _timeProvider;

    public TelemetryReferenceComparisonService(
        string? outputDirectory = null,
        TimeProvider? timeProvider = null)
    {
        _outputDirectory = outputDirectory ?? ProductDataPaths.DocumentsExportDirectory();
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<TelemetryReferenceComparisonResult> CompareAsync(
        HardwareSnapshot snapshot,
        string referenceTemplatePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentException.ThrowIfNullOrWhiteSpace(referenceTemplatePath);
        cancellationToken.ThrowIfCancellationRequested();

        var references = await LoadReferenceRowsAsync(referenceTemplatePath, cancellationToken)
            .ConfigureAwait(false);
        var localRows = TelemetryComparisonExporter.BuildRows(snapshot);
        var outcomes = Compare(localRows, references, DefaultComparisonWindow);
        Directory.CreateDirectory(_outputDirectory);
        var stamp = _timeProvider.GetLocalNow().ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        var reportPath = Path.Combine(
            _outputDirectory,
            $"{ProductBrand.EnglishName}-comparison-result-{stamp}.json");
        var payload = new
        {
            schemaVersion = 1,
            generatedAtUtc = _timeProvider.GetUtcNow(),
            comparisonWindowSeconds = DefaultComparisonWindow.TotalSeconds,
            privacy = "No user name, host name, serial number, MAC address, IP address, source file path, or provider diagnostic is included.",
            sourceFileName = SafeFileName(referenceTemplatePath),
            snapshot = new { sequence = snapshot.Sequence, capturedAtUtc = snapshot.CapturedAt },
            outcomes,
        };

        await WriteAtomicallyAsync(
            reportPath,
            JsonSerializer.Serialize(payload, JsonOptions),
            cancellationToken).ConfigureAwait(false);
        return new TelemetryReferenceComparisonResult(
            reportPath,
            outcomes.Count(static item => item.Verdict is TelemetryComparisonVerdict.Match or TelemetryComparisonVerdict.Variance),
            outcomes.Count(static item => item.Verdict == TelemetryComparisonVerdict.Match),
            outcomes.Count(static item => item.Verdict == TelemetryComparisonVerdict.Variance),
            outcomes.Count(static item => item.Verdict is not (TelemetryComparisonVerdict.Match or TelemetryComparisonVerdict.Variance)));
    }

    public static IReadOnlyList<TelemetryComparisonOutcome> Compare(
        IReadOnlyList<TelemetryComparisonCaptureRow> localRows,
        IReadOnlyList<TelemetryExternalReferenceRow> externalRows,
        TimeSpan comparisonWindow)
    {
        ArgumentNullException.ThrowIfNull(localRows);
        ArgumentNullException.ThrowIfNull(externalRows);
        if (comparisonWindow <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(comparisonWindow));
        }

        var externalBySensor = externalRows
            .GroupBy(static row => row.LocalSensorId, StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => group.Last(), StringComparer.Ordinal);
        return localRows.Select(local => CompareOne(local, externalBySensor, comparisonWindow)).ToArray();
    }

    public static async Task<IReadOnlyList<TelemetryExternalReferenceRow>> LoadReferenceRowsAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            throw new FileNotFoundException("Reference template was not found.", path);
        }

        if (info.Length > MaximumReferenceFileBytes)
        {
            throw new InvalidDataException("Reference template exceeds the 4 MiB limit.");
        }

        var lines = await File.ReadAllLinesAsync(path, cancellationToken).ConfigureAwait(false);
        if (lines.Length == 0)
        {
            throw new InvalidDataException("Reference template is empty.");
        }

        var header = ParseCsvLine(lines[0]);
        string[] expected =
        [
            "local_sensor_id",
            "local_sensor_name",
            "external_sensor_name",
            "external_value",
            "external_unit",
            "external_sampled_at_utc",
        ];
        if (!header.SequenceEqual(expected, StringComparer.Ordinal))
        {
            throw new InvalidDataException("Reference template header is not supported.");
        }

        if (lines.Length - 1 > MaximumReferenceRows)
        {
            throw new InvalidDataException("Reference template exceeds the 10,000-row limit.");
        }

        var rows = new List<TelemetryExternalReferenceRow>();
        for (var lineIndex = 1; lineIndex < lines.Length; lineIndex++)
        {
            if (string.IsNullOrWhiteSpace(lines[lineIndex]))
            {
                continue;
            }

            var values = ParseCsvLine(lines[lineIndex]);
            if (values.Count != expected.Length)
            {
                throw new InvalidDataException($"Reference template row {lineIndex + 1} has an invalid column count.");
            }

            var externalValue = ParseOptionalDouble(values[3], lineIndex + 1);
            var externalTimestamp = ParseOptionalTimestamp(values[5], lineIndex + 1);
            rows.Add(new TelemetryExternalReferenceRow(
                values[0].Trim(),
                values[1].Trim(),
                values[2].Trim(),
                externalValue,
                values[4].Trim(),
                externalTimestamp));
        }

        return rows;
    }

    private static TelemetryComparisonOutcome CompareOne(
        TelemetryComparisonCaptureRow local,
        IReadOnlyDictionary<string, TelemetryExternalReferenceRow> externalRows,
        TimeSpan comparisonWindow)
    {
        if (local.DataSource.StartsWith("SIMULATED", StringComparison.Ordinal) ||
            local.Quality is not (nameof(SensorQuality.Good) or nameof(SensorQuality.Estimated)) ||
            local.Value is null)
        {
            return Outcome(local, null, TelemetryComparisonVerdict.Ineligible, "Local row is unavailable, stale, erroneous, or simulated.");
        }

        if (!externalRows.TryGetValue(local.SensorId, out var external) || external.ExternalValue is null)
        {
            return Outcome(local, external, TelemetryComparisonVerdict.NoReference, "No external value was supplied for this sensor.");
        }

        if (external.ExternalSampledAtUtc is not { } externalTime)
        {
            return Outcome(local, external, TelemetryComparisonVerdict.OutOfWindow, "External timestamp is required for same-window verification.");
        }

        var timeDifference = (externalTime - local.SampledAtUtc).Duration();
        if (timeDifference > comparisonWindow)
        {
            return Outcome(local, external, TelemetryComparisonVerdict.OutOfWindow, $"Samples are {timeDifference.TotalSeconds:0.###} seconds apart.");
        }

        if (!TryConvertExternalValue(external.ExternalValue.Value, external.ExternalUnit, local.Unit, out var normalizedExternal))
        {
            return Outcome(local, external, TelemetryComparisonVerdict.UnitMismatch, "External unit cannot be converted to the local unit.");
        }

        var difference = Math.Abs(local.Value.Value - normalizedExternal);
        var tolerance = AllowedDifference(local.SensorKind, local.Unit, local.Value.Value);
        var verdict = difference <= tolerance
            ? TelemetryComparisonVerdict.Match
            : TelemetryComparisonVerdict.Variance;
        return new TelemetryComparisonOutcome(
            local.SensorId,
            local.SensorName,
            local.Unit,
            local.Value,
            external.ExternalSensorName,
            normalizedExternal,
            local.Unit,
            difference,
            tolerance,
            verdict,
            verdict == TelemetryComparisonVerdict.Match
                ? "Same-window value is inside the metric tolerance."
                : "Same-window value exceeds the metric tolerance; verify sensor definition and mapping.");
    }

    private static TelemetryComparisonOutcome Outcome(
        TelemetryComparisonCaptureRow local,
        TelemetryExternalReferenceRow? external,
        TelemetryComparisonVerdict verdict,
        string detail) => new(
            local.SensorId,
            local.SensorName,
            local.Unit,
            local.Value,
            external?.ExternalSensorName ?? string.Empty,
            external?.ExternalValue,
            external?.ExternalUnit ?? string.Empty,
            null,
            null,
            verdict,
            detail);

    private static double AllowedDifference(string sensorKind, string unit, double localValue)
    {
        if (unit == nameof(SensorUnit.Percent))
        {
            return 5d;
        }

        if (unit == nameof(SensorUnit.Celsius))
        {
            return 3d;
        }

        if (unit == nameof(SensorUnit.RevolutionsPerMinute))
        {
            return Math.Max(100d, Math.Abs(localValue) * 0.10d);
        }

        if (unit == nameof(SensorUnit.BytePerSecond))
        {
            return Math.Max(1_000_000d, Math.Abs(localValue) * 0.20d);
        }

        if (sensorKind == nameof(SensorKind.Power))
        {
            return Math.Max(5d, Math.Abs(localValue) * 0.15d);
        }

        return Math.Max(0.5d, Math.Abs(localValue) * 0.10d);
    }

    private static bool TryConvertExternalValue(
        double value,
        string externalUnit,
        string localUnit,
        out double converted)
    {
        converted = value;
        var unit = externalUnit.Trim().Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        return localUnit switch
        {
            nameof(SensorUnit.Celsius) => unit is "°C" or "C" or "CELSIUS",
            nameof(SensorUnit.Percent) => unit is "%" or "PERCENT",
            nameof(SensorUnit.Watt) => unit is "W" or "WATT",
            nameof(SensorUnit.Volt) => unit is "V" or "VOLT",
            nameof(SensorUnit.Ampere) => unit is "A" or "AMPERE",
            nameof(SensorUnit.RevolutionsPerMinute) => unit is "RPM",
            nameof(SensorUnit.Megahertz) => ConvertScaled(value, unit, "MHZ", "GHZ", 1_000d, out converted),
            nameof(SensorUnit.MegaTransfersPerSecond) => ConvertScaled(value, unit, "MT/S", "GT/S", 1_000d, out converted),
            nameof(SensorUnit.Hertz) => ConvertFrequencyToHertz(value, unit, out converted),
            nameof(SensorUnit.Byte) => ConvertBytes(value, unit, perSecond: false, out converted),
            nameof(SensorUnit.BytePerSecond) => ConvertBytes(value, unit, perSecond: true, out converted),
            nameof(SensorUnit.None) => string.IsNullOrEmpty(unit) || unit == "NONE",
            _ => false,
        };
    }

    private static bool ConvertScaled(
        double value,
        string unit,
        string directUnit,
        string scaledUnit,
        double scale,
        out double converted)
    {
        converted = unit == scaledUnit ? value * scale : value;
        return unit is not null && (unit == directUnit || unit == scaledUnit);
    }

    private static bool ConvertFrequencyToHertz(double value, string unit, out double converted)
    {
        var scale = unit switch
        {
            "HZ" => 1d,
            "KHZ" => 1_000d,
            "MHZ" => 1_000_000d,
            "GHZ" => 1_000_000_000d,
            _ => 0d,
        };
        converted = value * scale;
        return scale > 0d;
    }

    private static bool ConvertBytes(double value, string unit, bool perSecond, out double converted)
    {
        var suffix = perSecond ? "/S" : string.Empty;
        var scale = unit switch
        {
            var text when text == "B" + suffix => 1d,
            var text when text == "KB" + suffix => 1_000d,
            var text when text == "MB" + suffix => 1_000_000d,
            var text when text == "GB" + suffix => 1_000_000_000d,
            var text when text == "KIB" + suffix => 1_024d,
            var text when text == "MIB" + suffix => 1_048_576d,
            var text when text == "GIB" + suffix => 1_073_741_824d,
            _ => 0d,
        };
        converted = value * scale;
        return scale > 0d;
    }

    private static double? ParseOptionalDouble(string value, int rowNumber)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ||
            !double.IsFinite(parsed))
        {
            throw new InvalidDataException($"Reference template row {rowNumber} has an invalid external value.");
        }

        return parsed;
    }

    private static DateTimeOffset? ParseOptionalTimestamp(string value, int rowNumber)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (!DateTimeOffset.TryParse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var parsed))
        {
            throw new InvalidDataException($"Reference template row {rowNumber} has an invalid timestamp.");
        }

        return parsed;
    }

    private static IReadOnlyList<string> ParseCsvLine(string line)
    {
        var fields = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        for (var index = 0; index < line.Length; index++)
        {
            var character = line[index];
            if (character == '"')
            {
                if (quoted && index + 1 < line.Length && line[index + 1] == '"')
                {
                    current.Append('"');
                    index++;
                }
                else
                {
                    quoted = !quoted;
                }
            }
            else if (character == ',' && !quoted)
            {
                fields.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(character);
            }
        }

        if (quoted)
        {
            throw new InvalidDataException("Reference template contains an unterminated quoted field.");
        }

        fields.Add(current.ToString());
        return fields;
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
            try
            {
                File.Delete(temporaryPath);
            }
            catch (Exception cleanupException) when (cleanupException is IOException or UnauthorizedAccessException)
            {
                // Preserve the original failure.
            }

            throw;
        }
    }

    private static string SafeFileName(string path)
    {
        try
        {
            return Path.GetFileName(path);
        }
        catch (ArgumentException)
        {
            return "reference-template.csv";
        }
    }
}
