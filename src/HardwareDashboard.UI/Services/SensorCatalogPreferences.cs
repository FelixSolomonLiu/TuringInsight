// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;

namespace HardwareDashboard.UI.Services;

public sealed record SensorCatalogPreferences(
    int SchemaVersion,
    IReadOnlyList<string> FavoriteSensorIds,
    IReadOnlyDictionary<string, string> SensorAliases)
{
    public const int CurrentSchemaVersion = 2;
    private const int MaximumEntries = 256;
    private const int MaximumIdLength = 256;
    private const int MaximumAliasLength = 64;

    public static SensorCatalogPreferences Default { get; } = new(
        CurrentSchemaVersion,
        Array.Empty<string>(),
        new Dictionary<string, string>(StringComparer.Ordinal));

    public SensorCatalogPreferences Normalize()
    {
        var favorites = (FavoriteSensorIds ?? Array.Empty<string>())
            .Where(IsValidId)
            .Distinct(StringComparer.Ordinal)
            .Take(MaximumEntries)
            .ToArray();
        var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (id, value) in SensorAliases ??
                     new Dictionary<string, string>(StringComparer.Ordinal))
        {
            if (!IsValidId(id) || string.IsNullOrWhiteSpace(value) || aliases.Count >= MaximumEntries)
            {
                continue;
            }

            var alias = RemoveControlCharacters(value).Trim();
            if (alias.Length > MaximumAliasLength)
            {
                alias = alias[..MaximumAliasLength];
            }

            if (alias.Length > 0)
            {
                aliases.TryAdd(id, alias);
            }
        }

        return new SensorCatalogPreferences(CurrentSchemaVersion, favorites, aliases);
    }

    public static bool TryNormalize(
        SensorCatalogPreferences? preferences,
        out SensorCatalogPreferences normalized)
    {
        normalized = null!;
        if (preferences is null || preferences.SchemaVersion is not (1 or CurrentSchemaVersion))
        {
            return false;
        }

        normalized = preferences.Normalize();
        return true;
    }

    public static string NormalizeAlias(string? value)
    {
        var alias = RemoveControlCharacters(value ?? string.Empty).Trim();
        return alias.Length <= MaximumAliasLength ? alias : alias[..MaximumAliasLength];
    }

    private static bool IsValidId(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Length <= MaximumIdLength &&
        value.All(static character => !char.IsControl(character));

    private static string RemoveControlCharacters(string value) =>
        new(value.Where(static character => !char.IsControl(character)).ToArray());
}

public sealed record SensorCatalogPreferencesLoadResult(
    SensorCatalogPreferences Preferences,
    bool LoadedFromDisk,
    string? Diagnostic = null);

public sealed class SensorCatalogPreferencesStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly string _filePath;

    public SensorCatalogPreferencesStore(string? filePath = null)
    {
        _filePath = filePath ?? GetDefaultFilePath();
    }

    public string FilePath => _filePath;

    public SensorCatalogPreferencesLoadResult Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return new SensorCatalogPreferencesLoadResult(SensorCatalogPreferences.Default, false);
            }

            var preferences = JsonSerializer.Deserialize<SensorCatalogPreferences>(
                File.ReadAllText(_filePath),
                SerializerOptions);
            if (!SensorCatalogPreferences.TryNormalize(preferences, out var normalized))
            {
                return new SensorCatalogPreferencesLoadResult(
                    SensorCatalogPreferences.Default,
                    false,
                    "The sensor catalog settings have an unsupported or missing schema version.");
            }

            return new SensorCatalogPreferencesLoadResult(normalized, true);
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or JsonException
            or NotSupportedException)
        {
            return new SensorCatalogPreferencesLoadResult(
                SensorCatalogPreferences.Default,
                false,
                $"Sensor catalog settings could not be loaded ({exception.GetType().Name}).");
        }
    }

    public PreferencesSaveResult Save(SensorCatalogPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        var directory = Path.GetDirectoryName(_filePath);
        if (string.IsNullOrWhiteSpace(directory))
        {
            return new PreferencesSaveResult(false, "The sensor catalog settings path has no parent directory.");
        }

        var temporaryPath = _filePath + ".tmp";
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(
                temporaryPath,
                JsonSerializer.Serialize(preferences.Normalize(), SerializerOptions));
            File.Move(temporaryPath, _filePath, overwrite: true);
            return new PreferencesSaveResult(true);
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or NotSupportedException)
        {
            TryDelete(temporaryPath);
            return new PreferencesSaveResult(
                false,
                $"Sensor catalog settings could not be saved ({exception.GetType().Name}).");
        }
    }

    private static string GetDefaultFilePath()
    {
        return ProductDataPaths.LocalFile("sensor-catalog.json");
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Preserve the original save error.
        }
    }
}
