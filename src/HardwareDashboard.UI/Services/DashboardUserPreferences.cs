// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;

namespace HardwareDashboard.UI.Services;

public sealed record QuickOverviewPreferences(
    bool Enabled = true,
    bool EdgeDockEnabled = true,
    bool HoverExpandEnabled = true,
    bool AutoCollapseEnabled = true,
    bool Pinned = false,
    string Edge = "Right",
    double EdgeOffset = 0.18,
    bool AllowDuringGame = false,
    string Shortcut = "CtrlShiftSpace",
    string Layout = "Compact",
    string EdgeHandleStyle = "LightSeam",
    bool ShowExtraMetrics = true,
    int HoverDelayMilliseconds = 600,
    bool ShowMemoryTopProcesses = true,
    bool MemoryTopProcessesExpanded = false,
    int MemoryTopProcessCount = 5,
    bool GroupMemoryTopProcessesByName = true,
    string MemoryTopProcessMetric = "WorkingSet",
    bool TrendExpanded = true,
    double TrendHeight = 186d,
    string MemoryTopProcessBarScale = "UsedShare",
    string EnergyTrackingScope = "Session",
    double PanelWidth = 640d)
{
    public static QuickOverviewPreferences Default { get; } = new();

    public QuickOverviewPreferences Normalize() => this with
    {
        HoverDelayMilliseconds = HoverDelayMilliseconds is 300 or 600 or 1000 or 1500 ? HoverDelayMilliseconds : 600,
        Edge = Edge is "Left" or "Top" ? Edge : "Right",
        EdgeOffset = double.IsFinite(EdgeOffset) ? Math.Clamp(EdgeOffset, 0d, 1d) : 0.18,
        Pinned = Enabled && Pinned,
        Shortcut = Shortcut is "CtrlAltSpace" ? Shortcut : "CtrlShiftSpace",
        Layout = Layout is "TrendFirst" ? "TrendFirst" : "Compact",
        EdgeHandleStyle = EdgeHandleStyle is "ContourTab" ? "ContourTab" : "LightSeam",
        MemoryTopProcessCount = MemoryTopProcessCount is 3 or 5 or 8 or 10 ? MemoryTopProcessCount : 5,
        MemoryTopProcessMetric = MemoryTopProcessMetric is "PrivateBytes" ? "PrivateBytes" : "WorkingSet",
        TrendHeight = double.IsFinite(TrendHeight) ? Math.Clamp(Math.Round(TrendHeight), 120d, 340d) : 186d,
        MemoryTopProcessBarScale = MemoryTopProcessBarScale is "TotalShare" or "RelativeTop1"
            ? MemoryTopProcessBarScale
            : "UsedShare",
        EnergyTrackingScope = EnergyTrackingScope is "Daily" ? "Daily" : "Session",
        PanelWidth = double.IsFinite(PanelWidth) ? Math.Clamp(Math.Round(PanelWidth), 440d, 1080d) : 640d,
    };
}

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
    bool ShowMemoryDataRate = true,
    string IncludedProcesses = "",
    string ExcludedProcesses = "",
    bool ShowVram = false,
    bool ShowFrameTimeGraph = false,
    bool ExcludeFromCapture = false,
    bool ShowPresentMode = true,
    string ModuleOrder = "Frame,Cpu,Gpu,Memory",
    bool EnableRtssBridge = false)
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
        ShowMemoryDataRate,
        NormalizeProcessList(IncludedProcesses),
        NormalizeProcessList(ExcludedProcesses),
        ShowVram,
        ShowFrameTimeGraph,
        ExcludeFromCapture,
        ShowPresentMode,
        NormalizeModuleOrder(ModuleOrder),
        EnableRtssBridge);

    public static string NormalizeModuleOrder(string? raw)
    {
        string[] canonical = ["Frame", "Cpu", "Gpu", "Memory"];
        var ordered = new List<string>(4);
        if (!string.IsNullOrWhiteSpace(raw))
        {
            foreach (var token in raw.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var match = token.ToUpperInvariant() switch
                {
                    "FRAME" or "FPS" => "Frame",
                    "CPU" => "Cpu",
                    "GPU" => "Gpu",
                    "MEMORY" or "RAM" => "Memory",
                    _ => null,
                };
                if (match is not null && !ordered.Contains(match, StringComparer.Ordinal))
                {
                    ordered.Add(match);
                }
            }
        }
        foreach (var item in canonical)
        {
            if (!ordered.Contains(item, StringComparer.Ordinal))
            {
                ordered.Add(item);
            }
        }
        return string.Join(",", ordered);
    }

    /// <summary>Empty inclusion list means any foreground application that has
    /// confirmed real PresentMon frames; exclusions always win.</summary>
    public bool IsProcessEligible(string processName)
    {
        var candidate = NormalizeProcessToken(processName);
        if (candidate.Length == 0)
        {
            return false;
        }

        var excluded = ParseProcessList(ExcludedProcesses);
        if (excluded.Contains(candidate, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        var included = ParseProcessList(IncludedProcesses);
        return included.Count == 0 || included.Contains(candidate, StringComparer.OrdinalIgnoreCase);
    }

    private static string NormalizeProcessList(string? source) => string.Join(
        ", ",
        ParseProcessList(source).Distinct(StringComparer.OrdinalIgnoreCase).Take(32));

    private static IReadOnlyList<string> ParseProcessList(string? source) =>
        (source ?? string.Empty)
            .Split([',', ';', '\r', '\n', '\t', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(NormalizeProcessToken)
            .Where(static token => token.Length is > 0 and <= 96)
            .ToArray();

    internal static string NormalizeProcessToken(string? processName)
    {
        var value = Path.GetFileName(processName?.Trim() ?? string.Empty);
        return value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? value[..^4]
            : value;
    }
}

public sealed record GameHudProcessProfile(string ProcessName, bool DisplayEnabled, GameOverlayPreferences Appearance)
{
    internal static IReadOnlyList<GameHudProcessProfile> NormalizeAll(IReadOnlyList<GameHudProcessProfile>? profiles) =>
        (profiles ?? [])
        .Where(static profile => profile is not null)
        .Select(static profile => profile with
        {
            ProcessName = GameOverlayPreferences.NormalizeProcessToken(profile.ProcessName),
            Appearance = (profile.Appearance ?? GameOverlayPreferences.Default).Normalize() with
            {
                Enabled = false,
                SetupCompleted = false,
                IncludedProcesses = string.Empty,
                ExcludedProcesses = string.Empty,
            },
        })
        .Where(static profile => profile.ProcessName.Length is > 0 and <= 96)
        .DistinctBy(static profile => profile.ProcessName, StringComparer.OrdinalIgnoreCase)
        .Take(32)
        .ToArray();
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
    string Theme = "LabScope",
    int LiveLoadRangeMinutes = 5,
    GameOverlayPreferences? GameOverlay = null,
    string MetricMotionProfile = "Balanced",
    QuickOverviewPreferences? QuickOverview = null,
    IReadOnlyList<GameHudProcessProfile>? GameHudProfiles = null,
    int PersistentHistoryRetentionDays = 30,
    bool UseLightweightDaemon = false)
{
    public const int CurrentSchemaVersion = 8;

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
            "LabScope",
            5,
            GameOverlayPreferences.Default,
            "Balanced",
            QuickOverviewPreferences.Default,
            null,
            30,
            false);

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
        var theme = ThemePackCatalog.NormalizeId(Theme);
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

        var gameHudProfiles = GameHudProcessProfile.NormalizeAll(GameHudProfiles);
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
            metricMotionProfile,
            (QuickOverview ?? QuickOverviewPreferences.Default).Normalize(),
            gameHudProfiles.Count == 0 ? null : gameHudProfiles,
            PersistentHistoryRetentionDays is 7 or 14 ? PersistentHistoryRetentionDays : 30,
            UseLightweightDaemon);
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
