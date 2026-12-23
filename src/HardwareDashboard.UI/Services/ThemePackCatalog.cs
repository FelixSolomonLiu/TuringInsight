// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace HardwareDashboard.UI.Services;

public enum ThemeGaugeStyle
{
    ClassicRing = 0,
    TickedRing = 1,
    DashedHudRing = 2,
    TerminalBlockArc = 3,
}

public enum ThemeChartStyle
{
    Line = 0,
    AreaFill = 1,
    SteppedLine = 2,
}

public enum ThemeSurfaceKind
{
    MicroGrid = 0,
    PaperLight = 1,
    AuroraGlass = 2,
    OledBlack = 3,
    FlatTerminal = 4,
    LightPaperClean = 5,
    LightAuroraGlass = 6,
}

public sealed record ThemePackDefinition(
    string Id,
    string NameZh,
    string NameEn,
    string TagZh,
    string TagEn,
    string SummaryZh,
    string SummaryEn,
    bool IsLight,
    ThemeSurfaceKind SurfaceKind,
    ThemeGaugeStyle GaugeStyle,
    ThemeChartStyle ChartStyle,
    bool SegmentedBars,
    double CardCornerRadius,
    double ControlCornerRadius,
    double NavCornerRadius,
    double PanelBorderWidth,
    bool HasCardShadow,
    bool EnableGlowEffects,
    IReadOnlyDictionary<string, string> SurfaceColors,
    IReadOnlyDictionary<string, string> SemanticColors,
    string? BackdropGradientStart = null,
    string? BackdropGradientEnd = null,
    string QuickPanelBlurredHex = "#FA0B1319",
    string QuickPanelOpaqueHex = "#FC0B1319",
    bool UseRoundBarMarker = false,
    byte AreaFillTopAlpha = 0);

/// <summary>
/// Process-wide live visual rendering state for custom Skia controls (backdrop, gauges, meters, charts)
/// so switching themes instantaneously transforms geometry, texture, and drawing personality everywhere.
/// </summary>
public static class ThemeVisualState
{
    public static event EventHandler? Changed;

    public static string CurrentThemeId { get; private set; } = "LabScope";
    public static ThemeSurfaceKind CurrentSurfaceKind { get; private set; } = ThemeSurfaceKind.MicroGrid;
    public static ThemeGaugeStyle CurrentGaugeStyle { get; private set; } = ThemeGaugeStyle.ClassicRing;
    public static ThemeChartStyle CurrentChartStyle { get; private set; } = ThemeChartStyle.AreaFill;
    public static bool CurrentSegmentedBars { get; private set; }
    public static double CurrentCardCornerRadius { get; private set; } = 4d;
    public static double CurrentControlCornerRadius { get; private set; } = 4d;
    public static bool CurrentIsLight { get; private set; }
    public static bool CurrentEnableGlowEffects { get; private set; } = true;
    public static bool CurrentUseRoundBarMarker { get; private set; }
    public static byte CurrentAreaFillTopAlpha { get; private set; }
    public static Color CurrentAccentColor { get; private set; } = Color.Parse("#00D9FF");
    public static Color CurrentHairlineColor { get; private set; } = Color.Parse("#1E3847");
    public static Color CurrentQuickPanelBlurredColor { get; private set; } = Color.Parse("#FA0B1319");
    public static Color CurrentQuickPanelOpaqueColor { get; private set; } = Color.Parse("#FC0B1319");
    public static Color CurrentQuickPanelBorderColor { get; private set; } = Color.Parse("#2B4A5C");

    public static void Apply(ThemePackDefinition pack)
    {
        CurrentThemeId = pack.Id;
        CurrentSurfaceKind = pack.SurfaceKind;
        CurrentGaugeStyle = pack.GaugeStyle;
        CurrentChartStyle = pack.ChartStyle;
        CurrentSegmentedBars = pack.SegmentedBars;
        CurrentCardCornerRadius = pack.CardCornerRadius;
        CurrentControlCornerRadius = pack.ControlCornerRadius;
        CurrentIsLight = pack.IsLight;
        CurrentEnableGlowEffects = pack.EnableGlowEffects;
        CurrentUseRoundBarMarker = pack.UseRoundBarMarker;
        CurrentAreaFillTopAlpha = pack.AreaFillTopAlpha;
        CurrentAccentColor = Color.Parse(pack.SurfaceColors["AccentBrush"]);
        CurrentHairlineColor = Color.Parse(pack.SurfaceColors["HairlineBrush"]);
        CurrentQuickPanelBlurredColor = Color.Parse(pack.QuickPanelBlurredHex);
        CurrentQuickPanelOpaqueColor = Color.Parse(pack.QuickPanelOpaqueHex);
        CurrentQuickPanelBorderColor = Color.Parse(pack.SurfaceColors["HairlineBrush"]);
        Changed?.Invoke(null, EventArgs.Empty);
    }
}

public static class ThemePackCatalog
{
    public const string DefaultId = "LabScope";

    public static IReadOnlyList<ThemePackDefinition> All { get; } =
    [
        // A · 工业示波器 (LabScope) — sharp precision dark hardware lab with subtle micro-grid & ticked dials
        new(
            Id: "LabScope",
            NameZh: "深海青",
            NameEn: "Dark Cyan",
            TagZh: "默认深色",
            TagEn: "Default Dark",
            SummaryZh: "4px 锐角 · 暗色网格 · 洁净圆环 · 渐变面积",
            SummaryEn: "4px sharp · dark grid · clean rings · area fill",
            IsLight: false,
            SurfaceKind: ThemeSurfaceKind.MicroGrid,
            GaugeStyle: ThemeGaugeStyle.ClassicRing,
            ChartStyle: ThemeChartStyle.AreaFill,
            SegmentedBars: false,
            CardCornerRadius: 4,
            ControlCornerRadius: 4,
            NavCornerRadius: 5,
            PanelBorderWidth: 1,
            HasCardShadow: false,
            EnableGlowEffects: true,
            SurfaceColors: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["AppBackgroundBrush"] = "#070C10",
                ["SidebarBrush"] = "#E6080F14",
                ["PanelBrush"] = "#E60B141A",
                ["PanelDeepBrush"] = "#F2091116",
                ["HeaderBrush"] = "#080E12",
                ["InteractiveBrush"] = "#102029",
                ["HairlineBrush"] = "#213B4A",
                ["TextBrush"] = "#E8F4F8",
                ["MutedBrush"] = "#94B3C2",
                ["DimBrush"] = "#8DA8B6",
                ["AccentBrush"] = "#00D9FF",
                ["AccentDimBrush"] = "#123845",
                ["ActiveTextBrush"] = "#061014",
                ["MetricTrackBrush"] = "#162A36",
                ["ThermalTrackBrush"] = "#1A2E39",
                ["PageAltBrush"] = "#0A151B",
                ["TableHeaderBrush"] = "#0A1820",
                ["InputBrush"] = "#080F14",
                ["SettingsFieldBrush"] = "#091218",
                ["SettingsOutlineBrush"] = "#375666",
                ["SettingsHoverOutlineBrush"] = "#6993A8",
                ["SettingsForegroundBrush"] = "#E8F4F8",
                ["SettingsPlaceholderBrush"] = "#7A99A8",
                ["SubtleHoverBrush"] = "#1EFFFFFF",
                ["PowerPillBgBrush"] = "#1A170D",
                ["PowerPillBorderBrush"] = "#66531D",
                ["WarningBadgeBgBrush"] = "#2A2414",
                ["WarningBadgeBorderBrush"] = "#7A5C18",
                ["MemoryBadgeBgBrush"] = "#12261C",
                ["MemoryBadgeBorderBrush"] = "#2E5B42",
                ["MemoryBadgeFgBrush"] = "#8AE8AA",
                ["TooltipBgBrush"] = "#F709141C",
                ["QuickActiveCpuBgBrush"] = "#132A38",
                ["QuickActiveGpuBgBrush"] = "#201733",
                ["QuickActiveMemBgBrush"] = "#122A1E",
                ["QuickActiveDiskBgBrush"] = "#2B1C12",
                ["QuickActiveNetBgBrush"] = "#122238",
            },
            SemanticColors: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["SharedCpuBrush"] = "#00D9FF",
                ["SharedGpuBrush"] = "#B66CFF",
                ["SharedMemoryBrush"] = "#5EF29A",
                ["SharedDiskBrush"] = "#FF8A34",
                ["SharedNetworkBrush"] = "#5CA8FF",
                ["SharedFanBrush"] = "#FF55A8",
                ["SharedPowerBrush"] = "#FFE066",
                ["SharedHealthyBrush"] = "#45E6A8",
                ["SharedWarningBrush"] = "#FFB020",
                ["SharedCriticalBrush"] = "#FF3B5C",
                ["SuccessBrush"] = "#45E6A8",
                ["WarningBrush"] = "#FFB020",
                ["ErrorBrush"] = "#FF3B5C",
            },
            QuickPanelBlurredHex: "#F5091218",
            QuickPanelOpaqueHex: "#FC091218"),

        // B · 冷雾白 (ArcticPaper) — refined frosted cool-slate daylight theme (upgraded!)
        new(
            Id: "ArcticPaper",
            NameZh: "冷雾白",
            NameEn: "Mist Light",
            TagZh: "磨砂浅色",
            TagEn: "Frosted Light",
            SummaryZh: "10px 柔角 · 哑光雾灰 · 护眼高对比 · 轻透面积",
            SummaryEn: "10px soft · anti-glare mist · deep slate · airy fill",
            IsLight: true,
            SurfaceKind: ThemeSurfaceKind.PaperLight,
            GaugeStyle: ThemeGaugeStyle.ClassicRing,
            ChartStyle: ThemeChartStyle.AreaFill,
            SegmentedBars: false,
            CardCornerRadius: 10,
            ControlCornerRadius: 7,
            NavCornerRadius: 10,
            PanelBorderWidth: 1,
            HasCardShadow: true,
            EnableGlowEffects: false,
            SurfaceColors: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["AppBackgroundBrush"] = "#E2E8F0",
                ["SidebarBrush"] = "#D8E0EA",
                ["PanelBrush"] = "#F0F3F7",
                ["PanelDeepBrush"] = "#E8EDF3",
                ["HeaderBrush"] = "#DCE3EC",
                ["InteractiveBrush"] = "#DAE2EC",
                ["HairlineBrush"] = "#C5D0DE",
                ["TextBrush"] = "#162032",
                ["MutedBrush"] = "#415167",
                ["DimBrush"] = "#4E5F75",
                ["AccentBrush"] = "#1F4B99",
                ["AccentDimBrush"] = "#D6E2F5",
                ["ActiveTextBrush"] = "#FFFFFF",
                ["MetricTrackBrush"] = "#DCE3EC",
                ["ThermalTrackBrush"] = "#CED8E4",
                ["PageAltBrush"] = "#EAEEF4",
                ["TableHeaderBrush"] = "#E1E7EF",
                ["InputBrush"] = "#F6F8FB",
                ["SettingsFieldBrush"] = "#F6F8FB",
                ["SettingsOutlineBrush"] = "#B0BECE",
                ["SettingsHoverOutlineBrush"] = "#52647A",
                ["SettingsForegroundBrush"] = "#162032",
                ["SettingsPlaceholderBrush"] = "#52647A",
                ["SubtleHoverBrush"] = "#140F172A",
                ["PowerPillBgBrush"] = "#EFE8D8",
                ["PowerPillBorderBrush"] = "#D2BD93",
                ["WarningBadgeBgBrush"] = "#EFE7D6",
                ["WarningBadgeBorderBrush"] = "#D1BA8C",
                ["MemoryBadgeBgBrush"] = "#DDEBE5",
                ["MemoryBadgeBorderBrush"] = "#9CC2B2",
                ["MemoryBadgeFgBrush"] = "#155742",
                ["TooltipBgBrush"] = "#FAF2F5F9",
                ["QuickActiveCpuBgBrush"] = "#E3EAF6",
                ["QuickActiveGpuBgBrush"] = "#E9E5F4",
                ["QuickActiveMemBgBrush"] = "#DFECE6",
                ["QuickActiveDiskBgBrush"] = "#F0E6DE",
                ["QuickActiveNetBgBrush"] = "#E0ECF3",
                ["LogoTileBgBrush"] = "#263548",
            },
            SemanticColors: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["SharedCpuBrush"] = "#1F4B99",
                ["SharedGpuBrush"] = "#5B3E9E",
                ["SharedMemoryBrush"] = "#14634C",
                ["SharedDiskBrush"] = "#A34314",
                ["SharedNetworkBrush"] = "#0E5B85",
                ["SharedFanBrush"] = "#992E5C",
                ["SharedPowerBrush"] = "#8C4E07",
                ["SharedHealthyBrush"] = "#14634C",
                ["SharedWarningBrush"] = "#8C4E07",
                ["SharedCriticalBrush"] = "#A62630",
                ["SuccessBrush"] = "#14634C",
                ["WarningBrush"] = "#8C4E07",
                ["ErrorBrush"] = "#A62630",
            },
            QuickPanelBlurredHex: "#F7E8EDF3",
            QuickPanelOpaqueHex: "#FCE8EDF3",
            UseRoundBarMarker: true,
            AreaFillTopAlpha: 22),

        // B2 · 纯白 (CloudPaper) — clean crisp daylight theme
        new(
            Id: "CloudPaper",
            NameZh: "纯白",
            NameEn: "Pure Light",
            TagZh: "简约办公",
            TagEn: "Clean Light",
            SummaryZh: "10px 柔角 · 雾白无噪 · 双层柔影 · 轻透面积",
            SummaryEn: "10px soft · pure white · dual shadow · airy fill",
            IsLight: true,
            SurfaceKind: ThemeSurfaceKind.LightPaperClean,
            GaugeStyle: ThemeGaugeStyle.ClassicRing,
            ChartStyle: ThemeChartStyle.AreaFill,
            SegmentedBars: false,
            CardCornerRadius: 10,
            ControlCornerRadius: 7,
            NavCornerRadius: 10,
            PanelBorderWidth: 1,
            HasCardShadow: true,
            EnableGlowEffects: false,
            SurfaceColors: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["AppBackgroundBrush"] = "#F6F8FB",
                ["SidebarBrush"] = "#EEF2F7",
                ["PanelBrush"] = "#FFFFFF",
                ["PanelDeepBrush"] = "#FAFBFD",
                ["HeaderBrush"] = "#F2F5F9",
                ["InteractiveBrush"] = "#E8EEF5",
                ["HairlineBrush"] = "#E2E8F0",
                ["TextBrush"] = "#0F172A",
                ["MutedBrush"] = "#475569",
                ["DimBrush"] = "#64748B",
                ["AccentBrush"] = "#2563EB",
                ["AccentDimBrush"] = "#EFF6FF",
                ["ActiveTextBrush"] = "#FFFFFF",
                ["MetricTrackBrush"] = "#EDF1F7",
                ["ThermalTrackBrush"] = "#E2E8F0",
                ["PageAltBrush"] = "#F8FAFC",
                ["TableHeaderBrush"] = "#F1F5F9",
                ["InputBrush"] = "#FFFFFF",
                ["SettingsFieldBrush"] = "#FFFFFF",
                ["SettingsOutlineBrush"] = "#CBD5E1",
                ["SettingsHoverOutlineBrush"] = "#64748B",
                ["SettingsForegroundBrush"] = "#0F172A",
                ["SettingsPlaceholderBrush"] = "#64748B",
                ["SubtleHoverBrush"] = "#0F0F172A",
                ["PowerPillBgBrush"] = "#FFFBEB",
                ["PowerPillBorderBrush"] = "#FCD34D",
                ["WarningBadgeBgBrush"] = "#FFFBEB",
                ["WarningBadgeBorderBrush"] = "#FCD34D",
                ["MemoryBadgeBgBrush"] = "#ECFDF5",
                ["MemoryBadgeBorderBrush"] = "#6EE7B7",
                ["MemoryBadgeFgBrush"] = "#047857",
                ["TooltipBgBrush"] = "#FCFFFFFF",
                ["QuickActiveCpuBgBrush"] = "#EFF6FF",
                ["QuickActiveGpuBgBrush"] = "#F5F3FF",
                ["QuickActiveMemBgBrush"] = "#ECFDF5",
                ["QuickActiveDiskBgBrush"] = "#FFF7ED",
                ["QuickActiveNetBgBrush"] = "#F0F9FF",
                ["LogoTileBgBrush"] = "#0F172A",
            },
            SemanticColors: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["SharedCpuBrush"] = "#2563EB",
                ["SharedGpuBrush"] = "#7C3AED",
                ["SharedMemoryBrush"] = "#059669",
                ["SharedDiskBrush"] = "#EA580C",
                ["SharedNetworkBrush"] = "#0284C7",
                ["SharedFanBrush"] = "#DB2777",
                ["SharedPowerBrush"] = "#D97706",
                ["SharedHealthyBrush"] = "#059669",
                ["SharedWarningBrush"] = "#D97706",
                ["SharedCriticalBrush"] = "#DC2626",
                ["SuccessBrush"] = "#059669",
                ["WarningBrush"] = "#D97706",
                ["ErrorBrush"] = "#DC2626",
            },
            QuickPanelBlurredHex: "#F8F8FAFC",
            QuickPanelOpaqueHex: "#FCF8FAFC",
            UseRoundBarMarker: true,
            AreaFillTopAlpha: 34),

        // B3 · 冰晶磨砂 (IceGlass) — macOS translucent aurora frosted daylight glass
        new(
            Id: "IceGlass",
            NameZh: "浅蓝玻璃",
            NameEn: "Sky Glass",
            TagZh: "通透浅色",
            TagEn: "Airy Glass",
            SummaryZh: "14px 圆角 · 浅彩透底 · 冰白玻璃 · 轻透面积",
            SummaryEn: "14px round · pastel glass · frosted white · airy fill",
            IsLight: true,
            SurfaceKind: ThemeSurfaceKind.LightAuroraGlass,
            GaugeStyle: ThemeGaugeStyle.ClassicRing,
            ChartStyle: ThemeChartStyle.AreaFill,
            SegmentedBars: false,
            CardCornerRadius: 14,
            ControlCornerRadius: 9,
            NavCornerRadius: 12,
            PanelBorderWidth: 1,
            HasCardShadow: true,
            EnableGlowEffects: false,
            SurfaceColors: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["AppBackgroundBrush"] = "#EEF5FF",
                ["SidebarBrush"] = "#B8F1F6FE",
                ["PanelBrush"] = "#D4FFFFFF",
                ["PanelDeepBrush"] = "#E6FFFFFF",
                ["HeaderBrush"] = "#BCF3F6FF",
                ["InteractiveBrush"] = "#E0E8F2FC",
                ["HairlineBrush"] = "#CFE0F5",
                ["TextBrush"] = "#0F172A",
                ["MutedBrush"] = "#475569",
                ["DimBrush"] = "#5B6B82",
                ["AccentBrush"] = "#0284C7",
                ["AccentDimBrush"] = "#E0F2FE",
                ["ActiveTextBrush"] = "#FFFFFF",
                ["MetricTrackBrush"] = "#DCE7F5",
                ["ThermalTrackBrush"] = "#D2E0F2",
                ["PageAltBrush"] = "#C8F5F8FF",
                ["TableHeaderBrush"] = "#CCEBF2FC",
                ["InputBrush"] = "#E6FFFFFF",
                ["SettingsFieldBrush"] = "#E6FFFFFF",
                ["SettingsOutlineBrush"] = "#BFD3EB",
                ["SettingsHoverOutlineBrush"] = "#0284C7",
                ["SettingsForegroundBrush"] = "#0F172A",
                ["SettingsPlaceholderBrush"] = "#5B6B82",
                ["SubtleHoverBrush"] = "#140284C7",
                ["PowerPillBgBrush"] = "#FFF7ED",
                ["PowerPillBorderBrush"] = "#FDBA74",
                ["WarningBadgeBgBrush"] = "#FFF7ED",
                ["WarningBadgeBorderBrush"] = "#FDBA74",
                ["MemoryBadgeBgBrush"] = "#E6FBF7",
                ["MemoryBadgeBorderBrush"] = "#5EEAD4",
                ["MemoryBadgeFgBrush"] = "#0F766E",
                ["TooltipBgBrush"] = "#F5FFFFFF",
                ["QuickActiveCpuBgBrush"] = "#E0F2FE",
                ["QuickActiveGpuBgBrush"] = "#F3E8FF",
                ["QuickActiveMemBgBrush"] = "#CCFBF1",
                ["QuickActiveDiskBgBrush"] = "#FFEDD5",
                ["QuickActiveNetBgBrush"] = "#DBEAFE",
                ["LogoTileBgBrush"] = "#0C2447",
            },
            SemanticColors: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["SharedCpuBrush"] = "#0284C7",
                ["SharedGpuBrush"] = "#7C3AED",
                ["SharedMemoryBrush"] = "#0D9488",
                ["SharedDiskBrush"] = "#EA580C",
                ["SharedNetworkBrush"] = "#2563EB",
                ["SharedFanBrush"] = "#DB2777",
                ["SharedPowerBrush"] = "#C2410C",
                ["SharedHealthyBrush"] = "#0D9488",
                ["SharedWarningBrush"] = "#D97706",
                ["SharedCriticalBrush"] = "#DC2626",
                ["SuccessBrush"] = "#0D9488",
                ["WarningBrush"] = "#D97706",
                ["ErrorBrush"] = "#DC2626",
            },
            BackdropGradientStart: "#EEF5FF",
            BackdropGradientEnd: "#ECFDF7",
            QuickPanelBlurredHex: "#ECF4F8FF",
            QuickPanelOpaqueHex: "#FAF4F8FF",
            UseRoundBarMarker: true,
            AreaFillTopAlpha: 40),

        // C · 液态玻璃浮层 (FrostGlass) — aurora radial glow + translucent frosted glass panels
        new(
            Id: "FrostGlass",
            NameZh: "深蓝玻璃",
            NameEn: "Night Glass",
            TagZh: "极光暗色",
            TagEn: "Dark Glass",
            SummaryZh: "14px 圆角 · 极光透底 · 柔光面积",
            SummaryEn: "14px round · aurora glass · soft glow",
            IsLight: false,
            SurfaceKind: ThemeSurfaceKind.AuroraGlass,
            GaugeStyle: ThemeGaugeStyle.ClassicRing,
            ChartStyle: ThemeChartStyle.AreaFill,
            SegmentedBars: false,
            CardCornerRadius: 14,
            ControlCornerRadius: 9,
            NavCornerRadius: 12,
            PanelBorderWidth: 1,
            HasCardShadow: true,
            EnableGlowEffects: true,
            SurfaceColors: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["AppBackgroundBrush"] = "#0B1226",
                ["SidebarBrush"] = "#88101A36",
                ["PanelBrush"] = "#AE162445",
                ["PanelDeepBrush"] = "#CC121D38",
                ["HeaderBrush"] = "#880F1830",
                ["InteractiveBrush"] = "#B8223661",
                ["HairlineBrush"] = "#667DA4DB",
                ["TextBrush"] = "#F2F7FF",
                ["MutedBrush"] = "#B5C9E8",
                ["DimBrush"] = "#A7BCE0",
                ["AccentBrush"] = "#9D8BFF",
                ["AccentDimBrush"] = "#663B328A",
                ["ActiveTextBrush"] = "#FFFFFF",
                ["MetricTrackBrush"] = "#40314975",
                ["ThermalTrackBrush"] = "#44385282",
                ["PageAltBrush"] = "#90142140",
                ["TableHeaderBrush"] = "#B01B2C52",
                ["InputBrush"] = "#99101A33",
                ["SettingsFieldBrush"] = "#B0121D3B",
                ["SettingsOutlineBrush"] = "#667BA2DB",
                ["SettingsHoverOutlineBrush"] = "#A6AEC8F5",
                ["SettingsForegroundBrush"] = "#F2F7FF",
                ["SettingsPlaceholderBrush"] = "#96AFD6",
                ["SubtleHoverBrush"] = "#26FFFFFF",
                ["PowerPillBgBrush"] = "#403D3112",
                ["PowerPillBorderBrush"] = "#88F5C84B",
                ["WarningBadgeBgBrush"] = "#483A280E",
                ["WarningBadgeBorderBrush"] = "#88F0B43E",
                ["MemoryBadgeBgBrush"] = "#401A4235",
                ["MemoryBadgeBorderBrush"] = "#805CE6AA",
                ["MemoryBadgeFgBrush"] = "#9EF5CC",
                ["TooltipBgBrush"] = "#EA121D38",
                ["QuickActiveCpuBgBrush"] = "#80153A5E",
                ["QuickActiveGpuBgBrush"] = "#8034215E",
                ["QuickActiveMemBgBrush"] = "#80154037",
                ["QuickActiveDiskBgBrush"] = "#804A2A1A",
                ["QuickActiveNetBgBrush"] = "#8018335C",
            },
            SemanticColors: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["SharedCpuBrush"] = "#46E3FF",
                ["SharedGpuBrush"] = "#D088FF",
                ["SharedMemoryBrush"] = "#62F5B8",
                ["SharedDiskBrush"] = "#FFAA5E",
                ["SharedNetworkBrush"] = "#73BCFF",
                ["SharedFanBrush"] = "#FF7AC2",
                ["SharedPowerBrush"] = "#FFE378",
                ["SharedHealthyBrush"] = "#56EBAC",
                ["SharedWarningBrush"] = "#FFC34A",
                ["SharedCriticalBrush"] = "#FF5C78",
                ["SuccessBrush"] = "#56EBAC",
                ["WarningBrush"] = "#FFC34A",
                ["ErrorBrush"] = "#FF5C78",
            },
            BackdropGradientStart: "#081229",
            BackdropGradientEnd: "#1F113B",
            QuickPanelBlurredHex: "#E314203E",
            QuickPanelOpaqueHex: "#F814203E"),

        // D · 航天仪表舱 (AeroHUD) — pure OLED pitch-black tactical cockpit with amber reticle brackets
        new(
            Id: "AeroHUD",
            NameZh: "曜石黑",
            NameEn: "OLED Amber",
            TagZh: "纯黑高对比",
            TagEn: "Pure Black",
            SummaryZh: "2px 锐角 · 纯黑底色 · 虚线圆环 · 分段阶梯波",
            SummaryEn: "2px angular · OLED black · dashed · LED steps",
            IsLight: false,
            SurfaceKind: ThemeSurfaceKind.OledBlack,
            GaugeStyle: ThemeGaugeStyle.DashedHudRing,
            ChartStyle: ThemeChartStyle.SteppedLine,
            SegmentedBars: true,
            CardCornerRadius: 2,
            ControlCornerRadius: 2,
            NavCornerRadius: 2,
            PanelBorderWidth: 1,
            HasCardShadow: false,
            EnableGlowEffects: true,
            SurfaceColors: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["AppBackgroundBrush"] = "#000000",
                ["SidebarBrush"] = "#030406",
                ["PanelBrush"] = "#05080B",
                ["PanelDeepBrush"] = "#030508",
                ["HeaderBrush"] = "#020305",
                ["InteractiveBrush"] = "#12171D",
                ["HairlineBrush"] = "#333D48",
                ["TextBrush"] = "#FFF2D6",
                ["MutedBrush"] = "#C2AE84",
                ["DimBrush"] = "#A89772",
                ["AccentBrush"] = "#FFBE38",
                ["AccentDimBrush"] = "#3B2B08",
                ["ActiveTextBrush"] = "#0A0700",
                ["MetricTrackBrush"] = "#1B2026",
                ["ThermalTrackBrush"] = "#21262E",
                ["PageAltBrush"] = "#040608",
                ["TableHeaderBrush"] = "#0A0E12",
                ["InputBrush"] = "#020305",
                ["SettingsFieldBrush"] = "#040608",
                ["SettingsOutlineBrush"] = "#4D4836",
                ["SettingsHoverOutlineBrush"] = "#FFBE38",
                ["SettingsForegroundBrush"] = "#FFF2D6",
                ["SettingsPlaceholderBrush"] = "#8F8163",
                ["SubtleHoverBrush"] = "#24FFBE38",
                ["PowerPillBgBrush"] = "#241B05",
                ["PowerPillBorderBrush"] = "#8F6A14",
                ["WarningBadgeBgBrush"] = "#2B2006",
                ["WarningBadgeBorderBrush"] = "#A67B17",
                ["MemoryBadgeBgBrush"] = "#0C2112",
                ["MemoryBadgeBorderBrush"] = "#2C6E3B",
                ["MemoryBadgeFgBrush"] = "#7DFF94",
                ["TooltipBgBrush"] = "#FA040608",
                ["QuickActiveCpuBgBrush"] = "#261E07",
                ["QuickActiveGpuBgBrush"] = "#06232B",
                ["QuickActiveMemBgBrush"] = "#0B2611",
                ["QuickActiveDiskBgBrush"] = "#291408",
                ["QuickActiveNetBgBrush"] = "#081C2E",
            },
            SemanticColors: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["SharedCpuBrush"] = "#FFBE38",
                ["SharedGpuBrush"] = "#00E5FF",
                ["SharedMemoryBrush"] = "#6EFF82",
                ["SharedDiskBrush"] = "#FF6E2E",
                ["SharedNetworkBrush"] = "#56BAFF",
                ["SharedFanBrush"] = "#FF4FA3",
                ["SharedPowerBrush"] = "#FFE766",
                ["SharedHealthyBrush"] = "#58F296",
                ["SharedWarningBrush"] = "#FFBE38",
                ["SharedCriticalBrush"] = "#FF3D5A",
                ["SuccessBrush"] = "#58F296",
                ["WarningBrush"] = "#FFBE38",
                ["ErrorBrush"] = "#FF3D5A",
            },
            QuickPanelBlurredHex: "#FA030507",
            QuickPanelOpaqueHex: "#FE030507"),

        // E · 终端极客 (MonoTerm) — 0px square calm phosphor-green engineering TUI with dot-matrix
        new(
            Id: "MonoTerm",
            NameZh: "极简灰",
            NameEn: "Terminal",
            TagZh: "直角素色",
            TagEn: "Minimal Flat",
            SummaryZh: "0px 直角 · 点阵底纹 · 方块格 · 素色阶梯波",
            SummaryEn: "0px square · dot-matrix · blocks · calm TUI",
            IsLight: false,
            SurfaceKind: ThemeSurfaceKind.FlatTerminal,
            GaugeStyle: ThemeGaugeStyle.TerminalBlockArc,
            ChartStyle: ThemeChartStyle.SteppedLine,
            SegmentedBars: true,
            CardCornerRadius: 0,
            ControlCornerRadius: 0,
            NavCornerRadius: 0,
            PanelBorderWidth: 1,
            HasCardShadow: false,
            EnableGlowEffects: false,
            SurfaceColors: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["AppBackgroundBrush"] = "#111316",
                ["SidebarBrush"] = "#0E1012",
                ["PanelBrush"] = "#16191D",
                ["PanelDeepBrush"] = "#13161A",
                ["HeaderBrush"] = "#0F1114",
                ["InteractiveBrush"] = "#21262D",
                ["HairlineBrush"] = "#333A42",
                ["TextBrush"] = "#E3E8EE",
                ["MutedBrush"] = "#95A2B0",
                ["DimBrush"] = "#8491A0",
                ["AccentBrush"] = "#5CE08B",
                ["AccentDimBrush"] = "#1B3626",
                ["ActiveTextBrush"] = "#09140D",
                ["MetricTrackBrush"] = "#272D34",
                ["ThermalTrackBrush"] = "#2D343C",
                ["PageAltBrush"] = "#14171B",
                ["TableHeaderBrush"] = "#1A1E23",
                ["InputBrush"] = "#101215",
                ["SettingsFieldBrush"] = "#111417",
                ["SettingsOutlineBrush"] = "#3E4752",
                ["SettingsHoverOutlineBrush"] = "#5CE08B",
                ["SettingsForegroundBrush"] = "#E3E8EE",
                ["SettingsPlaceholderBrush"] = "#737F8D",
                ["SubtleHoverBrush"] = "#1A5CE08B",
                ["PowerPillBgBrush"] = "#1B1E1A",
                ["PowerPillBorderBrush"] = "#4F5A45",
                ["WarningBadgeBgBrush"] = "#242119",
                ["WarningBadgeBorderBrush"] = "#6D6242",
                ["MemoryBadgeBgBrush"] = "#18241C",
                ["MemoryBadgeBorderBrush"] = "#386347",
                ["MemoryBadgeFgBrush"] = "#7FE8A2",
                ["TooltipBgBrush"] = "#FA13161A",
                ["QuickActiveCpuBgBrush"] = "#16261C",
                ["QuickActiveGpuBgBrush"] = "#1E242B",
                ["QuickActiveMemBgBrush"] = "#22272D",
                ["QuickActiveDiskBgBrush"] = "#26231A",
                ["QuickActiveNetBgBrush"] = "#1A242C",
            },
            SemanticColors: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["SharedCpuBrush"] = "#5CE08B",
                ["SharedGpuBrush"] = "#9FB2C6",
                ["SharedMemoryBrush"] = "#C9D4E0",
                ["SharedDiskBrush"] = "#D6BC82",
                ["SharedNetworkBrush"] = "#84ACC9",
                ["SharedFanBrush"] = "#9FB2C6",
                ["SharedPowerBrush"] = "#D6BC82",
                ["SharedHealthyBrush"] = "#5CE08B",
                ["SharedWarningBrush"] = "#E3B857",
                ["SharedCriticalBrush"] = "#EB6573",
                ["SuccessBrush"] = "#5CE08B",
                ["WarningBrush"] = "#E3B857",
                ["ErrorBrush"] = "#EB6573",
            },
            QuickPanelBlurredHex: "#FA13161A",
            QuickPanelOpaqueHex: "#FC13161A"),
    ];

    public static string NormalizeId(string? rawId) => rawId switch
    {
        "LabScope" or "ArcticPaper" or "CloudPaper" or "IceGlass" or "FrostGlass" or "AeroHUD" or "MonoTerm" => rawId,
        "Cyan" => "LabScope",
        "Midnight" => "FrostGlass",
        "Violet" => "AeroHUD",
        _ => DefaultId,
    };

    public static ThemePackDefinition Get(string? rawId)
    {
        var id = NormalizeId(rawId);
        return All.First(t => string.Equals(t.Id, id, StringComparison.Ordinal));
    }

    public static ThemePackDefinition Apply(string? rawId, IResourceDictionary? windowResources = null)
    {
        var pack = Get(rawId);
        var app = Avalonia.Application.Current;

        // Switch Avalonia Fluent ThemeVariant so native menus, scrollbars, and popups match light/dark!
        if (app is not null)
        {
            app.RequestedThemeVariant = pack.IsLight ? ThemeVariant.Light : ThemeVariant.Dark;
        }

        // Apply surface brushes (including SettingsControls & Quick/Taskbar badges)
        foreach (var (key, hex) in pack.SurfaceColors)
        {
            SetBrush(key, hex, windowResources, app?.Resources);
        }

        // Optional rich aurora gradient backdrop for FrostGlass
        if (pack.BackdropGradientStart is not null && pack.BackdropGradientEnd is not null)
        {
            var gradient = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = new GradientStops
                {
                    new(Color.Parse(pack.BackdropGradientStart), 0),
                    new(Color.Parse(pack.BackdropGradientEnd), 1),
                },
            };
            SetObject("AppBackgroundBrush", gradient, windowResources, app?.Resources);
        }

        // Apply semantic hardware palette + legacy window aliases so EVERY window stays 100% synchronized!
        foreach (var (key, hex) in pack.SemanticColors)
        {
            SetBrush(key, hex, windowResources, app?.Resources);
        }

        var sem = pack.SemanticColors;
        SetBrush("CpuBrush", sem["SharedCpuBrush"], windowResources, app?.Resources);
        SetBrush("GpuBrush", sem["SharedGpuBrush"], windowResources, app?.Resources);
        SetBrush("MemoryBrush", sem["SharedMemoryBrush"], windowResources, app?.Resources);
        SetBrush("DiskActivityBrush", sem["SharedDiskBrush"], windowResources, app?.Resources);
        SetBrush("DiskReadBrush", sem["SharedDiskBrush"], windowResources, app?.Resources);
        SetBrush("DiskWriteBrush", sem["SharedDiskBrush"], windowResources, app?.Resources);
        SetBrush("NetworkReceiveBrush", sem["SharedNetworkBrush"], windowResources, app?.Resources);
        SetBrush("NetworkTransmitBrush", sem["SharedNetworkBrush"], windowResources, app?.Resources);
        SetBrush("FanBrush", sem["SharedFanBrush"], windowResources, app?.Resources);
        SetBrush("PowerBrush", sem["SharedPowerBrush"], windowResources, app?.Resources);
        SetBrush("VioletBrush", sem["SharedGpuBrush"], windowResources, app?.Resources);
        SetBrush("FrameBrush", pack.IsLight ? "#0F172A" : "#F4F7FB", windowResources, app?.Resources);
        SetBrush("NoDataBrush", pack.IsLight ? "#64748B" : "#718590", windowResources, app?.Resources);

        // Ensure LogoTileBgBrush defaults gracefully to InteractiveBrush on dark themes that omit it
        if (!pack.SurfaceColors.ContainsKey("LogoTileBgBrush"))
        {
            SetBrush("LogoTileBgBrush", pack.SurfaceColors["InteractiveBrush"], windowResources, app?.Resources);
        }

        // Apply geometry & elevation tokens
        SetObject("ThemeCardCornerRadius", new CornerRadius(pack.CardCornerRadius), windowResources, app?.Resources);
        SetObject("ThemeControlCornerRadius", new CornerRadius(pack.ControlCornerRadius), windowResources, app?.Resources);
        SetObject("ThemeNavCornerRadius", new CornerRadius(pack.NavCornerRadius), windowResources, app?.Resources);
        SetObject("ThemePanelBorderThickness", new Thickness(pack.PanelBorderWidth), windowResources, app?.Resources);
        SetObject("ThemeCardShadow",
            pack.HasCardShadow
                ? pack.SurfaceKind switch
                {
                    ThemeSurfaceKind.PaperLight => BoxShadows.Parse("0 1 2 0 #100F172A, 0 6 16 0 #0A0F172A"),
                    ThemeSurfaceKind.LightPaperClean => BoxShadows.Parse("0 1 3 0 #0D0F172A, 0 8 24 0 #0A0F172A"),
                    ThemeSurfaceKind.LightAuroraGlass => BoxShadows.Parse("0 2 8 0 #121E3A8A, 0 10 28 0 #121E3A8A"),
                    _ => pack.IsLight
                        ? BoxShadows.Parse("0 2 10 0 #140F172A, 0 1 2 0 #0C0F172A")
                        : BoxShadows.Parse("0 6 24 0 #48000000"),
                }
                : default(BoxShadows),
            windowResources,
            app?.Resources);

        // QuickOverview active card shadows: subtle neutral elevation on Light themes (no neon cyan leak!)
        SetQuickActiveShadow("QuickActiveCpuShadow", sem["SharedCpuBrush"], pack, windowResources, app?.Resources);
        SetQuickActiveShadow("QuickActiveGpuShadow", sem["SharedGpuBrush"], pack, windowResources, app?.Resources);
        SetQuickActiveShadow("QuickActiveMemShadow", sem["SharedMemoryBrush"], pack, windowResources, app?.Resources);
        SetQuickActiveShadow("QuickActiveDiskShadow", sem["SharedDiskBrush"], pack, windowResources, app?.Resources);
        SetQuickActiveShadow("QuickActiveNetShadow", sem["SharedNetworkBrush"], pack, windowResources, app?.Resources);

        ThemeVisualState.Apply(pack);
        return pack;
    }

    private static void SetQuickActiveShadow(string key, string colorHex, ThemePackDefinition pack, IResourceDictionary? windowRes, IResourceDictionary? appRes)
    {
        BoxShadows shadow;
        if (pack.IsLight)
        {
            var c = Color.Parse(colorHex);
            shadow = BoxShadows.Parse($"0 2 10 0 #1C{c.R:X2}{c.G:X2}{c.B:X2}");
        }
        else if (pack.EnableGlowEffects)
        {
            var c = Color.Parse(colorHex);
            shadow = BoxShadows.Parse($"0 0 14 0 #44{c.R:X2}{c.G:X2}{c.B:X2}");
        }
        else
        {
            shadow = default;
        }
        SetObject(key, shadow, windowRes, appRes);
    }

    private static void SetBrush(string key, string hex, IResourceDictionary? windowRes, IResourceDictionary? appRes)
    {
        var parsed = Color.Parse(hex);
        if (windowRes is not null)
        {
            if (windowRes.TryGetValue(key, out var existing) && existing is SolidColorBrush wb)
            {
                wb.Color = parsed;
            }
            else
            {
                windowRes[key] = new SolidColorBrush(parsed);
            }
        }

        if (appRes is not null)
        {
            if (appRes.TryGetValue(key, out var existing) && existing is SolidColorBrush ab)
            {
                ab.Color = parsed;
            }
            else
            {
                appRes[key] = new SolidColorBrush(parsed);
            }
        }
    }

    private static void SetObject(string key, object value, IResourceDictionary? windowRes, IResourceDictionary? appRes)
    {
        if (windowRes is not null)
        {
            windowRes[key] = value;
        }

        if (appRes is not null)
        {
            appRes[key] = value;
        }
    }
}
