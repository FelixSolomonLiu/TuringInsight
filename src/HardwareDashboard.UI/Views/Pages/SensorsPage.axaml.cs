using Avalonia.Controls;
using Avalonia.Input;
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
        SensorInspectorPanel.BringIntoView();
    }

    private void OnSensorRowPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel &&
            sender is Control { DataContext: SensorReadingItemViewModel sensor })
        {
            viewModel.InspectSensorCommand.Execute(sensor);
        }
    }

    private void OnClearSensorProviderClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.SensorProviderFilter = null;
        }
    }
}
