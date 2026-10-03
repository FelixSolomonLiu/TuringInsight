// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using HardwareDashboard.Contracts;
using HardwareDashboard.Domain;

namespace HardwareDashboard.UI.Services;

/// <summary>
/// Creates a local, user-initiated support bundle. It intentionally excludes user name,
/// host name, serial numbers, MAC addresses, IP addresses and any hardware write command.
/// </summary>
public sealed record DiagnosticReportInput(
    IReadOnlyCollection<HardwareSnapshot> Snapshots,
    string TelemetryMode,
    string CurrentAlertState,
    string AgentState,
    bool AgentEnabled,
    string? AgentLogPath,
    string SettingsPersistenceState,
    string HistoryPersistenceState,
    TimeSpan SamplingInterval,
    TimeSpan HistoryWindow);

public sealed record DiagnosticReportResult(
    string JsonPath,
    string TextPath,
    int SnapshotCount,
    int SensorCount);

public sealed class DiagnosticReportExporter
{
    private static readonly JsonSerializerOptions JsonOptions = new(HardwareJsonCodec.Options)
    {
        WriteIndented = true,
    };

    private readonly string _exportDirectory;
    private readonly TimeProvider _timeProvider;

    public DiagnosticReportExporter(string? exportDirectory = null, TimeProvider? timeProvider = null)
    {
        _exportDirectory = exportDirectory ?? ProductDataPaths.DocumentsExportDirectory();
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<DiagnosticReportResult> ExportAsync(
        DiagnosticReportInput input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.Snapshots);

        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(_exportDirectory);

        var capturedAt = _timeProvider.GetUtcNow();
        var stamp = _timeProvider.GetLocalNow().ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        var baseName = $"{ProductBrand.EnglishName}-diagnostic-{stamp}";
        var jsonPath = Path.Combine(_exportDirectory, baseName + ".json");
        var textPath = Path.Combine(_exportDirectory, baseName + ".txt");
        var snapshots = input.Snapshots.OrderBy(static snapshot => snapshot.CapturedAt).ToArray();
        var latest = snapshots.LastOrDefault();
        var sensorCount = latest?.Sensors.Count ?? 0;
        var agentLogFileName = SafeFileName(input.AgentLogPath);

        var payload = new
        {
            schemaVersion = 1,
            generatedAt = capturedAt,
            privacy = "No user name, host name, serial number, MAC address or IP address is included.",
            product = new
            {
                chineseName = ProductBrand.ChineseName,
                englishName = ProductBrand.EnglishName,
                userAgent = ProductBrand.UserAgent,
            },
            runtime = new
            {
                osDescription = RuntimeInformation.OSDescription,
                osArchitecture = RuntimeInformation.OSArchitecture.ToString(),
                processArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
                framework = RuntimeInformation.FrameworkDescription,
            },
            session = new
            {
                input.TelemetryMode,
                input.CurrentAlertState,
                input.AgentState,
                input.AgentEnabled,
                agentLogAvailable = agentLogFileName is not null,
                agentLogFileName,
                input.SettingsPersistenceState,
                input.HistoryPersistenceState,
                samplingIntervalSeconds = input.SamplingInterval.TotalSeconds,
                historyWindowMinutes = input.HistoryWindow.TotalMinutes,
            },
            snapshotSummary = new
            {
                count = snapshots.Length,
                latestSequence = latest?.Sequence,
                latestCapturedAt = latest?.CapturedAt,
                latestSensorCount = sensorCount,
                latestProviderStatuses = latest?.Providers,
            },
            snapshots = snapshots.Select(static snapshot => snapshot.ToDto()).ToArray(),
        };

        await WriteAtomicallyAsync(
            jsonPath,
            JsonSerializer.Serialize(payload, JsonOptions),
            cancellationToken).ConfigureAwait(false);
        await WriteAtomicallyAsync(
            textPath,
            BuildTextReport(capturedAt, input, snapshots, latest),
            cancellationToken).ConfigureAwait(false);

        return new DiagnosticReportResult(jsonPath, textPath, snapshots.Length, sensorCount);
    }

    private static string BuildTextReport(
        DateTimeOffset generatedAt,
        DiagnosticReportInput input,
        IReadOnlyCollection<HardwareSnapshot> snapshots,
        HardwareSnapshot? latest)
    {
        var builder = new StringBuilder();
        builder.AppendLine($"{ProductBrand.ChineseName} · {ProductBrand.EnglishName} diagnostic report");
        builder.AppendLine($"Generated (UTC): {generatedAt:O}");
        builder.AppendLine($"Runtime: {RuntimeInformation.OSDescription} · {RuntimeInformation.FrameworkDescription}");
        builder.AppendLine("Privacy: no user name, host name, serial number, MAC address or IP address is included.");
        builder.AppendLine();
        builder.AppendLine($"Telemetry mode: {input.TelemetryMode}");
        builder.AppendLine($"Alert state: {input.CurrentAlertState}");
        builder.AppendLine($"Sampling interval: {input.SamplingInterval.TotalSeconds:0.##} s");
        builder.AppendLine($"History window: {input.HistoryWindow.TotalMinutes:0} min");
        builder.AppendLine($"Agent: {input.AgentState} · enabled={input.AgentEnabled}");
        var agentLogFileName = SafeFileName(input.AgentLogPath);
        if (agentLogFileName is not null)
        {
            builder.AppendLine($"Agent log: local app data / {agentLogFileName}");
        }

        builder.AppendLine($"Settings persistence: {input.SettingsPersistenceState}");
        builder.AppendLine($"History persistence: {input.HistoryPersistenceState}");
        builder.AppendLine();
        builder.AppendLine($"Snapshots: {snapshots.Count}");
        if (latest is null)
        {
            builder.AppendLine("Latest snapshot: unavailable");
            return builder.ToString();
        }

        builder.AppendLine($"Latest snapshot: sequence {latest.Sequence} · {latest.CapturedAt:O}");
        builder.AppendLine($"Sensors: {latest.Sensors.Count} · readings: {latest.Readings.Count}");
        builder.AppendLine("Providers:");
        foreach (var provider in latest.Providers.OrderBy(static provider => provider.ProviderId, StringComparer.Ordinal))
        {
            builder.AppendLine($"- {provider.ProviderId}: {provider.Health} {provider.Diagnostic}".TrimEnd());
        }

        builder.AppendLine("Unavailable or degraded readings:");
        var problems = latest.Readings
            .Where(static reading => reading.Quality is not SensorQuality.Good)
            .OrderBy(static reading => reading.SensorId, StringComparer.Ordinal)
            .ToArray();
        if (problems.Length == 0)
        {
            builder.AppendLine("- none");
        }
        else
        {
            foreach (var reading in problems)
            {
                builder.AppendLine($"- {reading.SensorId}: {reading.Quality} {reading.Diagnostic}".TrimEnd());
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

    private static string? SafeFileName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            var fileName = Path.GetFileName(path);
            return fileName.Length == 0 || fileName.Any(char.IsControl) ? null : fileName;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
