// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class SensorCatalogPreferencesStoreTests
{
    [Fact]
    public void MissingFile_ReturnsEmptySafeDefaults()
    {
        var result = new SensorCatalogPreferencesStore(TemporaryFilePath()).Load();

        Assert.False(result.LoadedFromDisk);
        Assert.Empty(result.Preferences.FavoriteSensorIds);
        Assert.Empty(result.Preferences.SensorAliases);
    }

    [Fact]
    public void SaveThenLoad_RoundTripsFavoritesAndNormalizedAliases()
    {
        var path = TemporaryFilePath();
        try
        {
            var store = new SensorCatalogPreferencesStore(path);
            var save = store.Save(new SensorCatalogPreferences(
                1,
                ["sensor/a", "sensor/a", "sensor/b"],
                new Dictionary<string, string>
                {
                    ["sensor/a"] = "  CPU package  ",
                    ["sensor/b"] = "Fan\r\nrear",
                }));
            var load = store.Load();

            Assert.True(save.Saved, save.Diagnostic);
            Assert.True(load.LoadedFromDisk, load.Diagnostic);
            Assert.Equal(["sensor/a", "sensor/b"], load.Preferences.FavoriteSensorIds);
            Assert.Equal("CPU package", load.Preferences.SensorAliases["sensor/a"]);
            Assert.Equal("Fanrear", load.Preferences.SensorAliases["sensor/b"]);
        }
        finally
        {
            DeleteTemporaryDirectory(path);
        }
    }

    [Fact]
    public void Normalize_EnforcesEntryAndTextLimits()
    {
        var favorites = Enumerable.Range(0, 300).Select(index => $"sensor/{index}").ToArray();
        var aliases = favorites.ToDictionary(
            static id => id,
            static _ => new string('x', 100),
            StringComparer.Ordinal);

        var normalized = new SensorCatalogPreferences(1, favorites, aliases).Normalize();

        Assert.Equal(256, normalized.FavoriteSensorIds.Count);
        Assert.Equal(256, normalized.SensorAliases.Count);
        Assert.All(normalized.SensorAliases.Values, alias => Assert.Equal(64, alias.Length));
    }

    [Fact]
    public void CorruptFile_ReturnsSafeDefaults()
    {
        var path = TemporaryFilePath();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "{ no }");

            var result = new SensorCatalogPreferencesStore(path).Load();

            Assert.False(result.LoadedFromDisk);
            Assert.Empty(result.Preferences.FavoriteSensorIds);
            Assert.Contains("JsonException", result.Diagnostic, StringComparison.Ordinal);
        }
        finally
        {
            DeleteTemporaryDirectory(path);
        }
    }

    private static string TemporaryFilePath() => Path.Combine(
        Path.GetTempPath(),
        "HardwareDashboard.Tests",
        Guid.NewGuid().ToString("N"),
        "sensor-catalog.json");

    private static void DeleteTemporaryDirectory(string filePath)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (directory is not null && Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
