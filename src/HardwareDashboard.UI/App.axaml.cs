using Avalonia;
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
            if (Environment.GetCommandLineArgs().Any(static argument =>
                    string.Equals(argument, "--preview-hud", StringComparison.OrdinalIgnoreCase)))
            {
                _viewModel.PreviewGameHudCommand.Execute(null);
            }
            _mainWindow = new MainWindow
            {
                DataContext = _viewModel,
                ShouldMinimizeToTray = () => _viewModel.MinimizeToTrayEnabled,
                HasRememberedMinimizeDecision = () => _viewModel.MinimizeToTrayDecisionRemembered,
                RequestMinimizePrompt = ShowMinimizePromptAsync,
                ApplyMinimizePromptResult = _viewModel.ApplyMinimizeToTrayPromptResult,
                StartHidden = Environment.GetCommandLineArgs().Any(static argument =>
                    string.Equals(argument, "--minimized", StringComparison.OrdinalIgnoreCase)),
            };
            desktop.MainWindow = _mainWindow;
            Program.SingleInstanceCoordinator?.StartActivationListener(OnExistingInstanceActivationRequested);

            _trayService = DesktopTrayServiceFactory.Create();
            _trayService.OpenRequested += OnTrayOpenRequested;
            _trayService.NotificationPauseToggleRequested += OnNotificationPauseToggleRequested;
            _trayService.ExitRequested += OnTrayExitRequested;
            _viewModel.AlertNotificationRequested += OnAlertNotificationRequested;
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            _trayService.Start(CreateTrayText(), ToTrayState(_viewModel.CurrentAlertState), false);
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

    private void OnTrayOpenRequested(object? sender, EventArgs args) =>
        Dispatcher.UIThread.Post(() => _mainWindow?.ShowFromTray());

    private async Task<MinimizeToTrayPromptResult> ShowMinimizePromptAsync()
    {
        if (_mainWindow is null || _viewModel is null)
        {
            return new MinimizeToTrayPromptResult(MinimizeToTrayPromptAction.Cancel, false);
        }

        var prompt = new MinimizeToTrayPromptWindow(_viewModel.Text);
        var result = await prompt.ShowDialog<MinimizeToTrayPromptResult>(_mainWindow);
        return result ?? new MinimizeToTrayPromptResult(
            MinimizeToTrayPromptAction.Cancel,
            false);
    }

    private void OnExistingInstanceActivationRequested() =>
        Dispatcher.UIThread.Post(() => _mainWindow?.ShowFromTray());

    private void OnNotificationPauseToggleRequested(object? sender, EventArgs args) =>
        Dispatcher.UIThread.Post(() => _viewModel?.ToggleNotificationPauseCommand.Execute(null));

    private void OnTrayExitRequested(object? sender, EventArgs args) =>
        Dispatcher.UIThread.Post(() => _mainWindow?.RequestExplicitClose());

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
        if (args.PropertyName is nameof(MainViewModel.CurrentAlertState)
            or nameof(MainViewModel.DesktopNotificationsPaused)
            or nameof(MainViewModel.DesktopNotificationsEnabled)
            or nameof(MainViewModel.Text))
        {
            UpdateTray();
        }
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
            $"{ProductBrand.EnglishName} · {_viewModel?.CurrentAlertState ?? "WAITING"}",
            text.Get("OpenDashboard"),
            text.Get("PauseNotifications"),
            text.Get("ResumeNotifications"),
            text.Get("ExitApplication"));
    }

    private static DesktopTrayState ToTrayState(string state) => state switch
    {
        "CRITICAL" or "ERROR" => DesktopTrayState.Critical,
        "WARNING" or "WAITING" => DesktopTrayState.Warning,
        _ => DesktopTrayState.Normal,
    };

    private void OnDesktopExit(object? sender, ControlledApplicationLifetimeExitEventArgs args)
    {
        if (_viewModel is not null)
        {
            _viewModel.AlertNotificationRequested -= OnAlertNotificationRequested;
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _trayService?.Dispose();
        _trayService = null;
        _gameOverlayCoordinator?.Dispose();
        _gameOverlayCoordinator = null;
    }
}
