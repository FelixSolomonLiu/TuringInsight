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

    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Themes =
        new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
        {
            ["Cyan"] = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["AppBackgroundBrush"] = "#070B0E",
                ["SidebarBrush"] = "#080E12",
                ["PanelBrush"] = "#0B1217",
                ["HairlineBrush"] = "#1B2A33",
                ["TextBrush"] = "#E8F4F8",
                ["MutedBrush"] = "#9AB3BF",
                ["DimBrush"] = "#A0B9C4",
                ["AccentBrush"] = "#50DDF8",
                ["AccentDimBrush"] = "#153841",
                ["HeaderBrush"] = "#080D11",
                ["InteractiveBrush"] = "#0C171D",
                ["ActiveTextBrush"] = "#061014",
                ["MetricTrackBrush"] = "#182831",
                ["ThermalTrackBrush"] = "#1A2A32",
                ["PageAltBrush"] = "#0A151A",
                ["TableHeaderBrush"] = "#0A171C",
                ["InputBrush"] = "#070D10",
                ["PanelDeepBrush"] = "#0A1217",
            },
            ["Midnight"] = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["AppBackgroundBrush"] = "#07101D",
                ["SidebarBrush"] = "#091426",
                ["PanelBrush"] = "#0B1728",
                ["HairlineBrush"] = "#233A57",
                ["TextBrush"] = "#EAF2FF",
                ["MutedBrush"] = "#A1B6D3",
                ["DimBrush"] = "#A7BED9",
                ["AccentBrush"] = "#57A5FF",
                ["AccentDimBrush"] = "#193A6A",
                ["HeaderBrush"] = "#081323",
                ["InteractiveBrush"] = "#10233A",
                ["ActiveTextBrush"] = "#071322",
                ["MetricTrackBrush"] = "#1B3553",
                ["ThermalTrackBrush"] = "#203A55",
                ["PageAltBrush"] = "#0A1A2D",
                ["TableHeaderBrush"] = "#0B1B31",
                ["InputBrush"] = "#07111F",
                ["PanelDeepBrush"] = "#081525",
            },
            ["Violet"] = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["AppBackgroundBrush"] = "#0D0B12",
                ["SidebarBrush"] = "#14101B",
                ["PanelBrush"] = "#171320",
                ["HairlineBrush"] = "#342A44",
                ["TextBrush"] = "#F5F0FA",
                ["MutedBrush"] = "#C2B3CE",
                ["DimBrush"] = "#C7BBD5",
                ["AccentBrush"] = "#B691FF",
                ["AccentDimBrush"] = "#3B2859",
                ["HeaderBrush"] = "#120F19",
                ["InteractiveBrush"] = "#241A31",
                ["ActiveTextBrush"] = "#130E1C",
                ["MetricTrackBrush"] = "#38294A",
                ["ThermalTrackBrush"] = "#443354",
                ["PageAltBrush"] = "#1A1522",
                ["TableHeaderBrush"] = "#1B1625",
                ["InputBrush"] = "#110E17",
                ["PanelDeepBrush"] = "#15101C",
            },
        };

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
        var restoreState = _lastNonMinimizedState;
        Show();
        WindowState = restoreState;
        Activate();
    }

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
            ApplyWindowsDarkTitleBar();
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
        }
    }

    private void ApplyWindowsDarkTitleBar()
    {
        try
        {
            var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (handle == IntPtr.Zero)
            {
                return;
            }

            // Win10 20H1+/Win11 (Build >= 18985) uses DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
            // earlier Win10 builds (1809~1909) use undocumented attribute 19.
            var useDark = 1;
            var primaryAttr = Environment.OSVersion.Version.Build >= 18985 ? 20 : 19;
            if (DwmSetWindowAttribute(handle, primaryAttr, ref useDark, sizeof(int)) != 0 && primaryAttr == 20)
            {
                _ = DwmSetWindowAttribute(handle, 19, ref useDark, sizeof(int));
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Older/stripped Windows environments can safely keep the default caption chrome.
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int valueSize);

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
        var workingArea = (Screens.ScreenFromPoint(Position) ?? primary).WorkingArea;
        if (workingArea.Width >= MinWidth && Width > workingArea.Width)
        {
            Width = workingArea.Width;
        }

        if (workingArea.Height >= MinHeight && Height > workingArea.Height)
        {
            Height = workingArea.Height;
        }
    }

    private void OnClosing(object? sender, WindowClosingEventArgs args)
    {
        if (!_explicitCloseRequested && ShouldMinimizeToTray?.Invoke() == true)
        {
            args.Cancel = true;
            Hide();
        }
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs args)
    {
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
        if (!Themes.TryGetValue(selectedTheme, out var colors))
        {
            colors = Themes["Cyan"];
        }

        foreach (var (resourceKey, colorText) in colors)
        {
            var parsed = Color.Parse(colorText);
            if (Resources[resourceKey] is SolidColorBrush brush)
            {
                brush.Color = parsed;
            }

            if (Avalonia.Application.Current?.Resources[resourceKey] is SolidColorBrush appBrush)
            {
                appBrush.Color = parsed;
            }
        }

        ApplyTelemetryPalette();
        SetGlowColor("AccentGlowEffect", colors["AccentBrush"]);
        SetGlowColor("CpuGlowEffect", TelemetryColorTokens.Cpu);
        SetGlowColor("GpuGlowEffect", TelemetryColorTokens.Gpu);
        SetGlowColor("MemoryGlowEffect", TelemetryColorTokens.Memory);
        SetGlowColor("VioletGlowEffect", TelemetryColorTokens.Gpu);
        SetGlowColor("SuccessGlowEffect", TelemetryColorTokens.Healthy);
        SetGlowColor("WarningGlowEffect", TelemetryColorTokens.Warning);
        SetGlowColor("DiskActivityGlowEffect", TelemetryColorTokens.Disk);
        SetGlowColor("DiskReadGlowEffect", TelemetryColorTokens.Disk);
        SetGlowColor("DiskWriteGlowEffect", TelemetryColorTokens.Disk);
        SetGlowColor("NetworkReceiveGlowEffect", TelemetryColorTokens.Network);
        SetGlowColor("NetworkTransmitGlowEffect", TelemetryColorTokens.Network);
    }

    private void ApplyTelemetryPalette()
    {
        SetBrushColor("CpuBrush", TelemetryColorTokens.Cpu);
        SetBrushColor("GpuBrush", TelemetryColorTokens.Gpu);
        SetBrushColor("MemoryBrush", TelemetryColorTokens.Memory);
        SetBrushColor("DiskActivityBrush", TelemetryColorTokens.Disk);
        SetBrushColor("DiskReadBrush", TelemetryColorTokens.Disk);
        SetBrushColor("DiskWriteBrush", TelemetryColorTokens.Disk);
        SetBrushColor("NetworkReceiveBrush", TelemetryColorTokens.Network);
        SetBrushColor("NetworkTransmitBrush", TelemetryColorTokens.Network);
        SetBrushColor("FanBrush", TelemetryColorTokens.Fan);
        SetBrushColor("PowerBrush", TelemetryColorTokens.Power);
        SetBrushColor("FrameBrush", TelemetryColorTokens.Frame);
        SetBrushColor("SuccessBrush", TelemetryColorTokens.Healthy);
        SetBrushColor("WarningBrush", TelemetryColorTokens.Warning);
        SetBrushColor("ErrorBrush", TelemetryColorTokens.Critical);
        SetBrushColor("NoDataBrush", TelemetryColorTokens.Unavailable);
        SetBrushColor("VioletBrush", TelemetryColorTokens.Gpu);
    }

    private void SetBrushColor(string resourceKey, string colorText)
    {
        if (Resources[resourceKey] is SolidColorBrush brush)
        {
            brush.Color = Color.Parse(colorText);
        }
    }

    private void SetGlowColor(string resourceKey, string colorText)
    {
        if (Resources[resourceKey] is DropShadowEffect effect)
        {
            effect.Color = Color.Parse(colorText);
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
