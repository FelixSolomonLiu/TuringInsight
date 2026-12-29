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

/// <summary>A second view of the existing telemetry model. In the collapsed
/// state only a small, real hit target remains at the physical screen edge.</summary>
public partial class QuickOverviewWindow : Window
{
    private const int GwlExStyle = -20;
    private const long WsExTopmost = 0x00000008L;
    private const long WsExTransparent = 0x00000020L;
    private const long WsExToolWindow = 0x00000080L;
    private static readonly IntPtr HwndTopmost = new(-1);
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;
    private const double DefaultExpandedWidth = 640d;
    private const double MinExpandedWidth = 440d;
    private const double MaxExpandedWidth = 1080d;
    private const double HoverDeadZonePixels = 6d;
    private const double CollapsedScreenInset = 0d;
    // A reserves the full 144 px fade with its luminous core against the edge;
    // B retains its independently selectable 26x80 curved tab.
    private const double SeamNormalLength = 22d;
    private const double SeamCrossLength = 144d;
    private const double TabNormalLength = 26d;
    private const double TabCrossLength = 80d;
    private static IBrush BlurredPanelBrush => new SolidColorBrush(ThemeVisualState.CurrentQuickPanelBlurredColor);
    private static IBrush OpaquePanelBrush => new SolidColorBrush(ThemeVisualState.CurrentQuickPanelOpaqueColor);
    private static readonly IBrush ClearBrush = Brushes.Transparent;
    private static IBrush PanelBorderBrush => new SolidColorBrush(ThemeVisualState.CurrentQuickPanelBorderColor);
    private static readonly Geometry[] SeamAuraGeometries =
    [
        Geometry.Parse("M16,0 C15.4,28 10.4,51 10,72 C10.4,93 15.4,116 16,144 C16.6,116 21.6,93 22,72 C21.6,51 16.6,28 16,0 Z"),
        Geometry.Parse("M6,0 C6.6,28 11.6,51 12,72 C11.6,93 6.6,116 6,144 C5.4,116 0.4,93 0,72 C0.4,51 5.4,28 6,0 Z"),
        Geometry.Parse("M0,6 C28,6.6 51,11.6 72,12 C93,11.6 116,6.6 144,6 C116,5.4 93,0.4 72,0 C51,0.4 28,5.4 0,6 Z"),
    ];
    private static readonly Geometry[] SeamGlowGeometries =
    [
        Geometry.Parse("M16,4 C15.8,30 13.1,52 12.5,72 C13.1,92 15.8,114 16,140 C16.2,114 18.9,92 19.5,72 C18.9,52 16.2,30 16,4 Z"),
        Geometry.Parse("M6,4 C6.2,30 8.9,52 9.5,72 C8.9,92 6.2,114 6,140 C5.8,114 3.1,92 2.5,72 C3.1,52 5.8,30 6,4 Z"),
        Geometry.Parse("M4,6 C30,6.2 52,8.9 72,9.5 C92,8.9 114,6.2 140,6 C114,5.8 92,3.1 72,2.5 C52,3.1 30,5.8 4,6 Z"),
    ];
    private static readonly Geometry[] SeamLineGeometries =
    [
        Geometry.Parse("M16,8 C15.9,33 14.8,55 14.5,72 C14.8,89 15.9,111 16,136 C16.1,111 17.2,89 17.5,72 C17.2,55 16.1,33 16,8 Z"),
        Geometry.Parse("M6,8 C6.1,33 7.2,55 7.5,72 C7.2,89 6.1,111 6,136 C5.9,111 4.8,89 4.5,72 C4.8,55 5.9,33 6,8 Z"),
        Geometry.Parse("M8,6 C33,6.1 55,7.2 72,7.5 C89,7.2 111,6.1 136,6 C111,5.9 89,4.8 72,4.5 C55,4.8 33,5.9 8,6 Z"),
    ];
    private static readonly IBrush[] SeamAuraBrushes =
        [CreateSeamBrush(36, false), CreateSeamBrush(36, true)];
    private static readonly IBrush[] SeamGlowBrushes =
        [CreateSeamBrush(140, false), CreateSeamBrush(140, true)];
    private static readonly IBrush[] SeamLineBrushes =
        [CreateSeamBrush(255, false, true), CreateSeamBrush(255, true, true)];
    private static readonly Geometry[] ContourBodyGeometries =
    [
        Geometry.Parse("M26,0 C22,0 20,4 20,10 L20,17 C20,23 18,25 12,28 C3,32 1,35 1,40 C1,45 3,48 12,52 C18,55 20,57 20,63 L20,70 C20,76 22,80 26,80 Z"),
        Geometry.Parse("M0,0 C4,0 6,4 6,10 L6,17 C6,23 8,25 14,28 C23,32 25,35 25,40 C25,45 23,48 14,52 C8,55 6,57 6,63 L6,70 C6,76 4,80 0,80 Z"),
        Geometry.Parse("M0,0 C0,4 4,6 10,6 L17,6 C23,6 25,8 28,14 C32,23 35,25 40,25 C45,25 48,23 52,14 C55,8 57,6 63,6 L70,6 C76,6 80,4 80,0 Z"),
    ];
    private static readonly Geometry[] ContourAccentGeometries =
    [
        Geometry.Parse("M20,17 C20,23 18,25 12,28 C3,32 1,35 1,40 C1,45 3,48 12,52 C18,55 20,57 20,63"),
        Geometry.Parse("M6,17 C6,23 8,25 14,28 C23,32 25,35 25,40 C25,45 23,48 14,52 C8,55 6,57 6,63"),
        Geometry.Parse("M17,6 C23,6 25,8 28,14 C32,23 35,25 40,25 C45,25 48,23 52,14 C55,8 57,6 63,6"),
    ];
    private readonly DispatcherTimer _hoverTimer = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private readonly QuickOverviewHoverDwell _hoverDwell = new();
    private readonly DispatcherTimer _leaveTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly DispatcherTimer _edgeGuardTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer _trendHoverSettleTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly DispatcherTimer _trendHoverLeaveTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _memoryTopTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly ScaleTransform _morphScale = new();
    private readonly TranslateTransform _morphShift = new();
    private readonly TranslateTransform _contentShift = new();
    private readonly TranslateTransform _seamShift = new();
    private readonly TranslateTransform _seamAuraEdgeShift = new();
    private readonly TranslateTransform _seamGlowEdgeShift = new();
    private readonly TranslateTransform _seamLineEdgeShift = new();
    private readonly TranslateTransform _contourShift = new();
    private readonly TranslateTransform _previewShift = new();
    private readonly RectangleGeometry _panelClip = new(new Rect(0d, 0d, 0d, 0d));
    private MainViewModel _viewModel = null!;
    private PixelRect _workingArea;
    private double _screenScale = 1d;
    private bool _expanded;
    private bool _suppressHoverUntilPointerLeaves;
    private bool _draggingHandle;
    private double _dragOffset;
    private bool _resizingTrend;
    private double _trendResizeStartY;
    private double _trendResizeStartHeight;
    private double? _trendDragPreviewHeight;
    private bool _resizingPanel;
    private bool _resizingPanelWithHeight;
    private int _panelResizeStartScreenX;
    private int _panelResizeStartScreenY;
    private double _panelResizeStartWidth;
    private double _panelResizeStartTrendHeight;
    private double? _panelDragPreviewWidth;
    private bool _heightSyncPending;
    private PixelPoint _handlePressPoint;
    private bool _disposed;
    private QuickOverviewIslandFrame _currentMorphFrame;
    private QuickOverviewIslandFrame _motionStartFrame;
    private QuickOverviewIslandFrame _motionHiddenFrame;
    private bool _motionClosing;
    private bool _motionActive;
    private bool _animationFramePending;
    private bool _trendDirty = true;
    private bool _animationClickThrough;
    private bool _animationClickThroughAdded;
    private bool _cardLayoutConfigured;
    private bool _cardLayoutSingleColumn;
    private bool _cardLayoutTrendFirst;
    private long _motionStarted;
    private double _pendingTrendHoverX;
    private double _pendingTrendHoverY;
    private double _lastTrendHoverPixelX = double.NaN;
    private double _lastTrendHoverPixelY = double.NaN;

    private double HandleNormalLength => _viewModel.QuickOverviewEdgeHandleStyle == "ContourTab"
        ? TabNormalLength : SeamNormalLength;
    private double HandleCrossLength => _viewModel.QuickOverviewEdgeHandleStyle == "ContourTab"
        ? TabCrossLength : SeamCrossLength;

    public QuickOverviewWindow()
    {
        InitializeComponent();
        EdgeAura.Fill = SeamAuraBrushes[0];
        EdgeGlow.Fill = SeamGlowBrushes[0];
        EdgeLine.Fill = SeamLineBrushes[0];
        EdgeAura.RenderTransform = _seamAuraEdgeShift;
        EdgeGlow.RenderTransform = _seamGlowEdgeShift;
        EdgeLine.RenderTransform = _seamLineEdgeShift;
        LightSeamHandle.RenderTransform = _seamShift;
        ContourTabHandle.RenderTransform = _contourShift;
        MorphPreview.RenderTransform = _previewShift;
        PanelContent.RenderTransform = _contentShift;
        var transforms = new TransformGroup();
        transforms.Children.Add(_morphScale);
        transforms.Children.Add(_morphShift);
        MorphSurface.RenderTransform = transforms;
        _trendHoverSettleTimer.Tick += OnTrendHoverSettleTimerTick;
        _trendHoverLeaveTimer.Tick += OnTrendHoverLeaveTimerTick;
        _memoryTopTimer.Tick += (_, _) =>
        {
            if (_expanded && _viewModel.QuickOverviewShowMemoryTopProcesses && _viewModel.QuickOverviewMemoryTopProcessesExpanded)
            {
                _viewModel.RefreshQuickOverviewActiveDetail();
            }
            else
            {
                _memoryTopTimer.Stop();
            }
        };
    }

    public QuickOverviewWindow(MainViewModel viewModel) : this()
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = viewModel;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        ThemeVisualState.Changed += OnThemeVisualStateChanged;
        ApplyQuickOverviewThemeColors();
        RefreshQuickTrendLines();
        QuickRangeSelector.DropDownOpened += OnQuickRangeDropDownOpened;
        QuickRangeSelector.DropDownClosed += OnQuickRangeDropDownClosed;
        PointerEntered += OnPointerEntered;
        PointerExited += OnPointerExited;
        EdgeHandle.PointerPressed += OnHandlePointerPressed;
        EdgeHandle.PointerMoved += OnHandlePointerMoved;
        EdgeHandle.PointerReleased += OnHandlePointerReleased;
        _hoverTimer.Tick += OnHoverTimerTick;
        _leaveTimer.Tick += OnLeaveTimerTick;
        _edgeGuardTimer.Tick += OnEdgeGuardTimerTick;
        Screens.Changed += OnScreensChanged;
        Resized += OnWindowResized;
        Deactivated += OnWindowDeactivated;
        Opened += OnWindowOpened;
    }

    private void OnQuickRangeDropDownOpened(object? sender, EventArgs args) => _leaveTimer.Stop();

    private void OnQuickRangeDropDownClosed(object? sender, EventArgs args)
    {
        if (_expanded && _viewModel.QuickOverviewAutoCollapseEnabled &&
            !_viewModel.QuickOverviewPinned && !IsPointerInsideWindow())
        {
            _leaveTimer.Start();
        }
    }

    private void OnHoverTimerTick(object? sender, EventArgs args)
    {
        if (!CanHoverExpand() || !IsPointerInsideWindow())
        {
            CancelHoverExpansion();
            return;
        }
        if (_hoverDwell.IsReady(_viewModel.QuickOverviewHoverDelayMilliseconds))
        {
            CancelHoverExpansion();
            Expand();
        }
    }

    private void OnLeaveTimerTick(object? sender, EventArgs args)
    {
        _leaveTimer.Stop();
        if (_viewModel.QuickOverviewAutoCollapseEnabled && !_viewModel.QuickOverviewPinned &&
            !QuickRangeSelector.IsDropDownOpen && !IsPointerInsideWindow())
        {
            Collapse();
        }
    }

    private void OnWindowOpened(object? sender, EventArgs args)
    {
        SelectScreenAtCursor();
        EnsureWindowStyles();
        ApplyBackdropMaterial();
        ApplyGeometry();
        UpdateVisibility();
        if (!_isWaylandSession)
        {
            Dispatcher.UIThread.Post(EnsureEdgeAnchored, DispatcherPriority.Render);
        }
        _suppressHoverUntilPointerLeaves = IsPointerInsideWindow();
    }

    public void InitializeOnStartup()
    {
        if (_disposed || !_viewModel.QuickOverviewEnabled ||
            !_viewModel.QuickOverviewEdgeDockEnabled || _isWaylandSession || IsGameBlocked())
        {
            return;
        }

        ShowIfNeeded();
    }

    public event EventHandler? OpenFullDashboardRequested;

    public void ToggleFromShortcut()
    {
        if (!_viewModel.QuickOverviewEnabled)
        {
            return;
        }

        if (_expanded)
        {
            Collapse();
        }
        else
        {
            SelectScreenAtCursor();
            Expand();
        }
    }

    public void OpenFromTray()
    {
        if (!_viewModel.QuickOverviewEnabled)
        {
            _viewModel.QuickOverviewEnabled = true;
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        SelectScreenAtCursor();
        ShowIfNeeded();
        EnsureWindowStyles();
        Expand();
        Activate();
    }

    public void CollapseForDashboardActivation()
    {
        _suppressHoverUntilPointerLeaves = IsPointerInsideWindow();
        CancelHoverExpansion();
        if (_expanded)
        {
            Collapse();
        }
    }

    private void Expand()
    {
        if (_expanded && !_motionClosing)
        {
            return;
        }

        _leaveTimer.Stop();
        CancelHoverExpansion();
        var wasMorphing = MorphSurface.IsVisible;
        var fromFrame = _currentMorphFrame;
        _expanded = true;
        _viewModel.SetQuickOverviewOpen(true);
        ShowIfNeeded();
        EdgeHandle.IsVisible = true;
        MorphSurface.IsVisible = true;
        UpdatePinLabel();
        ApplyGeometry();
        var hidden = HiddenFrame();
        BeginPanelMotion(opening: true, wasMorphing ? fromFrame : hidden, hidden);
    }

    private void Collapse()
    {
        if (!_expanded && _motionClosing)
        {
            return;
        }

        _leaveTimer.Stop();
        CancelHoverExpansion();
        ClearTrendHover();
        _expanded = false;
        _viewModel.SetQuickOverviewOpen(false);
        if ((!PanelRoot.IsVisible && !MorphSurface.IsVisible) || !IsVisible ||
            IsGameBlocked() || !_viewModel.QuickOverviewEnabled)
        {
            FinishCollapse();
            return;
        }

        var fromFrame = MorphSurface.IsVisible
            ? _currentMorphFrame : QuickOverviewIslandMotion.Shown;
        EdgeHandle.IsVisible = true;
        MorphSurface.IsVisible = true;
        BeginPanelMotion(opening: false, fromFrame, HiddenFrame());
    }

    private void UpdateVisibility()
    {
        if (!_viewModel.QuickOverviewEnabled || IsGameBlocked() ||
            (!_expanded && (_isWaylandSession || !_viewModel.QuickOverviewEdgeDockEnabled)))
        {
            _edgeGuardTimer.Stop();
            Hide();
        }
        else
        {
            ShowIfNeeded();
            if (!_isWaylandSession && !_edgeGuardTimer.IsEnabled)
            {
                _edgeGuardTimer.Start();
            }
            if (!_expanded && !_motionActive && !_isWaylandSession)
            {
                Dispatcher.UIThread.Post(EnsureEdgeAnchored, DispatcherPriority.Render);
            }
        }
    }

    private void ShowIfNeeded()
    {
        if (!IsVisible)
        {
            Show();
        }
    }

    private bool IsGameBlocked() => !_viewModel.QuickOverviewAllowDuringGame &&
        _viewModel.GameHudRuntimeState == "CONNECTED";

    private bool CanHoverExpand() => !_disposed && IsVisible && !_expanded && !_draggingHandle &&
        !_suppressHoverUntilPointerLeaves && _viewModel.QuickOverviewEnabled &&
        _viewModel.QuickOverviewEdgeDockEnabled && _viewModel.QuickOverviewHoverExpandEnabled && !IsGameBlocked();

    private void CancelHoverExpansion()
    {
        _hoverTimer.Stop();
        _hoverDwell.Cancel();
    }

    private void OnPointerEntered(object? sender, PointerEventArgs args)
    {
        if (_suppressHoverUntilPointerLeaves)
        {
            return;
        }

        _leaveTimer.Stop();
        if (!_expanded)
        {
            ApplyHandleAppearance(hovered: true);
        }
        if (CanHoverExpand())
        {
            _hoverDwell.Start();
            _hoverTimer.Start();
        }
    }

    private void OnPointerExited(object? sender, PointerEventArgs args)
    {
        _suppressHoverUntilPointerLeaves = false;
        CancelHoverExpansion();
        ApplyHandleAppearance(hovered: false);
        if (_expanded && _viewModel.QuickOverviewAutoCollapseEnabled &&
            !_viewModel.QuickOverviewPinned && !QuickRangeSelector.IsDropDownOpen)
        {
            _leaveTimer.Start();
        }
    }

    private void OnHandlePointerPressed(object? sender, PointerPressedEventArgs args)
    {
        if (!args.GetCurrentPoint(EdgeHandle).Properties.IsLeftButtonPressed)
        {
            return;
        }

        CancelHoverExpansion();
        _draggingHandle = true;
        _dragOffset = _viewModel.QuickOverviewEdgeOffset;
        if (OperatingSystem.IsWindows() && GetCursorPos(out var pressPoint))
        {
            _handlePressPoint = new PixelPoint(pressPoint.X, pressPoint.Y);
        }
        else
        {
            var local = args.GetPosition(this);
            _handlePressPoint = new PixelPoint(
                Position.X + (int)Math.Round(local.X * _screenScale),
                Position.Y + (int)Math.Round(local.Y * _screenScale));
        }
        args.Pointer.Capture(EdgeHandle);
        args.Handled = true;
    }

    private void OnHandlePointerMoved(object? sender, PointerEventArgs args)
    {
        if (!_draggingHandle)
        {
            return;
        }

        var localPoint = args.GetPosition(this);
        var pointer = OperatingSystem.IsWindows() && GetCursorPos(out var nativePoint)
            ? new PixelPoint(nativePoint.X, nativePoint.Y)
            : new PixelPoint(
                Position.X + (int)Math.Round(localPoint.X * _screenScale),
                Position.Y + (int)Math.Round(localPoint.Y * _screenScale));
        var area = (Screens.ScreenFromPoint(pointer) ?? Screens.Primary)?.WorkingArea;
        if (area is null)
        {
            return;
        }

        _workingArea = area.Value;
        _screenScale = Math.Max(0.5d,
            (Screens.ScreenFromPoint(pointer) ?? Screens.Primary)?.Scaling ?? 1d);
        var vertical = _viewModel.QuickOverviewEdge != "Top";
        var handleLength = HandleCrossLength * _screenScale;
        var extent = vertical ? _workingArea.Height - handleLength : _workingArea.Width - handleLength;
        var coordinate = vertical ? pointer.Y - _workingArea.Y : pointer.X - _workingArea.X;
        _dragOffset = extent <= 0
            ? 0d
            : Math.Clamp((coordinate - handleLength / 2d) / extent, 0d, 1d);
        Reposition();
        args.Handled = true;
    }

    private void OnHandlePointerReleased(object? sender, PointerReleasedEventArgs args)
    {
        if (_draggingHandle)
        {
            _draggingHandle = false;
            args.Pointer.Capture(null);
            _viewModel.QuickOverviewEdgeOffset = _dragOffset;
            PixelPoint releasedPoint;
            if (OperatingSystem.IsWindows() && GetCursorPos(out var nativePoint))
            {
                releasedPoint = new PixelPoint(nativePoint.X, nativePoint.Y);
            }
            else
            {
                var local = args.GetPosition(this);
                releasedPoint = new PixelPoint(
                    Position.X + (int)Math.Round(local.X * _screenScale),
                    Position.Y + (int)Math.Round(local.Y * _screenScale));
            }
            var tapTolerance = Math.Max(8d, 10d * _screenScale);
            if (Math.Abs(releasedPoint.X - _handlePressPoint.X) < tapTolerance &&
                Math.Abs(releasedPoint.Y - _handlePressPoint.Y) < tapTolerance)
            {
                Expand();
            }
            args.Handled = true;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(MainViewModel.LiveCpuTrendPoints)
            or nameof(MainViewModel.LiveGpuTrendPoints)
            or nameof(MainViewModel.LiveMemoryTrendPoints)
            or nameof(MainViewModel.LiveStorageActivityTrendPoints))
        {
            _trendDirty = true;
            if (_expanded && !_motionActive)
            {
                RefreshQuickTrendLines();
            }
            return;
        }

        if (args.PropertyName is nameof(MainViewModel.QuickOverviewHoverDelayMilliseconds)
            or nameof(MainViewModel.QuickOverviewHoverExpandEnabled)
            or nameof(MainViewModel.QuickOverviewEnabled)
            or nameof(MainViewModel.QuickOverviewEdgeDockEnabled)
            or nameof(MainViewModel.QuickOverviewEdge)
            or nameof(MainViewModel.QuickOverviewEdgeOffset)
            or nameof(MainViewModel.QuickOverviewEdgeHandleStyle)
            or nameof(MainViewModel.QuickOverviewAllowDuringGame)
            or nameof(MainViewModel.GameHudRuntimeState))
        {
            CancelHoverExpansion();
        }

        if (args.PropertyName is nameof(MainViewModel.QuickOverviewEnabled)
            or nameof(MainViewModel.QuickOverviewEdgeDockEnabled)
            or nameof(MainViewModel.QuickOverviewAllowDuringGame)
            or nameof(MainViewModel.GameHudRuntimeState))
        {
            ApplyBackdropMaterial();
            if (IsGameBlocked() && _expanded && !_viewModel.QuickOverviewPinned)
            {
                Collapse();
            }
            UpdateVisibility();
        }
        else if (args.PropertyName is nameof(MainViewModel.QuickOverviewEdge)
            or nameof(MainViewModel.QuickOverviewEdgeOffset)
            or nameof(MainViewModel.QuickOverviewLayout)
            or nameof(MainViewModel.QuickOverviewEdgeHandleStyle))
        {
            ApplyGeometry(preserveTop: false);
            SyncMemoryTopTimer();
        }
        else if (args.PropertyName is nameof(MainViewModel.QuickOverviewShowMemoryTopProcesses)
            or nameof(MainViewModel.QuickOverviewMemoryTopProcessesExpanded)
            or nameof(MainViewModel.QuickOverviewMemoryTopProcessCount)
            or nameof(MainViewModel.QuickOverviewTrendExpanded)
            or nameof(MainViewModel.QuickOverviewTrendHeight)
            or nameof(MainViewModel.HasQuickOverviewMemoryTopProcesses)
            or nameof(MainViewModel.HasQuickOverviewCpuTopProcesses)
            or nameof(MainViewModel.HasQuickOverviewDiskTopProcesses)
            or nameof(MainViewModel.QuickOverviewDetailMode)
            or nameof(MainViewModel.QuickOverviewMemoryTopSummaryText))
        {
            if (_expanded && !_motionActive)
            {
                ScheduleExpandedHeightSync();
            }
            SyncMemoryTopTimer();
        }
        else if (args.PropertyName is nameof(MainViewModel.SelectedTheme))
        {
            ApplyBackdropMaterial();
        }
        else if (args.PropertyName is nameof(MainViewModel.QuickOverviewPinned))
        {
            if (_viewModel.QuickOverviewPinned)
            {
                Expand();
            }
            UpdatePinLabel();
        }
        else if (args.PropertyName is nameof(MainViewModel.Text))
        {
            UpdatePinLabel();
        }
    }


    private void BeginPanelMotion(
        bool opening, QuickOverviewIslandFrame from, QuickOverviewIslandFrame hidden)
    {
        _motionClosing = !opening;
        _motionStartFrame = from;
        _motionHiddenFrame = hidden;
        if (opening)
        {
            RefreshQuickTrendLines();
        }
        _motionActive = true;
        SetAnimationClickThrough(true);
        ApplyMorphFrame(from);
        _motionStarted = Stopwatch.GetTimestamp();
        RequestNextMotionFrame();
    }

    private void RequestNextMotionFrame()
    {
        if (!_motionActive || _animationFramePending)
        {
            return;
        }

        _animationFramePending = true;
        RequestAnimationFrame(OnAnimationFrame);
    }

    private void OnAnimationFrame(TimeSpan timestamp)
    {
        _ = timestamp;
        _animationFramePending = false;
        if (!_motionActive)
        {
            return;
        }

        AdvanceMotion();
        RequestNextMotionFrame();
    }

    private void AdvanceMotion()
    {
        var duration = _motionClosing
            ? QuickOverviewIslandMotion.ClosingDurationMs
            : QuickOverviewIslandMotion.OpeningDurationMs;
        var fraction = Math.Clamp(
            Stopwatch.GetElapsedTime(_motionStarted).TotalMilliseconds / duration, 0d, 1d);
        var frame = _motionClosing
            ? QuickOverviewIslandMotion.Closing(fraction, _motionStartFrame, _motionHiddenFrame)
            : QuickOverviewIslandMotion.Opening(fraction, _motionStartFrame);
        ApplyMorphFrame(frame);
        if (fraction >= 1d)
        {
            if (_motionClosing)
            {
                FinishCollapse();
            }
            else
            {
                FinishExpand();
            }
        }
    }

    private void FinishExpand()
    {
        _motionActive = false;
        _motionClosing = false;
        _currentMorphFrame = QuickOverviewIslandMotion.Shown;
        PanelRoot.IsVisible = true;
        PanelRoot.Background = MorphSurface.Background;
        PanelRoot.BorderBrush = Avalonia.Application.Current?.Resources["HairlineBrush"] is IBrush expandBorder
            ? expandBorder
            : PanelBorderBrush;
        PanelRoot.Clip = null;
        PanelRoot.IsHitTestVisible = true;
        PanelContent.Opacity = 1d;
        _contentShift.X = _contentShift.Y = 0d;
        MorphSurface.IsVisible = false;
        MorphPreview.IsVisible = false;
        EdgeHandle.IsVisible = false;
        _seamShift.X = _seamShift.Y = 0d;
        _contourShift.X = _contourShift.Y = 0d;
        RefreshQuickTrendLines();
        SyncMemoryTopTimer();
        SetAnimationClickThrough(false);
        EnsureWindowStyles();
        if (_viewModel.QuickOverviewAutoCollapseEnabled && !_viewModel.QuickOverviewPinned &&
            !IsPointerInsideWindow())
        {
            _leaveTimer.Start();
        }
    }

    private void FinishCollapse()
    {
        _motionActive = false;
        _motionClosing = false;
        PanelRoot.IsVisible = false;
        PanelRoot.Clip = null;
        PanelRoot.Background = MorphSurface.Background;
        PanelRoot.BorderBrush = Avalonia.Application.Current?.Resources["HairlineBrush"] is IBrush collapseBorder
            ? collapseBorder
            : PanelBorderBrush;
        PanelContent.Opacity = 1d;
        _contentShift.X = _contentShift.Y = 0d;
        MorphSurface.IsVisible = false;
        MorphPreview.IsVisible = false;
        EdgeHandle.IsVisible = true;
        _memoryTopTimer.Stop();
        ApplyGeometry();
        SetAnimationClickThrough(false);
        UpdateVisibility();
        Dispatcher.UIThread.Post(EnsureEdgeAnchored, DispatcherPriority.Render);
    }

    private QuickOverviewIslandFrame HiddenFrame()
    {
        var top = _viewModel.QuickOverviewEdge == "Top";
        var normalLength = top ? Height : Width;
        var crossLength = top ? Width : Height;
        var offset = Math.Clamp(_viewModel.QuickOverviewEdgeOffset, 0d, 1d);
        var areaLength = top ? _workingArea.Width : _workingArea.Height;
        var areaOrigin = top ? _workingArea.X : _workingArea.Y;
        var windowOrigin = top ? Position.X : Position.Y;
        var handleLength = HandleCrossLength * _screenScale;
        var handleCenter = areaOrigin + offset * Math.Max(0d, areaLength - handleLength) +
            handleLength / 2d;
        var windowCenter = windowOrigin + crossLength * _screenScale / 2d;
        var crossShift = (handleCenter - windowCenter) / _screenScale;
        return QuickOverviewIslandMotion.Hidden(
            normalLength, crossLength, crossShift, HandleNormalLength, HandleCrossLength);
    }

    private void ApplyMorphFrame(QuickOverviewIslandFrame frame)
    {
        ApplyMorphFrame(frame, _viewModel.QuickOverviewEdge);
    }

    internal void PreviewMorphFrame(
        QuickOverviewIslandFrame frame, QuickOverviewIslandFrame hidden,
        string edge, string style = "LightSeam")
    {
        _motionHiddenFrame = hidden;
        PreviewHandleAppearance(edge, style);
        EdgeHandle.IsVisible = true;
        MorphSurface.IsVisible = true;
        MorphSurface.RenderTransformOrigin = edge switch
        {
            "Left" => new RelativePoint(0d, 0.5d, RelativeUnit.Relative),
            "Top" => new RelativePoint(0.5d, 0d, RelativeUnit.Relative),
            _ => new RelativePoint(1d, 0.5d, RelativeUnit.Relative),
        };
        ApplyMorphFrame(frame, edge);
    }

    private void ApplyMorphFrame(QuickOverviewIslandFrame frame, string edge)
    {
        _currentMorphFrame = frame;
        var top = edge == "Top";
        var left = edge == "Left";
        _morphScale.ScaleX = top ? frame.CrossScale : frame.NormalScale;
        _morphScale.ScaleY = top ? frame.NormalScale : frame.CrossScale;
        _morphShift.X = top ? frame.CrossShift : 0d;
        _morphShift.Y = top ? 0d : frame.CrossShift;
        _seamShift.X = top ? _motionHiddenFrame.CrossShift : 0d;
        _seamShift.Y = top ? 0d : _motionHiddenFrame.CrossShift;
        _contourShift.X = _seamShift.X;
        _contourShift.Y = _seamShift.Y;
        _previewShift.X = top ? frame.CrossShift : 0d;
        _previewShift.Y = top ? 0d : frame.CrossShift;
        MorphPreview.HorizontalAlignment = top ? Avalonia.Layout.HorizontalAlignment.Center
            : left ? Avalonia.Layout.HorizontalAlignment.Left
            : Avalonia.Layout.HorizontalAlignment.Right;
        MorphPreview.VerticalAlignment = top ? Avalonia.Layout.VerticalAlignment.Top
            : Avalonia.Layout.VerticalAlignment.Center;
        MorphPreview.Margin = top ? new Thickness(0d, 14d, 0d, 0d)
            : left ? new Thickness(14d, 0d, 0d, 0d)
            : new Thickness(0d, 0d, 14d, 0d);
        var previewOpacity = top ? 0d : QuickOverviewIslandMotion.PreviewOpacity(frame, _motionHiddenFrame);
        MorphPreview.Opacity = previewOpacity;
        MorphPreview.IsVisible = previewOpacity > 0.01d;
        MorphSurface.CornerRadius = new CornerRadius(
            QuickOverviewIslandMotion.CornerRadius(frame, _motionHiddenFrame));
        var normalLength = top ? Height : Width;
        var crossLength = top ? Width : Height;
        var normalExtent = Math.Clamp(normalLength * frame.NormalScale, 0d, normalLength);
        var crossExtent = Math.Clamp(crossLength * frame.CrossScale, 0d, crossLength);
        var crossOrigin = (crossLength - crossExtent) / 2d + frame.CrossShift;
        _panelClip.Rect = top
            ? new Rect(crossOrigin, 0d, crossExtent, normalExtent)
            : new Rect(left ? 0d : normalLength - normalExtent, crossOrigin,
                normalExtent, crossExtent);
        PanelRoot.Clip = _panelClip;
        PanelRoot.Background = ClearBrush;
        PanelRoot.BorderBrush = ClearBrush;
        PanelRoot.IsHitTestVisible = false;
        PanelRoot.IsVisible = frame.ContentOpacity > 0.001d;
        PanelContent.Opacity = frame.ContentOpacity;
        var nearEdge = 9d * (1d - frame.ContentOpacity);
        _contentShift.X = top ? 0d : left ? -nearEdge : nearEdge;
        _contentShift.Y = top ? -nearEdge : 0d;
        var shellProgress = Math.Clamp(
            (frame.NormalScale - _motionHiddenFrame.NormalScale) /
            Math.Max(0.001d, 1d - _motionHiddenFrame.NormalScale), 0d, 1d);
        MorphSurface.Opacity = shellProgress * shellProgress * (3d - 2d * shellProgress);
    }

    private void RefreshQuickTrendLines()
    {
        if (!_trendDirty || _viewModel is null)
        {
            return;
        }

        QuickCpuTrendLine.Points = _viewModel.LiveCpuTrendPoints;
        QuickGpuTrendLine.Points = _viewModel.LiveGpuTrendPoints;
        QuickMemoryTrendLine.Points = _viewModel.LiveMemoryTrendPoints;
        QuickStorageTrendLine.Points = _viewModel.LiveStorageActivityTrendPoints;
        _trendDirty = false;
    }

    private static IBrush CreateSeamBrush(byte peakAlpha, bool horizontal, bool highlight = false)
    {
        static Color Blue(byte alpha) => Color.FromArgb(alpha, 24, 105, 255);
        static Color Cyan(byte alpha) => Color.FromArgb(alpha, 35, 190, 255);
        static Color Center(byte alpha, bool highlight) => highlight
            ? Color.FromArgb(alpha, 120, 246, 255)
            : Color.FromArgb(alpha, 48, 220, 255);
        return new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0d, 0d, RelativeUnit.Relative),
            EndPoint = new RelativePoint(horizontal ? 1d : 0d,
                horizontal ? 0d : 1d, RelativeUnit.Relative),
            GradientStops = new GradientStops
            {
                new(Blue(0), 0d),
                new(Blue((byte)(peakAlpha * 0.40d)), 0.12d),
                new(Cyan((byte)(peakAlpha * 0.76d)), 0.34d),
                new(Center(peakAlpha, highlight), 0.50d),
                new(Cyan((byte)(peakAlpha * 0.76d)), 0.66d),
                new(Blue((byte)(peakAlpha * 0.40d)), 0.88d),
                new(Blue(0), 1d),
            },
        };
    }

    private void SetAnimationClickThrough(bool enabled)
    {
        if (!OperatingSystem.IsWindows() || _animationClickThrough == enabled)
        {
            return;
        }

        var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var oldStyle = GetWindowLongPtr(handle, GwlExStyle).ToInt64();
        if (enabled)
        {
            _animationClickThroughAdded = (oldStyle & WsExTransparent) == 0;
        }
        var newStyle = enabled ? oldStyle | WsExTransparent
            : _animationClickThroughAdded ? oldStyle & ~WsExTransparent : oldStyle;
        if (newStyle != oldStyle)
        {
            _ = SetWindowLongPtr(handle, GwlExStyle, new IntPtr(newStyle));
            _ = SetWindowPos(handle, IntPtr.Zero, 0, 0, 0, 0,
                SwpNoSize | SwpNoMove | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
        }
        _animationClickThrough = enabled;
        if (!enabled)
        {
            _animationClickThroughAdded = false;
        }
    }

    private readonly bool _isWaylandSession =
        OperatingSystem.IsLinux() && HardwareDashboard.Application.Linux.LinuxWindowingInfo.Detect().IsWayland;

    private void Reposition()
    {
        if (_isWaylandSession || _workingArea.Width <= 0 || _workingArea.Height <= 0)
        {
            return;
        }

        var pixelWidth = (int)Math.Ceiling(Width * _screenScale);
        var pixelHeight = (int)Math.Ceiling(Height * _screenScale);
        var collapsed = !_expanded && !MorphSurface.IsVisible;
        if (collapsed && OperatingSystem.IsWindows())
        {
            var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (handle != IntPtr.Zero && GetWindowRect(handle, out var rect))
            {
                var actualWidth = rect.Right - rect.Left;
                var actualHeight = rect.Bottom - rect.Top;
                // Win10/11 can enforce a minimum top-level window width (up to ~136-152 px)
                // wider than our 22 DIP seam. Adopt it whenever collapsed so the docked
                // edge handle never spills past the right/bottom monitor border.
                if (QuickOverviewEdgePlacement.ShouldAdoptCollapsedSize(actualWidth, pixelWidth, _workingArea.Width))
                {
                    pixelWidth = actualWidth;
                }
                if (QuickOverviewEdgePlacement.ShouldAdoptCollapsedSize(actualHeight, pixelHeight, _workingArea.Height))
                {
                    pixelHeight = actualHeight;
                }
            }
        }

        var offset = Math.Clamp(_draggingHandle ? _dragOffset : _viewModel.QuickOverviewEdgeOffset, 0d, 1d);
        var inset = collapsed
            ? (int)Math.Ceiling(CollapsedScreenInset * _screenScale)
            : 0;
        Position = QuickOverviewEdgePlacement.Calculate(
            _workingArea,
            new PixelSize(pixelWidth, pixelHeight),
            _viewModel.QuickOverviewEdge,
            offset,
            inset);
    }

    private void EnsureWindowStyles()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var oldStyle = GetWindowLongPtr(handle, GwlExStyle).ToInt64();
        var newStyle = oldStyle | WsExToolWindow | WsExTopmost;
        if (newStyle != oldStyle)
        {
            _ = SetWindowLongPtr(handle, GwlExStyle, new IntPtr(newStyle));
            _ = SetWindowPos(handle, HwndTopmost, 0, 0, 0, 0,
                SwpNoSize | SwpNoMove | SwpNoActivate | SwpFrameChanged);
        }
        else
        {
            _ = SetWindowPos(handle, HwndTopmost, 0, 0, 0, 0,
                SwpNoSize | SwpNoMove | SwpNoActivate);
        }
    }

    private void RefreshWorkingAreaForCurrentWindow()
    {
        var anchor = Position;
        if (OperatingSystem.IsWindows())
        {
            var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (handle != IntPtr.Zero && GetWindowRect(handle, out var rect))
            {
                anchor = new PixelPoint(
                    (rect.Left + rect.Right) / 2,
                    (rect.Top + rect.Bottom) / 2);
            }
        }

        var screen = Screens.ScreenFromPoint(anchor) ?? Screens.Primary;
        if (screen is not null)
        {
            _workingArea = screen.WorkingArea;
            _screenScale = Math.Max(0.5d, screen.Scaling);
        }
    }

    private bool IsWorkingAreaStillValid() =>
        _workingArea.Width > 0 && _workingArea.Height > 0 &&
        Screens.All.Any(screen =>
            screen.WorkingArea == _workingArea &&
            Math.Abs(Math.Max(0.5d, screen.Scaling) - _screenScale) < 0.01d);

    private bool IsRectVisibleOnAnyScreen(NativeRect rect)
    {
        var windowRect = new PixelRect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
        return Screens.All.Any(screen => screen.WorkingArea.Intersects(windowRect));
    }

    private void EnsureEdgeAnchored()
    {
        if (!OperatingSystem.IsWindows() || _disposed || !IsVisible ||
            _expanded || _motionActive || MorphSurface.IsVisible || _draggingHandle)
        {
            return;
        }

        var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (handle == IntPtr.Zero || !GetWindowRect(handle, out var rect))
        {
            return;
        }

        if (!IsWorkingAreaStillValid() || !IsRectVisibleOnAnyScreen(rect))
        {
            RefreshWorkingAreaForCurrentWindow();
            if (_workingArea.Width <= 0 || _workingArea.Height <= 0)
            {
                return;
            }
        }

        var expectedWidth = (int)Math.Ceiling(Width * _screenScale);
        var expectedHeight = (int)Math.Ceiling(Height * _screenScale);
        var actualWidth = rect.Right - rect.Left;
        var actualHeight = rect.Bottom - rect.Top;
        if (actualWidth <= 0 || actualHeight <= 0 ||
            actualWidth > Math.Min(_workingArea.Width / 2, Math.Max(expectedWidth + 180, 240)) ||
            actualHeight > Math.Min(_workingArea.Height / 2, Math.Max(expectedHeight + 180, 240)))
        {
            return;
        }

        var offset = Math.Clamp(_viewModel.QuickOverviewEdgeOffset, 0d, 1d);
        var inset = (int)Math.Ceiling(CollapsedScreenInset * _screenScale);
        var target = QuickOverviewEdgePlacement.Calculate(
            _workingArea,
            new PixelSize(actualWidth, actualHeight),
            _viewModel.QuickOverviewEdge,
            offset,
            inset);
        var exStyle = GetWindowLongPtr(handle, GwlExStyle).ToInt64();
        var needsTopmost = (exStyle & WsExTopmost) == 0;
        var needsMove = rect.Left != target.X || rect.Top != target.Y;
        if (needsMove || needsTopmost)
        {
            _ = SetWindowPos(
                handle,
                HwndTopmost,
                target.X,
                target.Y,
                0,
                0,
                SwpNoSize | SwpNoActivate | (needsMove ? 0u : SwpNoMove));
        }
    }

    private void OnEdgeGuardTimerTick(object? sender, EventArgs args) => EnsureEdgeAnchored();

    private void OnScreensChanged(object? sender, EventArgs args)
    {
        if (_disposed)
        {
            return;
        }

        RefreshWorkingAreaForCurrentWindow();
        ApplyGeometry();
        EnsureEdgeAnchored();
    }

    private void OnWindowResized(object? sender, WindowResizedEventArgs args)
    {
        if (!_expanded && !_motionActive && !MorphSurface.IsVisible)
        {
            Dispatcher.UIThread.Post(EnsureEdgeAnchored, DispatcherPriority.Render);
        }
    }

    private void OnWindowDeactivated(object? sender, EventArgs args)
    {
        if (!_expanded && !_motionActive)
        {
            EnsureEdgeAnchored();
        }
    }

    private bool IsPointerInsideWindow()
    {
        if (!OperatingSystem.IsWindows() || !GetCursorPos(out var cursor))
        {
            return false;
        }

        var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (handle != IntPtr.Zero && GetWindowRect(handle, out var rect))
        {
            return cursor.X >= rect.Left && cursor.X < rect.Right &&
                cursor.Y >= rect.Top && cursor.Y < rect.Bottom;
        }

        var pixelWidth = (int)Math.Ceiling(Width * _screenScale);
        var pixelHeight = (int)Math.Ceiling(Height * _screenScale);
        return cursor.X >= Position.X && cursor.X < Position.X + pixelWidth &&
            cursor.Y >= Position.Y && cursor.Y < Position.Y + pixelHeight;
    }


    private void SyncMemoryTopTimer()
    {
        if (_expanded && _viewModel.QuickOverviewShowMemoryTopProcesses && _viewModel.QuickOverviewMemoryTopProcessesExpanded)
        {
            _viewModel.RefreshQuickOverviewActiveDetail();
            if (!_memoryTopTimer.IsEnabled)
            {
                _memoryTopTimer.Start();
            }
        }
        else
        {
            _memoryTopTimer.Stop();
        }
    }

    private void OnCollapseClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (_viewModel.QuickOverviewPinned)
        {
            _viewModel.QuickOverviewPinned = false;
        }
        Collapse();
    }

    private void OnOpenFullClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        OpenFullDashboardRequested?.Invoke(this, EventArgs.Empty);
        if (!_viewModel.QuickOverviewPinned)
        {
            Collapse();
        }
    }

    private void OnAlertDetailsClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        _viewModel.NavigateToPage("History");
        OnOpenFullClicked(sender, args);
    }

    private void OnQuickTrendPointerMoved(object? sender, PointerEventArgs args)
    {
        if (DataContext is not MainViewModel viewModel ||
            QuickTrendChart.Bounds.Width <= 0 || QuickTrendChart.Bounds.Height <= 0)
        {
            return;
        }

        var position = args.GetPosition(QuickTrendChart);
        _trendHoverLeaveTimer.Stop();
        if (viewModel.IsLiveLoadHoverLocked)
        {
            return;
        }

        var physicalX = position.X * QuickTrendPlot.Bounds.Width / QuickTrendChart.Bounds.Width;
        var physicalY = position.Y * QuickTrendPlot.Bounds.Height / QuickTrendChart.Bounds.Height;
        if (double.IsFinite(_lastTrendHoverPixelX) &&
            Math.Abs(physicalX - _lastTrendHoverPixelX) < HoverDeadZonePixels &&
            Math.Abs(physicalY - _lastTrendHoverPixelY) < HoverDeadZonePixels)
        {
            return;
        }

        _pendingTrendHoverX = Math.Clamp(position.X / QuickTrendChart.Bounds.Width, 0d, 1d);
        _pendingTrendHoverY = Math.Clamp(position.Y / QuickTrendChart.Bounds.Height, 0d, 1d);
        _trendHoverSettleTimer.Stop();
        _trendHoverSettleTimer.Start();
    }

    private void OnQuickTrendPointerPressed(object? sender, PointerPressedEventArgs args)
    {
        if (DataContext is not MainViewModel viewModel ||
            QuickTrendChart.Bounds.Width <= 0 || QuickTrendChart.Bounds.Height <= 0)
        {
            return;
        }

        var position = args.GetPosition(QuickTrendChart);
        _pendingTrendHoverX = Math.Clamp(position.X / QuickTrendChart.Bounds.Width, 0d, 1d);
        _pendingTrendHoverY = Math.Clamp(position.Y / QuickTrendChart.Bounds.Height, 0d, 1d);
        QuickTrendChart.Focus();
        ApplyPendingTrendHover(viewModel);
        viewModel.ToggleLiveLoadHoverLock();
        args.Handled = true;
    }

    private void OnQuickTrendPointerExited(object? sender, PointerEventArgs args)
    {
        _trendHoverSettleTimer.Stop();
        if (DataContext is MainViewModel viewModel && !viewModel.IsLiveLoadHoverLocked)
        {
            _trendHoverLeaveTimer.Stop();
            _trendHoverLeaveTimer.Start();
        }
    }

    private void OnQuickTrendKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key == Key.Escape && DataContext is MainViewModel viewModel)
        {
            _trendHoverSettleTimer.Stop();
            _trendHoverLeaveTimer.Stop();
            viewModel.DismissLiveLoadHover();
            ResetTrendHoverDeadZone();
            args.Handled = true;
        }
    }

    private void OnTrendHoverSettleTimerTick(object? sender, EventArgs args)
    {
        _trendHoverSettleTimer.Stop();
        if (DataContext is MainViewModel viewModel && !viewModel.IsLiveLoadHoverLocked)
        {
            ApplyPendingTrendHover(viewModel);
        }
    }

    private void OnTrendHoverLeaveTimerTick(object? sender, EventArgs args)
    {
        _trendHoverLeaveTimer.Stop();
        if (DataContext is MainViewModel viewModel && !viewModel.IsLiveLoadHoverLocked)
        {
            viewModel.ClearLiveLoadHover();
            ResetTrendHoverDeadZone();
        }
    }

    private void ApplyPendingTrendHover(MainViewModel viewModel)
    {
        viewModel.UpdateLiveLoadHover(_pendingTrendHoverX, _pendingTrendHoverY);
        _lastTrendHoverPixelX = _pendingTrendHoverX * QuickTrendPlot.Bounds.Width;
        _lastTrendHoverPixelY = _pendingTrendHoverY * QuickTrendPlot.Bounds.Height;
    }

    private void ClearTrendHover()
    {
        _trendHoverSettleTimer.Stop();
        _trendHoverLeaveTimer.Stop();
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.DismissLiveLoadHover();
        }
        ResetTrendHoverDeadZone();
    }

    private void ResetTrendHoverDeadZone()
    {
        _lastTrendHoverPixelX = double.NaN;
        _lastTrendHoverPixelY = double.NaN;
    }

    protected override void OnKeyDown(KeyEventArgs args)
    {
        base.OnKeyDown(args);
        if (args.Key == Key.Escape)
        {
            OnCollapseClicked(this, new Avalonia.Interactivity.RoutedEventArgs());
            args.Handled = true;
        }
    }

    public void DisposeWindow()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CancelHoverExpansion();
        _hoverTimer.Tick -= OnHoverTimerTick;
        _leaveTimer.Stop();
        _leaveTimer.Tick -= OnLeaveTimerTick;
        _edgeGuardTimer.Stop();
        _edgeGuardTimer.Tick -= OnEdgeGuardTimerTick;
        _trendHoverSettleTimer.Tick -= OnTrendHoverSettleTimerTick;
        _trendHoverLeaveTimer.Tick -= OnTrendHoverLeaveTimerTick;
        PointerEntered -= OnPointerEntered;
        PointerExited -= OnPointerExited;
        EdgeHandle.PointerPressed -= OnHandlePointerPressed;
        EdgeHandle.PointerMoved -= OnHandlePointerMoved;
        EdgeHandle.PointerReleased -= OnHandlePointerReleased;
        QuickRangeSelector.DropDownOpened -= OnQuickRangeDropDownOpened;
        QuickRangeSelector.DropDownClosed -= OnQuickRangeDropDownClosed;
        Screens.Changed -= OnScreensChanged;
        Resized -= OnWindowResized;
        Deactivated -= OnWindowDeactivated;
        Opened -= OnWindowOpened;
        _memoryTopTimer.Stop();
        ClearTrendHover();
        _motionActive = false;
        SetAnimationClickThrough(false);
        ThemeVisualState.Changed -= OnThemeVisualStateChanged;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        Close();
    }

    private void OnThemeVisualStateChanged(object? sender, EventArgs args) =>
        Dispatcher.UIThread.Post(ApplyQuickOverviewThemeColors);

    private void ApplyQuickOverviewThemeColors()
    {
        if (_disposed)
        {
            return;
        }

        var pack = ThemePackCatalog.Get(ThemeVisualState.CurrentThemeId);
        SetQuickBrush("QuickCpu", pack.SemanticColors["SharedCpuBrush"]);
        SetQuickBrush("QuickGpu", pack.SemanticColors["SharedGpuBrush"]);
        SetQuickBrush("QuickMemory", pack.SemanticColors["SharedMemoryBrush"]);
        SetQuickBrush("QuickDisk", pack.SemanticColors["SharedDiskBrush"]);
        SetQuickBrush("QuickNetwork", pack.SemanticColors["SharedNetworkBrush"]);
        SetQuickBrush("QuickLine", pack.SurfaceColors["HairlineBrush"]);
        SetQuickBrush("QuickText", pack.SurfaceColors["TextBrush"]);
        SetQuickBrush("QuickMuted", pack.SurfaceColors["MutedBrush"]);
        PanelRoot.BorderBrush = new SolidColorBrush(Color.Parse(pack.SurfaceColors["HairlineBrush"]));
        PanelRoot.CornerRadius = new CornerRadius(pack.CardCornerRadius);
        ApplyBackdropMaterial();
        RefreshQuickTrendLines();
    }

    private void SetQuickBrush(string key, string hex)
    {
        var color = Color.Parse(hex);
        if (Resources.TryGetValue(key, out var existing) && existing is SolidColorBrush brush)
        {
            brush.Color = color;
        }
        else
        {
            Resources[key] = new SolidColorBrush(color);
        }
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr newLong);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter,
        int x, int y, int width, int height, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);
}
