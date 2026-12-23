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
    string QuickPanelOpaqueHex = "#FC0B1319");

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
            NameZh: "工业示波器",
            NameEn: "LabScope",
            TagZh: "精密仪器",
            TagEn: "Instrument",
            SummaryZh: "4px 锐角 · 示波微格 · 洁净圆环 · 渐变面积",
            SummaryEn: "4px sharp · micro-grid · clean rings · area fill",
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

        // B · 极简磨砂浅色 (ArcticPaper) — TRUE crisp daylight porcelain Light theme
        new(
            Id: "ArcticPaper",
            NameZh: "极简磨砂浅色",
            NameEn: "ArcticPaper",
            TagZh: "亮色办公",
            TagEn: "Light",
            SummaryZh: "10px 柔角 · 瓷白浮卡 · 柔和阴影 · 面积填充",
            SummaryEn: "10px soft · white cards · elevation · area fill",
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
                ["AppBackgroundBrush"] = "#EDF2F7",
                ["SidebarBrush"] = "#E3EAF2",
                ["PanelBrush"] = "#FFFFFF",
                ["PanelDeepBrush"] = "#F8FAFC",
                ["HeaderBrush"] = "#E9EFF6",
                ["InteractiveBrush"] = "#E2E8F0",
                ["HairlineBrush"] = "#CBD5E1",
                ["TextBrush"] = "#0F172A",
                ["MutedBrush"] = "#475569",
                ["DimBrush"] = "#64748B",
                ["AccentBrush"] = "#2563EB",
                ["AccentDimBrush"] = "#DBEAFE",
                ["ActiveTextBrush"] = "#FFFFFF",
                ["MetricTrackBrush"] = "#E2E8F0",
                ["ThermalTrackBrush"] = "#D5DFEB",
                ["PageAltBrush"] = "#F4F7FB",
                ["TableHeaderBrush"] = "#E9EFF6",
                ["InputBrush"] = "#FFFFFF",
                ["SettingsFieldBrush"] = "#FFFFFF",
                ["SettingsOutlineBrush"] = "#B8C5D6",
                ["SettingsHoverOutlineBrush"] = "#64748B",
                ["SettingsForegroundBrush"] = "#0F172A",
                ["SettingsPlaceholderBrush"] = "#64748B",
                ["SubtleHoverBrush"] = "#140F172A",
                ["PowerPillBgBrush"] = "#FEF3C7",
                ["PowerPillBorderBrush"] = "#D97706",
                ["WarningBadgeBgBrush"] = "#FEF3C7",
                ["WarningBadgeBorderBrush"] = "#D97706",
                ["MemoryBadgeBgBrush"] = "#DCFCE7",
                ["MemoryBadgeBorderBrush"] = "#16A34A",
                ["MemoryBadgeFgBrush"] = "#166534",
                ["TooltipBgBrush"] = "#FAFFFFFF",
                ["QuickActiveCpuBgBrush"] = "#EFF6FF",
                ["QuickActiveGpuBgBrush"] = "#F5F3FF",
                ["QuickActiveMemBgBrush"] = "#ECFDF5",
                ["QuickActiveDiskBgBrush"] = "#FFF7ED",
                ["QuickActiveNetBgBrush"] = "#F0F9FF",
            },
            SemanticColors: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["SharedCpuBrush"] = "#1D4ED8",
                ["SharedGpuBrush"] = "#7C3AED",
                ["SharedMemoryBrush"] = "#059669",
                ["SharedDiskBrush"] = "#C2410C",
                ["SharedNetworkBrush"] = "#0369A1",
                ["SharedFanBrush"] = "#BE185D",
                ["SharedPowerBrush"] = "#B45309",
                ["SharedHealthyBrush"] = "#047857",
                ["SharedWarningBrush"] = "#B45309",
                ["SharedCriticalBrush"] = "#DC2626",
                ["SuccessBrush"] = "#047857",
                ["WarningBrush"] = "#B45309",
                ["ErrorBrush"] = "#DC2626",
            },
            QuickPanelBlurredHex: "#F7F8FAFC",
            QuickPanelOpaqueHex: "#FCF8FAFC"),

        // C · 液态玻璃浮层 (FrostGlass) — aurora radial glow + translucent frosted glass panels
        new(
            Id: "FrostGlass",
            NameZh: "液态玻璃浮层",
            NameEn: "FrostGlass",
            TagZh: "现代毛玻璃",
            TagEn: "Glass",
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
            NameZh: "航天仪表舱",
            NameEn: "AeroHUD",
            TagZh: "OLED 战术",
            TagEn: "OLED HUD",
            SummaryZh: "2px 切角 · 准星边框 · 虚线环 · LED 阶梯波",
            SummaryEn: "2px angular · HUD reticles · dashed · LED steps",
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
            NameZh: "终端极客",
            NameEn: "MonoTerm",
            TagZh: "零干扰 TUI",
            TagEn: "Minimal",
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
        "LabScope" or "ArcticPaper" or "FrostGlass" or "AeroHUD" or "MonoTerm" => rawId,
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

        // Apply geometry & elevation tokens
        SetObject("ThemeCardCornerRadius", new CornerRadius(pack.CardCornerRadius), windowResources, app?.Resources);
        SetObject("ThemeControlCornerRadius", new CornerRadius(pack.ControlCornerRadius), windowResources, app?.Resources);
        SetObject("ThemeNavCornerRadius", new CornerRadius(pack.NavCornerRadius), windowResources, app?.Resources);
        SetObject("ThemePanelBorderThickness", new Thickness(pack.PanelBorderWidth), windowResources, app?.Resources);
        SetObject("ThemeCardShadow",
            pack.HasCardShadow
                ? (pack.IsLight
                    ? BoxShadows.Parse("0 2 10 0 #140F172A, 0 1 2 0 #0C0F172A")
                    : BoxShadows.Parse("0 6 24 0 #48000000"))
                : default(BoxShadows),
            windowResources,
            app?.Resources);

        ThemeVisualState.Apply(pack);
        return pack;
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
