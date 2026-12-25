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
    TimeSpan HistoryWindow,
    string? HardwareAccessStatus = null,
    string? CpuTemperatureDiagnostic = null);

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
        var uptime = SystemUptimeProbe.Capture();
        var buildVersion = BuildIdentity.Current;
        var exportedSnapshots = snapshots.Select(ToSupportSnapshot).ToArray();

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
                buildVersion,
            },
            runtime = new
            {
                osDescription = RuntimeInformation.OSDescription,
                osArchitecture = RuntimeInformation.OSArchitecture.ToString(),
                processArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
                framework = RuntimeInformation.FrameworkDescription,
                uptime.KernelUptimeMinutes,
                uptime.SignInUptimeMinutes,
                uptime.FastStartupEnabled,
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
                input.HardwareAccessStatus,
                input.CpuTemperatureDiagnostic,
            },
            snapshotSummary = new
            {
                count = snapshots.Length,
                latestSequence = latest?.Sequence,
                latestCapturedAt = latest?.CapturedAt,
                latestSensorCount = sensorCount,
                latestProviderStatuses = exportedSnapshots.LastOrDefault()?.Providers,
            },
            snapshots = exportedSnapshots,
        };

        await WriteAtomicallyAsync(
            jsonPath,
            JsonSerializer.Serialize(payload, JsonOptions),
            cancellationToken).ConfigureAwait(false);
        await WriteAtomicallyAsync(
            textPath,
            BuildTextReport(capturedAt, input, snapshots, latest, uptime, buildVersion),
            cancellationToken).ConfigureAwait(false);

        return new DiagnosticReportResult(jsonPath, textPath, snapshots.Length, sensorCount);
    }

    private static HardwareSnapshotDto ToSupportSnapshot(HardwareSnapshot snapshot)
    {
        var serialized = snapshot.ToDto();
        // Adapter-supplied metadata and diagnostic text can contain user paths or
        // device identifiers. Keep the typed readings and health states.
        return serialized with
        {
            Devices = serialized.Devices.Select(static device => device with { Properties = [] }).ToArray(),
            Readings = serialized.Readings.Select(static reading => reading with { Diagnostic = null }).ToArray(),
            Providers = serialized.Providers.Select(static provider => provider with { Diagnostic = null }).ToArray(),
        };
    }

    private static string BuildTextReport(
        DateTimeOffset generatedAt,
        DiagnosticReportInput input,
        IReadOnlyCollection<HardwareSnapshot> snapshots,
        HardwareSnapshot? latest,
        SystemUptimeSnapshot uptime,
        string buildVersion)
    {
        var builder = new StringBuilder();
        builder.AppendLine($"{ProductBrand.ChineseName} · {ProductBrand.EnglishName} diagnostic report");
        builder.AppendLine($"Generated (UTC): {generatedAt:O}");
        builder.AppendLine($"Runtime: {RuntimeInformation.OSDescription} · {RuntimeInformation.FrameworkDescription}");
        builder.AppendLine($"Build: {buildVersion}");
        builder.AppendLine($"Windows kernel uptime: {uptime.KernelUptimeMinutes} minutes (since last full restart; Fast Startup may preserve it across shutdown)");
        builder.AppendLine($"Current sign-in: {(uptime.SignInUptimeMinutes is { } minutes ? minutes.ToString(CultureInfo.InvariantCulture) + " minutes" : "unavailable")}");
        builder.AppendLine($"Fast Startup enabled: {(uptime.FastStartupEnabled is { } enabled ? enabled.ToString() : "unknown")}");
        builder.AppendLine("Privacy: no user name, host name, serial number, MAC address or IP address is included.");
        builder.AppendLine();
        builder.AppendLine($"Telemetry mode: {input.TelemetryMode}");
        builder.AppendLine($"Alert state: {input.CurrentAlertState}");
        builder.AppendLine($"Sampling interval: {input.SamplingInterval.TotalSeconds:0.##} s");
        builder.AppendLine($"History window: {input.HistoryWindow.TotalMinutes:0} min");
        builder.AppendLine($"Agent: {input.AgentState} · enabled={input.AgentEnabled}");
        builder.AppendLine($"Hardware access: {input.HardwareAccessStatus ?? "not supplied"}");
        builder.AppendLine($"CPU temperature diagnosis: {input.CpuTemperatureDiagnostic ?? "not supplied"}");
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
            builder.AppendLine($"- {provider.ProviderId}: {provider.Health}");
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
                builder.AppendLine($"- {reading.SensorId}: {reading.Quality}");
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
            var normalized = path.Replace('\\', '/');
            var fileName = Path.GetFileName(normalized);
            return fileName.Length == 0 || fileName.Any(char.IsControl) ? null : fileName;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
