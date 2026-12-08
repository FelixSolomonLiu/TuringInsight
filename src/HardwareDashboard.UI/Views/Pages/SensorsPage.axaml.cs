using Avalonia.Controls;
using Avalonia.Interactivity;
using HardwareDashboard.UI.ViewModels;

namespace HardwareDashboard.UI.Views.Pages;

public partial class SensorsPage : UserControl
{
    public SensorsPage()
    {
        InitializeComponent();
    }
    private void OnSensorAliasEditClick(object? sender, RoutedEventArgs e)
    {
        SensorAliasEditor.BringIntoView();
    }

    private void OnClearSensorProviderClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel) viewModel.SensorProviderFilter = null;
    }
}
