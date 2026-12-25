// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Text.Json;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using HardwareDashboard.Contracts;
using HardwareDashboard.Overlay.Animation;
using HardwareDashboard.Overlay.Controls;
using HardwareDashboard.Overlay.Views;

namespace HardwareDashboard.Overlay.ViewModels;

public partial class OverlayViewModel : ObservableObject, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string _pipeName;
    private readonly int _parentProcessId;
    private readonly IClassicDesktopStyleApplicationLifetime _desktop;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly MetricReadoutController _metricReadouts = new();
    private GameOverlayWindow? _window;
    private Task? _readerTask;
    private GameOverlaySnapshot? _latestSnapshot;
    private double? _displayFps;
    private double? _displayOnePercentLowFps;
    private double? _displayFrameTimeMilliseconds;
    private double? _displayCpuUtilizationPercent;
    private double? _displayCpuTemperatureCelsius;
    private double? _displayCpuClockMegahertz;
    private double? _displayCpuPowerWatts;
    private double? _displayCpuFanRpm;
    private double? _displayGpuUtilizationPercent;
    private double? _displayGpuTemperatureCelsius;
    private double? _displayGpuClockMegahertz;
    private double? _displayGpuPowerWatts;
    private double? _displayGpuFanRpm;
    private double? _displayMemoryUtilizationPercent;
    private double? _displayMemoryUsedBytes;

    [ObservableProperty] private bool _isGameHudHorizontal = true;
    [ObservableProperty] private bool _isGameHudVertical;
    [ObservableProperty] private bool _isGameHudDiagnostic;
    [ObservableProperty] private bool _showGameHudClock = true;
    [ObservableProperty] private bool _showGameHudFps = true;
    [ObservableProperty] private bool _showGameHudOnePercentLow = true;
    [ObservableProperty] private bool _showGameHudFrameTime;
    [ObservableProperty] private bool _showGameHudCpu = true;
    [ObservableProperty] private bool _showGameHudGpu = true;
    [ObservableProperty] private bool _showGameHudMemory = true;
    [ObservableProperty] private bool _showGameHudUtilization = true;
    [ObservableProperty] private bool _showGameHudTemperature = true;
    [ObservableProperty] private bool _showGameHudFrequency = true;
    [ObservableProperty] private bool _showGameHudPower;
    [ObservableProperty] private bool _showGameHudFans;
    [ObservableProperty] private bool _showGameHudMemoryDetails = true;
    [ObservableProperty] private bool _showGameHudMemoryDataRate = true;
    [ObservableProperty] private HorizontalAlignment _hudContentHorizontalAlignment = HorizontalAlignment.Left;
    [ObservableProperty] private double _hudDesignWidth = 1320;
    [ObservableProperty] private double _hudDesignHeight = 40;
    [ObservableProperty] private double _hudOpacity = 0.78;
    [ObservableProperty] private string _hudClockText = "--:--";
    [ObservableProperty] private string _hudFpsText = "--";
    [ObservableProperty] private string _hudOnePercentLowText = "--";
    [ObservableProperty] private string _hudFrameTimeText = "-- ms";
    [ObservableProperty] private string _hudFrameSummaryText = "FPS --   1%L --   -- ms";
    [ObservableProperty] private string _hudCpuText = "--";
    [ObservableProperty] private string _hudGpuText = "--";
    [ObservableProperty] private string _hudMemoryText = "--";
    [ObservableProperty] private string _hudCpuUtilizationPartText = "--%";
    [ObservableProperty] private string _hudCpuTemperaturePartText = " / --°C";
    [ObservableProperty] private string _hudCpuFrequencyPartText = " / --GHz";
    [ObservableProperty] private string _hudCpuPowerPartText = string.Empty;
    [ObservableProperty] private string _hudCpuFanPartText = string.Empty;
    [ObservableProperty] private string _hudGpuUtilizationPartText = "--%";
    [ObservableProperty] private string _hudGpuTemperaturePartText = " / --°C";
    [ObservableProperty] private string _hudGpuFrequencyPartText = " / --GHz";
    [ObservableProperty] private string _hudGpuPowerPartText = string.Empty;
    [ObservableProperty] private string _hudGpuFanPartText = string.Empty;
    [ObservableProperty] private string _hudGpuVramPartText = string.Empty;
    [ObservableProperty] private string _hudDiagnosticExtraText = "VRAM --GB/--GB   0.1%L --   P99 --ms";
    [ObservableProperty] private string _hudMemoryUtilizationPartText = "--%";
    [ObservableProperty] private string _hudMemoryDetailsPartText = " / --GB/--GB";
    [ObservableProperty] private string _hudMemoryDataRatePartText = " / --GT/s";
    [ObservableProperty] private IBrush _hudCpuTemperatureBrush = GameHudSemanticPalette.Muted;
    [ObservableProperty] private IBrush _hudGpuTemperatureBrush = GameHudSemanticPalette.Muted;
    [ObservableProperty] private IBrush _hudMemoryUtilizationBrush = GameHudSemanticPalette.Muted;
    [ObservableProperty] private IBrush _hudMemoryDetailsBrush = GameHudSemanticPalette.Muted;
    [ObservableProperty] private IBrush _hudMemoryDataRateBrush = GameHudSemanticPalette.Muted;
    [ObservableProperty] private string _hudCpuDiagnosticText = "CPU --";
    [ObservableProperty] private string _hudGpuDiagnosticText = "GPU --";
    [ObservableProperty] private string _hudMemoryDiagnosticText = "RAM --";
    [ObservableProperty] private string _hudProcessText = "WAITING FOR GAME";
    [ObservableProperty] private string _hudRuntimeStateText = "WAITING";

    public double HudBackdropOpacity => HudOpacity * 0.35d;

    public OverlayViewModel(
        string pipeName,
        int parentProcessId,
        IClassicDesktopStyleApplicationLifetime desktop)
    {
        _pipeName = pipeName;
        _parentProcessId = parentProcessId;
        _desktop = desktop;
        _metricReadouts.ReadoutsAdvanced += OnMetricReadoutsAdvanced;
    }

    public void Attach(GameOverlayWindow window) => _window = window;

    public void Start()
    {
        _readerTask ??= Task.Run(() => ReadSnapshotsAsync(_cancellation.Token));
    }

    partial void OnHudOpacityChanged(double value) => OnPropertyChanged(nameof(HudBackdropOpacity));

    private async Task ReadSnapshotsAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested && IsParentAlive())
        {
            try
            {
                await using var pipe = new NamedPipeClientStream(
                    ".",
                    _pipeName,
                    PipeDirection.In,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.ConnectAsync(2000, cancellationToken).ConfigureAwait(false);
                using var reader = new StreamReader(pipe);
                while (!cancellationToken.IsCancellationRequested && pipe.IsConnected)
                {
                    var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                    if (line is null)
                    {
                        break;
                    }

                    if (line.Length > 64 * 1024)
                    {
                        continue;
                    }

                    var snapshot = JsonSerializer.Deserialize<GameOverlaySnapshot>(line, JsonOptions);
                    if (snapshot is null ||
                        snapshot.ProtocolVersion != GameOverlaySnapshot.CurrentProtocolVersion)
                    {
                        continue;
                    }

                    Dispatcher.UIThread.Post(() => Apply(snapshot));
                }
            }
            catch (Exception exception) when (exception is IOException
                or TimeoutException
                or OperationCanceledException
                or JsonException)
            {
                if (!cancellationToken.IsCancellationRequested)
                {
                    Dispatcher.UIThread.Post(() => _window?.Hide());
                    await Task.Delay(250, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        Dispatcher.UIThread.Post(() => _desktop.Shutdown());
    }

    private void Apply(GameOverlaySnapshot snapshot)
    {
        _latestSnapshot = snapshot;
        IsGameHudHorizontal = snapshot.Layout == "Horizontal";
        IsGameHudVertical = snapshot.Layout == "Vertical";
        IsGameHudDiagnostic = snapshot.Layout == "Diagnostic";
        HudContentHorizontalAlignment = GameHudLayoutSizing.ResolveContentAlignment(snapshot.Position);
        var designSize = GameHudLayoutSizing.ResolveDesignSize(snapshot);
        HudDesignWidth = designSize.Width;
        HudDesignHeight = designSize.Height;
        ShowGameHudClock = snapshot.ShowClock;
        ShowGameHudFps = snapshot.ShowFps;
        ShowGameHudOnePercentLow = snapshot.ShowOnePercentLow;
        ShowGameHudFrameTime = snapshot.ShowFrameTime;
        ShowGameHudCpu = snapshot.ShowCpu;
        ShowGameHudGpu = snapshot.ShowGpu;
        ShowGameHudMemory = snapshot.ShowMemory;
        ShowGameHudUtilization = snapshot.ShowUtilization;
        ShowGameHudTemperature = snapshot.ShowTemperature;
        ShowGameHudFrequency = snapshot.ShowFrequency;
        ShowGameHudPower = snapshot.ShowPower;
        ShowGameHudFans = snapshot.ShowFans;
        ShowGameHudMemoryDetails = snapshot.ShowMemoryDetails;
        ShowGameHudMemoryDataRate = snapshot.ShowMemoryDataRate;
        HudOpacity = Math.Clamp(snapshot.Opacity, 0.45, 0.95);
        ApplyMetricReadoutProfile(snapshot.MotionProfile);
        RetargetMetricReadouts(snapshot);
        UpdateHudText(snapshot);
        HudProcessText = string.IsNullOrWhiteSpace(snapshot.ProcessName)
            ? "WAITING FOR GAME"
            : snapshot.ProcessName.ToUpperInvariant();
        HudRuntimeStateText = snapshot.RuntimeState;
        _window?.ApplySnapshot(snapshot);
    }

    private void RetargetMetricReadouts(GameOverlaySnapshot snapshot)
    {
        RetargetNullable(nameof(_displayFps), snapshot.Fps, value => _displayFps = value, MetricReadoutCadence.Fast);
        RetargetNullable(
            nameof(_displayOnePercentLowFps),
            snapshot.OnePercentLowFps,
            value => _displayOnePercentLowFps = value,
            MetricReadoutCadence.Slow);
        RetargetNullable(nameof(_displayFrameTimeMilliseconds), snapshot.FrameTimeMilliseconds, value => _displayFrameTimeMilliseconds = value, MetricReadoutCadence.Fast);
        RetargetNullable(nameof(_displayCpuUtilizationPercent), snapshot.CpuUtilizationPercent, value => _displayCpuUtilizationPercent = value, MetricReadoutCadence.Fast);
        RetargetNullable(nameof(_displayCpuTemperatureCelsius), snapshot.CpuTemperatureCelsius, value => _displayCpuTemperatureCelsius = value, MetricReadoutCadence.Fast, TemperatureRequiresImmediatePresentation);
        RetargetNullable(nameof(_displayCpuClockMegahertz), snapshot.CpuClockMegahertz, value => _displayCpuClockMegahertz = value, MetricReadoutCadence.Fast);
        RetargetNullable(nameof(_displayCpuPowerWatts), snapshot.CpuPowerWatts, value => _displayCpuPowerWatts = value, MetricReadoutCadence.Fast);
        RetargetNullable(nameof(_displayCpuFanRpm), snapshot.CpuFanRpm, value => _displayCpuFanRpm = value, MetricReadoutCadence.Fast, FanStopRequiresImmediatePresentation);
        RetargetNullable(nameof(_displayGpuUtilizationPercent), snapshot.GpuUtilizationPercent, value => _displayGpuUtilizationPercent = value, MetricReadoutCadence.Fast);
        RetargetNullable(nameof(_displayGpuTemperatureCelsius), snapshot.GpuTemperatureCelsius, value => _displayGpuTemperatureCelsius = value, MetricReadoutCadence.Fast, TemperatureRequiresImmediatePresentation);
        RetargetNullable(nameof(_displayGpuClockMegahertz), snapshot.GpuClockMegahertz, value => _displayGpuClockMegahertz = value, MetricReadoutCadence.Fast);
        RetargetNullable(nameof(_displayGpuPowerWatts), snapshot.GpuPowerWatts, value => _displayGpuPowerWatts = value, MetricReadoutCadence.Fast);
        RetargetNullable(nameof(_displayGpuFanRpm), snapshot.GpuFanRpm, value => _displayGpuFanRpm = value, MetricReadoutCadence.Fast, FanStopRequiresImmediatePresentation);
        RetargetNullable(nameof(_displayMemoryUtilizationPercent), snapshot.MemoryUtilizationPercent, value => _displayMemoryUtilizationPercent = value, MetricReadoutCadence.Fast);
        RetargetNullable(nameof(_displayMemoryUsedBytes), snapshot.MemoryUsedBytes, value => _displayMemoryUsedBytes = value, MetricReadoutCadence.Fast);
    }

    private void ApplyMetricReadoutProfile(string profile) => _metricReadouts.Configure(profile);

    private void RetargetNullable(
        string id,
        double? target,
        Action<double?> apply,
        MetricReadoutCadence cadence,
        Func<double, double, bool>? shouldPresentImmediately = null)
    {
        if (target is double value && double.IsFinite(value))
        {
            _metricReadouts.Retarget(id, value, current => apply(current), cadence, shouldPresentImmediately);
            return;
        }

        _metricReadouts.Forget(id);
        apply(null);
    }

    private void OnMetricReadoutsAdvanced(object? sender, EventArgs args)
    {
        if (_latestSnapshot is not null)
        {
            UpdateHudText(_latestSnapshot);
        }
    }

    private static bool TemperatureRequiresImmediatePresentation(double current, double target) =>
        (current < 85d && target >= 85d) || (current < 95d && target >= 95d);

    private static bool FanStopRequiresImmediatePresentation(double current, double target) =>
        current > 0d && target <= 0d;

    private void UpdateHudText(GameOverlaySnapshot snapshot)
    {
        HudClockText = snapshot.CapturedAt.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);
        HudFpsText = FormatNumber(_displayFps, "0");
        HudOnePercentLowText = FormatNumber(_displayOnePercentLowFps, "0");
        HudFrameTimeText = FormatUnit(_displayFrameTimeMilliseconds, "0.0", "ms");
        HudFrameSummaryText = $"FPS {HudFpsText}   1%L {HudOnePercentLowText}   {HudFrameTimeText}";
        HudCpuText = JoinAvailable(
            snapshot.ShowUtilization ? FormatUnit(_displayCpuUtilizationPercent, "0", "%") : null,
            snapshot.ShowTemperature ? FormatUnit(_displayCpuTemperatureCelsius, "0", "°C") : null,
            snapshot.ShowFrequency ? FormatClock(_displayCpuClockMegahertz) : null,
            snapshot.ShowPower ? FormatPowerUnit(_displayCpuPowerWatts) : null,
            snapshot.ShowFans ? FormatUnit(_displayCpuFanRpm, "0", "RPM") : null);
        HudGpuText = JoinAvailable(
            snapshot.ShowUtilization ? FormatUnit(_displayGpuUtilizationPercent, "0", "%") : null,
            snapshot.ShowTemperature ? FormatUnit(_displayGpuTemperatureCelsius, "0", "°C") : null,
            snapshot.ShowFrequency ? FormatClock(_displayGpuClockMegahertz) : null,
            snapshot.ShowPower ? FormatPowerUnit(_displayGpuPowerWatts) : null,
            snapshot.ShowFans ? FormatUnit(_displayGpuFanRpm, "0", "RPM") : null);
        HudMemoryText = JoinAvailable(
            snapshot.ShowUtilization ? FormatUnit(_displayMemoryUtilizationPercent, "0", "%") : null,
            snapshot.ShowMemoryDetails
                ? $"{FormatBytes(_displayMemoryUsedBytes)}/{FormatBytes(snapshot.MemoryTotalBytes)}"
                : null,
            snapshot.ShowMemoryDataRate
                ? FormatDataRate(snapshot.MemoryConfiguredDataRateMegaTransfersPerSecond)
                : null);
        HudCpuUtilizationPartText = HudPart(
            snapshot.ShowUtilization,
            FormatUnit(_displayCpuUtilizationPercent, "0", "%"),
            hasPrevious: false);
        HudCpuTemperaturePartText = HudPart(
            snapshot.ShowTemperature,
            FormatUnit(_displayCpuTemperatureCelsius, "0", "°C"),
            snapshot.ShowUtilization);
        HudCpuFrequencyPartText = HudPart(
            snapshot.ShowFrequency,
            FormatClock(_displayCpuClockMegahertz),
            snapshot.ShowUtilization || snapshot.ShowTemperature);
        HudCpuPowerPartText = HudPart(
            snapshot.ShowPower,
            FormatPowerUnit(_displayCpuPowerWatts),
            snapshot.ShowUtilization || snapshot.ShowTemperature || snapshot.ShowFrequency);
        HudCpuFanPartText = HudPart(
            snapshot.ShowFans,
            FormatUnit(_displayCpuFanRpm, "0", "RPM"),
            snapshot.ShowUtilization || snapshot.ShowTemperature || snapshot.ShowFrequency || snapshot.ShowPower);
        HudGpuUtilizationPartText = HudPart(
            snapshot.ShowUtilization,
            FormatUnit(_displayGpuUtilizationPercent, "0", "%"),
            hasPrevious: false);
        HudGpuTemperaturePartText = HudPart(
            snapshot.ShowTemperature,
            FormatUnit(_displayGpuTemperatureCelsius, "0", "°C"),
            snapshot.ShowUtilization);
        HudGpuFrequencyPartText = HudPart(
            snapshot.ShowFrequency,
            FormatClock(_displayGpuClockMegahertz),
            snapshot.ShowUtilization || snapshot.ShowTemperature);
        HudGpuPowerPartText = HudPart(
            snapshot.ShowPower,
            FormatPowerUnit(_displayGpuPowerWatts),
            snapshot.ShowUtilization || snapshot.ShowTemperature || snapshot.ShowFrequency);
        HudGpuFanPartText = HudPart(
            snapshot.ShowFans,
            FormatUnit(_displayGpuFanRpm, "0", "RPM"),
            snapshot.ShowUtilization || snapshot.ShowTemperature || snapshot.ShowFrequency || snapshot.ShowPower);
        HudGpuVramPartText = HudPart(
            snapshot.ShowVram,
            $"{FormatBytes(snapshot.GpuMemoryUsedBytes)}/{FormatBytes(snapshot.GpuMemoryCapacityBytes)}",
            snapshot.ShowUtilization || snapshot.ShowTemperature || snapshot.ShowFrequency || snapshot.ShowPower || snapshot.ShowFans);
        HudDiagnosticExtraText =
            $"VRAM {FormatBytes(snapshot.GpuMemoryUsedBytes)}/{FormatBytes(snapshot.GpuMemoryCapacityBytes)}   " +
            $"0.1%L {FormatNumber(snapshot.PointOnePercentLowFps, "0")}   " +
            $"P99 {FormatUnit(snapshot.P99FrameTimeMilliseconds, "0.0", "ms")}";
        HudMemoryUtilizationPartText = HudPart(
            snapshot.ShowUtilization,
            FormatUnit(_displayMemoryUtilizationPercent, "0", "%"),
            hasPrevious: false);
        HudMemoryDetailsPartText = HudPart(
            snapshot.ShowMemoryDetails,
            $"{FormatBytes(_displayMemoryUsedBytes)}/{FormatBytes(snapshot.MemoryTotalBytes)}",
            snapshot.ShowUtilization);
        HudMemoryDataRatePartText = HudPart(
            snapshot.ShowMemoryDataRate,
            FormatDataRate(snapshot.MemoryConfiguredDataRateMegaTransfersPerSecond),
            snapshot.ShowUtilization || snapshot.ShowMemoryDetails);
        HudCpuTemperatureBrush = GameHudSemanticPalette.ForTemperature(_displayCpuTemperatureCelsius);
        HudGpuTemperatureBrush = GameHudSemanticPalette.ForTemperature(_displayGpuTemperatureCelsius);
        HudMemoryUtilizationBrush = GameHudSemanticPalette.ForMemoryUtilization(_displayMemoryUtilizationPercent);
        HudMemoryDetailsBrush = GameHudSemanticPalette.ForMemoryDetails(
            _displayMemoryUsedBytes,
            snapshot.MemoryTotalBytes);
        HudMemoryDataRateBrush = GameHudSemanticPalette.ForMemoryDataRate(
            snapshot.MemoryConfiguredDataRateMegaTransfersPerSecond);
        HudCpuDiagnosticText = $"CPU {HudCpuText}";
        HudGpuDiagnosticText = $"GPU {HudGpuText}";
        HudMemoryDiagnosticText = $"RAM {HudMemoryText}   {FormatBytes(_displayMemoryUsedBytes)} / {FormatBytes(snapshot.MemoryTotalBytes)}";
    }

    private bool IsParentAlive()
    {
        if (_parentProcessId <= 0)
        {
            return true;
        }

        try
        {
            using var parent = Process.GetProcessById(_parentProcessId);
            return !parent.HasExited;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private static string FormatNumber(double? value, string format) =>
        value is double number && double.IsFinite(number)
            ? number.ToString(format, CultureInfo.InvariantCulture)
            : "--";

    private static string FormatUnit(double? value, string format, string unit) =>
        value is double number && double.IsFinite(number)
            ? $"{number.ToString(format, CultureInfo.InvariantCulture)}{unit}"
            : $"--{unit}";

    internal static string FormatPowerUnit(double? watts) =>
        watts is double value && double.IsFinite(value)
            ? value > 0 && value < 0.01d
                ? "<0.01W"
                : $"{value.ToString(value > 0 && value < 0.5d ? "0.##" : "0", CultureInfo.InvariantCulture)}W"
            : "--W";

    private static string FormatClock(double? megahertz) =>
        megahertz is double value && double.IsFinite(value)
            ? value >= 1000
                ? $"{value / 1000:0.00}GHz"
                : $"{value:0}MHz"
            : "--GHz";

    private static string FormatBytes(double? bytes) =>
        bytes is double value && double.IsFinite(value)
            ? $"{value / 1024d / 1024d / 1024d:0.0}GB"
            : "--GB";

    private static string FormatDataRate(double? megaTransfersPerSecond) =>
        megaTransfersPerSecond is double value && double.IsFinite(value)
            ? value >= 1000
                ? $"{value / 1000d:0.0}GT/s"
                : $"{value:0}MT/s"
            : "--GT/s";

    private static string JoinAvailable(params string?[] values)
    {
        var available = values.Where(static value => !string.IsNullOrWhiteSpace(value)).ToArray();
        return available.Length == 0 ? "--" : string.Join(" / ", available);
    }

    private static string HudPart(bool enabled, string value, bool hasPrevious) =>
        enabled ? $"{(hasPrevious ? "/" : string.Empty)}{value}" : string.Empty;

    public void Dispose()
    {
        _metricReadouts.ReadoutsAdvanced -= OnMetricReadoutsAdvanced;
        _metricReadouts.Dispose();
        _cancellation.Cancel();
        _cancellation.Dispose();
    }
}
