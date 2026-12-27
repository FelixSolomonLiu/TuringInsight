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
    private void ApplyBackdropMaterial()
    {
        // Acrylic/blur can be unavailable over exclusive presentation surfaces,
        // remote sessions, or older Windows compositor paths. In those cases an
        // almost-opaque surface preserves contrast instead of leaking the desktop
        // through the live values. The cheaper opaque path is also used in games.
        var blurAvailable = ActualTransparencyLevel == WindowTransparencyLevel.AcrylicBlur ||
            ActualTransparencyLevel == WindowTransparencyLevel.Blur;
        var gameActive = _viewModel.GameHudRuntimeState == "CONNECTED";
        var opaque = !blurAvailable || gameActive;
        var baseColor = Avalonia.Application.Current?.Resources["PanelDeepBrush"] is ISolidColorBrush panelSolid
            ? panelSolid.Color
            : ThemeVisualState.CurrentQuickPanelOpaqueColor;
        var material = new SolidColorBrush(Color.FromArgb(opaque ? (byte)252 : (byte)245, baseColor.R, baseColor.G, baseColor.B));
        var borderBrush = Avalonia.Application.Current?.Resources["HairlineBrush"] is IBrush themeBorder
            ? themeBorder
            : PanelBorderBrush;
        MorphSurface.Background = material;
        MorphSurface.BorderBrush = borderBrush;
        if (!_motionActive)
        {
            PanelRoot.Background = material;
            PanelRoot.BorderBrush = borderBrush;
        }
    }

    private void SelectScreenAtCursor()
    {
        PixelPoint cursor;
        if (OperatingSystem.IsWindows() && GetCursorPos(out var nativePoint))
        {
            cursor = new PixelPoint(nativePoint.X, nativePoint.Y);
        }
        else
        {
            cursor = Position;
        }

        var screen = Screens.ScreenFromPoint(cursor) ?? Screens.Primary;
        _workingArea = screen?.WorkingArea ?? new PixelRect(0, 0, 1920, 1080);
        _screenScale = Math.Max(0.5d, screen?.Scaling ?? 1d);
    }

    private void ScheduleExpandedHeightSync()
    {
        if (_heightSyncPending || _disposed || !_expanded || _motionActive)
        {
            return;
        }

        _heightSyncPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            _heightSyncPending = false;
            if (!_disposed && _expanded && !_motionActive)
            {
                ApplyGeometry(preserveTop: true);
            }
        }, DispatcherPriority.Loaded);
    }

    private void ApplyGeometry(bool preserveTop = false)
    {
        if (_workingArea.Width <= 0 || _workingArea.Height <= 0)
        {
            SelectScreenAtCursor();
        }

        var maxWidth = Math.Max(MinExpandedWidth, _workingArea.Width / _screenScale - 16d);
        var maxHeight = Math.Max(320d, _workingArea.Height / _screenScale - 16d);
        var sheetVisible = _expanded || MorphSurface.IsVisible;
        var desiredWidth = _panelDragPreviewWidth ?? _viewModel.QuickOverviewPanelWidth;
        var targetWidth = sheetVisible
            ? Math.Clamp(desiredWidth, Math.Min(MinExpandedWidth, maxWidth), Math.Min(MaxExpandedWidth, maxWidth))
            : _viewModel.QuickOverviewEdge == "Top"
                ? HandleCrossLength
                : HandleNormalLength;
        Width = targetWidth;
        UpdatePanelResizeGrips(sheetVisible && !_motionActive);
        ApplyCardColumns(sheetVisible && targetWidth < 525d);
        var targetHeight = sheetVisible
            ? MeasureTargetExpandedHeight(targetWidth, maxHeight)
            : _viewModel.QuickOverviewEdge == "Top"
                ? HandleNormalLength
                : HandleCrossLength;

        if (!sheetVisible)
        {
            _seamShift.X = _contourShift.X = 0d;
            _seamShift.Y = _contourShift.Y = 0d;
        }
        ApplyHandleAppearance(hovered: false);
        MorphSurface.RenderTransformOrigin = _viewModel.QuickOverviewEdge switch
        {
            "Left" => new RelativePoint(0d, 0.5d, RelativeUnit.Relative),
            "Top" => new RelativePoint(0.5d, 0d, RelativeUnit.Relative),
            _ => new RelativePoint(1d, 0.5d, RelativeUnit.Relative),
        };

        if (sheetVisible && preserveTop && !_motionActive && OperatingSystem.IsWindows())
        {
            var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (handle != IntPtr.Zero && GetWindowRect(handle, out var currentRect))
            {
                var pixelWidth = (int)Math.Ceiling(targetWidth * _screenScale);
                var pixelHeight = (int)Math.Ceiling(targetHeight * _screenScale);
                var offset = Math.Clamp(_viewModel.QuickOverviewEdgeOffset, 0d, 1d);
                var basePos = QuickOverviewEdgePlacement.Calculate(
                    _workingArea,
                    new PixelSize(pixelWidth, pixelHeight),
                    _viewModel.QuickOverviewEdge,
                    offset,
                    0);
                // Keep the top edge anchored while expanding/collapsing so the
                // header and clicked toggle never jump under the cursor.
                var clampedY = Math.Clamp(
                    currentRect.Top,
                    _workingArea.Y,
                    Math.Max(_workingArea.Y, _workingArea.Bottom - pixelHeight));
                var targetX = basePos.X;
                Height = targetHeight;
                _ = SetWindowPos(handle, IntPtr.Zero, targetX, clampedY, pixelWidth, pixelHeight,
                    SwpNoZOrder | SwpNoActivate);
                return;
            }
        }

        Height = targetHeight;
        Reposition();
    }

    private void ApplyCardColumns(bool singleColumn) =>
        ApplyCardColumns(singleColumn, _viewModel.IsQuickOverviewTrendFirst, Width);

    internal void PreviewCardColumns(bool singleColumn, bool trendFirst, double panelWidth) =>
        ApplyCardColumns(singleColumn, trendFirst, panelWidth);

    private double MeasureTargetExpandedHeight(double panelWidth, double maxHeight)
    {
        if (PanelMainGrid is null || _viewModel is null)
        {
            return Math.Min(_viewModel?.QuickOverviewExpandedHeight ?? 620d, maxHeight);
        }

        // Measure the real content grid so the bottom border hugs the footer
        // symmetrically (~10 px) instead of reserving hardcoded extra space.
        TrendCard.Height = _trendDragPreviewHeight ?? _viewModel.QuickOverviewTrendCardHeight;
        var innerWidth = Math.Max(220d, panelWidth - 30d);
        PanelMainGrid.Measure(new Size(innerWidth, double.PositiveInfinity));
        var measured = PanelMainGrid.DesiredSize.Height;
        const double chromeVertical = 11d + 10d + 2d; // PanelRoot top + bottom padding + border
        if (!double.IsFinite(measured) || measured < 180d)
        {
            return Math.Min(_viewModel.QuickOverviewExpandedHeight, maxHeight);
        }

        // When Memory/CPU Top-N is expanding before the async scan returns, reserve
        // the exact row space immediately so the window opens cleanly in one pass
        // instead of clipping to 1 row with a scrollbar.
        if (_viewModel.QuickOverviewShowMemoryTopProcesses &&
            _viewModel.QuickOverviewMemoryTopProcessesExpanded &&
            (_viewModel.IsQuickOverviewDetailMemory || _viewModel.IsQuickOverviewDetailCpu))
        {
            var renderedRows = _viewModel.IsQuickOverviewDetailCpu
                ? _viewModel.QuickOverviewCpuTopProcesses.Count
                : _viewModel.QuickOverviewMemoryTopProcesses.Count;
            var expectedRows = Math.Clamp(_viewModel.QuickOverviewMemoryTopProcessCount, 3, 10);
            if (renderedRows < expectedRows)
            {
                measured += (expectedRows - renderedRows) * 25d;
            }
            measured += 2d;
        }

        return Math.Min(Math.Ceiling(measured + chromeVertical), maxHeight);
    }

    private void ApplyCardColumns(bool singleColumn, bool trendFirst, double panelWidth)
    {
        PinButton.IsVisible = !singleColumn || panelWidth >= 360d;
        PowerEnergyPill.IsVisible = !singleColumn && panelWidth >= 560d;
        TrendCard.Height = _viewModel is null
            ? (singleColumn ? 216d : trendFirst ? 226d : 186d)
            : _viewModel.QuickOverviewTrendCardHeight;
        if (_cardLayoutConfigured && _cardLayoutSingleColumn == singleColumn &&
            _cardLayoutTrendFirst == trendFirst)
        {
            return;
        }
        _cardLayoutConfigured = true;
        _cardLayoutSingleColumn = singleColumn;
        _cardLayoutTrendFirst = trendFirst;
        TrendHeader.RowDefinitions = new RowDefinitions(singleColumn ? "Auto,Auto" : "Auto");
        Grid.SetRow(TrendLegend, singleColumn ? 1 : 0);
        Grid.SetColumn(TrendLegend, singleColumn ? 0 : 1);
        Grid.SetColumnSpan(TrendLegend, singleColumn ? 4 : 1);
        NetworkCard.Height = 86d;
        StatusCard.Height = 86d;
        CardGrid.ColumnDefinitions = new ColumnDefinitions(singleColumn ? "*" : "*,*");
        CardGrid.RowDefinitions = new RowDefinitions(singleColumn
            ? "Auto,Auto,Auto,Auto,Auto,Auto,Auto"
            : "Auto,Auto,Auto,Auto");

        if (singleColumn)
        {
            var ordered = trendFirst
                ? new Control[] { CpuCard, GpuCard, TrendCard, MemoryCard, StorageCard, NetworkCard, StatusCard }
                : new Control[] { CpuCard, GpuCard, MemoryCard, StorageCard, NetworkCard, StatusCard, TrendCard };
            for (var index = 0; index < ordered.Length; index++)
            {
                Grid.SetRow(ordered[index], index);
                Grid.SetColumn(ordered[index], 0);
                Grid.SetColumnSpan(ordered[index], 1);
            }
            return;
        }

        Grid.SetRow(CpuCard, 0); Grid.SetColumn(CpuCard, 0);
        Grid.SetRow(GpuCard, 0); Grid.SetColumn(GpuCard, 1);
        Grid.SetRow(MemoryCard, trendFirst ? 2 : 1); Grid.SetColumn(MemoryCard, 0);
        Grid.SetRow(StorageCard, trendFirst ? 2 : 1); Grid.SetColumn(StorageCard, 1);
        Grid.SetRow(NetworkCard, trendFirst ? 3 : 2); Grid.SetColumn(NetworkCard, 0);
        Grid.SetRow(StatusCard, trendFirst ? 3 : 2); Grid.SetColumn(StatusCard, 1);
        Grid.SetRow(TrendCard, trendFirst ? 1 : 3); Grid.SetColumn(TrendCard, 0);
        Grid.SetColumnSpan(TrendCard, 2);
    }

    private void ApplyHandleAppearance(bool hovered) => ApplyHandleAppearance(
        hovered, _viewModel.QuickOverviewEdge, _viewModel.QuickOverviewEdgeHandleStyle);

    internal void PreviewHandleAppearance(string edge, string style) =>
        ApplyHandleAppearance(false, edge, style);

    private void ApplyHandleAppearance(bool hovered, string edge, string style)
    {
        var top = edge == "Top";
        var left = edge == "Left";
        var tab = style == "ContourTab";
        LightSeamHandle.IsVisible = !tab;
        ContourTabHandle.IsVisible = tab;

        var seamSide = top ? Avalonia.Layout.HorizontalAlignment.Center
            : left ? Avalonia.Layout.HorizontalAlignment.Left
            : Avalonia.Layout.HorizontalAlignment.Right;
        var seamVertical = top ? Avalonia.Layout.VerticalAlignment.Top
            : Avalonia.Layout.VerticalAlignment.Center;
        EdgeAura.HorizontalAlignment = EdgeGlow.HorizontalAlignment = EdgeLine.HorizontalAlignment =
            seamSide;
        EdgeAura.VerticalAlignment = EdgeGlow.VerticalAlignment = EdgeLine.VerticalAlignment =
            seamVertical;
        EdgeAura.Width = EdgeGlow.Width = EdgeLine.Width = top ? SeamCrossLength : SeamNormalLength;
        EdgeAura.Height = EdgeGlow.Height = EdgeLine.Height = top ? SeamNormalLength : SeamCrossLength;
        var orientation = top ? 2 : left ? 1 : 0;
        EdgeAura.Data = SeamAuraGeometries[orientation];
        EdgeGlow.Data = SeamGlowGeometries[orientation];
        EdgeLine.Data = SeamLineGeometries[orientation];
        EdgeAura.Fill = SeamAuraBrushes[top ? 1 : 0];
        EdgeGlow.Fill = SeamGlowBrushes[top ? 1 : 0];
        EdgeLine.Fill = SeamLineBrushes[top ? 1 : 0];
        // Move the glow inside the fixed 22 px hit target rather than moving
        // the window itself; the outer pixel now touches the selected edge.
        // Right-side rasterization at 150% DPI puts the peak one physical
        // pixel farther inward than the mirrored left path.
        var normalShift = top || left ? -4d : 5d;
        _seamAuraEdgeShift.X = _seamGlowEdgeShift.X = _seamLineEdgeShift.X = top ? 0d : normalShift;
        _seamAuraEdgeShift.Y = _seamGlowEdgeShift.Y = _seamLineEdgeShift.Y = top ? normalShift : 0d;
        EdgeAura.Opacity = hovered ? 0.90d : 0.75d;
        EdgeGlow.Opacity = hovered ? 1d : 0.82d;
        EdgeLine.Opacity = 1d;

        ContourTabBody.Width = top ? TabCrossLength : TabNormalLength;
        ContourTabBody.Height = top ? TabNormalLength : TabCrossLength;
        ContourTabAccent.Width = ContourTabBody.Width;
        ContourTabAccent.Height = ContourTabBody.Height;
        ContourTabBody.HorizontalAlignment = seamSide;
        ContourTabBody.VerticalAlignment = seamVertical;
        ContourTabAccent.HorizontalAlignment = seamSide;
        ContourTabAccent.VerticalAlignment = seamVertical;
        var contour = top ? 2 : left ? 1 : 0;
        ContourTabBody.Data = ContourBodyGeometries[contour];
        ContourTabAccent.Data = ContourAccentGeometries[contour];
        ContourTabBody.Opacity = hovered ? 1d : 0.86d;
        ContourTabAccent.Opacity = hovered ? 1d : 0.78d;
    }
}
