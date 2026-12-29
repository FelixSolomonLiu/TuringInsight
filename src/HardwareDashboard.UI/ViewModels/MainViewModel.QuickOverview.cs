// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HardwareDashboard.Overlay.Controls;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.UI.ViewModels;

public sealed partial class QuickOverviewMemoryProcessItemViewModel : ObservableObject
{
    [ObservableProperty] private int _rank;
    [ObservableProperty] private string _displayName = string.Empty;
    [ObservableProperty] private string _sizeText = string.Empty;
    [ObservableProperty] private string _percentText = string.Empty;
    [ObservableProperty] private double _percentValue;
    [ObservableProperty] private string _detailTooltip = string.Empty;
    [ObservableProperty] private string? _executablePath;
    [ObservableProperty] private int _primaryProcessId;
    [ObservableProperty] private IBrush _barBrush = Brushes.Transparent;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIcon))]
    [NotifyPropertyChangedFor(nameof(HasNoIcon))]
    private Bitmap? _icon;

    public bool HasIcon => Icon is not null;
    public bool HasNoIcon => Icon is null;
    public bool HasExecutablePath => !string.IsNullOrWhiteSpace(ExecutablePath);

    public void UpdateFrom(
        RankedMemoryProcess ranked,
        double barMaxPercent,
        double usedMemoryBytes,
        string barScaleMode,
        IBrush accentBrush,
        Bitmap? icon)
    {
        Rank = ranked.Rank;
        DisplayName = ranked.DisplayName;
        SizeText = ProcessMemoryRankingService.FormatCompactBytes(ranked.Bytes);
        PercentText = $"{ranked.PercentOfTotal:0.0}%";
        ExecutablePath = ranked.ExecutablePath;
        PrimaryProcessId = ranked.PrimaryProcessId;
        PercentValue = barScaleMode switch
        {
            "TotalShare" => Math.Clamp(ranked.PercentOfTotal, 1.5d, 100d),
            "RelativeTop1" => barMaxPercent > 0d
                ? Math.Clamp(ranked.PercentOfTotal / barMaxPercent * 92d, 3d, 92d)
                : Math.Clamp(ranked.PercentOfTotal, 0d, 92d),
            _ => usedMemoryBytes > 0d
                ? Math.Clamp(ranked.Bytes / usedMemoryBytes * 100d, 2d, 100d)
                : Math.Clamp(ranked.PercentOfTotal, 1.5d, 100d),
        };
        DetailTooltip = string.IsNullOrWhiteSpace(ranked.ExecutablePath)
            ? ranked.DetailSummary
            : $"{ranked.DetailSummary}\n{ranked.ExecutablePath}";
        BarBrush = accentBrush;
        Icon = icon;
    }

    public void UpdateFromCpu(
        RankedCpuProcess ranked,
        double barMaxPercent,
        IBrush accentBrush,
        Bitmap? icon)
    {
        Rank = ranked.Rank;
        DisplayName = ranked.DisplayName;
        SizeText = $"{ranked.CpuPercent:0.0}%";
        PercentText = $"PID {ranked.PrimaryProcessId}";
        ExecutablePath = ranked.ExecutablePath;
        PrimaryProcessId = ranked.PrimaryProcessId;
        PercentValue = barMaxPercent > 0d
            ? Math.Clamp(ranked.CpuPercent / barMaxPercent * 92d, 3d, 92d)
            : Math.Clamp(ranked.CpuPercent, 0d, 100d);
        DetailTooltip = string.IsNullOrWhiteSpace(ranked.ExecutablePath)
            ? ranked.DetailSummary
            : $"{ranked.DetailSummary}\n{ranked.ExecutablePath}";
        BarBrush = accentBrush;
        Icon = icon;
    }

    public void UpdateFromDiskIo(
        RankedDiskIoProcess ranked,
        double barMaxBytesPerSecond,
        IBrush accentBrush,
        Bitmap? icon)
    {
        Rank = ranked.Rank;
        DisplayName = ranked.DisplayName;
        SizeText = ProcessDiskIoRankingService.FormatCompactRate(ranked.TotalBytesPerSecond);
        PercentText = ranked.WriteBytesPerSecond >= ranked.ReadBytesPerSecond
            ? $"↑{ProcessDiskIoRankingService.FormatCompactRate(ranked.WriteBytesPerSecond)}"
            : $"↓{ProcessDiskIoRankingService.FormatCompactRate(ranked.ReadBytesPerSecond)}";
        ExecutablePath = ranked.ExecutablePath;
        PrimaryProcessId = ranked.PrimaryProcessId;
        PercentValue = barMaxBytesPerSecond > 0d
            ? Math.Clamp(ranked.TotalBytesPerSecond / barMaxBytesPerSecond * 92d, 4d, 92d)
            : 4d;
        DetailTooltip = string.IsNullOrWhiteSpace(ranked.ExecutablePath)
            ? ranked.DetailSummary
            : $"{ranked.DetailSummary}\n{ranked.ExecutablePath}";
        BarBrush = accentBrush;
        Icon = icon;
    }
}

public partial class MainViewModel
{
    private static readonly Dictionary<string, IBrush> ThemeSemanticBrushCache = new(StringComparer.Ordinal);

    private IBrush ResolveQuickThemeBrush(string key, string fallbackHex)
    {
        var pack = ThemePackCatalog.Get(SelectedTheme);
        var hex = pack.SemanticColors.TryGetValue(key, out var mapped) ? mapped : fallbackHex;
        if (ThemeSemanticBrushCache.TryGetValue(hex, out var cached))
        {
            return cached;
        }
        var brush = new SolidColorBrush(Color.Parse(hex));
        ThemeSemanticBrushCache[hex] = brush;
        return brush;
    }

    private IBrush QuickOverviewNormalMemoryBrush => ResolveQuickThemeBrush("SharedMemoryBrush", "#5EF29A");
    private IBrush QuickOverviewCpuAccentBrush => ResolveQuickThemeBrush("SharedCpuBrush", "#00D9FF");
    private IBrush QuickOverviewGpuAccentBrush => ResolveQuickThemeBrush("SharedGpuBrush", "#B66CFF");
    private IBrush QuickOverviewDiskAccentBrush => ResolveQuickThemeBrush("SharedDiskBrush", "#FF8A34");
    private IBrush QuickOverviewNetworkAccentBrush => ResolveQuickThemeBrush("SharedNetworkBrush", "#5CA8FF");
    private readonly ProcessCpuRankingService _processCpuRankingService = new();
    private readonly ProcessDiskIoRankingService _processDiskIoRankingService = new();
    private ObservableCollection<QuickOverviewMemoryProcessItemViewModel>? _quickOverviewCpuTopProcesses;
    private ObservableCollection<QuickOverviewMemoryProcessItemViewModel>? _quickOverviewDiskTopProcesses;
    private int _cpuTopScanGate;
    private int _diskTopScanGate;
    private readonly object _batterySync = new();
    private int _batteryPollGate;
    private HardwareDashboard.Application.Native.TiBatteryInfo _latestBatteryInfo;
    private long _lastBatteryPollUtcTicks;
    private int _ipv4RefreshGate;
    private long _lastIpv4RefreshUtcTicks;
    private string _cachedActiveIpv4Text = "--";
    private bool _initializingQuickOverview;
    private int _quickOverviewEstimatedSensorCount;
    private int _quickOverviewStaleSensorCount;
    private int _quickOverviewUnavailableSensorCount;
    private int _quickOverviewErrorSensorCount;
    private readonly string[] _quickOverviewTrendTicks = ["--:--", "--:--", "--:--", "--:--", "--:--", "--:--"];

    [ObservableProperty] private bool _quickOverviewEnabled = true;
    [ObservableProperty] private bool _quickOverviewEdgeDockEnabled = true;
    [ObservableProperty] private bool _quickOverviewHoverExpandEnabled = true;
    [ObservableProperty] private int _quickOverviewHoverDelayMilliseconds = 600;
    [ObservableProperty] private bool _quickOverviewAutoCollapseEnabled = true;
    [ObservableProperty] private bool _quickOverviewPinned;
    [ObservableProperty] private string _quickOverviewEdge = "Right";
    [ObservableProperty] private double _quickOverviewEdgeOffset = 0.18;
    [ObservableProperty] private bool _quickOverviewAllowDuringGame;
    [ObservableProperty] private string _quickOverviewShortcut = "CtrlShiftSpace";
    [ObservableProperty] private bool _quickOverviewHotkeyRegistered = true;
    [ObservableProperty] private string _quickOverviewLayout = "Compact";
    [ObservableProperty] private bool _quickOverviewShowExtraMetrics = true;
    private readonly QuickOverviewEnergyTracker _quickOverviewEnergyTracker = new(QuickOverviewEnergyTracker.DefaultDailyFilePath);
    private QuickOverviewEnergySnapshot _quickOverviewEnergySnapshot = new(null, null, null, 0d, 0d, 0d, 0d, DateOnly.FromDateTime(DateTime.Now));
    private Avalonia.Threading.DispatcherTimer? _quickOverviewSaveTimer;
    private ObservableCollection<QuickOverviewMemoryProcessItemViewModel>? _quickOverviewMemoryTopProcesses;
    private int _memoryTopScanGate;

    [ObservableProperty] private string _quickOverviewEdgeHandleStyle = "LightSeam";
    [ObservableProperty] private bool _quickOverviewShowMemoryTopProcesses = true;
    [ObservableProperty] private bool _quickOverviewMemoryTopProcessesExpanded;
    [ObservableProperty] private int _quickOverviewMemoryTopProcessCount = 5;
    [ObservableProperty] private bool _quickOverviewGroupMemoryTopProcessesByName = true;
    [ObservableProperty] private string _quickOverviewMemoryTopProcessMetric = "WorkingSet";
    [ObservableProperty] private string _quickOverviewMemoryTopProcessBarScale = "UsedShare";
    [ObservableProperty] private bool _quickOverviewTrendExpanded = true;
    [ObservableProperty] private double _quickOverviewTrendHeight = 186d;
    [ObservableProperty] private double _quickOverviewPanelWidth = 640d;
    [ObservableProperty] private string _quickOverviewEnergyTrackingScope = "Session";
    [ObservableProperty] private string _quickOverviewDetailMode = "Memory";

    public ObservableCollection<QuickOverviewMemoryProcessItemViewModel> QuickOverviewCpuTopProcesses =>
        _quickOverviewCpuTopProcesses ??= [];

    public ObservableCollection<QuickOverviewMemoryProcessItemViewModel> QuickOverviewDiskTopProcesses =>
        _quickOverviewDiskTopProcesses ??= [];

    public bool IsQuickOverviewDetailMemory => QuickOverviewDetailMode is not ("Cpu" or "Gpu" or "Disk" or "Network");
    public bool IsQuickOverviewDetailCpu => QuickOverviewDetailMode == "Cpu";
    public bool IsQuickOverviewDetailGpu => QuickOverviewDetailMode == "Gpu";
    public bool IsQuickOverviewDetailDisk => QuickOverviewDetailMode == "Disk";
    public bool IsQuickOverviewDetailNetwork => QuickOverviewDetailMode == "Network";

    public bool IsQuickOverviewCardActiveCpu => QuickOverviewMemoryTopProcessesExpanded && IsQuickOverviewDetailCpu;
    public bool IsQuickOverviewCardActiveGpu => QuickOverviewMemoryTopProcessesExpanded && IsQuickOverviewDetailGpu;
    public bool IsQuickOverviewCardActiveMemory => QuickOverviewMemoryTopProcessesExpanded && IsQuickOverviewDetailMemory;
    public bool IsQuickOverviewCardActiveDisk => QuickOverviewMemoryTopProcessesExpanded && IsQuickOverviewDetailDisk;
    public bool IsQuickOverviewCardActiveNetwork => QuickOverviewMemoryTopProcessesExpanded && IsQuickOverviewDetailNetwork;

    public bool IsQuickOverviewCardDimmedCpu => QuickOverviewMemoryTopProcessesExpanded && !IsQuickOverviewDetailCpu;
    public bool IsQuickOverviewCardDimmedGpu => QuickOverviewMemoryTopProcessesExpanded && !IsQuickOverviewDetailGpu;
    public bool IsQuickOverviewCardDimmedMemory => QuickOverviewMemoryTopProcessesExpanded && !IsQuickOverviewDetailMemory;
    public bool IsQuickOverviewCardDimmedDisk => QuickOverviewMemoryTopProcessesExpanded && !IsQuickOverviewDetailDisk;
    public bool IsQuickOverviewCardDimmedNetwork => QuickOverviewMemoryTopProcessesExpanded && !IsQuickOverviewDetailNetwork;

    public bool HasQuickOverviewCpuTopProcesses => QuickOverviewCpuTopProcesses.Count > 0;
    public bool HasNoQuickOverviewCpuTopProcesses => QuickOverviewCpuTopProcesses.Count == 0;
    public bool HasQuickOverviewDiskTopProcesses => QuickOverviewDiskTopProcesses.Count > 0;
    public bool HasNoQuickOverviewDiskTopProcesses => QuickOverviewDiskTopProcesses.Count == 0;
    public bool HasQuickOverviewDetailRefresh => IsQuickOverviewDetailMemory || IsQuickOverviewDetailCpu || IsQuickOverviewDetailDisk;

    public string QuickOverviewDetailTitleText => QuickOverviewDetailMode switch
    {
        "Cpu" => Text.Get("QuickOverviewCpuTopTitle"),
        "Gpu" => Text.Get("QuickOverviewGpuInfoTitle"),
        "Disk" => Text.Get("QuickOverviewDiskInfoTitle"),
        "Network" => Text.Get("QuickOverviewNetInfoTitle"),
        _ => Text.Get("QuickOverviewMemoryTopTitle"),
    };

    public IBrush QuickOverviewDetailAccentBrush => QuickOverviewDetailMode switch
    {
        "Cpu" => QuickOverviewCpuAccentBrush,
        "Gpu" => QuickOverviewGpuAccentBrush,
        "Disk" => QuickOverviewDiskAccentBrush,
        "Network" => QuickOverviewNetworkAccentBrush,
        _ => QuickOverviewNormalMemoryBrush,
    };

    public string QuickOverviewDetailSummaryText => QuickOverviewDetailMode switch
    {
        "Cpu" => $"{CpuGaugeValueText} · {CpuClockText}",
        "Gpu" => $"{GpuGaugeValueText} · {GpuTemperatureText}",
        "Disk" => $"{StorageDriveTelemetryItems.Count} {(IsEnglishLanguage ? "drives" : "块物理盘")}",
        "Network" => QuickOverviewActiveIpv4Text,
        _ => QuickOverviewMemoryTopSummaryText,
    };

    public string QuickOverviewActiveIpv4Text
    {
        get
        {
            ScheduleActiveIpv4Refresh(force: false);
            return _cachedActiveIpv4Text;
        }
    }

    private void ScheduleActiveIpv4Refresh(bool force)
    {
        var nowTicks = DateTimeOffset.UtcNow.UtcTicks;
        var lastTicks = Volatile.Read(ref _lastIpv4RefreshUtcTicks);
        if (!force && lastTicks > 0 && nowTicks - lastTicks <= TimeSpan.TicksPerSecond * 10)
        {
            return;
        }

        if (Interlocked.Exchange(ref _ipv4RefreshGate, 1) != 0)
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                var resolved = ResolveActiveIpv4Address();
                var prev = Volatile.Read(ref _cachedActiveIpv4Text);
                var changed = !string.Equals(prev, resolved, StringComparison.Ordinal);
                Volatile.Write(ref _cachedActiveIpv4Text, resolved);
                Volatile.Write(ref _lastIpv4RefreshUtcTicks, DateTimeOffset.UtcNow.UtcTicks);
                if (changed)
                {
                    void Notify()
                    {
                        OnPropertyChanged(nameof(QuickOverviewActiveIpv4Text));
                        OnPropertyChanged(nameof(QuickOverviewDetailSummaryText));
                    }

                    if (Avalonia.Application.Current?.ApplicationLifetime is not Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime ||
                        Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
                    {
                        Notify();
                    }
                    else
                    {
                        Avalonia.Threading.Dispatcher.UIThread.Post(Notify);
                    }
                }
            }
            finally
            {
                Interlocked.Exchange(ref _ipv4RefreshGate, 0);
            }
        });
    }

    public ObservableCollection<QuickOverviewMemoryProcessItemViewModel> QuickOverviewMemoryTopProcesses =>
        _quickOverviewMemoryTopProcesses ??= [];

    public bool IsQuickOverviewLeft => QuickOverviewEdge == "Left";
    public bool IsQuickOverviewRight => QuickOverviewEdge == "Right";
    public bool IsQuickOverviewTop => QuickOverviewEdge == "Top";
    public bool IsQuickOverviewCompact => QuickOverviewLayout == "Compact";
    public bool IsQuickOverviewTrendFirst => QuickOverviewLayout == "TrendFirst";
    public bool IsQuickOverviewLightSeam => QuickOverviewEdgeHandleStyle == "LightSeam";
    public bool IsQuickOverviewContourTab => QuickOverviewEdgeHandleStyle == "ContourTab";
    public int QuickOverviewMiddleRow => IsQuickOverviewTrendFirst ? 2 : 1;
    public int QuickOverviewBottomRow => IsQuickOverviewTrendFirst ? 3 : 2;
    public int QuickOverviewTrendRow => IsQuickOverviewTrendFirst ? 1 : 3;
    public double QuickOverviewPrimaryCardHeight => 90d;
    public double QuickOverviewMiddleCardHeight => 90d;
    public double QuickOverviewBottomCardHeight => 86d;
    public double QuickOverviewTrendCardHeight => QuickOverviewTrendExpanded
        ? Math.Clamp(Math.Round(QuickOverviewTrendHeight), 120d, 340d)
        : 38d;
    public string QuickOverviewTrendChevronText => QuickOverviewTrendExpanded ? "▾" : "▸";
    public bool IsQuickOverviewTrendSizeSmall => Math.Abs(QuickOverviewTrendHeight - 136d) < 12d;
    public bool IsQuickOverviewTrendSizeMedium => Math.Abs(QuickOverviewTrendHeight - 186d) < 18d;
    public bool IsQuickOverviewTrendSizeLarge => Math.Abs(QuickOverviewTrendHeight - 260d) < 20d;
    public string QuickOverviewTrendSummaryCpuText => $"CPU {CpuGaugeValueText}";
    public string QuickOverviewTrendSummaryGpuText => $"GPU {GpuGaugeValueText}";
    public string QuickOverviewTrendSummaryMemText => $"{Text.Get("QuickShortMemCard")} {MemoryUsageText}";
    public string QuickOverviewTrendSummaryDiskText => $"{Text.Get("QuickShortDiskCard")} {StorageActiveText}";
    public double QuickOverviewMemoryTopCardHeight => !QuickOverviewShowMemoryTopProcesses
        ? 0d
        : QuickOverviewMemoryTopProcessesExpanded
            ? 42d + Math.Clamp(QuickOverviewMemoryTopProcessCount, 3, 10) * 23d + 14d
            : 40d;
    public double QuickOverviewExpandedHeight =>
        388d + QuickOverviewTrendCardHeight +
        (QuickOverviewShowMemoryTopProcesses ? QuickOverviewMemoryTopCardHeight + 10d : 0d);
    public bool IsQuickOverviewMemoryBarUsedShare => QuickOverviewMemoryTopProcessBarScale is not ("TotalShare" or "RelativeTop1");
    public bool IsQuickOverviewMemoryBarTotalShare => QuickOverviewMemoryTopProcessBarScale == "TotalShare";
    public bool IsQuickOverviewMemoryBarRelativeTop1 => QuickOverviewMemoryTopProcessBarScale == "RelativeTop1";
    public string QuickOverviewMemoryTopBarScaleBadgeText => QuickOverviewMemoryTopProcessBarScale switch
    {
        "TotalShare" => Text.Get("QuickOverviewMemoryBarTotalShort"),
        "RelativeTop1" => Text.Get("QuickOverviewMemoryBarRelativeShort"),
        _ => Text.Get("QuickOverviewMemoryBarUsedShort"),
    };
    public bool IsQuickOverviewEnergySession => QuickOverviewEnergyTrackingScope != "Daily";
    public bool IsQuickOverviewEnergyDaily => QuickOverviewEnergyTrackingScope == "Daily";
    public string QuickOverviewTotalPowerText => QuickOverviewEnergyTracker.FormatWatts(_quickOverviewEnergySnapshot.TotalWatts);
    public string QuickOverviewEnergyText => QuickOverviewEnergyTracker.FormatEnergy(
        IsQuickOverviewEnergyDaily
            ? _quickOverviewEnergySnapshot.DailyWattHours
            : _quickOverviewEnergySnapshot.SessionWattHours);
    public bool IsBatteryPresent =>
        _latestBatteryInfo.Present == 1u &&
        double.IsFinite(_latestBatteryInfo.ChargePct) &&
        _latestBatteryInfo.ChargePct is >= 0d and <= 100d;

    public string QuickOverviewBatteryBadgeText
    {
        get
        {
            if (!IsBatteryPresent)
            {
                return string.Empty;
            }

            var pct = $"{_latestBatteryInfo.ChargePct:0}%";
            if (_latestBatteryInfo.Charging == 1u)
            {
                return double.IsFinite(_latestBatteryInfo.RateWatts) && _latestBatteryInfo.RateWatts > 0.2d
                    ? $"⚡{pct} +{_latestBatteryInfo.RateWatts:0.#}W"
                    : $"⚡{pct}";
            }

            if (_latestBatteryInfo.Charging == 0u && double.IsFinite(_latestBatteryInfo.RateWatts) && _latestBatteryInfo.RateWatts > 0.2d)
            {
                return $"{pct} -{_latestBatteryInfo.RateWatts:0.#}W";
            }

            return pct;
        }
    }

    public bool TryGetLatestBatterySnapshot(out HardwareDashboard.Application.Native.TiBatteryInfo battery)
    {
        lock (_batterySync)
        {
            battery = _latestBatteryInfo;
        }
        return battery.Present == 1u;
    }

    public string QuickOverviewPowerEnergyTooltipText
    {
        get
        {
            var snap = _quickOverviewEnergySnapshot;
            var cpu = snap.CpuWatts is { } c ? $"{c:0.0} W" : Text.Get("QuickOverviewNotRead");
            var gpu = snap.GpuWatts is { } g ? $"{g:0.0} W" : Text.Get("QuickOverviewNotRead");
            var total = snap.TotalWatts is { } t ? $"{t:0.0} W" : "-- W";
            var wh = IsQuickOverviewEnergyDaily ? snap.DailyWattHours : snap.SessionWattHours;
            var elapsed = IsQuickOverviewEnergyDaily ? snap.DailyElapsedSeconds : snap.SessionElapsedSeconds;
            var minutes = Math.Max(0, (int)(elapsed / 60d));
            var cost = wh / 1000d * QuickOverviewEnergyTracker.ReferenceYuanPerKwh;
            var scopeLabel = IsQuickOverviewEnergyDaily
                ? Text.Get("QuickOverviewEnergyScopeDaily")
                : Text.Get("QuickOverviewEnergyScopeSession");
            var baseTip = IsEnglishLanguage
                ? $"CPU Package: {cpu}\nGPU Board: {gpu}\nCore Total: {total} (excludes motherboard/RAM/SSD/PSU loss)\n{scopeLabel}: {QuickOverviewEnergyTracker.FormatEnergy(wh)} ({minutes} min)\nEst. cost @ ¥{QuickOverviewEnergyTracker.ReferenceYuanPerKwh:0.00}/kWh: ¥{cost:0.000}"
                : $"CPU 封装功耗：{cpu}\nGPU 板卡功耗：{gpu}\n核心合计：{total}（不含主板/内存/硬盘/电源损耗）\n{scopeLabel}：{QuickOverviewEnergyTracker.FormatEnergy(wh)}（已统计 {minutes} 分钟）\n参考电费（按 ¥{QuickOverviewEnergyTracker.ReferenceYuanPerKwh:0.00}/kWh）：¥{cost:0.000}";

            if (!IsBatteryPresent)
            {
                return baseTip;
            }

            var bat = _latestBatteryInfo;
            var stateText = bat.Charging switch
            {
                1u => IsEnglishLanguage ? "Charging" : "充电中",
                0u => IsEnglishLanguage ? "Discharging" : "电池供电",
                _ => IsEnglishLanguage ? "AC Connected" : "已接通电源",
            };
            var rateText = double.IsFinite(bat.RateWatts) && bat.RateWatts > 0.1d ? $" · {bat.RateWatts:0.0} W" : string.Empty;
            var remText = bat.RemainingMinutes > 0
                ? (IsEnglishLanguage ? $" · {bat.RemainingMinutes / 60}h {bat.RemainingMinutes % 60}m left" : $" · 预计剩余 {bat.RemainingMinutes / 60}小时{bat.RemainingMinutes % 60}分")
                : string.Empty;
            var healthText = double.IsFinite(bat.HealthPct) && bat.HealthPct > 0d
                ? (IsEnglishLanguage ? $"\nBattery Health: {bat.HealthPct:0.0}%" : $"\n电池健康度：{bat.HealthPct:0.0}%")
                : string.Empty;
            return baseTip + (IsEnglishLanguage
                ? $"\nBattery: {bat.ChargePct:0}% ({stateText}{rateText}{remText}){healthText}"
                : $"\n电池状态：{bat.ChargePct:0}%（{stateText}{rateText}{remText}）{healthText}");
        }
    }
    public string QuickOverviewMemoryTopBadgeText => $"Top {QuickOverviewMemoryTopProcessCount}";
    public string QuickOverviewMemoryTopChevronText => QuickOverviewMemoryTopProcessesExpanded ? "▾" : "▸";
    public string QuickOverviewMemoryTopSummaryText => IsCurrentReading(MemoryUsedBytesSensorId) && IsCurrentReading(MemoryTotalBytesSensorId)
        ? $"{FormatBytes(ToByteCount(ReadoutMemoryUsedBytes))} / {FormatBytes(ToByteCount(MemoryTotalBytes))}"
        : MemoryUsageText;
    public bool IsQuickOverviewMemoryCount3 => QuickOverviewMemoryTopProcessCount == 3;
    public bool IsQuickOverviewMemoryCount5 => QuickOverviewMemoryTopProcessCount == 5;
    public bool IsQuickOverviewMemoryCount8 => QuickOverviewMemoryTopProcessCount == 8;
    public bool IsQuickOverviewMemoryCount10 => QuickOverviewMemoryTopProcessCount == 10;
    public bool IsQuickOverviewMemoryWorkingSet => QuickOverviewMemoryTopProcessMetric != "PrivateBytes";
    public bool IsQuickOverviewMemoryPrivateBytes => QuickOverviewMemoryTopProcessMetric == "PrivateBytes";
    public string QuickOverviewMemoryTopMetricLabelText => IsQuickOverviewMemoryPrivateBytes
        ? Text.Get("QuickOverviewMemoryTopPrivateBytes")
        : Text.Get("QuickOverviewMemoryTopWorkingSet");
    public bool HasQuickOverviewMemoryTopProcesses => QuickOverviewMemoryTopProcesses.Count > 0;
    public bool HasNoQuickOverviewMemoryTopProcesses => QuickOverviewMemoryTopProcesses.Count == 0;
    public bool IsQuickOverviewCtrlShiftShortcut => QuickOverviewShortcut == "CtrlShiftSpace";
    public bool IsQuickOverviewCtrlAltShortcut => QuickOverviewShortcut == "CtrlAltSpace";
    public string QuickOverviewShortcutDisplayText => QuickOverviewShortcut == "CtrlAltSpace"
        ? "Ctrl + Alt + Space" : "Ctrl + Shift + Space";
    public string QuickOverviewHotkeyStatusText => QuickOverviewHotkeyRegistered
        ? Text.Get("QuickOverviewHotkeyReady") : Text.Get("QuickOverviewHotkeyConflict");

    public string QuickOverviewMemoryTemperatureText => IsMemoryTemperatureAvailable
        ? MemoryTemperatureText
        : IsEnglishLanguage ? "N/A" : "未暴露";

    public string QuickOverviewGpuMemoryText =>
        GpuMemoryCompactText
            .Replace(" / ", "/", StringComparison.Ordinal)
            .Replace(" GiB", "G", StringComparison.Ordinal)
            .Replace(".0G", "G", StringComparison.Ordinal);

    public string QuickOverviewMemoryCapacityText =>
        MemoryCapacityUsageText.Replace(" / ", "/", StringComparison.Ordinal);

    public IBrush QuickOverviewMemoryRingBrush => !IsCurrentReading(MemoryUtilizationSensorId)
        ? GameHudSemanticPalette.Muted
        : ReadoutMemoryUsage >= 90d ? GameHudSemanticPalette.Critical
        : ReadoutMemoryUsage >= 75d ? GameHudSemanticPalette.Warning
        : QuickOverviewNormalMemoryBrush;
    public bool ShowQuickOverviewCpuFan => QuickOverviewShowExtraMetrics && IsCpuCoolingFanRpmAvailable;
    public bool ShowQuickOverviewCpuCoreLoad => !ShowQuickOverviewCpuFan && IsCpuCoreLoadAvailable;
    public bool ShowQuickOverviewGpuPower => QuickOverviewShowExtraMetrics && IsGpuPowerAvailable;
    public bool ShowQuickOverviewGpuFan => QuickOverviewShowExtraMetrics && IsGpuFanRpmAvailable;
    public string QuickOverviewDiskLegendSeriesText => $"━ {Text.Get("QuickOverviewDiskLegend")}";
    public string TaskbarStorageCompactText =>
        $"↓ {StorageReadText.Replace(".0 ", " ", StringComparison.Ordinal)} · ↑ {StorageWriteText.Replace(".0 ", " ", StringComparison.Ordinal)}";
    public string TaskbarNetworkLabelText => IsEnglishLanguage ? "NET" : "网络";
    public string TaskbarNetworkCompactText =>
        $"↓ {NetworkReceiveText.Replace(".0 ", " ", StringComparison.Ordinal)} · ↑ {NetworkTransmitText.Replace(".0 ", " ", StringComparison.Ordinal)}";
    public string TaskbarAcknowledgeAlertsText => IsQuickOverviewAlertActionAvailable
        ? Text.Get("AlertAcknowledge")
        : Text.Get("AlertNoActive");

    public double QuickOverviewTrendUncollectedWidth
    {
        get
        {
            if (_liveLoadRenderedTimestamps.Length == 0) return 1000d;
            var recorded = _liveLoadRenderedTimestamps[^1] - _liveLoadRenderedTimestamps[0];
            return 1000d * (1d - Math.Clamp(recorded.TotalSeconds /
                Math.Max(1d, LiveLoadWindow.TotalSeconds), 0d, 1d));
        }
    }

    public string QuickOverviewTrendCoverageText
    {
        get
        {
            if (_liveLoadRenderedTimestamps.Length == 0)
                return IsEnglishLanguage ? "Collecting samples" : "正在采集";
            var recorded = _liveLoadRenderedTimestamps[^1] - _liveLoadRenderedTimestamps[0];
            if (recorded >= LiveLoadWindow - TimeSpan.FromSeconds(5)) return string.Empty;
            var seconds = Math.Max(0, (int)recorded.TotalSeconds);
            return IsEnglishLanguage
                ? $"Recorded {seconds / 60}:{seconds % 60:00} / {LiveLoadWindow.TotalMinutes:0} min"
                : $"已记录 {seconds / 60}:{seconds % 60:00} / {LiveLoadWindow.TotalMinutes:0} 分钟";
        }
    }
    public bool IsQuickOverviewTrendCoverageVisible =>
        !string.IsNullOrEmpty(QuickOverviewTrendCoverageText);

    public string QuickOverviewMemoryCapacityFullText =>
        IsCurrentReading(MemoryUsedBytesSensorId) && IsCurrentReading(MemoryTotalBytesSensorId)
            ? $"{FormatBytes(ToByteCount(ReadoutMemoryUsedBytes))} / {FormatBytes(ToByteCount(MemoryTotalBytes))}"
            : "-- / --";

    public string QuickOverviewCpuTemperatureText => IsCpuTemperatureAvailable
        ? CpuTemperatureText : Text.Get("QuickOverviewNotRead");

    public string QuickOverviewStorageTemperatureText => IsStorageTemperatureAvailable
        ? StorageTemperatureText : Text.Get("QuickOverviewNotRead");

    public string QuickOverviewTrendStartText => _liveLoadRenderedTimestamps.Length > 0
        ? (_liveLoadRenderedTimestamps[^1] - LiveLoadWindow).ToLocalTime().ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)
        : "--:--:--";

    public string QuickOverviewTrendEndText => _liveLoadRenderedTimestamps.Length > 0
        ? _liveLoadRenderedTimestamps[^1].ToLocalTime().ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)
        : "--:--:--";

    public string QuickOverviewTrendTick0Text => _quickOverviewTrendTicks[0];
    public string QuickOverviewTrendTick1Text => _quickOverviewTrendTicks[1];
    public string QuickOverviewTrendTick2Text => _quickOverviewTrendTicks[2];
    public string QuickOverviewTrendTick3Text => _quickOverviewTrendTicks[3];
    public string QuickOverviewTrendTick4Text => _quickOverviewTrendTicks[4];
    public string QuickOverviewTrendTick5Text => _quickOverviewTrendTicks[5];

    private void UpdateQuickOverviewTrendTicks(IReadOnlyList<HistorySample> samples)
    {
        if (samples.Count == 0)
        {
            Array.Fill(_quickOverviewTrendTicks, "--:--");
            return;
        }

        var last = samples[^1].CapturedAt;
        var first = last - LiveLoadWindow;
        var format = SelectedLiveLoadRange == "1" ? "HH:mm:ss" : "HH:mm";
        for (var index = 0; index < _quickOverviewTrendTicks.Length; index++)
        {
            var tick = first + TimeSpan.FromTicks((last - first).Ticks * index / 5);
            _quickOverviewTrendTicks[index] = tick.ToLocalTime().ToString(
                format, System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    public string QuickOverviewStorageReadText =>
        StorageReadText.Replace(".0 ", " ", StringComparison.Ordinal);

    public string QuickOverviewStorageWriteText =>
        StorageWriteText.Replace(".0 ", " ", StringComparison.Ordinal);

    public IBrush QuickOverviewMemoryTemperatureBrush => IsMemoryTemperatureAvailable
        ? GameHudSemanticPalette.ForTemperature(ReadoutMemoryTemperature)
        : GameHudSemanticPalette.Muted;

    public IBrush QuickStorageTemperatureBrush => !IsStorageTemperatureAvailable
        ? GameHudSemanticPalette.Muted
        : ReadoutStorageTemperature >= 75d
            ? GameHudSemanticPalette.Critical
            : ReadoutStorageTemperature >= 60d
                ? GameHudSemanticPalette.Warning
                : GameHudSemanticPalette.Normal;

    public string QuickOverviewSensorQualityText
    {
        get
        {
            if (_totalSensorCount > 0)
            {
                var other = Math.Max(0, _totalSensorCount - _goodSensorCount);
                return IsEnglishLanguage
                    ? $"{_goodSensorCount} good / {other} other"
                    : $"{_goodSensorCount} 正常 / {other} 其他";
            }

            var parts = GoodSensorCountText.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3 || !int.TryParse(parts[0], out var good) ||
                !int.TryParse(parts[2], out var total)) return GoodSensorCountText;
            var fallbackOther = Math.Max(0, total - good);
            return IsEnglishLanguage
                ? $"{good} good / {fallbackOther} other"
                : $"{good} 正常 / {fallbackOther} 其他";
        }
    }
    public string QuickOverviewSensorQualityDetailText => IsEnglishLanguage
        ? $"Estimated {_quickOverviewEstimatedSensorCount}, stale {_quickOverviewStaleSensorCount}, unavailable {_quickOverviewUnavailableSensorCount}, error {_quickOverviewErrorSensorCount}"
        : $"估算 {_quickOverviewEstimatedSensorCount}、过期 {_quickOverviewStaleSensorCount}、未读 {_quickOverviewUnavailableSensorCount}、错误 {_quickOverviewErrorSensorCount}";

    public string QuickOverviewAlertStateText
    {
        get
        {
            var count = CurrentAlertCountText.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault() ?? "0";
            return CurrentAlertState switch
            {
                "NORMAL" => IsEnglishLanguage ? "NORMAL" : "正常",
                "WAITING" => IsEnglishLanguage ? "WAITING" : "等待数据",
                "WARNING" => IsEnglishLanguage ? $"{count} WARNING" : $"{count} 项提醒",
                "CRITICAL" => IsEnglishLanguage ? $"{count} CRITICAL" : $"{count} 项严重",
                "ERROR" => IsEnglishLanguage ? "ERROR" : "异常",
                _ => CurrentAlertState,
            };
        }
    }

    public bool IsQuickOverviewAlertActionAvailable =>
        CurrentAlertState is "WARNING" or "CRITICAL" or "ERROR";

    public string QuickOverviewLastSampleText => IsEnglishLanguage
        ? $"UPDATED {LastSampleText}"
        : $"更新 {LastSampleText}";

    private void InitializeQuickOverview(QuickOverviewPreferences? preferences) =>
        ApplyQuickOverviewPreferences((preferences ?? QuickOverviewPreferences.Default).Normalize());

    private void ApplyQuickOverviewPreferences(QuickOverviewPreferences preferences)
    {
        _initializingQuickOverview = true;
        try
        {
            QuickOverviewEnabled = preferences.Enabled;
            QuickOverviewEdgeDockEnabled = preferences.EdgeDockEnabled;
            QuickOverviewHoverExpandEnabled = preferences.HoverExpandEnabled;
            QuickOverviewHoverDelayMilliseconds = preferences.HoverDelayMilliseconds;
            QuickOverviewAutoCollapseEnabled = preferences.AutoCollapseEnabled;
            QuickOverviewPinned = preferences.Pinned;
            QuickOverviewEdge = preferences.Edge;
            QuickOverviewEdgeOffset = preferences.EdgeOffset;
            QuickOverviewAllowDuringGame = preferences.AllowDuringGame;
            QuickOverviewShortcut = preferences.Shortcut;
            QuickOverviewLayout = preferences.Layout;
            QuickOverviewEdgeHandleStyle = preferences.EdgeHandleStyle;
            QuickOverviewShowExtraMetrics = preferences.ShowExtraMetrics;
            QuickOverviewShowMemoryTopProcesses = preferences.ShowMemoryTopProcesses;
            QuickOverviewMemoryTopProcessesExpanded = preferences.MemoryTopProcessesExpanded;
            QuickOverviewMemoryTopProcessCount = preferences.MemoryTopProcessCount;
            QuickOverviewGroupMemoryTopProcessesByName = preferences.GroupMemoryTopProcessesByName;
            QuickOverviewMemoryTopProcessMetric = preferences.MemoryTopProcessMetric;
            QuickOverviewMemoryTopProcessBarScale = preferences.MemoryTopProcessBarScale;
            QuickOverviewTrendExpanded = preferences.TrendExpanded;
            QuickOverviewTrendHeight = preferences.TrendHeight;
            QuickOverviewPanelWidth = preferences.PanelWidth;
            QuickOverviewEnergyTrackingScope = preferences.EnergyTrackingScope;
        }
        finally
        {
            _initializingQuickOverview = false;
        }
        _quickOverviewEnergySnapshot = _quickOverviewEnergyTracker.GetSnapshot();
    }

    private QuickOverviewPreferences CaptureQuickOverviewPreferences() => new(
        QuickOverviewEnabled,
        QuickOverviewEdgeDockEnabled,
        QuickOverviewHoverExpandEnabled,
        QuickOverviewAutoCollapseEnabled,
        QuickOverviewPinned,
        QuickOverviewEdge,
        QuickOverviewEdgeOffset,
        QuickOverviewAllowDuringGame,
        QuickOverviewShortcut,
        QuickOverviewLayout,
        QuickOverviewEdgeHandleStyle,
        QuickOverviewShowExtraMetrics,
        QuickOverviewHoverDelayMilliseconds,
        QuickOverviewShowMemoryTopProcesses,
        QuickOverviewMemoryTopProcessesExpanded,
        QuickOverviewMemoryTopProcessCount,
        QuickOverviewGroupMemoryTopProcessesByName,
        QuickOverviewMemoryTopProcessMetric,
        QuickOverviewTrendExpanded,
        QuickOverviewTrendHeight,
        QuickOverviewMemoryTopProcessBarScale,
        QuickOverviewEnergyTrackingScope,
        QuickOverviewPanelWidth);

    public string QuickOverviewHoverDelayText => QuickOverviewHoverDelayMilliseconds switch
    {
        300 => Text.Get("HoverDelayShort"),
        1000 => Text.Get("HoverDelayLong"),
        1500 => Text.Get("HoverDelayLongest"),
        _ => Text.Get("HoverDelayRecommended"),
    };

    [RelayCommand]
    private void SelectQuickOverviewHoverDelay(string? delay)
    {
        if (int.TryParse(delay, out var milliseconds) && milliseconds is 300 or 600 or 1000 or 1500)
            QuickOverviewHoverDelayMilliseconds = milliseconds;
    }

    public bool IsQuickOverviewHoverDelay300 => QuickOverviewHoverDelayMilliseconds == 300;
    public bool IsQuickOverviewHoverDelay600 => QuickOverviewHoverDelayMilliseconds == 600;
    public bool IsQuickOverviewHoverDelay1000 => QuickOverviewHoverDelayMilliseconds == 1000;
    public bool IsQuickOverviewHoverDelay1500 => QuickOverviewHoverDelayMilliseconds == 1500;

    partial void OnQuickOverviewHoverDelayMillisecondsChanged(int value)
    {
        OnPropertyChanged(nameof(QuickOverviewHoverDelayText));
        OnPropertyChanged(nameof(IsQuickOverviewHoverDelay300));
        OnPropertyChanged(nameof(IsQuickOverviewHoverDelay600));
        OnPropertyChanged(nameof(IsQuickOverviewHoverDelay1000));
        OnPropertyChanged(nameof(IsQuickOverviewHoverDelay1500));
        PersistQuickOverviewChange();
    }

    [RelayCommand]
    private void SelectQuickOverviewEdge(string? edge) =>
        QuickOverviewEdge = edge is "Left" or "Top" ? edge : "Right";

    [RelayCommand]
    private void ToggleQuickOverviewPin() => QuickOverviewPinned = !QuickOverviewPinned;

    [RelayCommand]
    private void SelectQuickOverviewShortcut(string? shortcut) =>
        QuickOverviewShortcut = shortcut == "CtrlAltSpace" ? shortcut : "CtrlShiftSpace";

    public event EventHandler? QuickOverviewExpandRequested;

    [RelayCommand]
    private void ExpandQuickOverviewNow()
    {
        if (!QuickOverviewEnabled)
        {
            QuickOverviewEnabled = true;
        }

        QuickOverviewExpandRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void SelectQuickOverviewLayout(string? layout) =>
        QuickOverviewLayout = layout == "TrendFirst" ? "TrendFirst" : "Compact";

    [RelayCommand]
    private void SelectQuickOverviewEdgeHandleStyle(string? style) =>
        QuickOverviewEdgeHandleStyle = style == "ContourTab" ? "ContourTab" : "LightSeam";

    [RelayCommand]
    private void ToggleQuickOverviewMemoryTopProcessesExpanded()
    {
        if (!QuickOverviewShowMemoryTopProcesses)
        {
            return;
        }

        QuickOverviewMemoryTopProcessesExpanded = !QuickOverviewMemoryTopProcessesExpanded;
        if (QuickOverviewMemoryTopProcessesExpanded)
        {
            RefreshQuickOverviewActiveDetail();
        }
    }

    [RelayCommand]
    private void SelectQuickOverviewMemoryTopProcessCount(string? countText)
    {
        if (int.TryParse(countText, out var count) && count is 3 or 5 or 8 or 10)
        {
            QuickOverviewMemoryTopProcessCount = count;
            if (QuickOverviewMemoryTopProcessesExpanded)
            {
                RefreshQuickOverviewActiveDetail();
            }
        }
    }

    [RelayCommand]
    private void SelectQuickOverviewMemoryTopProcessMetric(string? metric)
    {
        QuickOverviewMemoryTopProcessMetric = metric == "PrivateBytes" ? "PrivateBytes" : "WorkingSet";
        if (QuickOverviewMemoryTopProcessesExpanded)
        {
            RefreshQuickOverviewMemoryTopProcesses();
        }
    }

    [RelayCommand]
    private void SelectQuickOverviewMemoryTopProcessBarScale(string? scale)
    {
        QuickOverviewMemoryTopProcessBarScale = scale is "TotalShare" or "RelativeTop1" ? scale : "UsedShare";
        if (QuickOverviewMemoryTopProcessesExpanded)
        {
            RefreshQuickOverviewMemoryTopProcesses();
        }
    }

    [RelayCommand]
    private void ToggleQuickOverviewTrendExpanded() =>
        QuickOverviewTrendExpanded = !QuickOverviewTrendExpanded;

    [RelayCommand]
    private void SelectQuickOverviewTrendHeightPreset(string? preset)
    {
        QuickOverviewTrendHeight = preset switch
        {
            "Small" => 136d,
            "Large" => 260d,
            _ => 186d,
        };
        if (!QuickOverviewTrendExpanded)
        {
            QuickOverviewTrendExpanded = true;
        }
    }

    [RelayCommand]
    private void SelectQuickOverviewEnergyTrackingScope(string? scope) =>
        QuickOverviewEnergyTrackingScope = scope == "Daily" ? "Daily" : "Session";

    [RelayCommand]
    private void ToggleQuickOverviewEnergyScope() =>
        QuickOverviewEnergyTrackingScope = IsQuickOverviewEnergyDaily ? "Session" : "Daily";

    [RelayCommand]
    private void SelectQuickOverviewDetailMode(string? mode)
    {
        if (!QuickOverviewShowMemoryTopProcesses)
        {
            QuickOverviewShowMemoryTopProcesses = true;
        }

        var normalized = mode is "Cpu" or "Gpu" or "Disk" or "Network" ? mode : "Memory";
        if (QuickOverviewDetailMode == normalized && QuickOverviewMemoryTopProcessesExpanded)
        {
            QuickOverviewMemoryTopProcessesExpanded = false;
            return;
        }

        QuickOverviewDetailMode = normalized;
        QuickOverviewMemoryTopProcessesExpanded = true;
        if (normalized == "Disk")
        {
            RefreshActivePageInsights();
        }
        RefreshQuickOverviewActiveDetail();
    }

    [RelayCommand]
    public void RefreshQuickOverviewActiveDetail()
    {
        if (!QuickOverviewShowMemoryTopProcesses || !QuickOverviewMemoryTopProcessesExpanded)
        {
            return;
        }

        if (IsQuickOverviewDetailCpu)
        {
            RefreshQuickOverviewCpuTopProcesses();
        }
        else if (IsQuickOverviewDetailMemory)
        {
            RefreshQuickOverviewMemoryTopProcesses();
        }
        else if (IsQuickOverviewDetailDisk)
        {
            RefreshQuickOverviewDiskTopProcesses();
        }
        else if (IsQuickOverviewDetailNetwork)
        {
            ScheduleActiveIpv4Refresh(force: false);
            OnPropertyChanged(nameof(QuickOverviewDetailSummaryText));
        }
        else
        {
            OnPropertyChanged(nameof(QuickOverviewDetailSummaryText));
        }
    }

    public void RefreshQuickOverviewCpuTopProcesses()
    {
        if (!QuickOverviewShowMemoryTopProcesses || !QuickOverviewMemoryTopProcessesExpanded || !IsQuickOverviewDetailCpu)
        {
            return;
        }

        if (Interlocked.Exchange(ref _cpuTopScanGate, 1) != 0)
        {
            return;
        }

        var count = QuickOverviewMemoryTopProcessCount;
        var groupByName = QuickOverviewGroupMemoryTopProcessesByName;
        var accentBrush = QuickOverviewCpuAccentBrush;

        _ = Task.Run(async () =>
        {
            try
            {
                var hadBaseline = _processCpuRankingService.HasBaseline;
                var ranked = _processCpuRankingService.CaptureTop(count, groupByName);
                // On cold start (no previous FILETIME baseline), wait briefly and
                // capture the delta immediately so real CPU processes appear in ~0.35s.
                if (ranked.Count == 0 && !hadBaseline)
                {
                    await Task.Delay(350).ConfigureAwait(false);
                    ranked = _processCpuRankingService.CaptureTop(count, groupByName);
                }
                var icons = new Avalonia.Media.Imaging.Bitmap?[ranked.Count];
                for (var i = 0; i < ranked.Count; i++)
                {
                    icons[i] = ProcessIconCacheService.GetIcon(ranked[i].ExecutablePath);
                }

                void Apply()
                {
                    var items = QuickOverviewCpuTopProcesses;
                    var maxPct = ranked.Count > 0 ? Math.Max(5d, ranked[0].CpuPercent) : 100d;
                    for (var i = 0; i < ranked.Count; i++)
                    {
                        if (i < items.Count)
                        {
                            items[i].UpdateFromCpu(ranked[i], maxPct, accentBrush, icons[i]);
                        }
                        else
                        {
                            var vm = new QuickOverviewMemoryProcessItemViewModel();
                            vm.UpdateFromCpu(ranked[i], maxPct, accentBrush, icons[i]);
                            items.Add(vm);
                        }
                    }

                    while (items.Count > ranked.Count)
                    {
                        items.RemoveAt(items.Count - 1);
                    }

                    OnPropertyChanged(nameof(HasQuickOverviewCpuTopProcesses));
                    OnPropertyChanged(nameof(HasNoQuickOverviewCpuTopProcesses));
                    OnPropertyChanged(nameof(QuickOverviewDetailSummaryText));
                }

                if (Avalonia.Application.Current?.ApplicationLifetime is not Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime ||
                    Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
                {
                    Apply();
                }
                else
                {
                    Avalonia.Threading.Dispatcher.UIThread.Post(Apply);
                }
            }
            finally
            {
                Interlocked.Exchange(ref _cpuTopScanGate, 0);
            }
        });
    }

    public void RefreshQuickOverviewDiskTopProcesses()
    {
        if (!QuickOverviewShowMemoryTopProcesses || !QuickOverviewMemoryTopProcessesExpanded || !IsQuickOverviewDetailDisk)
        {
            return;
        }

        if (Interlocked.Exchange(ref _diskTopScanGate, 1) != 0)
        {
            return;
        }

        var count = QuickOverviewMemoryTopProcessCount;
        var groupByName = QuickOverviewGroupMemoryTopProcessesByName;
        var accentBrush = QuickOverviewDiskAccentBrush;

        _ = Task.Run(async () =>
        {
            try
            {
                var hadBaseline = _processDiskIoRankingService.HasBaseline;
                var ranked = _processDiskIoRankingService.CaptureTop(count, groupByName);
                if (ranked.Count == 0 && !hadBaseline)
                {
                    await Task.Delay(350).ConfigureAwait(false);
                    ranked = _processDiskIoRankingService.CaptureTop(count, groupByName);
                }

                var icons = new Avalonia.Media.Imaging.Bitmap?[ranked.Count];
                for (var i = 0; i < ranked.Count; i++)
                {
                    icons[i] = ProcessIconCacheService.GetIcon(ranked[i].ExecutablePath);
                }

                void Apply()
                {
                    var items = QuickOverviewDiskTopProcesses;
                    var maxRate = ranked.Count > 0 ? Math.Max(4096d, ranked[0].TotalBytesPerSecond) : 4096d;
                    for (var i = 0; i < ranked.Count; i++)
                    {
                        if (i < items.Count)
                        {
                            items[i].UpdateFromDiskIo(ranked[i], maxRate, accentBrush, icons[i]);
                        }
                        else
                        {
                            var vm = new QuickOverviewMemoryProcessItemViewModel();
                            vm.UpdateFromDiskIo(ranked[i], maxRate, accentBrush, icons[i]);
                            items.Add(vm);
                        }
                    }

                    while (items.Count > ranked.Count)
                    {
                        items.RemoveAt(items.Count - 1);
                    }

                    OnPropertyChanged(nameof(HasQuickOverviewDiskTopProcesses));
                    OnPropertyChanged(nameof(HasNoQuickOverviewDiskTopProcesses));
                    OnPropertyChanged(nameof(QuickOverviewDetailSummaryText));
                }

                if (Avalonia.Application.Current?.ApplicationLifetime is not Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime ||
                    Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
                {
                    Apply();
                }
                else
                {
                    Avalonia.Threading.Dispatcher.UIThread.Post(Apply);
                }
            }
            finally
            {
                Interlocked.Exchange(ref _diskTopScanGate, 0);
            }
        });
    }

    private static string ResolveActiveIpv4Address()
    {
        try
        {
            foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up ||
                    ni.NetworkInterfaceType is System.Net.NetworkInformation.NetworkInterfaceType.Loopback
                        or System.Net.NetworkInformation.NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                foreach (var addr in ni.GetIPProperties().UnicastAddresses)
                {
                    if (addr.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork &&
                        !System.Net.IPAddress.IsLoopback(addr.Address))
                    {
                        return addr.Address.ToString();
                    }
                }
            }
        }
        catch
        {
            // Keep UI clean if network interface query fails.
        }

        return "--";
    }

    [RelayCommand]
    private void ResetQuickOverviewDailyEnergy()
    {
        _quickOverviewEnergyTracker.ResetDaily();
        _quickOverviewEnergySnapshot = _quickOverviewEnergyTracker.GetSnapshot();
        NotifyQuickOverviewPowerEnergy();
    }

    private void RecordQuickOverviewEnergySample(DateTimeOffset capturedAt, double? cpuWatts, double? gpuWatts)
    {
        _quickOverviewEnergySnapshot = _quickOverviewEnergyTracker.RecordSample(capturedAt, cpuWatts, gpuWatts);
        if (capturedAt.UtcTicks - _lastBatteryPollUtcTicks >= TimeSpan.TicksPerSecond * 2 &&
            Interlocked.Exchange(ref _batteryPollGate, 1) == 0)
        {
            _lastBatteryPollUtcTicks = capturedAt.UtcTicks;
            // Run native battery query off the UI thread so root\WMI health checks never stall Dispatcher.UIThread.
            _ = Task.Run(() =>
            {
                try
                {
                    if (!HardwareDashboard.Application.Native.TuringNativeInterop.TryReadBattery(out var bat))
                    {
                        return;
                    }
                    uint prevPresent;
                    lock (_batterySync)
                    {
                        prevPresent = _latestBatteryInfo.Present;
                        _latestBatteryInfo = bat;
                    }
                    if (prevPresent != bat.Present || bat.Present == 1u)
                    {
                        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                        {
                            if (IsDisposed) return;
                            if (prevPresent != bat.Present) OnPropertyChanged(nameof(IsBatteryPresent));
                            if (bat.Present == 1u) OnPropertyChanged(nameof(QuickOverviewBatteryBadgeText));
                            OnPropertyChanged(nameof(QuickOverviewPowerEnergyTooltipText));
                        });
                    }
                }
                finally
                {
                    Interlocked.Exchange(ref _batteryPollGate, 0);
                }
            });
        }
        NotifyQuickOverviewPowerEnergy();
    }

    private void NotifyQuickOverviewPowerEnergy()
    {
        OnPropertyChanged(nameof(QuickOverviewTotalPowerText));
        OnPropertyChanged(nameof(QuickOverviewEnergyText));
        OnPropertyChanged(nameof(QuickOverviewPowerEnergyTooltipText));
    }

    private void FlushQuickOverviewEnergyTracker()
    {
        if (_quickOverviewSaveTimer is { IsEnabled: true } timer)
        {
            timer.Stop();
            SavePreferences();
        }

        _quickOverviewEnergyTracker.FlushDaily();
    }

    [RelayCommand]
    public void RefreshQuickOverviewMemoryTopProcesses()
    {
        if (!QuickOverviewShowMemoryTopProcesses || !QuickOverviewMemoryTopProcessesExpanded || !IsQuickOverviewDetailMemory)
        {
            return;
        }

        if (Interlocked.Exchange(ref _memoryTopScanGate, 1) != 0)
        {
            return;
        }

        var totalBytes = MemoryTotalBytes > 0 ? ToByteCount(MemoryTotalBytes) : 0UL;
        var usedBytes = MemoryUsedBytes > 0 ? MemoryUsedBytes : 0d;
        var barScaleMode = QuickOverviewMemoryTopProcessBarScale;
        var count = QuickOverviewMemoryTopProcessCount;
        var groupByName = QuickOverviewGroupMemoryTopProcessesByName;
        var usePrivate = QuickOverviewMemoryTopProcessMetric == "PrivateBytes";
        var accentBrush = QuickOverviewMemoryRingBrush;

        _ = Task.Run(() =>
        {
            try
            {
                var ranked = ProcessMemoryRankingService.CaptureTop(
                    totalBytes,
                    count,
                    groupByName,
                    usePrivate);
                var icons = new Avalonia.Media.Imaging.Bitmap?[ranked.Count];
                for (var i = 0; i < ranked.Count; i++)
                {
                    icons[i] = ProcessIconCacheService.GetIcon(ranked[i].ExecutablePath);
                }

                void Apply()
                {
                    var items = QuickOverviewMemoryTopProcesses;
                    var maxPct = ranked.Count > 0 ? Math.Max(1d, ranked[0].PercentOfTotal) : 100d;
                    for (var i = 0; i < ranked.Count; i++)
                    {
                        if (i < items.Count)
                        {
                            items[i].UpdateFrom(ranked[i], maxPct, usedBytes, barScaleMode, accentBrush, icons[i]);
                        }
                        else
                        {
                            var vm = new QuickOverviewMemoryProcessItemViewModel();
                            vm.UpdateFrom(ranked[i], maxPct, usedBytes, barScaleMode, accentBrush, icons[i]);
                            items.Add(vm);
                        }
                    }

                    while (items.Count > ranked.Count)
                    {
                        items.RemoveAt(items.Count - 1);
                    }

                    OnPropertyChanged(nameof(HasQuickOverviewMemoryTopProcesses));
                    OnPropertyChanged(nameof(HasNoQuickOverviewMemoryTopProcesses));
                    OnPropertyChanged(nameof(QuickOverviewMemoryTopSummaryText));
                }

                if (Avalonia.Application.Current?.ApplicationLifetime is not Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime ||
                    Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
                {
                    Apply();
                }
                else
                {
                    Avalonia.Threading.Dispatcher.UIThread.Post(Apply);
                }
            }
            finally
            {
                Interlocked.Exchange(ref _memoryTopScanGate, 0);
            }
        });
    }

    partial void OnQuickOverviewShowMemoryTopProcessesChanged(bool value)
    {
        if (!value && QuickOverviewMemoryTopProcessesExpanded)
        {
            QuickOverviewMemoryTopProcessesExpanded = false;
        }

        OnPropertyChanged(nameof(QuickOverviewMemoryTopCardHeight));
        OnPropertyChanged(nameof(QuickOverviewExpandedHeight));
        PersistQuickOverviewChange();
    }

    partial void OnQuickOverviewMemoryTopProcessesExpandedChanged(bool value)
    {
        OnPropertyChanged(nameof(QuickOverviewMemoryTopChevronText));
        OnPropertyChanged(nameof(QuickOverviewMemoryTopCardHeight));
        OnPropertyChanged(nameof(QuickOverviewExpandedHeight));
        NotifyQuickOverviewDetailModeFlags();
        PersistQuickOverviewChange();
    }

    partial void OnQuickOverviewDetailModeChanged(string value)
    {
        NotifyQuickOverviewDetailModeFlags();
        OnPropertyChanged(nameof(QuickOverviewDetailTitleText));
        OnPropertyChanged(nameof(QuickOverviewDetailAccentBrush));
        OnPropertyChanged(nameof(QuickOverviewDetailSummaryText));
        OnPropertyChanged(nameof(HasQuickOverviewDetailRefresh));
    }

    private void NotifyQuickOverviewDetailModeFlags()
    {
        OnPropertyChanged(nameof(IsQuickOverviewDetailMemory));
        OnPropertyChanged(nameof(IsQuickOverviewDetailCpu));
        OnPropertyChanged(nameof(IsQuickOverviewDetailGpu));
        OnPropertyChanged(nameof(IsQuickOverviewDetailDisk));
        OnPropertyChanged(nameof(IsQuickOverviewDetailNetwork));
        OnPropertyChanged(nameof(IsQuickOverviewCardActiveCpu));
        OnPropertyChanged(nameof(IsQuickOverviewCardActiveGpu));
        OnPropertyChanged(nameof(IsQuickOverviewCardActiveMemory));
        OnPropertyChanged(nameof(IsQuickOverviewCardActiveDisk));
        OnPropertyChanged(nameof(IsQuickOverviewCardActiveNetwork));
        OnPropertyChanged(nameof(IsQuickOverviewCardDimmedCpu));
        OnPropertyChanged(nameof(IsQuickOverviewCardDimmedGpu));
        OnPropertyChanged(nameof(IsQuickOverviewCardDimmedMemory));
        OnPropertyChanged(nameof(IsQuickOverviewCardDimmedDisk));
        OnPropertyChanged(nameof(IsQuickOverviewCardDimmedNetwork));
    }

    partial void OnQuickOverviewMemoryTopProcessCountChanged(int value)
    {
        OnPropertyChanged(nameof(QuickOverviewMemoryTopBadgeText));
        OnPropertyChanged(nameof(QuickOverviewMemoryTopCardHeight));
        OnPropertyChanged(nameof(QuickOverviewExpandedHeight));
        OnPropertyChanged(nameof(IsQuickOverviewMemoryCount3));
        OnPropertyChanged(nameof(IsQuickOverviewMemoryCount5));
        OnPropertyChanged(nameof(IsQuickOverviewMemoryCount8));
        OnPropertyChanged(nameof(IsQuickOverviewMemoryCount10));
        PersistQuickOverviewChange();
    }

    partial void OnQuickOverviewGroupMemoryTopProcessesByNameChanged(bool value)
    {
        if (QuickOverviewMemoryTopProcessesExpanded)
        {
            RefreshQuickOverviewActiveDetail();
        }

        PersistQuickOverviewChange();
    }

    partial void OnQuickOverviewMemoryTopProcessMetricChanged(string value)
    {
        OnPropertyChanged(nameof(IsQuickOverviewMemoryWorkingSet));
        OnPropertyChanged(nameof(IsQuickOverviewMemoryPrivateBytes));
        OnPropertyChanged(nameof(QuickOverviewMemoryTopMetricLabelText));
        PersistQuickOverviewChange();
    }

    partial void OnQuickOverviewMemoryTopProcessBarScaleChanged(string value)
    {
        OnPropertyChanged(nameof(IsQuickOverviewMemoryBarUsedShare));
        OnPropertyChanged(nameof(IsQuickOverviewMemoryBarTotalShare));
        OnPropertyChanged(nameof(IsQuickOverviewMemoryBarRelativeTop1));
        OnPropertyChanged(nameof(QuickOverviewMemoryTopBarScaleBadgeText));
        PersistQuickOverviewChange();
    }

    partial void OnQuickOverviewTrendExpandedChanged(bool value)
    {
        OnPropertyChanged(nameof(QuickOverviewTrendChevronText));
        OnPropertyChanged(nameof(QuickOverviewTrendCardHeight));
        OnPropertyChanged(nameof(QuickOverviewExpandedHeight));
        PersistQuickOverviewChange();
    }

    partial void OnQuickOverviewTrendHeightChanged(double value)
    {
        OnPropertyChanged(nameof(QuickOverviewTrendCardHeight));
        OnPropertyChanged(nameof(QuickOverviewExpandedHeight));
        OnPropertyChanged(nameof(IsQuickOverviewTrendSizeSmall));
        OnPropertyChanged(nameof(IsQuickOverviewTrendSizeMedium));
        OnPropertyChanged(nameof(IsQuickOverviewTrendSizeLarge));
        PersistQuickOverviewChange();
    }

    partial void OnQuickOverviewPanelWidthChanged(double value)
    {
        var clamped = double.IsFinite(value) ? Math.Clamp(Math.Round(value), 440d, 1080d) : 640d;
        if (Math.Abs(clamped - value) > 0.01d)
        {
            QuickOverviewPanelWidth = clamped;
            return;
        }

        PersistQuickOverviewChange();
    }

    partial void OnQuickOverviewEnergyTrackingScopeChanged(string value)
    {
        OnPropertyChanged(nameof(IsQuickOverviewEnergySession));
        OnPropertyChanged(nameof(IsQuickOverviewEnergyDaily));
        NotifyQuickOverviewPowerEnergy();
        PersistQuickOverviewChange();
    }

    private void PersistQuickOverviewChange()
    {
        if (_initializingQuickOverview)
        {
            return;
        }

        if (Avalonia.Application.Current?.ApplicationLifetime is not Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)
        {
            SavePreferences();
            return;
        }

        // Defer JSON persistence slightly so collapse/expand clicks render with
        // zero synchronous disk I/O hitch on the interaction frame.
        if (_quickOverviewSaveTimer is null)
        {
            _quickOverviewSaveTimer = new Avalonia.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(220),
            };
            _quickOverviewSaveTimer.Tick += (_, _) =>
            {
                _quickOverviewSaveTimer.Stop();
                SavePreferences();
            };
        }

        _quickOverviewSaveTimer.Stop();
        _quickOverviewSaveTimer.Start();
    }

    partial void OnQuickOverviewEnabledChanged(bool value) => PersistQuickOverviewChange();
    partial void OnQuickOverviewEdgeDockEnabledChanged(bool value) => PersistQuickOverviewChange();
    partial void OnQuickOverviewHoverExpandEnabledChanged(bool value) => PersistQuickOverviewChange();
    partial void OnQuickOverviewAutoCollapseEnabledChanged(bool value) => PersistQuickOverviewChange();
    partial void OnQuickOverviewPinnedChanged(bool value) => PersistQuickOverviewChange();
    partial void OnQuickOverviewShowExtraMetricsChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowQuickOverviewCpuFan));
        OnPropertyChanged(nameof(ShowQuickOverviewCpuCoreLoad));
        OnPropertyChanged(nameof(ShowQuickOverviewGpuPower));
        OnPropertyChanged(nameof(ShowQuickOverviewGpuFan));
        PersistQuickOverviewChange();
    }
    partial void OnQuickOverviewEdgeOffsetChanged(double value) => PersistQuickOverviewChange();
    partial void OnQuickOverviewEdgeHandleStyleChanged(string value)
    {
        OnPropertyChanged(nameof(IsQuickOverviewLightSeam));
        OnPropertyChanged(nameof(IsQuickOverviewContourTab));
        PersistQuickOverviewChange();
    }
    partial void OnQuickOverviewAllowDuringGameChanged(bool value) => PersistQuickOverviewChange();

    partial void OnQuickOverviewLayoutChanged(string value)
    {
        OnPropertyChanged(nameof(IsQuickOverviewCompact));
        OnPropertyChanged(nameof(IsQuickOverviewTrendFirst));
        OnPropertyChanged(nameof(QuickOverviewMiddleRow));
        OnPropertyChanged(nameof(QuickOverviewBottomRow));
        OnPropertyChanged(nameof(QuickOverviewTrendRow));
        OnPropertyChanged(nameof(QuickOverviewPrimaryCardHeight));
        OnPropertyChanged(nameof(QuickOverviewMiddleCardHeight));
        OnPropertyChanged(nameof(QuickOverviewBottomCardHeight));
        OnPropertyChanged(nameof(QuickOverviewTrendCardHeight));
        OnPropertyChanged(nameof(QuickOverviewExpandedHeight));
        PersistQuickOverviewChange();
    }

    partial void OnQuickOverviewShortcutChanged(string value)
    {
        OnPropertyChanged(nameof(IsQuickOverviewCtrlShiftShortcut));
        OnPropertyChanged(nameof(IsQuickOverviewCtrlAltShortcut));
        OnPropertyChanged(nameof(QuickOverviewShortcutDisplayText));
        PersistQuickOverviewChange();
    }

    partial void OnQuickOverviewHotkeyRegisteredChanged(bool value) =>
        OnPropertyChanged(nameof(QuickOverviewHotkeyStatusText));

    partial void OnGoodSensorCountTextChanged(string value)
    {
        OnPropertyChanged(nameof(QuickOverviewSensorQualityText));
        OnPropertyChanged(nameof(QuickOverviewSensorQualityDetailText));
    }

    partial void OnCurrentAlertCountTextChanged(string value) =>
        OnPropertyChanged(nameof(QuickOverviewAlertStateText));

    partial void OnLastSampleTextChanged(string value) =>
        OnPropertyChanged(nameof(QuickOverviewLastSampleText));

    partial void OnQuickOverviewEdgeChanged(string value)
    {
        OnPropertyChanged(nameof(IsQuickOverviewLeft));
        OnPropertyChanged(nameof(IsQuickOverviewRight));
        OnPropertyChanged(nameof(IsQuickOverviewTop));
        PersistQuickOverviewChange();
    }
}
