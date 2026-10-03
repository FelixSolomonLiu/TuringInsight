using Avalonia.Controls;
using Avalonia.Input;
using HardwareDashboard.UI.ViewModels;

namespace HardwareDashboard.UI.Views.Pages;

public partial class OverviewPage : UserControl
{
    public OverviewPage()
    {
        InitializeComponent();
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
        viewModel.UpdateLiveLoadHover(
            position.X / LiveLoadChart.Bounds.Width,
            position.Y / LiveLoadChart.Bounds.Height);
    }

    private void OnLiveLoadChartPointerExited(object? sender, PointerEventArgs eventArgs)
    {
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.ClearLiveLoadHover();
        }
    }

    private void OnLiveLoadChartPointerPressed(object? sender, PointerPressedEventArgs eventArgs)
    {
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.ToggleLiveLoadHoverLock();
        }
    }
}
