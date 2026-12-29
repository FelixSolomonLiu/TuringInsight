using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using HardwareDashboard.Contracts;
using HardwareDashboard.UI.Services;
using HardwareDashboard.UI.ViewModels;
using HardwareDashboard.UI.Views;

namespace HardwareDashboard.UI;

public partial class App : Avalonia.Application
{
    private readonly DesktopNotificationGate _notificationGate = new();
    private IDesktopTrayService? _trayService;
    private GameOverlayCoordinator? _gameOverlayCoordinator;
    private MainViewModel? _viewModel;
    private MainWindow? _mainWindow;
    private QuickOverviewWindow? _quickOverviewWindow;
    private TaskbarOverviewWindow? _taskbarOverviewWindow;
    private QuickOverviewHotkey? _quickOverviewHotkey;
    private readonly DispatcherTimer _trayTooltipTimer = new()
    {
        Interval = TimeSpan.FromSeconds(1),
    };

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        InstallRuntimeFaultLogging();
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _viewModel = new MainViewModel();
            _gameOverlayCoordinator = new GameOverlayCoordinator(_viewModel);
            ThemePackCatalog.Apply(_viewModel.SelectedTheme);
            if (Environment.GetCommandLineArgs().Any(static argument =>
                    string.Equals(argument, "--preview-hud", StringComparison.OrdinalIgnoreCase)))
            {
                _viewModel.PreviewGameHudCommand.Execute(null);
            }
            var startMinimized = Environment.GetCommandLineArgs().Any(static argument =>
                string.Equals(argument, "--minimized", StringComparison.OrdinalIgnoreCase));
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            if (!startMinimized || !_viewModel.MinimizeToTrayEnabled)
            {
                EnsureMainWindow();
            }
            else
            {
                _viewModel.SetTrayColdSleep(true);
            }
            _quickOverviewWindow = new QuickOverviewWindow(_viewModel);
            _quickOverviewWindow.OpenFullDashboardRequested += (_, _) =>
            {
                _quickOverviewWindow.CollapseForDashboardActivation();
                EnsureMainWindow()?.ShowFromTray();
            };
            _viewModel.QuickOverviewExpandRequested += (_, _) => _quickOverviewWindow?.OpenFromTray();
            RegisterQuickOverviewHotkey();
            Dispatcher.UIThread.Post(() => _quickOverviewWindow?.InitializeOnStartup(), DispatcherPriority.Loaded);
            if (Program.SingleInstanceCoordinator is { } singleInstance)
            {
                singleInstance.QuickOverviewToggleRequested += OnQuickOverviewToggleRequested;
                singleInstance.StartActivationListener(OnExistingInstanceActivationRequested);
            }

            _trayService = DesktopTrayServiceFactory.Create();
            _trayService.OpenRequested += OnTrayOpenRequested;
            _trayService.QuickOverviewRequested += OnTrayQuickOverviewRequested;
            _trayService.TaskbarOverviewRequested += OnTrayTaskbarOverviewRequested;
            _trayService.NotificationPauseToggleRequested += OnNotificationPauseToggleRequested;
            _trayService.ExitRequested += OnTrayExitRequested;
            _viewModel.AlertNotificationRequested += OnAlertNotificationRequested;
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            _trayService.Start(CreateTrayText(), ToTrayState(_viewModel.CurrentAlertState), false);
            _trayTooltipTimer.Tick += OnTrayTooltipTimerTick;
            _trayTooltipTimer.Start();
            desktop.Exit += OnDesktopExit;
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static void InstallRuntimeFaultLogging()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception exception)
            {
                ApplicationRuntimeLog.Write("AppDomain", exception);
            }
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            ApplicationRuntimeLog.Write("TaskScheduler", args.Exception);
            args.SetObserved();
        };
    }

    private MainWindow? EnsureMainWindow()
    {
        if (_mainWindow is not null || _viewModel is null)
        {
            return _mainWindow;
        }

        _mainWindow = new MainWindow
        {
            DataContext = _viewModel,
            ShouldMinimizeToTray = () => _viewModel.MinimizeToTrayEnabled,
            HasRememberedMinimizeDecision = () => _viewModel.MinimizeToTrayDecisionRemembered,
            RequestMinimizePrompt = ShowMinimizePromptAsync,
            ApplyMinimizePromptResult = _viewModel.ApplyMinimizeToTrayPromptResult,
        };
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = _mainWindow;
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
        }
        return _mainWindow;
    }

    private void RequestApplicationExit()
    {
        if (_mainWindow is not null)
        {
            _mainWindow.RequestExplicitClose();
            return;
        }
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
    }

    private void OnTrayOpenRequested(object? sender, EventArgs args) =>
        Dispatcher.UIThread.Post(() => EnsureMainWindow()?.ShowFromTray());

    private void OnTrayQuickOverviewRequested(object? sender, EventArgs args) =>
        Dispatcher.UIThread.Post(() => _quickOverviewWindow?.OpenFromTray());

    private void OnTrayTaskbarOverviewRequested(object? sender, TaskbarOverviewAnchor anchor) =>
        Dispatcher.UIThread.Post(() => EnsureTaskbarOverviewWindow()?.ToggleAt(anchor));

    private TaskbarOverviewWindow? EnsureTaskbarOverviewWindow()
    {
        if (_taskbarOverviewWindow is null && _viewModel is not null)
        {
            _taskbarOverviewWindow = new TaskbarOverviewWindow(_viewModel);
            _taskbarOverviewWindow.OpenFullDashboardRequested += (_, _) => EnsureMainWindow()?.ShowFromTray();
            _taskbarOverviewWindow.OpenEdgeOverviewRequested += (_, _) => _quickOverviewWindow?.OpenFromTray();
            _taskbarOverviewWindow.ExitApplicationRequested += (_, _) => RequestApplicationExit();
        }
        return _taskbarOverviewWindow;
    }

    private string _lastTrayTooltip = string.Empty;

    private void OnTrayTooltipTimerTick(object? sender, EventArgs args)
    {
        if (_trayService is not null)
        {
            var next = CreateTrayText().ToolTip;
            if (!string.Equals(next, _lastTrayTooltip, StringComparison.Ordinal))
            {
                _lastTrayTooltip = next;
                _trayService.UpdateTooltip(next);
            }
        }
    }

    private async Task<MinimizeToTrayPromptResult> ShowMinimizePromptAsync()
    {
        if (_mainWindow is null || _viewModel is null)
        {
            return new MinimizeToTrayPromptResult(MinimizeToTrayPromptAction.Cancel, false);
        }

        var prompt = new MinimizeToTrayPromptWindow(_viewModel.Text) { Icon = _mainWindow.Icon };
        var result = await prompt.ShowDialog<MinimizeToTrayPromptResult>(_mainWindow);
        return result ?? new MinimizeToTrayPromptResult(
            MinimizeToTrayPromptAction.Cancel,
            false);
    }

    private void OnExistingInstanceActivationRequested() => Dispatcher.UIThread.Post(() =>
    {
        _quickOverviewWindow?.CollapseForDashboardActivation();
        EnsureMainWindow()?.ShowFromTray();
    });

    private void OnQuickOverviewToggleRequested(object? sender, EventArgs args) =>
        Dispatcher.UIThread.Post(() => _quickOverviewWindow?.ToggleFromShortcut());

    private void OnNotificationPauseToggleRequested(object? sender, EventArgs args) =>
        Dispatcher.UIThread.Post(() => _viewModel?.ToggleNotificationPauseCommand.Execute(null));

    private void OnTrayExitRequested(object? sender, EventArgs args) =>
        Dispatcher.UIThread.Post(RequestApplicationExit);

    private void OnAlertNotificationRequested(object? sender, DesktopAlertNotification notification)
    {
        if (_viewModel is null || _trayService is null ||
            !_viewModel.DesktopNotificationsEnabled ||
            _viewModel.DesktopNotificationsPaused ||
            !_trayService.SupportsSystemNotifications ||
            !_notificationGate.TryAccept(notification, DateTimeOffset.UtcNow))
        {
            return;
        }

        _trayService.ShowNotification(notification);
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(MainViewModel.QuickOverviewShortcut))
        {
            RegisterQuickOverviewHotkey();
        }
        if (args.PropertyName is nameof(MainViewModel.CurrentAlertState)
            or nameof(MainViewModel.DesktopNotificationsPaused)
            or nameof(MainViewModel.DesktopNotificationsEnabled)
            or nameof(MainViewModel.Text))
        {
            UpdateTray();
        }
    }

    private void RegisterQuickOverviewHotkey()
    {
        _quickOverviewHotkey?.Dispose();
        _quickOverviewHotkey = null;
        if (_viewModel is null)
        {
            return;
        }

        _quickOverviewHotkey = new QuickOverviewHotkey(_viewModel.QuickOverviewShortcut, () =>
            Dispatcher.UIThread.Post(() => _quickOverviewWindow?.ToggleFromShortcut()));
        _viewModel.QuickOverviewHotkeyRegistered = _quickOverviewHotkey.IsRegistered;
    }

    private void UpdateTray()
    {
        if (_trayService is null || _viewModel is null)
        {
            return;
        }

        _trayService.Update(
            CreateTrayText(),
            ToTrayState(_viewModel.CurrentAlertState),
            _viewModel.DesktopNotificationsPaused);
    }

    private DesktopTrayText CreateTrayText()
    {
        var text = _viewModel?.Text ?? new UiTextCatalog();
        return new DesktopTrayText(
            _viewModel is null
                ? ProductBrand.EnglishName
                : $"{text.Get("AppName")} · CPU {_viewModel.CpuGaugeValueText} " +
                  $"GPU {_viewModel.GpuGaugeValueText} RAM {_viewModel.MemoryUsageText}",
            text.Get("OpenDashboard"),
            text.Get("PauseNotifications"),
            text.Get("ResumeNotifications"),
            text.Get("ExitApplication"),
            text.Get("QuickOverviewOpen"),
            text.Get("TaskbarOverviewOpen"));
    }

    private static DesktopTrayState ToTrayState(string state) => state switch
    {
        "CRITICAL" or "ERROR" => DesktopTrayState.Critical,
        "WARNING" or "WAITING" => DesktopTrayState.Warning,
        _ => DesktopTrayState.Normal,
    };

    private void OnDesktopExit(object? sender, ControlledApplicationLifetimeExitEventArgs args)
    {
        _trayTooltipTimer.Stop();
        _trayTooltipTimer.Tick -= OnTrayTooltipTimerTick;
        if (_viewModel is not null)
        {
            _viewModel.AlertNotificationRequested -= OnAlertNotificationRequested;
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        if (Program.SingleInstanceCoordinator is { } singleInstance)
        {
            singleInstance.QuickOverviewToggleRequested -= OnQuickOverviewToggleRequested;
        }
        _trayService?.Dispose();
        _trayService = null;
        _quickOverviewHotkey?.Dispose();
        _quickOverviewHotkey = null;
        _quickOverviewWindow?.DisposeWindow();
        _quickOverviewWindow = null;
        _taskbarOverviewWindow?.Close();
        _taskbarOverviewWindow = null;
        _gameOverlayCoordinator?.Dispose();
        _gameOverlayCoordinator = null;
        _viewModel?.Dispose();
    }
}
