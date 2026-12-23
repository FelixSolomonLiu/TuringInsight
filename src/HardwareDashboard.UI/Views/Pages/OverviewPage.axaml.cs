using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using HardwareDashboard.UI.ViewModels;

namespace HardwareDashboard.UI.Views.Pages;

public partial class OverviewPage : UserControl
{
    private const double HoverDeadZonePixels = 6d;
    private readonly DispatcherTimer _hoverSettleTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly DispatcherTimer _hoverLeaveTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private double _pendingHoverX;
    private double _pendingHoverY;
    private double _lastAppliedHoverPixelX = double.NaN;
    private double _lastAppliedHoverPixelY = double.NaN;

    public OverviewPage()
    {
        InitializeComponent();
        _hoverSettleTimer.Tick += OnHoverSettleTimerTick;
        _hoverLeaveTimer.Tick += OnHoverLeaveTimerTick;
        DetachedFromVisualTree += (_, _) =>
        {
            _hoverSettleTimer.Stop();
            _hoverLeaveTimer.Stop();
        };
    }

    private void OnLiveLoadChartPointerMoved(object? sender, PointerEventArgs eventArgs)
    {
        if (DataContext is not MainViewModel viewModel ||
            LiveLoadChart.Bounds.Width <= 0 ||
            LiveLoadChart.Bounds.Height <= 0)
        {
            return;
        }

        var position = eventArgs.GetPosition(LiveLoadChart);
        _hoverLeaveTimer.Stop();
        if (viewModel.IsLiveLoadHoverLocked)
        {
            return;
        }

        if (double.IsFinite(_lastAppliedHoverPixelX) &&
            Math.Abs(position.X - _lastAppliedHoverPixelX) < HoverDeadZonePixels &&
            Math.Abs(position.Y - _lastAppliedHoverPixelY) < HoverDeadZonePixels)
        {
            return;
        }

        _pendingHoverX = Math.Clamp(position.X / LiveLoadChart.Bounds.Width, 0d, 1d);
        _pendingHoverY = Math.Clamp(position.Y / LiveLoadChart.Bounds.Height, 0d, 1d);
        _hoverSettleTimer.Stop();
        _hoverSettleTimer.Start();
    }

    private void OnLiveLoadChartPointerExited(object? sender, PointerEventArgs eventArgs)
    {
        if (DataContext is MainViewModel viewModel)
        {
            _hoverSettleTimer.Stop();
            if (!viewModel.IsLiveLoadHoverLocked)
            {
                _hoverLeaveTimer.Stop();
                _hoverLeaveTimer.Start();
            }
        }
    }

    private void OnLiveLoadChartPointerPressed(object? sender, PointerPressedEventArgs eventArgs)
    {
        if (DataContext is MainViewModel viewModel)
        {
            LiveLoadChart.Focus();
            ApplyPendingHover(viewModel);
            viewModel.ToggleLiveLoadHoverLock();
            eventArgs.Handled = true;
        }
    }

    private void OnLiveLoadChartKeyDown(object? sender, KeyEventArgs eventArgs)
    {
        if (eventArgs.Key == Key.Escape && DataContext is MainViewModel viewModel)
        {
            _hoverSettleTimer.Stop();
            _hoverLeaveTimer.Stop();
            viewModel.DismissLiveLoadHover();
            ResetHoverDeadZone();
            eventArgs.Handled = true;
        }
    }

    private void OnHoverSettleTimerTick(object? sender, EventArgs eventArgs)
    {
        _hoverSettleTimer.Stop();
        if (DataContext is MainViewModel viewModel && !viewModel.IsLiveLoadHoverLocked)
        {
            ApplyPendingHover(viewModel);
        }
    }

    private void OnHoverLeaveTimerTick(object? sender, EventArgs eventArgs)
    {
        _hoverLeaveTimer.Stop();
        if (DataContext is MainViewModel viewModel && !viewModel.IsLiveLoadHoverLocked)
        {
            viewModel.ClearLiveLoadHover();
            ResetHoverDeadZone();
        }
    }

    private void ApplyPendingHover(MainViewModel viewModel)
    {
        viewModel.UpdateLiveLoadHover(_pendingHoverX, _pendingHoverY);
        _lastAppliedHoverPixelX = _pendingHoverX * LiveLoadChart.Bounds.Width;
        _lastAppliedHoverPixelY = _pendingHoverY * LiveLoadChart.Bounds.Height;
    }

    private void ResetHoverDeadZone()
    {
        _lastAppliedHoverPixelX = double.NaN;
        _lastAppliedHoverPixelY = double.NaN;
    }

    private void OnLiveLoadLegendPressed(object? sender, PointerPressedEventArgs eventArgs)
    {
        if (sender is not Control ctrl || ctrl.Tag is not string series)
        {
            return;
        }

        if (eventArgs.ClickCount >= 2)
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

        eventArgs.Handled = true;
    }

    private bool IsSeriesVisible(string series) => series switch
    {
        "Cpu" => OverviewCpuTrendLine.IsVisible,
        "Gpu" => OverviewGpuTrendLine.IsVisible,
        "Mem" => OverviewMemoryTrendLine.IsVisible,
        "Disk" => OverviewStorageTrendLine.IsVisible,
        _ => true,
    };

    private void SetSeriesVisible(string series, bool visible)
    {
        var opacity = visible ? 1d : 0.28d;
        switch (series)
        {
            case "Cpu": OverviewCpuTrendLine.IsVisible = visible; OverviewLegendCpu.Opacity = opacity; break;
            case "Gpu": OverviewGpuTrendLine.IsVisible = visible; OverviewLegendGpu.Opacity = opacity; break;
            case "Mem": OverviewMemoryTrendLine.IsVisible = visible; OverviewLegendMem.Opacity = opacity; break;
            case "Disk": OverviewStorageTrendLine.IsVisible = visible; OverviewLegendDisk.Opacity = opacity; break;
        }
    }
}
