// SPDX-License-Identifier: GPL-3.0-or-later

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Avalonia.Media;
using HardwareDashboard.Overlay.Controls;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.UI.ViewModels;

public partial class MainViewModel
{
    private bool _initializingQuickOverview;
    private readonly string[] _quickOverviewTrendTicks = ["--:--", "--:--", "--:--", "--:--", "--:--", "--:--"];

    [ObservableProperty] private bool _quickOverviewEnabled = true;
    [ObservableProperty] private bool _quickOverviewEdgeDockEnabled = true;
    [ObservableProperty] private bool _quickOverviewHoverExpandEnabled = true;
    [ObservableProperty] private bool _quickOverviewAutoCollapseEnabled = true;
    [ObservableProperty] private bool _quickOverviewPinned;
    [ObservableProperty] private string _quickOverviewEdge = "Right";
    [ObservableProperty] private double _quickOverviewEdgeOffset = 0.18;
    [ObservableProperty] private bool _quickOverviewAllowDuringGame;
    [ObservableProperty] private string _quickOverviewShortcut = "CtrlShiftSpace";
    [ObservableProperty] private bool _quickOverviewHotkeyRegistered = true;
    [ObservableProperty] private string _quickOverviewLayout = "Compact";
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
    public double QuickOverviewPrimaryCardHeight => IsQuickOverviewTrendFirst ? 145d : 158d;
    public double QuickOverviewMiddleCardHeight => IsQuickOverviewTrendFirst ? 145d : 155d;
    public double QuickOverviewBottomCardHeight => IsQuickOverviewTrendFirst ? 100d : 118d;
    public double QuickOverviewTrendCardHeight => IsQuickOverviewTrendFirst ? 236d : 184d;
    public double QuickOverviewExpandedHeight => IsQuickOverviewTrendFirst ? 770d : 752d;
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

    public string QuickOverviewMemoryCapacityText => MemoryCapacityUsageText
        .Replace(" GiB / ", "/", StringComparison.Ordinal)
        .Replace(" GiB", "G", StringComparison.Ordinal)
        .Replace(" MiB / ", "/", StringComparison.Ordinal)
        .Replace(" MiB", "M", StringComparison.Ordinal);

    public string QuickOverviewMemoryCapacityFullText => MemoryCapacityUsageText
        .Replace(" GiB / ", "/", StringComparison.Ordinal)
        .Replace(" MiB / ", "/", StringComparison.Ordinal);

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

    public string QuickOverviewSensorQualityText => IsEnglishLanguage
        ? GoodSensorCountText
        : GoodSensorCountText.Replace(" GOOD", " 正常", StringComparison.Ordinal);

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
            QuickOverviewAutoCollapseEnabled = preferences.AutoCollapseEnabled;
            QuickOverviewPinned = preferences.Pinned;
            QuickOverviewEdge = preferences.Edge;
            QuickOverviewEdgeOffset = preferences.EdgeOffset;
            QuickOverviewAllowDuringGame = preferences.AllowDuringGame;
            QuickOverviewShortcut = preferences.Shortcut;
            QuickOverviewLayout = preferences.Layout;
            QuickOverviewEdgeHandleStyle = preferences.EdgeHandleStyle;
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
        QuickOverviewEdgeHandleStyle);

    [RelayCommand]
    private void SelectQuickOverviewEdge(string? edge) =>
        QuickOverviewEdge = edge is "Left" or "Top" ? edge : "Right";

    [RelayCommand]
    private void ToggleQuickOverviewPin() => QuickOverviewPinned = !QuickOverviewPinned;

    [RelayCommand]
    private void SelectQuickOverviewShortcut(string? shortcut) =>
        QuickOverviewShortcut = shortcut == "CtrlAltSpace" ? shortcut : "CtrlShiftSpace";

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

    partial void OnGoodSensorCountTextChanged(string value) =>
        OnPropertyChanged(nameof(QuickOverviewSensorQualityText));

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
