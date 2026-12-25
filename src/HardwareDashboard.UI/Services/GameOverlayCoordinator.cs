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
    private readonly GameSessionTracker _gameSessions = new();
    private readonly CancellationTokenSource _cancellation = new();
    private readonly string _pipeName = $"TuringInsight.Overlay.v1.{Environment.ProcessId}";
    private readonly object _stateLock = new();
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
                PollHotkey(monitoringEnabled);
                if (!monitoringEnabled && !preview)
                {
                    PublishCompletedSession(_gameSessions.Finish());
                    _frameMonitor.Stop();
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
        var process = _overlayProcess;
        _overlayProcess = null;
        _overlayBackoffSeconds = 0;
        _nextOverlayLaunchAt = DateTimeOffset.MinValue;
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
            metrics?.PointOnePercentLowFps);
    }

    private void PublishRuntime(
        string state,
        string processName,
        PresentMonMetrics? metrics,
        bool visible,
        DateTimeOffset now)
    {
        var displayedState = !visible && state == "CONNECTED" ? "DETECTING" : state;
        var key = $"{displayedState}|{visible}|{processName}|{(metrics?.Fps is double f ? Math.Round(f, 0) : -1)}|{(metrics?.OnePercentLowFps is double l ? Math.Round(l, 0) : -1)}|{(metrics?.FrameTimeMilliseconds is double ft ? Math.Round(ft, 1) : -1)}";
        if (string.Equals(key, _lastPublishedKey, StringComparison.Ordinal))
        {
            return;
        }
        _lastPublishedKey = key;
        Dispatcher.UIThread.Post(() => _viewModel.UpdateGameHudRuntime(
            displayedState,
            processName,
            metrics?.Fps,
            metrics?.OnePercentLowFps,
            metrics?.FrameTimeMilliseconds,
            metrics?.P99FrameTimeMilliseconds,
            metrics?.PointOnePercentLowFps));
    }

    private void PublishCompletedSession(GameSessionSummary? report)
    {
        if (report is not null)
        {
            Dispatcher.UIThread.Post(() => _viewModel.LastGameSession = report);
        }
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

    private static ulong _shmSequence;

    private static void PublishToNativeSharedMemory(GameOverlaySnapshot snapshot, bool visible)
    {
        if (!HardwareDashboard.Application.Native.TuringNativeInterop.IsAvailable)
        {
            return;
        }

        var shm = new HardwareDashboard.Application.Native.TiShmSnapshot
        {
            Sequence = Interlocked.Increment(ref _shmSequence),
            TimestampUtcMs = snapshot.CapturedAt.ToUnixTimeMilliseconds(),
            Fps = (float)(snapshot.Fps ?? 0d),
            OnePctLow = (float)(snapshot.OnePercentLowFps ?? 0d),
            FrameTimeMs = (float)(snapshot.FrameTimeMilliseconds ?? 0d),
            HudVisible = visible ? 1u : 0u,
            HudLayout = snapshot.Layout == "Compact" ? 1u : 0u,
            HudOpacityPct = (uint)Math.Clamp(Math.Round(snapshot.Opacity * 100d), 20d, 100d),
            HudPosX = -1,
            HudPosY = -1,
        };
        shm.Sys.CpuUsagePct = snapshot.CpuUtilizationPercent ?? double.NaN;
        shm.Sys.MemUsedBytes = (ulong)Math.Max(0d, snapshot.MemoryUsedBytes ?? 0d);
        shm.Sys.MemTotalBytes = (ulong)Math.Max(0d, snapshot.MemoryTotalBytes ?? 0d);
        shm.Gpu.UtilPct = snapshot.GpuUtilizationPercent ?? double.NaN;
        shm.Gpu.TempC = snapshot.GpuTemperatureCelsius ?? double.NaN;
        shm.Gpu.PowerW = snapshot.GpuPowerWatts ?? double.NaN;
        shm.SetGameName(snapshot.ProcessName);
        _ = HardwareDashboard.Application.Native.TuringNativeInterop.TryPublishSnapshot(ref shm);
    }

    private void EnsureOverlayProcess()
    {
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

        // Keep Avalonia TuringInsight.Overlay as the default HUD until native turing_hud.exe
        // reaches full parity with color tokens, layouts, positioning, and all user toggles.
        // Opt in to the experimental minimal native HUD via TURING_USE_NATIVE_HUD=1.
        var useNativeHud = string.Equals(
            Environment.GetEnvironmentVariable("TURING_USE_NATIVE_HUD"),
            "1",
            StringComparison.Ordinal);
        var nativeHudName = OperatingSystem.IsWindows() ? "turing_hud.exe" : "turing_hud";
        var nativeHudPath = Path.Combine(AppContext.BaseDirectory, nativeHudName);
        if (useNativeHud && File.Exists(nativeHudPath) && HardwareDashboard.Application.Native.TuringNativeInterop.IsAvailable)
        {
            var nativeStart = new ProcessStartInfo
            {
                FileName = nativeHudPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = AppContext.BaseDirectory,
            };
            nativeStart.ArgumentList.Add("--owner");
            nativeStart.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            try
            {
                _overlayProcess = Process.Start(nativeStart);
                return;
            }
            catch (Exception exception) when (exception is InvalidOperationException
                or System.ComponentModel.Win32Exception)
            {
                _overlayProcess = null;
            }
        }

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
        var fileName = OperatingSystem.IsWindows() ? "TuringInsight.Overlay.exe" : "TuringInsight.Overlay";
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, fileName),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "HardwareDashboard.Overlay", "bin", "Release", "net10.0-windows", "TuringInsight.Overlay.exe")),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "HardwareDashboard.Overlay", "bin", "Debug", "net10.0-windows", "TuringInsight.Overlay.exe")),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "HardwareDashboard.Overlay", "bin", "Release", "net10.0", fileName)),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "HardwareDashboard.Overlay", "bin", "Debug", "net10.0", fileName)),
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
        try { Task.WaitAll([_runtimeTask, _pipeTask], TimeSpan.FromMilliseconds(500)); } catch { }
        _frameMonitor.Dispose();
        StopOverlayProcess();

        _cancellation.Dispose();
    }
}
