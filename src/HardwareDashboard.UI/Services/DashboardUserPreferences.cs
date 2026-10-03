// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;

namespace HardwareDashboard.UI.Services;

public sealed record GameOverlayPreferences(
    bool Enabled = false,
    bool SetupCompleted = false,
    string Layout = "Horizontal",
    string Size = "Standard",
    string Position = "TopLeft",
    int OpacityPercent = 78,
    bool ShowFps = true,
    bool ShowOnePercentLow = true,
    bool ShowFrameTime = false,
    bool ShowCpu = true,
    bool ShowGpu = true,
    bool ShowMemory = true,
    bool ShowPower = false,
    bool ShowFans = false,
    bool ShowClock = true,
    bool AutoHideUnavailable = true,
    bool AutoStartWithGame = true,
    bool AutoAdjust = true,
    bool ShowUtilization = true,
    bool ShowTemperature = true,
    bool ShowFrequency = true,
    bool ShowMemoryDetails = true,
    bool ShowMemoryDataRate = true)
{
    public static GameOverlayPreferences Default { get; } = new();

    public GameOverlayPreferences Normalize() => new(
        Enabled,
        SetupCompleted,
        Layout is "Vertical" or "Diagnostic" ? Layout : "Horizontal",
        Size is "Small" or "Large" ? Size : "Standard",
        Position switch
        {
            "TopCenter" or "TopRight" => Position,
            "BottomRight" => "TopRight",
            _ => "TopLeft",
        },
        Math.Clamp(OpacityPercent, 45, 95),
        ShowFps,
        ShowOnePercentLow,
        ShowFrameTime,
        ShowCpu,
        ShowGpu,
        ShowMemory,
        ShowPower,
        ShowFans,
        ShowClock,
        AutoHideUnavailable,
        AutoStartWithGame,
        AutoAdjust,
        ShowUtilization,
        ShowTemperature,
        ShowFrequency,
        ShowMemoryDetails,
        ShowMemoryDataRate);
}

public sealed record DashboardUserPreferences(
    int SchemaVersion,
    string Language,
    double SamplingIntervalSeconds,
    int HistoryWindowMinutes,
    bool SimulationFallbackEnabled = false,
    bool MinimizeToTrayEnabled = true,
    bool DesktopNotificationsEnabled = true,
    bool StartWithWindowsEnabled = false,
    bool AgentIpcEnabled = false,
    bool MinimizeToTrayDecisionRemembered = false,
    string Theme = "Cyan",
    int LiveLoadRangeMinutes = 5,
    GameOverlayPreferences? GameOverlay = null,
    string MetricMotionProfile = "Balanced")
{
    public const int CurrentSchemaVersion = 7;

    public static DashboardUserPreferences Default { get; } = new(
        CurrentSchemaVersion,
        "Chinese",
        1,
        5,
            false,
            true,
            true,
            false,
            false,
            false,
            "Cyan",
            5,
            GameOverlayPreferences.Default);

    public DashboardUserPreferences Normalize()
    {
        var language = string.Equals(Language, "English", StringComparison.Ordinal)
            ? "English"
            : "Chinese";
        var samplingInterval = SamplingIntervalSeconds is 0.25 or 0.5 or 1 or 2
            ? SamplingIntervalSeconds
            : Default.SamplingIntervalSeconds;
        var historyWindow = HistoryWindowMinutes is 1 or 5 or 10 or 30 or 60
            ? HistoryWindowMinutes
            : Default.HistoryWindowMinutes;
        var liveLoadRange = LiveLoadRangeMinutes is 1 or 5 or 10 or 30 or 60
            ? LiveLoadRangeMinutes
            : Default.LiveLoadRangeMinutes;
        var theme = Theme is "Midnight" or "Violet" ? Theme : "Cyan";
        var metricMotionProfile = MetricMotionProfile switch
        {
            "Readable" or "Balanced" or "Realtime" => MetricMotionProfile,
            "Gentle" => "Readable",
            "Off" or "Smooth" => "Balanced",
            _ => "Balanced",
        };

        var gameOverlay = (GameOverlay ?? GameOverlayPreferences.Default).Normalize();
        if (SchemaVersion <= 3)
        {
            // Before schema 4, Enabled meant "run the automatic detector".  It now
            // means "show manually"; migrate old installs to automatic mode without
            // leaving a permanent HUD on the desktop after an update.
            gameOverlay = gameOverlay with
            {
                Enabled = false,
                AutoStartWithGame = true,
            };
        }

        return new DashboardUserPreferences(
            CurrentSchemaVersion,
            language,
            samplingInterval,
            historyWindow,
            SimulationFallbackEnabled,
            MinimizeToTrayEnabled,
            DesktopNotificationsEnabled,
            StartWithWindowsEnabled,
            AgentIpcEnabled,
            MinimizeToTrayDecisionRemembered,
            theme,
            liveLoadRange,
            gameOverlay,
            metricMotionProfile);
    }

    /// <summary>
    /// Accepts only known local schemas.  Version 1 did not persist every optional
    /// desktop preference, but the record's optional parameters safely supply their
    /// historical defaults before the result is written back as schema 2.
    /// </summary>
    public static bool TryNormalize(
        DashboardUserPreferences? preferences,
        out DashboardUserPreferences normalized)
    {
        normalized = null!;
        if (preferences is null || preferences.SchemaVersion is < 1 or > CurrentSchemaVersion)
        {
            return false;
        }

        normalized = preferences.Normalize();
        return true;
    }
}

public sealed record PreferencesLoadResult(
    DashboardUserPreferences Preferences,
    bool LoadedFromDisk,
    string? Diagnostic = null);

public sealed record PreferencesSaveResult(bool Saved, string? Diagnostic = null);

public sealed class DashboardUserPreferencesStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly string _filePath;

    public DashboardUserPreferencesStore(string? filePath = null)
    {
        _filePath = filePath ?? GetDefaultFilePath();
    }

    public string FilePath => _filePath;

    public PreferencesLoadResult Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return new PreferencesLoadResult(DashboardUserPreferences.Default, false);
            }

            var json = File.ReadAllText(_filePath);
            var preferences = JsonSerializer.Deserialize<DashboardUserPreferences>(
                json,
                SerializerOptions);
            if (!DashboardUserPreferences.TryNormalize(preferences, out var normalized))
            {
                return new PreferencesLoadResult(
                    DashboardUserPreferences.Default,
                    false,
                    "The settings file has an unsupported or missing schema version.");
            }

            return new PreferencesLoadResult(normalized, true);
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or JsonException
            or NotSupportedException)
        {
            return new PreferencesLoadResult(
                DashboardUserPreferences.Default,
                false,
                $"Settings could not be loaded ({exception.GetType().Name}).");
        }
    }

    public PreferencesSaveResult Save(DashboardUserPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);

        var normalized = preferences.Normalize();
        var directory = Path.GetDirectoryName(_filePath);
        if (string.IsNullOrWhiteSpace(directory))
        {
            return new PreferencesSaveResult(false, "The settings path has no parent directory.");
        }

        var temporaryPath = _filePath + ".tmp";
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(
                temporaryPath,
                JsonSerializer.Serialize(normalized, SerializerOptions));
            File.Move(temporaryPath, _filePath, overwrite: true);
            return new PreferencesSaveResult(true);
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or NotSupportedException)
        {
            TryDeleteTemporaryFile(temporaryPath);
            return new PreferencesSaveResult(
                false,
                $"Settings could not be saved ({exception.GetType().Name}).");
        }
    }

    private static string GetDefaultFilePath()
    {
        return ProductDataPaths.LocalFile("settings.json");
    }

    private static void TryDeleteTemporaryFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The original save diagnostic is more useful than a temporary-file cleanup failure.
        }
    }
}
