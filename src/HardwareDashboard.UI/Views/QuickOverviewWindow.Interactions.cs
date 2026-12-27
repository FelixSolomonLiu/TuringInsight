// SPDX-License-Identifier: GPL-3.0-or-later

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Threading;
using HardwareDashboard.UI.Services;
using HardwareDashboard.UI.ViewModels;

namespace HardwareDashboard.UI.Views;

public partial class QuickOverviewWindow
{
    private void UpdatePinLabel() => PinButton.Content = _viewModel.Text.Get(
        _viewModel.QuickOverviewPinned ? "QuickOverviewUnpin" : "QuickOverviewPin");

    private void OnPinClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs args) =>
        _viewModel.ToggleQuickOverviewPinCommand.Execute(null);

    private void OnMemoryCardPointerPressed(object? sender, PointerPressedEventArgs args)
    {
        if (!_viewModel.QuickOverviewShowMemoryTopProcesses)
        {
            return;
        }

        _viewModel.SelectQuickOverviewDetailModeCommand.Execute("Memory");
        SyncMemoryTopTimer();
        ScheduleExpandedHeightSync();
        args.Handled = true;
    }

    private void OnMetricCardPointerPressed(object? sender, PointerPressedEventArgs args)
    {
        if (sender is not Border border || border.Tag is not string mode ||
            !args.GetCurrentPoint(border).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (args.ClickCount >= 2)
        {
            NavigateDashboardForCard(mode);
            args.Handled = true;
            return;
        }

        _viewModel.SelectQuickOverviewDetailModeCommand.Execute(mode);
        SyncMemoryTopTimer();
        ScheduleExpandedHeightSync();
        args.Handled = true;
    }

    private void OnStatusCardPointerPressed(object? sender, PointerPressedEventArgs args)
    {
        if (args.Source is Visual source)
        {
            for (Visual? cur = source; cur is not null && !ReferenceEquals(cur, StatusCard); cur = cur.Parent as Visual)
            {
                if (cur is Button)
                {
                    return;
                }
            }
        }

        _viewModel.NavigateToPage(_viewModel.IsQuickOverviewAlertActionAvailable ? "History" : "Sensors");
        OnOpenFullClicked(sender, args);
        args.Handled = true;
    }

    private void NavigateDashboardForCard(string mode)
    {
        switch (mode)
        {
            case "Cpu":
                _viewModel.NavigateToPage("Performance");
                _viewModel.SelectPerformanceTabCommand.Execute("Cpu");
                break;
            case "Gpu":
                _viewModel.NavigateToPage("Performance");
                _viewModel.SelectPerformanceTabCommand.Execute("Gpu");
                break;
            case "Memory":
                _viewModel.NavigateToPage("Performance");
                _viewModel.SelectPerformanceTabCommand.Execute("Memory");
                break;
            case "Disk":
                _viewModel.NavigateToPage("Performance");
                _viewModel.SelectPerformanceTabCommand.Execute("Io");
                break;
            case "Network":
                _viewModel.NavigateToPage("Hardware");
                break;
        }

        OnOpenFullClicked(this, new Avalonia.Interactivity.RoutedEventArgs());
    }

    private void OnPowerEnergyPillPressed(object? sender, PointerPressedEventArgs args)
    {
        if (args.GetCurrentPoint(PowerEnergyPill).Properties.IsLeftButtonPressed)
        {
            _viewModel.ToggleQuickOverviewEnergyScopeCommand.Execute(null);
            args.Handled = true;
        }
    }

    private async Task TryCopyToClipboardAsync(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is not null)
            {
                await clipboard.SetTextAsync(text);
            }
        }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException)
        {
            // Clipboard may be temporarily locked by another Windows process.
        }
    }

    private async void OnCopyPowerEnergyClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        await TryCopyToClipboardAsync($"{_viewModel.QuickOverviewTotalPowerText} · {_viewModel.QuickOverviewEnergyText}\n{_viewModel.QuickOverviewPowerEnergyTooltipText}");
    }

    private void OnResetDailyEnergyClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs args) =>
        _viewModel.ResetQuickOverviewDailyEnergyCommand.Execute(null);

    private async void OnCopyIpClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        var ip = _viewModel.QuickOverviewActiveIpv4Text;
        if (!string.IsNullOrWhiteSpace(ip) && ip != "--")
        {
            await TryCopyToClipboardAsync(ip);
        }
    }

    private void OnProcessRowPointerPressed(object? sender, PointerPressedEventArgs args)
    {
        if (sender is not Border border || border.DataContext is not QuickOverviewMemoryProcessItemViewModel item)
        {
            return;
        }

        if (args.GetCurrentPoint(border).Properties.IsLeftButtonPressed)
        {
            if (args.ClickCount >= 2)
            {
                ProcessCpuRankingService.OpenFolderSelectingFile(item.ExecutablePath);
            }
            else if (border.ContextMenu is { } menu)
            {
                menu.Open(border);
            }
            args.Handled = true;
        }
    }

    private static void OnProcessOpenFolderClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (sender is MenuItem { DataContext: QuickOverviewMemoryProcessItemViewModel item })
        {
            ProcessCpuRankingService.OpenFolderSelectingFile(item.ExecutablePath);
        }
    }

    private async void OnProcessCopyInfoClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (sender is MenuItem { DataContext: QuickOverviewMemoryProcessItemViewModel item })
        {
            await TryCopyToClipboardAsync($"{item.DisplayName} | PID {item.PrimaryProcessId} | {item.SizeText} ({item.PercentText}) | {item.ExecutablePath ?? ""}".Trim());
        }
    }

    private async void OnProcessCopyPathClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (sender is MenuItem { DataContext: QuickOverviewMemoryProcessItemViewModel item } &&
            !string.IsNullOrWhiteSpace(item.ExecutablePath))
        {
            await TryCopyToClipboardAsync(item.ExecutablePath);
        }
    }

    private static void OnOpenTaskManagerClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs args) =>
        ProcessCpuRankingService.OpenTaskManager();

    private void OnTrendLegendPressed(object? sender, PointerPressedEventArgs args)
    {
        if (sender is not Control ctrl || ctrl.Tag is not string series)
        {
            return;
        }

        if (args.ClickCount >= 2)
        {
            var onlyThisVisible = IsSeriesVisible(series) &&
                new[] { "Cpu", "Gpu", "Mem", "Disk" }.Count(IsSeriesVisible) == 1;
            foreach (var key in new[] { "Cpu", "Gpu", "Mem", "Disk" })
            {
                SetSeriesVisible(key, onlyThisVisible || key == series);
            }
        }
        else
        {
            SetSeriesVisible(series, !IsSeriesVisible(series));
        }

        args.Handled = true;
    }

    private bool IsSeriesVisible(string series) => series switch
    {
        "Cpu" => QuickCpuTrendLine.IsVisible,
        "Gpu" => QuickGpuTrendLine.IsVisible,
        "Mem" => QuickMemoryTrendLine.IsVisible,
        "Disk" => QuickStorageTrendLine.IsVisible,
        _ => true,
    };

    private void SetSeriesVisible(string series, bool visible)
    {
        var opacity = visible ? 1d : 0.28d;
        switch (series)
        {
            case "Cpu": QuickCpuTrendLine.IsVisible = visible; LegendCpu.Opacity = opacity; break;
            case "Gpu": QuickGpuTrendLine.IsVisible = visible; LegendGpu.Opacity = opacity; break;
            case "Mem": QuickMemoryTrendLine.IsVisible = visible; LegendMem.Opacity = opacity; break;
            case "Disk": QuickStorageTrendLine.IsVisible = visible; LegendDisk.Opacity = opacity; break;
        }
    }

    private void OnMemoryTopHeaderPressed(object? sender, PointerPressedEventArgs args)
    {
        _viewModel.ToggleQuickOverviewMemoryTopProcessesExpandedCommand.Execute(null);
        SyncMemoryTopTimer();
        ScheduleExpandedHeightSync();
        args.Handled = true;
    }

    private void OnTrendHeaderPressed(object? sender, PointerPressedEventArgs args)
    {
        if (args.Source is Visual source)
        {
            for (Visual? cur = source; cur is not null && !ReferenceEquals(cur, TrendHeader); cur = cur.Parent as Visual)
            {
                if (cur is Button or ComboBox || (cur is Border b && b.Classes.Contains("legendChip")))
                {
                    return;
                }
            }
        }

        _viewModel.ToggleQuickOverviewTrendExpandedCommand.Execute(null);
        ScheduleExpandedHeightSync();
        args.Handled = true;
    }

    private void UpdatePanelResizeGrips(bool visible)
    {
        if (PanelResizeGrip is null || PanelResizeCornerGrip is null)
        {
            return;
        }

        PanelResizeGrip.IsVisible = visible;
        PanelResizeCornerGrip.IsVisible = visible;
        var isLeftDock = _viewModel.QuickOverviewEdge == "Left";
        PanelResizeGrip.HorizontalAlignment = isLeftDock
            ? Avalonia.Layout.HorizontalAlignment.Right
            : Avalonia.Layout.HorizontalAlignment.Left;
        PanelResizeCornerGrip.HorizontalAlignment = isLeftDock
            ? Avalonia.Layout.HorizontalAlignment.Right
            : Avalonia.Layout.HorizontalAlignment.Left;
        PanelResizeCornerGrip.Margin = isLeftDock ? new Thickness(0, 0, 3, 3) : new Thickness(3, 0, 0, 3);
        PanelResizeCornerGrip.Cursor = new Cursor(isLeftDock ? StandardCursorType.BottomRightCorner : StandardCursorType.BottomLeftCorner);
        if (PanelResizeCornerGlyph is not null)
        {
            PanelResizeCornerGlyph.HorizontalAlignment = isLeftDock
                ? Avalonia.Layout.HorizontalAlignment.Right
                : Avalonia.Layout.HorizontalAlignment.Left;
            PanelResizeCornerGlyph.Data = Geometry.Parse(isLeftDock
                ? "M0,10 L10,0 M4,10 L10,4 M8,10 L10,8"
                : "M0,0 L10,10 M0,4 L6,10 M0,8 L2,10");
        }
    }

    private void OnPanelResizeGripPressed(object? sender, PointerPressedEventArgs args) =>
        BeginPanelResize(args, includeHeight: false, PanelResizeGrip);

    private void OnPanelResizeCornerGripPressed(object? sender, PointerPressedEventArgs args) =>
        BeginPanelResize(args, includeHeight: true, PanelResizeCornerGrip);

    private void BeginPanelResize(PointerPressedEventArgs args, bool includeHeight, Control captureTarget)
    {
        if (!args.GetCurrentPoint(captureTarget).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (args.ClickCount >= 2)
        {
            _panelDragPreviewWidth = null;
            _trendDragPreviewHeight = null;
            _viewModel.QuickOverviewPanelWidth = DefaultExpandedWidth;
            ApplyGeometry(preserveTop: true);
            args.Handled = true;
            return;
        }

        _resizingPanel = true;
        _resizingPanelWithHeight = includeHeight;
        _panelResizeStartWidth = Width;
        _panelResizeStartTrendHeight = _viewModel.QuickOverviewTrendCardHeight;
        _panelDragPreviewWidth = _panelResizeStartWidth;
        if (includeHeight && _viewModel.QuickOverviewTrendExpanded)
        {
            _trendDragPreviewHeight = _panelResizeStartTrendHeight;
        }

        if (OperatingSystem.IsWindows() && GetCursorPos(out var pt))
        {
            _panelResizeStartScreenX = pt.X;
            _panelResizeStartScreenY = pt.Y;
        }
        else
        {
            var local = args.GetPosition(this);
            _panelResizeStartScreenX = (int)Math.Round(local.X * _screenScale);
            _panelResizeStartScreenY = (int)Math.Round(local.Y * _screenScale);
        }

        args.Pointer.Capture(captureTarget);
        args.Handled = true;
    }

    private void OnPanelResizeGripMoved(object? sender, PointerEventArgs args)
    {
        if (!_resizingPanel)
        {
            return;
        }

        int curX, curY;
        if (OperatingSystem.IsWindows() && GetCursorPos(out var pt))
        {
            curX = pt.X;
            curY = pt.Y;
        }
        else
        {
            var local = args.GetPosition(this);
            curX = (int)Math.Round(local.X * _screenScale);
            curY = (int)Math.Round(local.Y * _screenScale);
        }

        var isLeftDock = _viewModel.QuickOverviewEdge == "Left";
        var deltaX = (isLeftDock ? (curX - _panelResizeStartScreenX) : (_panelResizeStartScreenX - curX)) / _screenScale;
        var maxWidth = Math.Min(MaxExpandedWidth, Math.Max(MinExpandedWidth, _workingArea.Width / _screenScale - 16d));
        var nextWidth = Math.Clamp(Math.Round(_panelResizeStartWidth + deltaX), MinExpandedWidth, maxWidth);

        double? nextTrend = _trendDragPreviewHeight;
        if (_resizingPanelWithHeight && _viewModel.QuickOverviewTrendExpanded)
        {
            var deltaY = (curY - _panelResizeStartScreenY) / _screenScale;
            nextTrend = Math.Clamp(Math.Round(_panelResizeStartTrendHeight + deltaY), 120d, 340d);
        }

        if (_panelDragPreviewWidth == nextWidth && _trendDragPreviewHeight == nextTrend)
        {
            args.Handled = true;
            return;
        }

        _panelDragPreviewWidth = nextWidth;
        if (_resizingPanelWithHeight && _viewModel.QuickOverviewTrendExpanded && nextTrend.HasValue)
        {
            _trendDragPreviewHeight = nextTrend.Value;
            TrendCard.Height = nextTrend.Value;
        }

        ApplyGeometry(preserveTop: true);
        args.Handled = true;
    }

    private void OnPanelResizeGripReleased(object? sender, PointerReleasedEventArgs args)
    {
        if (!_resizingPanel)
        {
            return;
        }

        _resizingPanel = false;
        var resizedHeight = _resizingPanelWithHeight && _viewModel.QuickOverviewTrendExpanded;
        _resizingPanelWithHeight = false;
        args.Pointer.Capture(null);

        var finalWidth = _panelDragPreviewWidth ?? _viewModel.QuickOverviewPanelWidth;
        _panelDragPreviewWidth = null;
        _viewModel.QuickOverviewPanelWidth = finalWidth;

        if (resizedHeight && _trendDragPreviewHeight is { } finalTrend)
        {
            _trendDragPreviewHeight = null;
            _viewModel.QuickOverviewTrendHeight = finalTrend;
        }

        ApplyGeometry(preserveTop: true);
        ScheduleExpandedHeightSync();
        args.Handled = true;
    }

    private void OnTrendResizeGripPressed(object? sender, PointerPressedEventArgs args)
    {
        if (!args.GetCurrentPoint(TrendResizeGrip).Properties.IsLeftButtonPressed || !_viewModel.QuickOverviewTrendExpanded)
        {
            return;
        }

        _resizingTrend = true;
        _trendResizeStartY = args.GetPosition(this).Y;
        _trendResizeStartHeight = _viewModel.QuickOverviewTrendCardHeight;
        _trendDragPreviewHeight = _trendResizeStartHeight;
        args.Pointer.Capture(TrendResizeGrip);
        args.Handled = true;
    }

    private void OnTrendResizeGripMoved(object? sender, PointerEventArgs args)
    {
        if (!_resizingTrend)
        {
            return;
        }

        var deltaY = args.GetPosition(this).Y - _trendResizeStartY;
        var next = Math.Clamp(Math.Round(_trendResizeStartHeight + deltaY), 120d, 340d);
        if (_trendDragPreviewHeight == next)
        {
            args.Handled = true;
            return;
        }

        _trendDragPreviewHeight = next;
        TrendCard.Height = next;
        ApplyGeometry(preserveTop: true);
        args.Handled = true;
    }

    private void OnTrendResizeGripReleased(object? sender, PointerReleasedEventArgs args)
    {
        if (!_resizingTrend)
        {
            return;
        }

        _resizingTrend = false;
        args.Pointer.Capture(null);
        var finalHeight = _trendDragPreviewHeight ?? _viewModel.QuickOverviewTrendHeight;
        _trendDragPreviewHeight = null;
        _viewModel.QuickOverviewTrendHeight = finalHeight;
        ScheduleExpandedHeightSync();
        args.Handled = true;
    }
}
