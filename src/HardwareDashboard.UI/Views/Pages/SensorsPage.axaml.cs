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

    private void OnSearchBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DataContext is MainViewModel viewModel && !string.IsNullOrEmpty(viewModel.SensorSearchText))
        {
            viewModel.SensorSearchText = string.Empty;
            e.Handled = true;
        }
    }

    private void OnAliasBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel)
        {
            return;
        }

        if (e.Key == Key.Enter && viewModel.HasSensorAliasTarget)
        {
            viewModel.SaveSensorAliasCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            viewModel.SensorAliasDraft = string.Empty;
            e.Handled = true;
        }
    }
}
