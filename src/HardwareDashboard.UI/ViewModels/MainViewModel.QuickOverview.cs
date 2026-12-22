// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HardwareDashboard.Overlay.Controls;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.UI.ViewModels;

public partial class MainViewModel
{
    private static readonly IBrush QuickOverviewNormalMemoryBrush = Brush.Parse("#7CFF6B");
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
    [ObservableProperty] private string _quickOverviewEdgeHandleStyle = "LightSeam";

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
    public double QuickOverviewPrimaryCardHeight => 140d;
    public double QuickOverviewMiddleCardHeight => 140d;
    public double QuickOverviewBottomCardHeight => 96d;
    public double QuickOverviewTrendCardHeight => IsQuickOverviewTrendFirst ? 236d : 190d;
    public double QuickOverviewExpandedHeight => IsQuickOverviewTrendFirst ? 734d : 708d;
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
        GpuMemoryCompactText.Replace(" / ", "/", StringComparison.Ordinal);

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
        }
        finally
        {
            _initializingQuickOverview = false;
        }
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
        QuickOverviewHoverDelayMilliseconds);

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

    private void PersistQuickOverviewChange()
    {
        if (!_initializingQuickOverview)
        {
            SavePreferences();
        }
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
