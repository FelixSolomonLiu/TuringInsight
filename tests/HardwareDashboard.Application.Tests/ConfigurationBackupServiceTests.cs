// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;
using HardwareDashboard.Domain;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class ConfigurationBackupServiceTests
{
    [Fact]
    public void CreateThenRestore_RoundTripsNormalizedLocalSettings()
    {
        var directory = TemporaryDirectory();
        try
        {
            var service = new ConfigurationBackupService(directory);
            var backup = CreateBackup(new DateTimeOffset(2026, 9, 22, 1, 2, 3, TimeSpan.Zero));

            var write = service.Create(backup);
            var restored = service.RestoreLatest();

            Assert.True(write.Saved, write.Diagnostic);
            Assert.NotNull(write.Path);
            Assert.True(File.Exists(write.Path));
            Assert.True(restored.Restored, restored.Diagnostic);
            Assert.NotNull(restored.Backup);
            Assert.Equal("English", restored.Backup.Preferences.Language);
            Assert.Equal(60, restored.Backup.Preferences.HistoryWindowMinutes);
            Assert.Contains("runtime/cpu/load", restored.Backup.SensorCatalog.FavoriteSensorIds);
            Assert.Single(restored.Backup.AlertRules.Rules);
        }
        finally
        {
            Delete(directory);
        }
    }

    [Fact]
    public void RestoreLatest_SkipsMalformedNewerBundleAndUsesPreviousValidBundle()
    {
        var directory = TemporaryDirectory();
        try
        {
            var service = new ConfigurationBackupService(directory);
            var write = service.Create(CreateBackup(new DateTimeOffset(2026, 9, 21, 1, 2, 3, TimeSpan.Zero)));
            Assert.True(write.Saved, write.Diagnostic);
            Directory.CreateDirectory(directory);
            File.WriteAllText(
                Path.Combine(directory, "turinginsight-settings-20260922T010203000Z.json"),
                "{ not valid json }");

            var restored = service.RestoreLatest();

            Assert.True(restored.Restored, restored.Diagnostic);
            Assert.NotNull(restored.Path);
            Assert.EndsWith("20260921T010203000Z.json", restored.Path, StringComparison.Ordinal);
        }
        finally
        {
            Delete(directory);
        }
    }

    [Fact]
    public void RestoreLatest_RejectsOversizedOrForeignFiles()
    {
        var directory = TemporaryDirectory();
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(
                Path.Combine(directory, "turinginsight-settings-20260922T010203000Z.json"),
                new byte[(512 * 1024) + 1]);
            File.WriteAllText(Path.Combine(directory, "foreign-settings.json"), "{}");

            var restored = new ConfigurationBackupService(directory).RestoreLatest();

            Assert.False(restored.Restored);
            Assert.Contains("No configuration backup", restored.Diagnostic, StringComparison.Ordinal);
        }
        finally
        {
            Delete(directory);
        }
    }

    [Fact]
    public void RestoreFromFile_ImportsLegacyBackupFromAnExplicitUserSelectedPath()
    {
        var directory = TemporaryDirectory();
        try
        {
            Directory.CreateDirectory(directory);
            var selectedPath = Path.Combine(directory, "copied-from-another-pc.json");
            var legacy = new ConfigurationBackup(
                SchemaVersion: 1,
                CreatedAtUtc: new DateTimeOffset(2026, 9, 20, 1, 2, 3, TimeSpan.Zero),
                Preferences: new DashboardUserPreferences(1, "English", 1, 10),
                SensorCatalog: new SensorCatalogPreferences(1, ["runtime/cpu/load"], new Dictionary<string, string>()),
                AlertRules: new SensorAlertRuleSet(1, Array.Empty<SensorAlertRule>()));
            File.WriteAllText(selectedPath, JsonSerializer.Serialize(legacy));

            var restored = new ConfigurationBackupService(directory).RestoreFromFile(selectedPath);

            Assert.True(restored.Restored, restored.Diagnostic);
            Assert.NotNull(restored.Backup);
            Assert.Equal(selectedPath, restored.Path);
            Assert.Equal(ConfigurationBackup.CurrentSchemaVersion, restored.Backup.SchemaVersion);
            Assert.Equal(DashboardUserPreferences.CurrentSchemaVersion, restored.Backup.Preferences.SchemaVersion);
            Assert.Equal(SensorCatalogPreferences.CurrentSchemaVersion, restored.Backup.SensorCatalog.SchemaVersion);
            Assert.Equal(SensorAlertRuleSet.CurrentSchemaVersion, restored.Backup.AlertRules.SchemaVersion);
        }
        finally
        {
            Delete(directory);
        }
    }

    [Fact]
    public void PrepareForAnotherMachine_PreservesLocalAccessAndSkipsUnknownSensors()
    {
        var copied = CreateBackup(DateTimeOffset.UtcNow);
        copied = copied with
        {
            Preferences = copied.Preferences with
            {
                StartWithWindowsEnabled = true,
                AgentIpcEnabled = true,
                QuickOverview = new QuickOverviewPreferences(EdgeOffset: 0.9, Pinned: true),
            },
        };
        var local = copied with { Preferences = DashboardUserPreferences.Default };

        var result = copied.PrepareForAnotherMachine(local, new HashSet<string> { "local-sensor" });

        Assert.Equal("Midnight", result.Preferences.Theme);
        Assert.False(result.Preferences.StartWithWindowsEnabled);
        Assert.False(result.Preferences.AgentIpcEnabled);
        Assert.False(result.Preferences.QuickOverview!.Pinned);
        Assert.Equal(QuickOverviewPreferences.Default.EdgeOffset, result.Preferences.QuickOverview.EdgeOffset);
        Assert.Empty(result.SensorCatalog.FavoriteSensorIds);
        Assert.Empty(result.SensorCatalog.SensorAliases);
        Assert.Empty(result.AlertRules.Rules);

        var matched = copied.PrepareForAnotherMachine(local, new HashSet<string> { "runtime/cpu/load" });
        Assert.Single(matched.SensorCatalog.FavoriteSensorIds);
        Assert.Single(matched.AlertRules.Rules);
    }

    private static ConfigurationBackup CreateBackup(DateTimeOffset createdAt) => new(
        ConfigurationBackup.CurrentSchemaVersion,
        createdAt,
        new DashboardUserPreferences(
            1,
            "English",
            0.5,
            60,
            MinimizeToTrayEnabled: false,
            Theme: "Midnight",
            LiveLoadRangeMinutes: 30),
        new SensorCatalogPreferences(
            SensorCatalogPreferences.CurrentSchemaVersion,
            ["runtime/cpu/load"],
            new Dictionary<string, string> { ["runtime/cpu/load"] = "Processor" }),
        new SensorAlertRuleSet(
            SensorAlertRuleSet.CurrentSchemaVersion,
            [new SensorAlertRule(
                "runtime/cpu/load",
                "Processor",
                SensorUnit.Percent,
                SensorAlertDirection.Above,
                75,
                90,
                5,
                2,
                true)]));

    private static string TemporaryDirectory() => Path.Combine(
        Path.GetTempPath(),
        "HardwareDashboard.Tests",
        Guid.NewGuid().ToString("N"));

    private static void Delete(string directory)
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
