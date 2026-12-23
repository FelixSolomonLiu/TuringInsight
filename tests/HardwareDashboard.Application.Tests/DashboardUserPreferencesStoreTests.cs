// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class DashboardUserPreferencesStoreTests
{
    [Fact]
    public void MissingFile_ReturnsSafeDefaults()
    {
        var path = TemporaryFilePath();
        var result = new DashboardUserPreferencesStore(path).Load();

        Assert.False(result.LoadedFromDisk);
        Assert.Equal(DashboardUserPreferences.Default, result.Preferences);
        Assert.Null(result.Diagnostic);
    }

    [Fact]
    public void SaveThenLoad_RoundTripsNormalizedPreferences()
    {
        var path = TemporaryFilePath();
        try
        {
            var store = new DashboardUserPreferencesStore(path);
            var source = new DashboardUserPreferences(1, "English", 0.5, 30, true);
            var save = store.Save(source);
            var load = store.Load();

            Assert.True(save.Saved, save.Diagnostic);
            Assert.True(load.LoadedFromDisk, load.Diagnostic);
            Assert.Equal(source.Normalize(), load.Preferences);
        }
        finally
        {
            DeleteTemporaryDirectory(path);
        }
    }

    [Fact]
    public void GameHudProfiles_RoundTripWithoutChangingGlobalSettings()
    {
        var path = TemporaryFilePath();
        try
        {
            var store = new DashboardUserPreferencesStore(path);
            var original = DashboardUserPreferences.Default with
            {
                GameOverlay = new GameOverlayPreferences(Position: "TopRight", ExcludedProcesses: "browser"),
                GameHudProfiles = [
                    new("Example.exe", false, new GameOverlayPreferences(Position: "TopCenter", ShowCpu: false)),
                    new("EXAMPLE", true, new GameOverlayPreferences(Position: "TopLeft")),
                ],
            };
            Assert.True(store.Save(original).Saved);
            var result = store.Load();
            Assert.True(result.LoadedFromDisk);
            Assert.Equal("TopRight", result.Preferences.GameOverlay!.Position);
            Assert.Equal("browser", result.Preferences.GameOverlay.ExcludedProcesses);
            var profile = Assert.Single(result.Preferences.GameHudProfiles!);
            Assert.Equal("Example", profile.ProcessName);
            Assert.False(profile.DisplayEnabled);
            Assert.False(profile.Appearance.ShowCpu);
            Assert.Equal("TopCenter", profile.Appearance.Position);
        }
        finally
        {
            DeleteTemporaryDirectory(path);
        }
    }

    [Fact]
    public void QuickOverview_RoundTripsEdgeDockAndShortcutSettings()
    {
        var path = TemporaryFilePath();
        try
        {
            var store = new DashboardUserPreferencesStore(path);
            var expected = DashboardUserPreferences.Default with
            {
                QuickOverview = new QuickOverviewPreferences(
                    Enabled: true,
                    EdgeDockEnabled: true,
                    HoverExpandEnabled: true,
                    AutoCollapseEnabled: false,
                    Pinned: true,
                    Edge: "Top",
                    EdgeOffset: 0.72,
                    AllowDuringGame: false,
                    Shortcut: "CtrlAltSpace",
                    Layout: "TrendFirst",
                    EdgeHandleStyle: "ContourTab",
                    HoverDelayMilliseconds: 1000),
            };

            Assert.True(store.Save(expected).Saved);
            var loaded = store.Load();

            Assert.True(loaded.LoadedFromDisk, loaded.Diagnostic);
            Assert.Equal(expected.Normalize().QuickOverview, loaded.Preferences.QuickOverview);
        }
        finally
        {
            DeleteTemporaryDirectory(path);
        }
    }

    [Fact]
    public void QuickOverview_LegacyFileUsesDefaultDwell()
    {
        var loaded = System.Text.Json.JsonSerializer.Deserialize<QuickOverviewPreferences>("{}");
        Assert.Equal(600, loaded!.Normalize().HoverDelayMilliseconds);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(130)]
    [InlineData(int.MaxValue)]
    public void QuickOverview_UnsupportedDelayUsesSafeDefault(int milliseconds)
    {
        Assert.Equal(600, new QuickOverviewPreferences(HoverDelayMilliseconds: milliseconds).Normalize().HoverDelayMilliseconds);
    }

    [Fact]
    public void QuickOverview_InvalidSavedGeometryAndShortcutAreNormalized()
    {
        var source = DashboardUserPreferences.Default with
        {
            QuickOverview = new QuickOverviewPreferences(
                Enabled: false, Pinned: true, Edge: "Unknown", EdgeOffset: double.NaN,
                Shortcut: "Unknown", Layout: "Unknown", EdgeHandleStyle: "Unknown"),
        };

        var normalized = source.Normalize().QuickOverview!;

        Assert.False(normalized.Pinned);
        Assert.Equal("Right", normalized.Edge);
        Assert.Equal(0.18, normalized.EdgeOffset);
        Assert.Equal("CtrlShiftSpace", normalized.Shortcut);
        Assert.Equal("Compact", normalized.Layout);
        Assert.Equal("LightSeam", normalized.EdgeHandleStyle);
    }

    [Fact]
    public void SaveThenLoad_PersistsLanguageAndRememberedMinimizeChoice()
    {
        var path = TemporaryFilePath();
        try
        {
            var expected = new DashboardUserPreferences(
                SchemaVersion: 1,
                Language: "English",
                SamplingIntervalSeconds: 0.5,
                HistoryWindowMinutes: 30,
                SimulationFallbackEnabled: false,
                MinimizeToTrayEnabled: false,
                DesktopNotificationsEnabled: true,
                StartWithWindowsEnabled: false,
                AgentIpcEnabled: true,
                MinimizeToTrayDecisionRemembered: true);
            var store = new DashboardUserPreferencesStore(path);

            var save = store.Save(expected);
            var restored = new DashboardUserPreferencesStore(path).Load();

            Assert.True(save.Saved, save.Diagnostic);
            Assert.True(restored.LoadedFromDisk, restored.Diagnostic);
            Assert.Equal(expected.Normalize(), restored.Preferences);
        }
        finally
        {
            DeleteTemporaryDirectory(path);
        }
    }

    [Fact]
    public void CorruptFile_ReturnsSafeDefaultsWithoutThrowing()
    {
        var path = TemporaryFilePath();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "{ definitely not json }");

            var result = new DashboardUserPreferencesStore(path).Load();

            Assert.False(result.LoadedFromDisk);
            Assert.Equal(DashboardUserPreferences.Default, result.Preferences);
            Assert.Contains("JsonException", result.Diagnostic, StringComparison.Ordinal);
        }
        finally
        {
            DeleteTemporaryDirectory(path);
        }
    }

    [Fact]
    public void UnsupportedValues_AreNormalizedToSafeDefaults()
    {
        var preferences = new DashboardUserPreferences(1, "unknown", 9, 99).Normalize();

        Assert.Equal(DashboardUserPreferences.Default, preferences);
    }

    [Fact]
    public void HighFrequencyQuarterSecondInterval_IsPersisted()
    {
        var preferences = new DashboardUserPreferences(1, "Chinese", 0.25, 5).Normalize();

        Assert.Equal(0.25, preferences.SamplingIntervalSeconds);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(10)]
    [InlineData(30)]
    [InlineData(60)]
    public void SupportedHistoryWindows_ArePreserved(int minutes)
    {
        var preferences = new DashboardUserPreferences(1, "Chinese", 1, minutes).Normalize();

        Assert.Equal(minutes, preferences.HistoryWindowMinutes);
    }

    [Theory]
    [InlineData("LabScope", "LabScope")]
    [InlineData("ArcticPaper", "ArcticPaper")]
    [InlineData("FrostGlass", "FrostGlass")]
    [InlineData("AeroHUD", "AeroHUD")]
    [InlineData("MonoTerm", "MonoTerm")]
    [InlineData("Cyan", "LabScope")]
    [InlineData("Midnight", "FrostGlass")]
    [InlineData("Violet", "AeroHUD")]
    public void SupportedTheme_IsPreservedOrMigrated(string theme, string expected)
    {
        var preferences = new DashboardUserPreferences(1, "Chinese", 1, 5, Theme: theme).Normalize();

        Assert.Equal(expected, preferences.Theme);
    }

    [Fact]
    public void UnsupportedTheme_IsNormalizedToLabScope()
    {
        var preferences = new DashboardUserPreferences(1, "Chinese", 1, 5, Theme: "Light").Normalize();

        Assert.Equal("LabScope", preferences.Theme);
    }

    [Theory]
    [InlineData(200d, 440d)]
    [InlineData(760d, 760d)]
    [InlineData(1600d, 1080d)]
    [InlineData(double.NaN, 640d)]
    public void QuickOverviewPanelWidth_IsClampedAndPersisted(double raw, double expected)
    {
        var normalized = (QuickOverviewPreferences.Default with { PanelWidth = raw }).Normalize();
        Assert.Equal(expected, normalized.PanelWidth);
    }

    [Theory]
    [InlineData("Readable")]
    [InlineData("Balanced")]
    [InlineData("Realtime")]
    public void SupportedDataPresentationProfile_IsPreserved(string profile)
    {
        var preferences = new DashboardUserPreferences(
            DashboardUserPreferences.CurrentSchemaVersion,
            "Chinese",
            1,
            5,
            MetricMotionProfile: profile).Normalize();

        Assert.Equal(profile, preferences.MetricMotionProfile);
    }

    [Theory]
    [InlineData("Smooth", "Balanced")]
    [InlineData("Off", "Balanced")]
    [InlineData("Gentle", "Readable")]
    [InlineData("unknown", "Balanced")]
    public void LegacyMotionProfile_IsMigratedToReadableCadence(
        string legacyProfile,
        string expectedProfile)
    {
        var preferences = new DashboardUserPreferences(
            6,
            "Chinese",
            1,
            5,
            MetricMotionProfile: legacyProfile).Normalize();

        Assert.Equal(expectedProfile, preferences.MetricMotionProfile);
        Assert.Equal(DashboardUserPreferences.CurrentSchemaVersion, preferences.SchemaVersion);
    }

    [Fact]
    public void GameOverlayPreferences_AreNormalizedWithoutInventingEnabledState()
    {
        var source = new DashboardUserPreferences(
            3,
            "Chinese",
            1,
            5,
            GameOverlay: new GameOverlayPreferences(
                Enabled: false,
                Layout: "unknown",
                Size: "huge",
                Position: "center",
                OpacityPercent: 100));

        var normalized = source.Normalize();

        Assert.NotNull(normalized.GameOverlay);
        Assert.False(normalized.GameOverlay.Enabled);
        Assert.Equal("Horizontal", normalized.GameOverlay.Layout);
        Assert.Equal("Standard", normalized.GameOverlay.Size);
        Assert.Equal("TopLeft", normalized.GameOverlay.Position);
        Assert.Equal(95, normalized.GameOverlay.OpacityPercent);
        Assert.True(normalized.GameOverlay.AutoStartWithGame);
    }

    [Fact]
    public void CurrentSchema_PreservesIndependentManualAndAutomaticHudModes()
    {
        var source = new DashboardUserPreferences(
            DashboardUserPreferences.CurrentSchemaVersion,
            "Chinese",
            1,
            5,
            GameOverlay: new GameOverlayPreferences(
                Enabled: true,
                AutoStartWithGame: false));

        var normalized = source.Normalize();

        Assert.True(normalized.GameOverlay!.Enabled);
        Assert.False(normalized.GameOverlay.AutoStartWithGame);
    }

    [Fact]
    public void CurrentSchema_PreservesDisplayTopPlacementAndGranularHudChoices()
    {
        var source = new DashboardUserPreferences(
            DashboardUserPreferences.CurrentSchemaVersion,
            "Chinese",
            1,
            5,
            GameOverlay: new GameOverlayPreferences(
                Position: "TopCenter",
                AutoAdjust: false,
                ShowTemperature: false,
                ShowMemoryDetails: false,
                ShowMemoryDataRate: true));

        var normalized = source.Normalize();

        Assert.Equal("TopCenter", normalized.GameOverlay!.Position);
        Assert.False(normalized.GameOverlay.AutoAdjust);
        Assert.False(normalized.GameOverlay.ShowTemperature);
        Assert.False(normalized.GameOverlay.ShowMemoryDetails);
        Assert.True(normalized.GameOverlay.ShowMemoryDataRate);
    }

    [Theory]
    [InlineData("BottomLeft", "TopLeft")]
    [InlineData("BottomRight", "TopRight")]
    public void LegacyBottomPlacement_IsMovedToEquivalentDisplayTopEdge(
        string legacyPosition,
        string expectedPosition)
    {
        var normalized = new GameOverlayPreferences(Position: legacyPosition).Normalize();

        Assert.Equal(expectedPosition, normalized.Position);
    }

    [Fact]
    public void SchemaThreeHud_IsMigratedToAutomaticModeWithoutPermanentDesktopDisplay()
    {
        var source = new DashboardUserPreferences(
            3,
            "Chinese",
            1,
            5,
            GameOverlay: new GameOverlayPreferences(Enabled: true));

        var normalized = source.Normalize();

        Assert.False(normalized.GameOverlay!.Enabled);
        Assert.True(normalized.GameOverlay.AutoStartWithGame);
        Assert.Equal(DashboardUserPreferences.CurrentSchemaVersion, normalized.SchemaVersion);
    }

    [Fact]
    public void LegacySchema_ReceivesSafeDisabledGameOverlayDefaults()
    {
        var normalized = new DashboardUserPreferences(1, "Chinese", 1, 5).Normalize();

        Assert.Equal(GameOverlayPreferences.Default, normalized.GameOverlay);
        Assert.False(normalized.GameOverlay!.Enabled);
    }

    [Fact]
    public void GameOverlayProcessFilters_NormalizeNamesAndGiveExclusionsPriority()
    {
        var preferences = new GameOverlayPreferences(
            IncludedProcesses: " game.exe, GAME , other.exe ",
            ExcludedProcesses: "game.exe").Normalize();

        Assert.Equal("game, other", preferences.IncludedProcesses);
        Assert.Equal("game", preferences.ExcludedProcesses);
        Assert.False(preferences.IsProcessEligible("GAME.EXE"));
        Assert.True(preferences.IsProcessEligible("other"));
        Assert.False(preferences.IsProcessEligible("unlisted.exe"));
    }

    [Fact]
    public void LegacySettingsWithoutSimulationFlag_DefaultToRealOnlyMode()
    {
        var path = TemporaryFilePath();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(
                path,
                """
                {
                  "schemaVersion": 1,
                  "language": "English",
                  "samplingIntervalSeconds": 1,
                  "historyWindowMinutes": 5
                }
                """);

            var result = new DashboardUserPreferencesStore(path).Load();

            Assert.True(result.LoadedFromDisk, result.Diagnostic);
            Assert.False(result.Preferences.SimulationFallbackEnabled);
            Assert.True(result.Preferences.MinimizeToTrayEnabled);
            Assert.True(result.Preferences.DesktopNotificationsEnabled);
            Assert.False(result.Preferences.StartWithWindowsEnabled);
            Assert.Equal("LabScope", result.Preferences.Theme);
            Assert.Equal(DashboardUserPreferences.CurrentSchemaVersion, result.Preferences.SchemaVersion);
        }
        finally
        {
            DeleteTemporaryDirectory(path);
        }
    }

    [Fact]
    public void FutureSchema_IsRejectedWithoutReplacingSafeDefaults()
    {
        var path = TemporaryFilePath();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(
                path,
                """
                {
                  "schemaVersion": 999,
                  "language": "English",
                  "samplingIntervalSeconds": 0.5,
                  "historyWindowMinutes": 60
                }
                """);

            var result = new DashboardUserPreferencesStore(path).Load();

            Assert.False(result.LoadedFromDisk);
            Assert.Equal(DashboardUserPreferences.Default, result.Preferences);
            Assert.Contains("unsupported", result.Diagnostic, StringComparison.OrdinalIgnoreCase);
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
        "settings.json");

    private static void DeleteTemporaryDirectory(string filePath)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (directory is not null && Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
