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
    private static readonly TimeSpan SameProcessFrameGrace = TimeSpan.FromSeconds(2.5);
    private static readonly TimeSpan OffProcessStopGrace = TimeSpan.FromMilliseconds(750);
    private static readonly TimeSpan IdleHiddenStopGrace = TimeSpan.FromSeconds(10);
    private readonly MainViewModel _viewModel;
    private readonly PresentMonFrameMonitor _frameMonitor = new();
    private readonly RtssSharedMemoryBridge _rtssBridge = new();
    private readonly GameSessionTracker _gameSessions = new();
    private readonly CancellationTokenSource _cancellation = new();
    private readonly string _pipeName = $"TuringInsight.Overlay.v1.{Environment.ProcessId}";
    private readonly object _stateLock = new();
    private readonly object _processSync = new();
    private bool _disposed;
    private readonly Task _runtimeTask;
    private readonly Task _pipeTask;
    private volatile GameOverlaySnapshot? _latestSnapshot;
    private Process? _overlayProcess;
    private DateTimeOffset _nextOverlayLaunchAt = DateTimeOffset.MinValue;
    private int _overlayBackoffSeconds;
    private string _lastPublishedKey = string.Empty;
    private ForegroundApplication? _foreground;
    private ForegroundApplication? _lastConnectedApplication;
    private DateTimeOffset _lastForegroundPoll = DateTimeOffset.MinValue;
    private DateTimeOffset _lastConnectedAt = DateTimeOffset.MinValue;
    private DateTimeOffset _hiddenSince = DateTimeOffset.MinValue;
    private long _snapshotVersion;
    private long _previewUntilTicks;
    private bool _manualHidden;
    private bool _previousManualEnabled;
    private int _autoSuppressedProcessId;
    private int _lastConfirmedProcessId;
    private bool _hotkeyDown;
    private bool _posHotkeyDown;
    private int _layoutHotkeyDown;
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
        lock (_stateLock)
        {
            _previewUntilTicks = DateTimeOffset.UtcNow.AddSeconds(8).UtcTicks;
            _manualHidden = false;
        }
    }

    private void OnVisibilityRequested(object? sender, GameHudVisibilityRequestEventArgs args)
    {
        lock (_stateLock)
        {
            if (args.Visible)
            {
                _manualHidden = false;
                _autoSuppressedProcessId = 0;
            }
            else
            {
                _previewUntilTicks = 0;
                _manualHidden = false;
                _autoSuppressedProcessId = _lastConnectedApplication?.ProcessId ?? _foreground?.ProcessId ?? 0;
            }
        }
    }

    private async Task RunRuntimeAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var now = DateTimeOffset.UtcNow;
                bool preview;
                lock (_stateLock)
                {
                    preview = now.UtcTicks < _previewUntilTicks;
                }
                var manualEnabled = _viewModel.GameHudEnabled;
                var autoEnabled = _viewModel.GameHudAutoStartWithGame;
                var monitoringEnabled = manualEnabled || autoEnabled;

                if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
                {
                    PublishRuntime("UNSUPPORTED", string.Empty, null, visible: false, now);
                    await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
                    continue;
                }

                HandleManualModeTransition(manualEnabled);
                var hotkeyContextActive = preview || manualEnabled || _lastConnectedApplication is not null;
                PollHotkey(monitoringEnabled, hotkeyContextActive);
                if (!monitoringEnabled && !preview)
                {
                    PublishCompletedSession(_gameSessions.Finish());
                    _frameMonitor.Stop();
                    _rtssBridge.ClearSlot();
                    _foreground = null;
                    _lastConnectedApplication = null;
                    _lastConnectedAt = DateTimeOffset.MinValue;
                    _lastConfirmedProcessId = 0;
                    _autoSuppressedProcessId = 0;
                    _manualHidden = false;
                    var offSnapshot = CreateSnapshot(
                        now,
                        "OFF",
                        string.Empty,
                        0,
                        null,
                        visible: false,
                        target: null);
                    SetLatestSnapshot(offSnapshot);
                    PublishToNativeSharedMemory(offSnapshot, visible: false);
                    PublishRuntime("OFF", string.Empty, null, visible: false, now);
                    if (_hiddenSince == DateTimeOffset.MinValue)
                    {
                        _hiddenSince = now;
                    }
                    else if (now - _hiddenSince >= OffProcessStopGrace)
                    {
                        StopOverlayProcess();
                    }
                    await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if (preview)
                {
                    _hiddenSince = DateTimeOffset.MinValue;
                    var previewSnapshot = CreateSnapshot(
                        now,
                        "PREVIEW",
                        "TuringInsight Preview",
                        0,
                        null,
                        visible: true,
                        target: null);
                    SetLatestSnapshot(previewSnapshot);
                    PublishToNativeSharedMemory(previewSnapshot, visible: true);
                    _ = _rtssBridge.TryPublish(previewSnapshot, _viewModel.GameHudEnableRtssBridge);
                    EnsureOverlayProcess();
                    PublishRuntime("PREVIEW", previewSnapshot.ProcessName, null, visible: true, now);
                    await Task.Delay(LoopInterval, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if (now - _lastForegroundPoll >= ForegroundPollInterval)
                {
                    _lastForegroundPoll = now;
                    if (ForegroundWindowProbe.TryGet(out var foreground) &&
                        _viewModel.IsGameHudProcessEligible(foreground.ProcessName))
                    {
                        _foreground = foreground;
                        // Start() is idempotent while capture is healthy and
                        // applies a bounded retry when PresentMon exited.
                        _frameMonitor.Start(foreground.ProcessId);
                    }
                    else
                    {
                        _foreground = null;
                        if (!KeepCaptureDuringForegroundLoss(
                            _frameMonitor.TargetProcessId, _lastConnectedApplication?.ProcessId, now - _lastConnectedAt))
                        {
                            _frameMonitor.Stop();
                        }
                    }
                }

                PresentMonMetrics metrics;
                if (OperatingSystem.IsLinux())
                {
                    var mango = LinuxMangoHudReader.TryReadLatest();
                    metrics = mango is not null
                        ? new PresentMonMetrics(
                            mango.Fps,
                            null,
                            mango.FrameTimeMilliseconds,
                            now,
                            now,
                            1,
                            "CONNECTED",
                            "MangoHud CSV read-only bridge")
                        : new PresentMonMetrics(
                            null,
                            null,
                            null,
                            null,
                            null,
                            0,
                            "WAITING_FOR_FRAMES",
                            "Hardware HUD active (start a game with MangoHud logging for FPS).");
                }
                else
                {
                    metrics = _frameMonitor.GetMetrics(now);
                }
                var freshFrames = metrics.Fps is > 5 &&
                    metrics.LastFrameAt is DateTimeOffset lastFrame &&
                    now - lastFrame <= TimeSpan.FromSeconds(1);
                var confirmed = _foreground is not null && freshFrames &&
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

                var sameForegroundGame = _foreground is not null &&
                    _lastConnectedApplication is not null &&
                    _foreground.ProcessId == _lastConnectedApplication.ProcessId;
                var graceWindow = sameForegroundGame ? SameProcessFrameGrace : FocusLossGrace;
                var withinFocusGrace = now - _lastConnectedAt <= graceWindow;
                var target = confirmed ? _foreground : withinFocusGrace ? _lastConnectedApplication : _foreground;
                var profile = target is null ? null : _viewModel.GetGameHudProfile(target.ProcessName);
                var hasConnectedGame = confirmed || withinFocusGrace;
                var autoSuppressed = target is not null && _autoSuppressedProcessId == target.ProcessId;
                var visible = ShouldShowOverlay(
                    manualEnabled,
                    autoEnabled,
                    _manualHidden,
                    hasConnectedGame,
                    autoSuppressed,
                    profile is not { DisplayEnabled: false });
                var targetMetrics = target?.ProcessId == _frameMonitor.TargetProcessId ? metrics : null;
                var state = metrics.State switch
                {
                    "DEPENDENCY_MISSING" => "DEPENDENCY_MISSING",
                    "PERMISSION_REQUIRED" => "PERMISSION_REQUIRED",
                    "TRACE_SESSION_CONFLICT" => "TRACE_SESSION_CONFLICT",
                    "CAPTURE_STOPPED" => "CAPTURE_STOPPED",
                    _ when profile is { DisplayEnabled: false } => "MANUAL_HIDDEN",
                    _ when hasConnectedGame && autoSuppressed && !(manualEnabled && !_manualHidden) => "MANUAL_HIDDEN",
                    _ when hasConnectedGame && targetMetrics?.Fps is > 0 => "CONNECTED",
                    "FRAME_STREAM_STALE" => "FRAME_STREAM_STALE",
                    "WAITING_FOR_FRAMES" => "WAITING_FOR_FRAMES",
                    _ when manualEnabled && !_manualHidden => "MANUAL",
                    _ => "DETECTING",
                };
                var processName = target?.ProcessName ?? string.Empty;
                var snapshot = CreateSnapshot(
                    now,
                    state,
                    processName,
                    target?.ProcessId ?? 0,
                    targetMetrics,
                    visible,
                    target,
                    profile?.Appearance);
                SetLatestSnapshot(snapshot);
                PublishToNativeSharedMemory(snapshot, visible);
                _ = _rtssBridge.TryPublish(snapshot, visible && _viewModel.GameHudEnableRtssBridge);
                if (visible)
                {
                    _hiddenSince = DateTimeOffset.MinValue;
                    EnsureOverlayProcess();
                }
                else
                {
                    if (_hiddenSince == DateTimeOffset.MinValue)
                    {
                        _hiddenSince = now;
                    }
                    else if (now - _hiddenSince >= IdleHiddenStopGrace)
                    {
                        StopOverlayProcess();
                    }
                }
                PublishCompletedSession(_gameSessions.Observe(snapshot, confirmed, _foreground?.ProcessId ?? 0));
                PublishRuntime(state, processName, targetMetrics, visible, now);
                await Task.Delay(LoopInterval, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                ApplicationRuntimeLog.Write("GameOverlayCoordinator", exception);
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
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
            _autoSuppressedProcessId = _lastConnectedApplication?.ProcessId ?? _foreground?.ProcessId ?? 0;
            _manualHidden = false;
        }

        _previousManualEnabled = manualEnabled;
    }

    internal static bool ShouldShowOverlay(
        bool manualEnabled,
        bool autoEnabled,
        bool manualHidden,
        bool hasConnectedGame,
        bool autoSuppressed,
        bool profileAllows)
    {
        var manualVisible = manualEnabled && !manualHidden;
        var automaticVisible = autoEnabled && hasConnectedGame && !autoSuppressed && !manualHidden;
        return (manualVisible || automaticVisible) && profileAllows;
    }

    private void SetLatestSnapshot(GameOverlaySnapshot snapshot)
    {
        _latestSnapshot = snapshot;
        Interlocked.Increment(ref _snapshotVersion);
    }

    private void StopOverlayProcess()
    {
        Process? process;
        lock (_processSync)
        {
            process = _overlayProcess;
            _overlayProcess = null;
            _overlayBackoffSeconds = 0;
            _nextOverlayLaunchAt = DateTimeOffset.MinValue;
        }
        if (process is null)
        {
            return;
        }

        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(1500);
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException
            or System.ComponentModel.Win32Exception
            or NotSupportedException)
        {
        }
        finally
        {
            process.Dispose();
        }
    }

    internal static bool KeepCaptureDuringForegroundLoss(int captureProcessId, int? confirmedProcessId, TimeSpan elapsed) =>
        captureProcessId > 0 && captureProcessId == confirmedProcessId && elapsed >= TimeSpan.Zero && elapsed <= FocusLossGrace;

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
                long lastSentVersion = -1;
                var lastSentAt = DateTimeOffset.MinValue;
                while (!cancellationToken.IsCancellationRequested && pipe.IsConnected)
                {
                    var snapshot = _latestSnapshot;
                    var version = Volatile.Read(ref _snapshotVersion);
                    var now = DateTimeOffset.UtcNow;
                    if (snapshot is not null &&
                        (version != lastSentVersion || now - lastSentAt >= LoopInterval))
                    {
                        await writer.WriteLineAsync(
                            JsonSerializer.Serialize(snapshot, JsonOptions).AsMemory(),
                            cancellationToken).ConfigureAwait(false);
                        lastSentVersion = version;
                        lastSentAt = now;
                    }

                    await Task.Delay(50, cancellationToken).ConfigureAwait(false);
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
        ForegroundApplication? target,
        GameOverlayPreferences? appearance = null)
    {
        var options = appearance ?? _viewModel.CaptureGameHudPreferences();
        var hardware = _viewModel.CaptureGameHudHardwareSample();
        var showPower = options.ShowPower &&
            (!options.AutoHideUnavailable ||
             hardware.CpuPowerWatts is not null || hardware.GpuPowerWatts is not null);
        var showFans = options.ShowFans &&
            (!options.AutoHideUnavailable ||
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
            options.Layout,
            options.Size,
            options.Position,
            options.OpacityPercent / 100d,
            options.ShowFps,
            options.ShowOnePercentLow,
            options.ShowFrameTime,
            options.ShowCpu,
            options.ShowGpu,
            options.ShowMemory,
            showPower,
            showFans,
            options.ShowClock,
            options.AutoAdjust,
            _viewModel.SelectedMetricMotionProfile,
            options.ShowUtilization,
            options.ShowTemperature,
            options.ShowFrequency,
            options.ShowMemoryDetails,
            options.ShowMemoryDataRate,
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
            hardware.MemoryConfiguredDataRateMegaTransfersPerSecond,
            options.ShowVram,
            hardware.GpuMemoryUsedBytes,
            hardware.GpuMemoryCapacityBytes,
            metrics?.P99FrameTimeMilliseconds,
            metrics?.PointOnePercentLowFps,
            SessionDurationSeconds: null,
            options.ShowFrameTimeGraph,
            options.ExcludeFromCapture,
            options.ShowPresentMode,
            options.ModuleOrder,
            metrics?.RecentFrameTimesMilliseconds,
            metrics?.PresentMode,
            metrics?.GpuBusyMilliseconds);
    }

    private void PublishRuntime(
        string state,
        string processName,
        PresentMonMetrics? metrics,
        bool visible,
        DateTimeOffset now)
    {
        var displayedState = !visible && state == "CONNECTED" ? "DETECTING" : state;
        var key = $"{displayedState}|{visible}|{processName}|{(metrics?.Fps is double f ? Math.Round(f, 0) : -1)}|{(metrics?.OnePercentLowFps is double l ? Math.Round(l, 0) : -1)}|{(metrics?.FrameTimeMilliseconds is double ft ? Math.Round(ft, 1) : -1)}|{metrics?.PresentMode}";
        if (string.Equals(key, _lastPublishedKey, StringComparison.Ordinal))
        {
            return;
        }
        _lastPublishedKey = key;
        var recentRing = metrics?.RecentFrameTimesMilliseconds;
        var presentMode = metrics?.PresentMode;
        var gpuBusy = metrics?.GpuBusyMilliseconds;
        Dispatcher.UIThread.Post(() => _viewModel.UpdateGameHudRuntime(
            displayedState,
            processName,
            metrics?.Fps,
            metrics?.OnePercentLowFps,
            metrics?.FrameTimeMilliseconds,
            metrics?.P99FrameTimeMilliseconds,
            metrics?.PointOnePercentLowFps,
            recentRing,
            presentMode,
            gpuBusy));
    }

    private void PublishCompletedSession(GameSessionSummary? report)
    {
        if (report is not null)
        {
            Dispatcher.UIThread.Post(() => _viewModel.LastGameSession = report);
        }
    }

    private void PollHotkey(bool enabled, bool gameOrPreviewActive)
    {
        if (!enabled)
        {
            _hotkeyDown = false;
            _posHotkeyDown = false;
            _layoutHotkeyDown = 0;
            _manualHidden = false;
            return;
        }

        var ctrlShift = IsKeyDown(0x11) && IsKeyDown(0x10);
        var togglePressed = ctrlShift && IsKeyDown(0x4F); // Ctrl+Shift+O
        if (togglePressed && !_hotkeyDown)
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
        _hotkeyDown = togglePressed;

        if (!gameOrPreviewActive || _manualHidden)
        {
            _posHotkeyDown = false;
            _layoutHotkeyDown = 0;
            return;
        }

        var posPressed = ctrlShift && IsKeyDown(0x50); // Ctrl+Shift+P (only while HUD active/in-game)
        if (posPressed && !_posHotkeyDown)
        {
            Dispatcher.UIThread.Post(() => _viewModel.CycleGameHudPosition());
        }
        _posHotkeyDown = posPressed;

        var layoutKey = ctrlShift
            ? (IsKeyDown(0x31) ? 1 : IsKeyDown(0x32) ? 2 : IsKeyDown(0x33) ? 3 : 0)
            : 0;
        if (layoutKey != 0 && _layoutHotkeyDown == 0)
        {
            var nextLayout = layoutKey switch
            {
                2 => "Vertical",
                3 => "Diagnostic",
                _ => "Horizontal",
            };
            Dispatcher.UIThread.Post(() => _viewModel.SelectGameHudLayoutCommand.Execute(nextLayout));
        }
        _layoutHotkeyDown = layoutKey;
    }

    private static ulong _shmSequence;
    private static readonly object GpuIdCacheLock = new();
    private static (string Name, string Backend)? _cachedNativeGpuId;

    private static (string Name, string Backend) ResolveNativeGpuIdentity()
    {
        lock (GpuIdCacheLock)
        {
            if (_cachedNativeGpuId is { } cached && !string.IsNullOrEmpty(cached.Name))
            {
                return cached;
            }
        }
        var gpus = HardwareDashboard.Application.Native.TuringNativeInterop.TryReadGpus(1);
        if (gpus is { Length: > 0 })
        {
            var resolved = (gpus[0].GetName(), gpus[0].GetBackend());
            if (!string.IsNullOrEmpty(resolved.Item1))
            {
                lock (GpuIdCacheLock)
                {
                    _cachedNativeGpuId = resolved;
                }
            }
            return resolved;
        }
        return (string.Empty, string.Empty);
    }

    private void PublishToNativeSharedMemory(GameOverlaySnapshot snapshot, bool visible)
    {
        if (!HardwareDashboard.Application.Native.TuringNativeInterop.IsAvailable)
        {
            return;
        }

        uint flags = 0;
        if (snapshot.ShowFps) flags |= HardwareDashboard.Application.Native.TiNativeConstants.HudFlagFps;
        if (snapshot.ShowOnePercentLow) flags |= HardwareDashboard.Application.Native.TiNativeConstants.HudFlagOnePctLow;
        if (snapshot.ShowFrameTime) flags |= HardwareDashboard.Application.Native.TiNativeConstants.HudFlagFrameTime;
        if (snapshot.ShowClock) flags |= HardwareDashboard.Application.Native.TiNativeConstants.HudFlagClock;
        if (snapshot.ShowCpu) flags |= HardwareDashboard.Application.Native.TiNativeConstants.HudFlagCpu;
        if (snapshot.ShowGpu) flags |= HardwareDashboard.Application.Native.TiNativeConstants.HudFlagGpu;
        if (snapshot.ShowMemory) flags |= HardwareDashboard.Application.Native.TiNativeConstants.HudFlagMem;
        if (snapshot.ShowPower) flags |= HardwareDashboard.Application.Native.TiNativeConstants.HudFlagPower;
        if (snapshot.ShowFans) flags |= HardwareDashboard.Application.Native.TiNativeConstants.HudFlagFans;
        if (snapshot.ShowVram) flags |= HardwareDashboard.Application.Native.TiNativeConstants.HudFlagVram;
        if (snapshot.ShowUtilization) flags |= HardwareDashboard.Application.Native.TiNativeConstants.HudFlagUtil;
        if (snapshot.ShowTemperature) flags |= HardwareDashboard.Application.Native.TiNativeConstants.HudFlagTemp;
        if (snapshot.ShowFrequency) flags |= HardwareDashboard.Application.Native.TiNativeConstants.HudFlagFreq;
        if (snapshot.ShowMemoryDetails) flags |= HardwareDashboard.Application.Native.TiNativeConstants.HudFlagMemDetails;
        if (snapshot.ShowMemoryDataRate) flags |= HardwareDashboard.Application.Native.TiNativeConstants.HudFlagMemRate;
        if (snapshot.AutoAdjust) flags |= HardwareDashboard.Application.Native.TiNativeConstants.HudFlagAutoAdjust;
        if (snapshot.ShowFrameTimeGraph) flags |= HardwareDashboard.Application.Native.TiNativeConstants.HudFlagFrameTimeGraph;
        if (snapshot.ExcludeFromCapture) flags |= HardwareDashboard.Application.Native.TiNativeConstants.HudFlagExcludeCapture;
        if (snapshot.ShowPresentMode) flags |= HardwareDashboard.Application.Native.TiNativeConstants.HudFlagPresentMode;

        var layout = snapshot.Layout switch
        {
            "Vertical" => HardwareDashboard.Application.Native.TiNativeConstants.HudLayoutVertical,
            "Diagnostic" => HardwareDashboard.Application.Native.TiNativeConstants.HudLayoutDiagnostic,
            _ => HardwareDashboard.Application.Native.TiNativeConstants.HudLayoutHorizontal,
        };
        var size = snapshot.Size switch
        {
            "Small" => HardwareDashboard.Application.Native.TiNativeConstants.HudSizeSmall,
            "Large" => HardwareDashboard.Application.Native.TiNativeConstants.HudSizeLarge,
            _ => HardwareDashboard.Application.Native.TiNativeConstants.HudSizeStandard,
        };
        var anchor = snapshot.Position switch
        {
            "TopCenter" => HardwareDashboard.Application.Native.TiNativeConstants.HudAnchorTopCenter,
            "TopRight" => HardwareDashboard.Application.Native.TiNativeConstants.HudAnchorTopRight,
            _ => HardwareDashboard.Application.Native.TiNativeConstants.HudAnchorTopLeft,
        };

        var shm = new HardwareDashboard.Application.Native.TiShmSnapshot
        {
            Sequence = Interlocked.Increment(ref _shmSequence),
            TimestampUtcMs = snapshot.CapturedAt.ToUnixTimeMilliseconds(),
            Fps = (float)(snapshot.Fps ?? 0d),
            OnePctLow = (float)(snapshot.OnePercentLowFps ?? 0d),
            FrameTimeMs = (float)(snapshot.FrameTimeMilliseconds ?? 0d),
            HudVisible = visible ? 1u : 0u,
            HudLayout = layout,
            HudSize = size,
            HudAnchor = anchor,
            HudFlags = flags,
            HudOpacityPct = (uint)Math.Clamp(Math.Round(snapshot.Opacity * 100d), 20d, 100d),
            HudPosX = -1,
            HudPosY = -1,
            P99FrameTimeMs = (float)(snapshot.P99FrameTimeMilliseconds ?? 0d),
            PointOnePctLow = (float)(snapshot.PointOnePercentLowFps ?? 0d),
            CpuTempC = (float)(snapshot.CpuTemperatureCelsius ?? 0d),
            CpuClockMhz = (float)(snapshot.CpuClockMegahertz ?? 0d),
            CpuPowerW = (float)(snapshot.CpuPowerWatts ?? 0d),
            CpuFanRpm = (float)(snapshot.CpuFanRpm ?? 0d),
            GpuClockMhz = (float)(snapshot.GpuClockMegahertz ?? 0d),
            GpuFanRpm = (float)(snapshot.GpuFanRpm ?? 0d),
            MemDataRateMts = (float)(snapshot.MemoryConfiguredDataRateMegaTransfersPerSecond ?? 0d),
            DiskPct = _viewModel.IsStorageActiveMeterAvailable ? (float)_viewModel.ReadoutStorageActive : float.NaN,
            TargetLeft = snapshot.TargetLeft,
            TargetTop = snapshot.TargetTop,
            TargetWidth = snapshot.TargetWidth,
            TargetHeight = snapshot.TargetHeight,
        };
        shm.Sys.CpuUsagePct = snapshot.CpuUtilizationPercent ?? double.NaN;
        shm.Sys.MemUsedBytes = (ulong)Math.Max(0d, snapshot.MemoryUsedBytes ?? 0d);
        shm.Sys.MemTotalBytes = (ulong)Math.Max(0d, snapshot.MemoryTotalBytes ?? 0d);
        shm.Gpu.UtilPct = snapshot.GpuUtilizationPercent ?? double.NaN;
        shm.Gpu.TempC = snapshot.GpuTemperatureCelsius ?? double.NaN;
        shm.Gpu.PowerW = snapshot.GpuPowerWatts ?? double.NaN;
        shm.Gpu.VramUsedMib = snapshot.GpuMemoryUsedBytes is double vUsed ? vUsed / (1024d * 1024d) : double.NaN;
        shm.Gpu.VramTotalMib = snapshot.GpuMemoryCapacityBytes is double vCap ? vCap / (1024d * 1024d) : double.NaN;
        var (gpuName, gpuBackend) = ResolveNativeGpuIdentity();
        shm.Gpu.SetName(gpuName);
        shm.Gpu.SetBackend(gpuBackend);
        shm.GpuBusyMs = (float)(snapshot.GpuBusyMilliseconds ?? 0d);
        shm.SetGameName(snapshot.ProcessName);
        shm.SetHudState(snapshot.RuntimeState);
        shm.SetPresentMode(snapshot.PresentMode);
        shm.SetHudOrder(ParseNativeHudOrder(snapshot.ModuleOrder));
        if (snapshot.FrameTimeHistoryMs is { Length: > 0 } ring)
        {
            shm.SetFrameTimes(ring);
        }
        if (_viewModel.TryGetLatestBatterySnapshot(out var bat))
        {
            shm.Battery = bat;
        }
        _ = HardwareDashboard.Application.Native.TuringNativeInterop.TryPublishSnapshot(ref shm);
    }

    private static ReadOnlySpan<byte> ParseNativeHudOrder(string? moduleOrder)
    {
        var order = new byte[4];
        Span<bool> seen = stackalloc bool[4];
        var idx = 0;
        if (!string.IsNullOrWhiteSpace(moduleOrder))
        {
            foreach (var token in moduleOrder.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                byte code = token.ToUpperInvariant() switch
                {
                    "FRAME" or "FPS" => HardwareDashboard.Application.Native.TiNativeConstants.HudModFrame,
                    "CPU" => HardwareDashboard.Application.Native.TiNativeConstants.HudModCpu,
                    "GPU" => HardwareDashboard.Application.Native.TiNativeConstants.HudModGpu,
                    "MEMORY" or "RAM" => HardwareDashboard.Application.Native.TiNativeConstants.HudModMem,
                    _ => 255,
                };
                if (code < 4 && !seen[code] && idx < 4)
                {
                    seen[code] = true;
                    order[idx++] = code;
                }
            }
        }
        for (byte m = 0; m < 4; m++)
        {
            if (!seen[m] && idx < 4)
            {
                order[idx++] = m;
            }
        }
        return order;
    }

    private void EnsureOverlayProcess()
    {
        lock (_processSync)
        {
            if (_disposed)
            {
                return;
            }

            if (_overlayProcess is { HasExited: false })
            {
                _overlayBackoffSeconds = 0;
                return;
            }

            var now = DateTimeOffset.UtcNow;
            if (_overlayProcess is not null)
            {
                _overlayProcess.Dispose();
                _overlayProcess = null;
                _overlayBackoffSeconds = _overlayBackoffSeconds == 0 ? 1 : Math.Min(15, _overlayBackoffSeconds * 2);
                _nextOverlayLaunchAt = now.AddSeconds(_overlayBackoffSeconds);
            }

            if (now < _nextOverlayLaunchAt)
            {
                return;
            }
        }

        // Launch the ultra-lightweight native C++20 HUD (~55 KB EXE, ~6 MB SW Direct2D RAM on Windows;
        // X11 + XShape + Cairo/Pango on Linux X11). HardwareDashboard.Overlay standalone EXE is retired.
        var nativeHudName = OperatingSystem.IsWindows() ? "turing_hud.exe" : "turing_hud";
        var nativeCandidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, nativeHudName),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "native", "build", "Release", nativeHudName)),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "native", "build-linux", nativeHudName)),
        };
        var nativeHudPath = nativeCandidates.FirstOrDefault(File.Exists);
        if (nativeHudPath is null || !HardwareDashboard.Application.Native.TuringNativeInterop.IsAvailable)
        {
            return;
        }

        var nativeStart = new ProcessStartInfo
        {
            FileName = nativeHudPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(nativeHudPath) ?? AppContext.BaseDirectory,
        };
        nativeStart.ArgumentList.Add("--owner");
        nativeStart.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        lock (_processSync)
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                _overlayProcess = Process.Start(nativeStart);
            }
            catch (Exception exception) when (exception is InvalidOperationException
                or System.ComponentModel.Win32Exception)
            {
                _overlayProcess = null;
                _overlayBackoffSeconds = _overlayBackoffSeconds == 0 ? 1 : Math.Min(15, _overlayBackoffSeconds * 2);
                _nextOverlayLaunchAt = DateTimeOffset.UtcNow.AddSeconds(_overlayBackoffSeconds);
            }
        }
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

        lock (_processSync)
        {
            _disposed = true;
        }

        _viewModel.GameHudPreviewRequested -= OnPreviewRequested;
        _viewModel.GameHudVisibilityRequested -= OnVisibilityRequested;
        _cancellation.Cancel();
        var completed = false;
        try { completed = Task.WaitAll([_runtimeTask, _pipeTask], TimeSpan.FromMilliseconds(1500)); } catch { }
        _frameMonitor.Dispose();
        _rtssBridge.Dispose();
        StopOverlayProcess();

        if (completed)
        {
            _cancellation.Dispose();
        }
        else
        {
            _ = Task.WhenAll(_runtimeTask, _pipeTask).ContinueWith(
                _ => _cancellation.Dispose(),
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }
}
