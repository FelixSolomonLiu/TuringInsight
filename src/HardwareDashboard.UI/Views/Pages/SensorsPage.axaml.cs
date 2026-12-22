using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using HardwareDashboard.UI.ViewModels;

namespace HardwareDashboard.UI.Views.Pages;

public partial class SensorsPage : UserControl
{
    private ScrollViewer? _hostScrollViewer;

    public SensorsPage()
    {
        InitializeComponent();
        SizeChanged += (_, _) => UpdateTableViewportCap();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _hostScrollViewer = this.GetVisualAncestors().OfType<ScrollViewer>().FirstOrDefault();
        if (_hostScrollViewer is not null)
        {
            _hostScrollViewer.PropertyChanged += OnHostScrollViewerPropertyChanged;
        }

        UpdateTableViewportCap();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_hostScrollViewer is not null)
        {
            _hostScrollViewer.PropertyChanged -= OnHostScrollViewerPropertyChanged;
            _hostScrollViewer = null;
        }

        base.OnDetachedFromVisualTree(e);
    }

    private void OnHostScrollViewerPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == ScrollViewer.ViewportProperty)
        {
            UpdateTableViewportCap();
        }
    }

    private void UpdateTableViewportCap()
    {
        var viewportHeight = _hostScrollViewer?.Viewport.Height ?? 0d;
        if (viewportHeight <= 240d)
        {
            return;
        }

        if (Bounds.Width >= 1120d)
        {
            var chromeHeight = Math.Max(148d, SensorCommandBar.Bounds.Height + SensorTableHeader.Bounds.Height + 36d);
            SensorRowsScroll.MaxHeight = Math.Max(320d, viewportHeight - chromeHeight);
        }
        else
        {
            SensorRowsScroll.MaxHeight = 440d;
        }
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
