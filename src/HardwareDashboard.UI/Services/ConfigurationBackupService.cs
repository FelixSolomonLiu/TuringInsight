// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;

namespace HardwareDashboard.UI.Services;

/// <summary>
/// A deliberately small, local-only recovery bundle for the three user-editable
/// configuration files. Telemetry history is intentionally not included: it has
/// its own SQLite-consistent backup path and can be much larger.
/// </summary>
public sealed record ConfigurationBackup(
    int SchemaVersion,
    DateTimeOffset CreatedAtUtc,
    DashboardUserPreferences Preferences,
    SensorCatalogPreferences SensorCatalog,
    SensorAlertRuleSet AlertRules)
{
    public const int CurrentSchemaVersion = 2;

    public ConfigurationBackup PrepareForAnotherMachine(
        ConfigurationBackup local,
        IReadOnlySet<string> knownSensorIds)
    {
        var localDock = local.Preferences.QuickOverview ?? QuickOverviewPreferences.Default;
        var importedDock = Preferences.QuickOverview ?? QuickOverviewPreferences.Default;
        var preferences = Preferences with
        {
            StartWithWindowsEnabled = local.Preferences.StartWithWindowsEnabled,
            AgentIpcEnabled = local.Preferences.AgentIpcEnabled,
            QuickOverview = importedDock with { EdgeOffset = localDock.EdgeOffset, Pinned = localDock.Pinned },
        };

        if (knownSensorIds.Count == 0)
        {
            return this with { Preferences = preferences, SensorCatalog = local.SensorCatalog, AlertRules = local.AlertRules };
        }

        return this with
        {
            Preferences = preferences,
            SensorCatalog = SensorCatalog with
            {
                FavoriteSensorIds = SensorCatalog.FavoriteSensorIds.Where(knownSensorIds.Contains).ToArray(),
                SensorAliases = SensorCatalog.SensorAliases.Where(pair => knownSensorIds.Contains(pair.Key))
                    .ToDictionary(StringComparer.Ordinal),
            },
            AlertRules = AlertRules with { Rules = AlertRules.Rules.Where(rule => knownSensorIds.Contains(rule.SensorId)).ToArray() },
        };
    }

    public static bool TryNormalize(
        ConfigurationBackup? backup,
        out ConfigurationBackup normalized)
    {
        normalized = null!;
        if (backup is null || backup.SchemaVersion is not (1 or CurrentSchemaVersion) ||
            backup.CreatedAtUtc == DateTimeOffset.MinValue ||
            !DashboardUserPreferences.TryNormalize(backup.Preferences, out var preferences) ||
            !SensorCatalogPreferences.TryNormalize(backup.SensorCatalog, out var sensorCatalog) ||
            !SensorAlertRuleSet.TryNormalize(backup.AlertRules, out var alertRules))
        {
            return false;
        }

        normalized = new ConfigurationBackup(
            CurrentSchemaVersion,
            backup.CreatedAtUtc.ToUniversalTime(),
            preferences,
            sensorCatalog,
            alertRules);
        return true;
    }
}

public sealed record ConfigurationBackupWriteResult(
    bool Saved,
    string? Path,
    string? Diagnostic = null);

public sealed record ConfigurationBackupRestoreResult(
    bool Restored,
    ConfigurationBackup? Backup,
    string? Path,
    string? Diagnostic = null);

/// <summary>
/// Stores versioned recovery bundles below Documents/TuringInsight/Backups.
/// Restoring only ever considers files made by this service in that directory;
/// no arbitrary path is opened and malformed bundles are rejected before the
/// caller mutates its active settings.
/// </summary>
public sealed class ConfigurationBackupService
{
    private const int MaximumBackupBytes = 512 * 1024;
    private const string FilePrefix = "turinginsight-settings-";
    private const string FileSuffix = ".json";

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly string _directoryPath;

    public ConfigurationBackupService(string? directoryPath = null)
    {
        _directoryPath = directoryPath ?? Path.Combine(
            ProductDataPaths.DocumentsExportDirectory(),
            "Backups");
    }

    public string DirectoryPath => _directoryPath;

    public ConfigurationBackupWriteResult Create(ConfigurationBackup backup)
    {
        if (!ConfigurationBackup.TryNormalize(backup, out var normalized))
        {
            return new ConfigurationBackupWriteResult(false, null, "The configuration backup was invalid.");
        }

        var fileName = FilePrefix + normalized.CreatedAtUtc.ToString("yyyyMMddTHHmmssfffZ") + FileSuffix;
        var outputPath = Path.Combine(_directoryPath, fileName);
        var temporaryPath = outputPath + ".tmp";
        try
        {
            Directory.CreateDirectory(_directoryPath);
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(normalized, SerializerOptions));
            File.Move(temporaryPath, outputPath, overwrite: false);
            return new ConfigurationBackupWriteResult(true, outputPath);
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or NotSupportedException)
        {
            TryDelete(temporaryPath);
            return new ConfigurationBackupWriteResult(false, null, exception.GetType().Name);
        }
    }

    public ConfigurationBackupRestoreResult RestoreLatest()
    {
        try
        {
            if (!Directory.Exists(_directoryPath))
            {
                return new ConfigurationBackupRestoreResult(false, null, null, "No configuration backup exists.");
            }

            var candidates = Directory.EnumerateFiles(_directoryPath, FilePrefix + "*" + FileSuffix)
                .Select(path => new FileInfo(path))
                .Where(file => file.Length is > 0 and <= MaximumBackupBytes)
                .OrderByDescending(static file => file.Name, StringComparer.Ordinal)
                .ToArray();
            if (candidates.Length == 0)
            {
                return new ConfigurationBackupRestoreResult(false, null, null, "No configuration backup exists.");
            }

            foreach (var candidate in candidates)
            {
                try
                {
                    var restore = ReadAndNormalize(candidate.FullName);
                    if (restore.Restored)
                    {
                        return restore;
                    }
                }
                catch (Exception exception) when (exception is IOException
                    or UnauthorizedAccessException
                    or JsonException
                    or NotSupportedException)
                {
                    // Continue to the previous valid recovery point.
                }
            }

            return new ConfigurationBackupRestoreResult(false, null, null, "No valid configuration backup exists.");
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or NotSupportedException)
        {
            return new ConfigurationBackupRestoreResult(false, null, null, exception.GetType().Name);
        }
    }

    /// <summary>
    /// Restores a user-selected local backup without accepting arbitrary bulk data.
    /// The UI only calls this after the user chooses a JSON file; the same size and
    /// schema validation used for automatic recovery applies before any preference
    /// is mutated.
    /// </summary>
    public ConfigurationBackupRestoreResult RestoreFromFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
        {
            return new ConfigurationBackupRestoreResult(false, null, null, "The selected backup path is invalid.");
        }

        return ReadAndNormalize(path);
    }

    private static ConfigurationBackupRestoreResult ReadAndNormalize(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists)
            {
                return new ConfigurationBackupRestoreResult(false, null, null, "The selected backup file does not exist.");
            }

            if (file.Length is <= 0 or > MaximumBackupBytes)
            {
                return new ConfigurationBackupRestoreResult(false, null, null, "The selected backup file is outside the supported size limit.");
            }

            var backup = JsonSerializer.Deserialize<ConfigurationBackup>(
                File.ReadAllText(file.FullName),
                SerializerOptions);
            return ConfigurationBackup.TryNormalize(backup, out var normalized)
                ? new ConfigurationBackupRestoreResult(true, normalized, file.FullName)
                : new ConfigurationBackupRestoreResult(false, null, null, "The selected backup has an unsupported schema or invalid contents.");
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or JsonException
            or NotSupportedException)
        {
            return new ConfigurationBackupRestoreResult(false, null, null, exception.GetType().Name);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The initial write error is more relevant than a cleanup failure.
        }
    }
}
