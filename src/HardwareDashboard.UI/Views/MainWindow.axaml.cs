using System.ComponentModel;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using HardwareDashboard.Contracts;
using HardwareDashboard.UI.Services;
using HardwareDashboard.UI.ViewModels;
using HardwareDashboard.UI.Views.Pages;

namespace HardwareDashboard.UI.Views;

public partial class MainWindow : Window
{
    private bool _explicitCloseRequested;
    private bool _minimizePromptInFlight;
    private bool _initialSizeFitted;
    private bool _placementRestored;
    private MainViewModel? _themeViewModel;
    private string? _loadedPage;
    private WindowState _lastNonMinimizedState = WindowState.Normal;
    private readonly DispatcherTimer _placementSaveTimer;

    public MainWindow()
    {
        InitializeComponent();
        ShowPage("Overview");
        Title = $"图灵洞见 · TuringInsight · {BuildIdentity.Current}";
        _placementSaveTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(750),
        };
        _placementSaveTimer.Tick += (_, _) =>
        {
            _placementSaveTimer.Stop();
            PersistWindowPlacement();
        };
        Closing += OnClosing;
        PropertyChanged += OnWindowPropertyChanged;
        Activated += (_, _) =>
        {
            if (IsVisible && _loadedPage is null && _themeViewModel is not null)
            {
                ShowPage(_themeViewModel.SelectedPage);
            }
        };
        PositionChanged += (_, _) => ScheduleWindowPlacementSave();
        DataContextChanged += OnDataContextChanged;
        Closed += (_, _) =>
        {
            _placementSaveTimer.Stop();
            PersistWindowPlacement();
            if (_themeViewModel is not null)
            {
                _themeViewModel.PropertyChanged -= OnThemeViewModelPropertyChanged;
            }

            (DataContext as IDisposable)?.Dispose();
        };
    }

    public Func<bool>? ShouldMinimizeToTray { get; set; }

    public Func<bool>? HasRememberedMinimizeDecision { get; set; }

    public Func<Task<MinimizeToTrayPromptResult>>? RequestMinimizePrompt { get; set; }

    public Action<MinimizeToTrayPromptResult>? ApplyMinimizePromptResult { get; set; }

    public bool StartHidden { get; set; }

    /// <summary>
    /// Exposed for desktop-host tests; the default store is scoped to the current
    /// Windows user and is independent from portable executable files.
    /// </summary>
    public WindowPlacementStore WindowPlacementStore { get; set; } = new();

    public void ShowFromTray()
    {
        _themeViewModel?.SetTrayColdSleep(false);
        _themeViewModel?.SyncFromNativeRing();
        if (_loadedPage is null && _themeViewModel is not null)
        {
            ShowPage(_themeViewModel.SelectedPage);
        }
        var restoreState = _lastNonMinimizedState;
        Show();
        WindowState = restoreState;
        Activate();
    }

    /// <summary>
    /// Tray cold-sleep: detaches active page controls and Skia visual trees while hidden
    /// in the tray so idle RAM drops sharply. Telemetry and history remain alive in ViewModel.
    /// </summary>
    public void ReleaseForTray()
    {
        if (PageContentHost.Content is Control previous) previous.DataContext = null;
        if (SettingsContentHost.Content is Control settings) settings.DataContext = null;
        PageContentHost.Content = null;
        SettingsContentHost.Content = null;
        _loadedPage = null;
        _themeViewModel?.SetTrayColdSleep(true);
        GC.Collect(1, GCCollectionMode.Optimized, blocking: false);
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var self = System.Diagnostics.Process.GetCurrentProcess();
                _ = EmptyWorkingSet(self.Handle);
            }
            catch
            {
                // Best-effort working-set trim.
            }
        }
    }

    [DllImport("psapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyWorkingSet(IntPtr hProcess);

    public void RequestExplicitClose()
    {
        _explicitCloseRequested = true;
        Close();
    }

    // Ctrl+1 through Ctrl+8 is intentionally global: no mouse precision is
    // required to reach a page, and ordinary number entry inside text fields is
    // unaffected because the Control modifier is mandatory.
    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel ||
            !e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            return;
        }

        var page = e.Key switch
        {
            Key.D1 or Key.NumPad1 => "Overview",
            Key.D2 or Key.NumPad2 => "Performance",
            Key.D3 or Key.NumPad3 => "Thermal",
            Key.D4 or Key.NumPad4 => "Hardware",
            Key.D5 or Key.NumPad5 => "Sensors",
            Key.D6 or Key.NumPad6 => "Capabilities",
            Key.D7 or Key.NumPad7 => "History",
            Key.D8 or Key.NumPad8 => "Settings",
            _ => null,
        };
        if (page is null)
        {
            return;
        }

        viewModel.NavigateToPage(page);
        e.Handled = true;
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (OperatingSystem.IsWindows())
        {
            WindowsTitleBarHelper.Apply(this);
            if (SystemParametersInfo(0x1042, 0, out var animationsEnabled, 0) && !animationsEnabled)
            {
                NavigationIndicator.Transitions = null;
            }
        }
        RestoreWindowPlacement();
        FitInitialSizeToWorkingArea();
        if (StartHidden && ShouldMinimizeToTray?.Invoke() == true)
        {
            Hide();
            ReleaseForTray();
        }
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint parameter, [MarshalAs(UnmanagedType.Bool)] out bool value, uint flags);

    /// <summary>
    /// Keeps the initial 1440×900 command-center canvas inside the usable primary
    /// display area. This matters on 1366-wide Win10 panels and at 125% DPI: a
    /// restored window must not start beyond the right edge. Users can still resize
    /// or maximize the window normally afterwards.
    /// </summary>
    private void FitInitialSizeToWorkingArea()
    {
        if (_initialSizeFitted || Screens?.Primary is not { } primary)
        {
            return;
        }

        _initialSizeFitted = true;
        var screen = Screens.ScreenFromPoint(Position) ?? primary;
        var scaling = Math.Max(0.1d, screen.Scaling);
        var availableWidth = screen.WorkingArea.Width / scaling;
        var availableHeight = screen.WorkingArea.Height / scaling;
        if (availableWidth >= MinWidth && Width > availableWidth)
        {
            Width = availableWidth;
        }

        if (availableHeight >= MinHeight && Height > availableHeight)
        {
            Height = availableHeight;
        }
    }

    private void OnClosing(object? sender, WindowClosingEventArgs args)
    {
        if (!_explicitCloseRequested && ShouldMinimizeToTray?.Invoke() == true)
        {
            args.Cancel = true;
            Hide();
            ReleaseForTray();
        }
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs args)
    {
        if (args.Property == IsVisibleProperty && IsVisible && _loadedPage is null && _themeViewModel is not null)
        {
            ShowPage(_themeViewModel.SelectedPage);
        }
        if (args.Property == WindowStateProperty && WindowState != WindowState.Minimized && !_minimizePromptInFlight)
            _lastNonMinimizedState = WindowState;
        if (args.Property == WidthProperty ||
            args.Property == HeightProperty ||
            args.Property == WindowStateProperty)
        {
            ScheduleWindowPlacementSave();
        }

        if (args.Property == WindowStateProperty &&
            WindowState == WindowState.Minimized)
        {
            if (!_minimizePromptInFlight &&
                HasRememberedMinimizeDecision?.Invoke() != true &&
                RequestMinimizePrompt is not null)
            {
                _minimizePromptInFlight = true;
                WindowState = WindowState.Normal;
                Dispatcher.UIThread.Post(async () =>
                {
                    try
                    {
                        var result = await RequestMinimizePrompt();
                        ApplyMinimizePromptResult?.Invoke(result);
                        if (result.Action == MinimizeToTrayPromptAction.MinimizeToTray)
                        {
                            Hide();
                            ReleaseForTray();
                        }
                        else if (result.Action == MinimizeToTrayPromptAction.MinimizeToTaskbar)
                        {
                            WindowState = WindowState.Minimized;
                        }
                        else WindowState = _lastNonMinimizedState;
                    }
                    catch (Exception exception)
                    {
                        ApplicationRuntimeLog.Write("MinimizePrompt", exception);
                        WindowState = WindowState.Minimized;
                    }
                    finally
                    {
                        _minimizePromptInFlight = false;
                    }
                });
                return;
            }

            if (ShouldMinimizeToTray?.Invoke() == true)
            {
                Hide();
                ReleaseForTray();
            }
        }
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_themeViewModel is not null)
        {
            _themeViewModel.PropertyChanged -= OnThemeViewModelPropertyChanged;
        }

        _themeViewModel = DataContext as MainViewModel;
        if (_themeViewModel is null)
        {
            return;
        }

        _themeViewModel.PropertyChanged += OnThemeViewModelPropertyChanged;
        ShowPage(_themeViewModel.SelectedPage);
        ApplyTheme(_themeViewModel.SelectedTheme);
    }

    /// <summary>Keep only the active page's controls and bindings alive. Data remains in the view model.</summary>
    public UserControl ShowPage(string page)
    {
        var key = page is "Performance" or "Thermal" or "Hardware" or "Sensors" or "Capabilities" or "History" or "Settings"
            ? page : "Overview";
        var host = key == "Settings" ? SettingsContentHost : PageContentHost;
        if (_loadedPage == key && host.Content is UserControl current)
            return current;

        if (PageContentHost.Content is Control previous) previous.DataContext = null;
        if (SettingsContentHost.Content is Control settings) settings.DataContext = null;
        PageContentHost.Content = null;
        SettingsContentHost.Content = null;
        UserControl content = key switch
        {
            "Performance" => new PerformancePage(),
            "Thermal" => new ThermalPage(),
            "Hardware" => new HardwarePage(),
            "Sensors" => new SensorsPage(),
            "Capabilities" => new CapabilitiesPage(),
            "History" => new HistoryAlertsPage(),
            "Settings" => new SettingsPage(),
            _ => new OverviewPage(),
        };
        host.Content = content;
        SettingsContentHost.IsVisible = key == "Settings";
        PageScrollViewer.SetCurrentValue(IsVisibleProperty, key != "Settings");
        PageScrollViewer.Offset = default;
        _loadedPage = key;
        return content;
    }

    private void OnThemeViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.SelectedPage) && sender is MainViewModel navigation)
            ShowPage(navigation.SelectedPage);
        if (e.PropertyName == nameof(MainViewModel.SelectedPage) ||
            e.PropertyName == nameof(MainViewModel.SelectedThermalTab) && sender is MainViewModel { IsThermalPage: true })
        {
            PageScrollViewer.Offset = default;
        }

        if (e.PropertyName == nameof(MainViewModel.SelectedTheme) &&
            sender is MainViewModel viewModel)
        {
            ApplyTheme(viewModel.SelectedTheme);
        }
    }

    private void ApplyTheme(string selectedTheme)
    {
        var pack = ThemePackCatalog.Apply(selectedTheme);
        WindowsTitleBarHelper.Apply(this);

        var glowOpacity = pack.EnableGlowEffects && !pack.IsLight ? 0.55 : 0.0;
        SetGlow("AccentGlowEffect", pack.SurfaceColors["AccentBrush"], glowOpacity);
        SetGlow("CpuGlowEffect", pack.SemanticColors["SharedCpuBrush"], glowOpacity);
        SetGlow("GpuGlowEffect", pack.SemanticColors["SharedGpuBrush"], glowOpacity);
        SetGlow("MemoryGlowEffect", pack.SemanticColors["SharedMemoryBrush"], glowOpacity);
        SetGlow("VioletGlowEffect", pack.SemanticColors["SharedGpuBrush"], glowOpacity);
        SetGlow("SuccessGlowEffect", pack.SemanticColors["SharedHealthyBrush"], glowOpacity);
        SetGlow("WarningGlowEffect", pack.SemanticColors["SharedWarningBrush"], glowOpacity);
        SetGlow("DiskActivityGlowEffect", pack.SemanticColors["SharedDiskBrush"], glowOpacity);
        SetGlow("DiskReadGlowEffect", pack.SemanticColors["SharedDiskBrush"], glowOpacity);
        SetGlow("DiskWriteGlowEffect", pack.SemanticColors["SharedDiskBrush"], glowOpacity);
        SetGlow("NetworkReceiveGlowEffect", pack.SemanticColors["SharedNetworkBrush"], glowOpacity);
        SetGlow("NetworkTransmitGlowEffect", pack.SemanticColors["SharedNetworkBrush"], glowOpacity);
    }

    private void SetGlow(string resourceKey, string colorText, double opacity)
    {
        if (Resources[resourceKey] is DropShadowEffect effect)
        {
            effect.Color = Color.Parse(colorText);
            effect.Opacity = opacity;
        }
    }

    private void RestoreWindowPlacement()
    {
        if (_placementRestored || Screens?.Primary is not { } primary)
        {
            return;
        }

        _placementRestored = true;
        var placement = WindowPlacementStore.Load().Placement;
        if (placement is null)
        {
            return;
        }

        var savedPoint = new PixelPoint(placement.X, placement.Y);
        var target = Screens.All.FirstOrDefault(screen => screen.WorkingArea.Contains(savedPoint)) ?? primary;
        var scaling = Math.Max(0.1d, target.Scaling);
        var availableWidth = target.WorkingArea.Width / scaling;
        var availableHeight = target.WorkingArea.Height / scaling;
        if (availableWidth >= MinWidth)
        {
            Width = Math.Clamp(placement.Width, MinWidth, availableWidth);
        }

        if (availableHeight >= MinHeight)
        {
            Height = Math.Clamp(placement.Height, MinHeight, availableHeight);
        }

        // Keep a visible title-bar-sized target inside the current working area.
        // The saved coordinates may reference a monitor which is no longer attached.
        var rightMostVisibleX = Math.Max(target.WorkingArea.X, target.WorkingArea.Right - 160);
        var bottomMostVisibleY = Math.Max(target.WorkingArea.Y, target.WorkingArea.Bottom - 48);
        Position = new PixelPoint(
            Math.Clamp(placement.X, target.WorkingArea.X, rightMostVisibleX),
            Math.Clamp(placement.Y, target.WorkingArea.Y, bottomMostVisibleY));
        if (placement.IsMaximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    private void ScheduleWindowPlacementSave()
    {
        if (!_placementRestored || WindowState == WindowState.Minimized)
        {
            return;
        }

        _placementSaveTimer.Stop();
        _placementSaveTimer.Start();
    }

    private void PersistWindowPlacement()
    {
        if (!_placementRestored || WindowState == WindowState.Minimized)
        {
            return;
        }

        var bounds = Bounds;
        if (!double.IsFinite(bounds.Width) || !double.IsFinite(bounds.Height) ||
            bounds.Width < 320d || bounds.Height < 240d)
        {
            return;
        }

        _ = WindowPlacementStore.Save(new WindowPlacement(
            WindowPlacement.CurrentSchemaVersion,
            Position.X,
            Position.Y,
            bounds.Width,
            bounds.Height,
            WindowState == WindowState.Maximized));
    }
}
