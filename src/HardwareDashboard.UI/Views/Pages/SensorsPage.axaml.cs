using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using HardwareDashboard.UI.ViewModels;
using ShapePath = Avalonia.Controls.Shapes.Path;

namespace HardwareDashboard.UI.Views.Pages;

public partial class SensorsPage : UserControl
{
    private ScrollViewer? _hostScrollViewer;
    private MenuFlyout? _rowContextFlyout;
    private MenuItem? _pinMenuItem;
    private MenuItem? _editAliasMenuItem;
    private MenuItem? _createAlertMenuItem;
    private MenuItem? _viewHistoryMenuItem;
    private MenuItem? _copyIdMenuItem;
    private SensorReadingItemViewModel? _contextSensor;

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

    private void OnSensorRowPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel &&
            sender is Control { DataContext: SensorReadingItemViewModel sensor })
        {
            viewModel.InspectSensorCommand.Execute(sensor);
        }
    }

    private void OnSensorRowContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel ||
            sender is not Control { DataContext: SensorReadingItemViewModel sensor } rowControl)
        {
            return;
        }

        _contextSensor = sensor;
        viewModel.InspectSensorCommand.Execute(sensor);

        var flyout = EnsureRowContextFlyout();
        _pinMenuItem!.Header = viewModel.Text.Get(sensor.IsFavorite ? "SensorMenuUnpin" : "SensorMenuPin");
        _pinMenuItem.Classes.Set("current", sensor.IsFavorite);
        _editAliasMenuItem!.Header = viewModel.Text.Get("SensorMenuEditAlias");
        _createAlertMenuItem!.Header = viewModel.Text.Get("SensorMenuCreateAlert");
        _viewHistoryMenuItem!.Header = viewModel.Text.Get("SensorMenuViewHistory");
        _copyIdMenuItem!.Header = viewModel.Text.Get("SensorMenuCopyId");

        flyout.ShowAt(rowControl, showAtPointer: true);
        e.Handled = true;
    }

    private MenuFlyout EnsureRowContextFlyout()
    {
        if (_rowContextFlyout is not null)
        {
            return _rowContextFlyout;
        }

        var starColor = HardwareDashboard.UI.Services.ThemePackCatalog.Get(
            HardwareDashboard.UI.Services.ThemeVisualState.CurrentThemeId).SemanticColors["SharedWarningBrush"];
        _pinMenuItem = CreateContextMenuItem("IconStar", starColor, (_, _) =>
        {
            if (DataContext is MainViewModel vm && _contextSensor is { } target)
            {
                vm.ToggleSensorFavoriteCommand.Execute(target);
            }
        });
        _editAliasMenuItem = CreateContextMenuItem("IconPen", null, (_, _) =>
        {
            if (DataContext is MainViewModel vm && _contextSensor is { } target)
            {
                vm.InspectSensorCommand.Execute(target);
                SensorInspectorPanel.BringIntoView();
                Dispatcher.UIThread.Post(() =>
                {
                    SensorAliasBox.Focus();
                    SensorAliasBox.SelectAll();
                });
            }
        });
        _createAlertMenuItem = CreateContextMenuItem("IconBell", null, (_, _) =>
        {
            if (DataContext is MainViewModel vm && _contextSensor is { } target)
            {
                vm.InspectSensorCommand.Execute(target);
                vm.CreateAlertFromInspectedSensorCommand.Execute(null);
            }
        });
        _viewHistoryMenuItem = CreateContextMenuItem("IconHistory", null, (_, _) =>
        {
            if (DataContext is MainViewModel vm && _contextSensor is { } target)
            {
                vm.InspectSensorCommand.Execute(target);
                vm.ViewHistoryFromInspectedSensorCommand.Execute(null);
            }
        });
        _copyIdMenuItem = CreateContextMenuItem("IconCopy", null, (_, _) =>
        {
            if (DataContext is MainViewModel vm && _contextSensor is { } target)
            {
                vm.InspectSensorCommand.Execute(target);
                vm.CopyInspectedSensorIdCommand.Execute(null);
            }
        });

        _rowContextFlyout = new MenuFlyout
        {
            Items =
            {
                _pinMenuItem,
                _editAliasMenuItem,
                _createAlertMenuItem,
                _viewHistoryMenuItem,
                new Separator(),
                _copyIdMenuItem,
            },
        };
        _rowContextFlyout.FlyoutPresenterClasses.Add("settings-menu");
        return _rowContextFlyout;
    }

    private MenuItem CreateContextMenuItem(string iconResourceKey, string? fixedHexColor, EventHandler<RoutedEventArgs> onClick)
    {
        var item = new MenuItem();
        item.Classes.Add("settings-menu-item");
        if (Avalonia.Application.Current?.TryGetResource(iconResourceKey, ActualThemeVariant, out var res) == true &&
            res is Geometry geometry)
        {
            var iconPath = new ShapePath
            {
                Width = 13,
                Height = 13,
                Stretch = Stretch.Uniform,
                Data = geometry,
            };
            if (fixedHexColor is not null)
            {
                iconPath.Fill = new SolidColorBrush(Color.Parse(fixedHexColor));
            }
            else if (Avalonia.Application.Current.TryGetResource("AccentBrush", ActualThemeVariant, out var accent) &&
                     accent is IBrush accentBrush)
            {
                iconPath.Fill = accentBrush;
            }

            item.Icon = iconPath;
        }

        item.Click += onClick;
        return item;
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
