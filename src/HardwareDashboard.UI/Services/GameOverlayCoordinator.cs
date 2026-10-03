// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Avalonia.Threading;
using HardwareDashboard.Contracts;
using HardwareDashboard.UI.ViewModels;

namespace HardwareDashboard.UI.Services;

public sealed class GameOverlayCoordinator : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan LoopInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan ForegroundPollInterval = TimeSpan.FromMilliseconds(750);
    private static readonly TimeSpan GameConfirmationDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan FocusLossGrace = TimeSpan.FromSeconds(1.5);
    private readonly MainViewModel _viewModel;
    private readonly PresentMonFrameMonitor _frameMonitor = new();
    private readonly CancellationTokenSource _cancellation = new();
    private readonly string _pipeName = $"TuringInsight.Overlay.v1.{Environment.ProcessId}";
    private readonly Task _runtimeTask;
    private readonly Task _pipeTask;
    private volatile GameOverlaySnapshot? _latestSnapshot;
    private Process? _overlayProcess;
    private ForegroundApplication? _foreground;
    private ForegroundApplication? _lastConnectedApplication;
    private DateTimeOffset _lastForegroundPoll = DateTimeOffset.MinValue;
    private DateTimeOffset _lastConnectedAt = DateTimeOffset.MinValue;
    private DateTimeOffset _previewUntil = DateTimeOffset.MinValue;
    private bool _manualHidden;
    private bool _previousManualEnabled;
    private int _autoSuppressedProcessId;
    private int _lastConfirmedProcessId;
    private bool _hotkeyDown;
    private int _disposeState;

    public GameOverlayCoordinator(MainViewModel viewModel)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _previousManualEnabled = _viewModel.GameHudEnabled;
        _viewModel.GameHudPreviewRequested += OnPreviewRequested;
        _viewModel.GameHudVisibilityRequested += OnVisibilityRequested;
        _runtimeTask = Task.Run(() => RunRuntimeAsync(_cancellation.Token));
        _pipeTask = Task.Run(() => RunPipeServerAsync(_cancellation.Token));
    }

    private void OnPreviewRequested(object? sender, EventArgs args)
    {
        _previewUntil = DateTimeOffset.UtcNow.AddSeconds(8);
        _manualHidden = false;
    }

    private void OnVisibilityRequested(object? sender, GameHudVisibilityRequestEventArgs args)
    {
        if (args.Visible)
        {
            _manualHidden = false;
            _autoSuppressedProcessId = 0;
        }
        else
        {
            _manualHidden = false;
            _autoSuppressedProcessId = _lastConnectedApplication?.ProcessId ?? 0;
        }
    }

    private async Task RunRuntimeAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var now = DateTimeOffset.UtcNow;
                var preview = now < _previewUntil;
                var manualEnabled = _viewModel.GameHudEnabled;
                var autoEnabled = _viewModel.GameHudAutoStartWithGame;
                var monitoringEnabled = manualEnabled || autoEnabled;

                if (!OperatingSystem.IsWindows())
                {
                    PublishRuntime("UNSUPPORTED", string.Empty, null, visible: false, now);
                    await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
                    continue;
                }

                HandleManualModeTransition(manualEnabled);
                PollHotkey(monitoringEnabled);
                if (!monitoringEnabled && !preview)
                {
                    _frameMonitor.Stop();
                    _foreground = null;
                    _lastConnectedApplication = null;
                    _lastConnectedAt = DateTimeOffset.MinValue;
                    _autoSuppressedProcessId = 0;
                    _latestSnapshot = CreateSnapshot(
                        now,
                        "OFF",
                        string.Empty,
                        0,
                        null,
                        visible: false,
                        target: null);
                    PublishRuntime("OFF", string.Empty, null, visible: false, now);
                    await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken).ConfigureAwait(false);
                    continue;
                }

                EnsureOverlayProcess();
                if (preview)
                {
                    var previewSnapshot = CreateSnapshot(
                        now,
                        "PREVIEW",
                        "TuringInsight Preview",
                        0,
                        null,
                        visible: true,
                        target: null);
                    _latestSnapshot = previewSnapshot;
                    PublishRuntime("PREVIEW", previewSnapshot.ProcessName, null, visible: true, now);
                    await Task.Delay(LoopInterval, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if (now - _lastForegroundPoll >= ForegroundPollInterval)
                {
                    _lastForegroundPoll = now;
                    if (ForegroundWindowProbe.TryGet(out var foreground))
                    {
                        _foreground = foreground;
                        // Start() is idempotent while capture is healthy and
                        // applies a bounded retry when PresentMon exited.
                        _frameMonitor.Start(foreground.ProcessId);
                    }
                    else
                    {
                        _foreground = null;
                    }
                }

                var metrics = _frameMonitor.GetMetrics(now);
                var freshFrames = metrics.Fps is > 5 &&
                    metrics.LastFrameAt is DateTimeOffset lastFrame &&
                    now - lastFrame <= TimeSpan.FromSeconds(1);
                var confirmed = freshFrames &&
                    metrics.FirstFrameAt is DateTimeOffset firstFrame &&
                    now - firstFrame >= GameConfirmationDelay;
                if (confirmed && _foreground is not null)
                {
                    if (_lastConfirmedProcessId != _foreground.ProcessId)
                    {
                        _lastConfirmedProcessId = _foreground.ProcessId;
                        _manualHidden = false;
                        if (_autoSuppressedProcessId != _foreground.ProcessId)
                        {
                            _autoSuppressedProcessId = 0;
                        }
                    }

                    _lastConnectedAt = now;
                    _lastConnectedApplication = _foreground;
                }

                var withinFocusGrace = now - _lastConnectedAt <= FocusLossGrace;
                var target = confirmed ? _foreground : withinFocusGrace ? _lastConnectedApplication : _foreground;
                var hasConnectedGame = confirmed || withinFocusGrace;
                var autoSuppressed = target is not null && _autoSuppressedProcessId == target.ProcessId;
                var manualVisible = manualEnabled && !_manualHidden;
                var automaticVisible = autoEnabled && hasConnectedGame && !autoSuppressed && !_manualHidden;
                var visible = manualVisible || automaticVisible;
                var state = metrics.State switch
                {
                    "DEPENDENCY_MISSING" => "DEPENDENCY_MISSING",
                    "PERMISSION_REQUIRED" => "PERMISSION_REQUIRED",
                    "TRACE_SESSION_CONFLICT" => "TRACE_SESSION_CONFLICT",
                    "ERROR" when manualVisible => "MANUAL",
                    "ERROR" => "DETECTING",
                    _ when hasConnectedGame && autoSuppressed && !manualVisible => "MANUAL_HIDDEN",
                    _ when hasConnectedGame => "CONNECTED",
                    _ when manualVisible => "MANUAL",
                    _ => "DETECTING",
                };
                var processName = target?.ProcessName ?? string.Empty;
                var snapshot = CreateSnapshot(
                    now,
                    state,
                    processName,
                    target?.ProcessId ?? 0,
                    metrics,
                    visible,
                    target);
                _latestSnapshot = snapshot;
                PublishRuntime(state, processName, metrics, visible, now);
                await Task.Delay(LoopInterval, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private void HandleManualModeTransition(bool manualEnabled)
    {
        if (_previousManualEnabled == manualEnabled)
        {
            return;
        }

        if (manualEnabled)
        {
            _manualHidden = false;
            _autoSuppressedProcessId = 0;
        }
        else
        {
            // Manual close wins for the current game, but deliberately does not
            // disable the automatic policy for a later game process.
            _autoSuppressedProcessId = _lastConnectedApplication?.ProcessId ?? 0;
            _manualHidden = false;
        }

        _previousManualEnabled = manualEnabled;
    }

    private async Task RunPipeServerAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.Out,
                    1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                await using var writer = new StreamWriter(
                    pipe,
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                    bufferSize: 16 * 1024,
                    leaveOpen: true)
                {
                    AutoFlush = true,
                };
                while (!cancellationToken.IsCancellationRequested && pipe.IsConnected)
                {
                    var snapshot = _latestSnapshot;
                    if (snapshot is not null)
                    {
                        await writer.WriteLineAsync(
                            JsonSerializer.Serialize(snapshot, JsonOptions).AsMemory(),
                            cancellationToken).ConfigureAwait(false);
                    }

                    await Task.Delay(LoopInterval, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception exception) when (exception is IOException
                or OperationCanceledException
                or ObjectDisposedException)
            {
                if (!cancellationToken.IsCancellationRequested)
                {
                    await Task.Delay(500, cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }

    private GameOverlaySnapshot CreateSnapshot(
        DateTimeOffset capturedAt,
        string state,
        string processName,
        int processId,
        PresentMonMetrics? metrics,
        bool visible,
        ForegroundApplication? target)
    {
        var hardware = _viewModel.CaptureGameHudHardwareSample();
        var showPower = _viewModel.ShowGameHudPower &&
            (!_viewModel.GameHudAutoHideUnavailable ||
             hardware.CpuPowerWatts is not null || hardware.GpuPowerWatts is not null);
        var showFans = _viewModel.ShowGameHudFans &&
            (!_viewModel.GameHudAutoHideUnavailable ||
             hardware.CpuFanRpm is not null || hardware.GpuFanRpm is not null);
        return new GameOverlaySnapshot(
            GameOverlaySnapshot.CurrentProtocolVersion,
            capturedAt,
            visible,
            state,
            processName,
            processId,
            target?.Left ?? 0,
            target?.Top ?? 0,
            target?.Width ?? 0,
            target?.Height ?? 0,
            _viewModel.SelectedGameHudLayout,
            _viewModel.SelectedGameHudSize,
            _viewModel.SelectedGameHudPosition,
            _viewModel.HudOpacity,
            _viewModel.ShowGameHudFps,
            _viewModel.ShowGameHudOnePercentLow,
            _viewModel.ShowGameHudFrameTime,
            _viewModel.ShowGameHudCpu,
            _viewModel.ShowGameHudGpu,
            _viewModel.ShowGameHudMemory,
            showPower,
            showFans,
            _viewModel.ShowGameHudClock,
            _viewModel.GameHudAutoAdjust,
            _viewModel.SelectedMetricMotionProfile,
            _viewModel.ShowGameHudUtilization,
            _viewModel.ShowGameHudTemperature,
            _viewModel.ShowGameHudFrequency,
            _viewModel.ShowGameHudMemoryDetails,
            _viewModel.ShowGameHudMemoryDataRate,
            metrics?.Fps,
            metrics?.OnePercentLowFps,
            metrics?.FrameTimeMilliseconds,
            hardware.CpuUtilizationPercent,
            hardware.CpuTemperatureCelsius,
            hardware.CpuClockMegahertz,
            hardware.CpuPowerWatts,
            hardware.CpuFanRpm,
            hardware.GpuUtilizationPercent,
            hardware.GpuTemperatureCelsius,
            hardware.GpuClockMegahertz,
            hardware.GpuPowerWatts,
            hardware.GpuFanRpm,
            hardware.MemoryUtilizationPercent,
            hardware.MemoryUsedBytes,
            hardware.MemoryTotalBytes,
            hardware.MemoryConfiguredDataRateMegaTransfersPerSecond);
    }

    private void PublishRuntime(
        string state,
        string processName,
        PresentMonMetrics? metrics,
        bool visible,
        DateTimeOffset now)
    {
        var displayedState = !visible && state == "CONNECTED" ? "DETECTING" : state;
        Dispatcher.UIThread.Post(() => _viewModel.UpdateGameHudRuntime(
            displayedState,
            processName,
            metrics?.Fps,
            metrics?.OnePercentLowFps,
            metrics?.FrameTimeMilliseconds));
    }

    private void PollHotkey(bool enabled)
    {
        if (!enabled)
        {
            _hotkeyDown = false;
            _manualHidden = false;
            return;
        }

        var pressed = IsKeyDown(0x11) && IsKeyDown(0x10) && IsKeyDown(0x4F);
        if (pressed && !_hotkeyDown)
        {
            _manualHidden = !_manualHidden;
            if (_manualHidden)
            {
                _autoSuppressedProcessId = _lastConnectedApplication?.ProcessId ?? 0;
            }
            else
            {
                _autoSuppressedProcessId = 0;
            }
        }

        _hotkeyDown = pressed;
    }

    private void EnsureOverlayProcess()
    {
        if (_overlayProcess is { HasExited: false })
        {
            return;
        }

        _overlayProcess?.Dispose();
        _overlayProcess = null;
        var executable = ResolveOverlayExecutable();
        if (executable is null)
        {
            return;
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = AppContext.BaseDirectory,
        };
        startInfo.ArgumentList.Add("--pipe");
        startInfo.ArgumentList.Add(_pipeName);
        startInfo.ArgumentList.Add("--parent");
        startInfo.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        try
        {
            _overlayProcess = Process.Start(startInfo);
        }
        catch (Exception exception) when (exception is InvalidOperationException
            or System.ComponentModel.Win32Exception)
        {
            _overlayProcess = null;
        }
    }

    private static string? ResolveOverlayExecutable()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "TuringInsight.Overlay.exe"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "HardwareDashboard.Overlay", "bin", "Debug", "net10.0-windows10.0.17763.0", "TuringInsight.Overlay.exe")),
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private static bool IsKeyDown(int virtualKey) =>
        OperatingSystem.IsWindows() && (GetAsyncKeyState(virtualKey) & 0x8000) != 0;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposeState, 1) != 0)
        {
            return;
        }

        _viewModel.GameHudPreviewRequested -= OnPreviewRequested;
        _viewModel.GameHudVisibilityRequested -= OnVisibilityRequested;
        _cancellation.Cancel();
        _frameMonitor.Dispose();
        if (_overlayProcess is not null)
        {
            try
            {
                if (!_overlayProcess.HasExited)
                {
                    _overlayProcess.Kill(entireProcessTree: true);
                    _overlayProcess.WaitForExit(1500);
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException
                or System.ComponentModel.Win32Exception
                or NotSupportedException)
            {
            }
            finally
            {
                _overlayProcess.Dispose();
            }
        }

        _cancellation.Dispose();
    }
}
