using System.Globalization;
using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HardwareDashboard.Application;
using HardwareDashboard.Domain;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.UI.ViewModels;

public partial class MainViewModel
{
    private void StartLocalAgent(bool requestElevation = true)
    {
        if (IsDisposed)
        {
            return;
        }

        if (!AgentIpcEnabled || !OperatingSystem.IsWindows())
        {
            AgentConnectionState = AgentIpcEnabled ? "UNSUPPORTED" : "LOCAL";
            return;
        }

        var generation = Interlocked.Increment(ref _agentGeneration);
        var pipeName = $"{LocalAgentProcessHost.DefaultPipeName}.{Environment.ProcessId}.{generation}";
        var host = new LocalAgentProcessHost(
            requestElevation: requestElevation,
            intervalMilliseconds: (int)Math.Round(
                _runtimeSettings.SamplingInterval.TotalMilliseconds,
                MidpointRounding.AwayFromZero),
            pipeName: pipeName);
        host.Exited += (_, args) => OnLocalAgentExited(generation, args);
        // UAC consent can wait indefinitely. Never hold up construction of the
        // main window (or its UI thread) while Windows presents that dialog.
        _agentIsElevated = requestElevation;
        AgentConnectionState = "STARTING";
        OnPropertyChanged(nameof(AgentIpcStatusText));
        _ = Task.Run(async () =>
        {
            try
            {
                var startResult = host.TryStart();
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (IsDisposed || !AgentIpcEnabled || generation != _agentGeneration)
                    {
                        host.Dispose();
                        return;
                    }

                    _agentLogPath = startResult.LogPath;
                    if (!startResult.Started)
                    {
                        ApplicationRuntimeLog.Write("AgentStartup", $"Agent start did not complete: {startResult.State}.");
                        host.Dispose();
                        AgentConnectionState = "FALLBACK";
                        if (!requestElevation && startResult.State == "START FAILED")
                        {
                            ScheduleAgentRecovery("current-user Agent startup failed");
                        }
                        return;
                    }

                    _localAgentHost = host;
                    _localAgentPipeClient = new LocalAgentPipeClient(pipeName, snapshotTimeout: TimeSpan.FromSeconds(5));
                    AgentConnectionState = startResult.State;
                }, DispatcherPriority.Background);
            }
            catch (Exception exception)
            {
                host.Dispose();
                ApplicationRuntimeLog.Write("AgentStartup", exception);
                if (!IsDisposed)
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (!IsDisposed && AgentIpcEnabled && generation == _agentGeneration)
                        {
                            AgentConnectionState = "FALLBACK";
                        }
                    }, DispatcherPriority.Background);
                }
            }
        });
    }

    private async Task RestartLocalAgentAsync(bool requestElevation = true, int? expectedGeneration = null)
    {
        if (IsDisposed)
        {
            return;
        }

        await _agentLifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var previous = await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (IsDisposed || (expectedGeneration.HasValue &&
                    (!AgentIpcEnabled || expectedGeneration.Value != _agentGeneration)))
                {
                    return (Restart: false, Client: (LocalAgentPipeClient?)null, Host: (LocalAgentProcessHost?)null);
                }

                // Invalidate outstanding exit callbacks and launch results before closing
                // the old pipe. A delayed recovery must never replace a newer user session.
                Interlocked.Increment(ref _agentGeneration);
                if (expectedGeneration.HasValue)
                {
                    _agentLifecycleRecovery.BeginRecoveryAttempt();
                }
                else
                {
                    _agentLifecycleRecovery.RecordConnected();
                }

                return (
                    Restart: true,
                    Client: Interlocked.Exchange(ref _localAgentPipeClient, null),
                    Host: Interlocked.Exchange(ref _localAgentHost, null));
            }, DispatcherPriority.Background);
            if (!previous.Restart)
            {
                return;
            }

            previous.Host?.Dispose();
            if (previous.Client is not null)
            {
                await previous.Client.DisposeAsync().ConfigureAwait(false);
            }

            await Dispatcher.UIThread.InvokeAsync(
                () => StartLocalAgent(requestElevation),
                DispatcherPriority.Background);
        }
        catch (Exception exception) when (exception is IOException
            or InvalidOperationException
            or UnauthorizedAccessException
            or System.ComponentModel.Win32Exception)
        {
            await Dispatcher.UIThread.InvokeAsync(
                () => AgentConnectionState = "FALLBACK",
                DispatcherPriority.Background);
        }
        finally
        {
            _agentLifecycleGate.Release();
        }
    }

    private void OnLocalAgentExited(int generation, AgentProcessExitedEventArgs args)
    {
        if (IsDisposed)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (IsDisposed || !AgentIpcEnabled || generation != _agentGeneration)
            {
                return;
            }

            ScheduleAgentRecovery($"Agent process {args.ProcessId} exited ({args.ExitCode?.ToString() ?? "unknown"})");
        }, DispatcherPriority.Background);
    }

    private void OnSystemResumed(object? sender, EventArgs args)
    {
        if (IsDisposed)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (IsDisposed)
            {
                return;
            }

            _telemetryContinuityTracker.Reset();
            _telemetryGapCount++;
        _liveLoadStartsSegment = true;
            _lastVisualSnapshotAt = DateTimeOffset.MinValue;
            LastTelemetryGap = TimeSpan.Zero;
            TelemetryContinuityState = "RESUMED";
            AddAlertEvent(
                DateTimeOffset.UtcNow,
                "INFO",
                IsEnglishLanguage
                    ? "Windows resume observed; telemetry started a fresh baseline."
                    : "已检测到 Windows 唤醒；遥测已开始新的基线。");
            // The existing elevated Agent usually survives sleep. Its pipe client
            // reconnects after an interrupted frame; restarting it here would
            // silently replace it with an unprivileged Agent and lose CPU sensors.
            ApplicationRuntimeLog.Write("AgentLifecycle", "Windows resume: retained the existing read-only Agent; the pipe client will reconnect if needed.");
        }, DispatcherPriority.Background);
    }

    private void ScheduleAgentRecovery(string reason)
    {
        if (IsDisposed || !AgentIpcEnabled)
        {
            return;
        }

        if (!_agentLifecycleRecovery.TryScheduleAfterFailure(DateTimeOffset.UtcNow, out var delay))
        {
            return;
        }

        AgentConnectionState = "RECOVERING";
        var generation = _agentGeneration;
        var cancellationToken = _samplingCancellation.Token;
        var audit = $"Agent recovery scheduled after {reason}; delay {delay.TotalMilliseconds:0} ms; using current-user read-only retry.";
        _localAgentHost?.WriteAudit(audit);
        ApplicationRuntimeLog.Write("AgentLifecycle", audit);
        _ = Task.Run(async () =>
        {
            try
            {
                if (delay > TimeSpan.Zero)
                {
                    await Task.Delay(delay, TimeProvider.System, cancellationToken).ConfigureAwait(false);
                }

                // Runtime recovery intentionally does not repeat a UAC prompt. The dashboard
                // continues local read-only sampling while a current-user Agent reconnects.
                await RestartLocalAgentAsync(requestElevation: false, expectedGeneration: generation).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_samplingCancellation.IsCancellationRequested)
            {
                // UI shutdown cancels delayed recovery safely.
            }
            catch (Exception exception)
            {
                ApplicationRuntimeLog.Write("AgentRecovery", exception);
            }
        });
    }

    private Task RunSamplingAsync(CancellationToken cancellationToken) =>
        TelemetrySamplingLoop.RunAsync(SampleOnceAsync, ReportSamplingFailureAsync, cancellationToken);

    private async Task<TimeSpan> SampleOnceAsync(CancellationToken cancellationToken)
    {
        HardwareSnapshot? snapshot = null;
        var agentClient = Volatile.Read(ref _localAgentPipeClient);
        if (agentClient is not null && !_agentLifecycleRecovery.IsRecoveryScheduled)
        {
            try
            {
                snapshot = await agentClient.ReadSnapshotAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (IOException exception) when (!cancellationToken.IsCancellationRequested)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (IsDisposed || !ReferenceEquals(agentClient, _localAgentPipeClient))
                    {
                        return;
                    }

                    var reason = exception.InnerException is TimeoutException
                        ? "named pipe timeout"
                        : "named pipe read failure";
                    if (_agentLifecycleRecovery.RecordPipeFailure())
                    {
                        ScheduleAgentRecovery(reason);
                    }
                }, DispatcherPriority.Background);
            }
            catch (ObjectDisposedException) when (!ReferenceEquals(agentClient, Volatile.Read(ref _localAgentPipeClient)))
            {
                // The user changed Agent settings while the sampler held the old connection.
            }
        }

        var sampledByAgent = snapshot is not null;
        if (sampledByAgent)
        {
            _agentLifecycleRecovery.RecordHealthyFrame();
        }
        snapshot ??= await _samplingCoordinator.CaptureOnceAsync(cancellationToken).ConfigureAwait(false);
        if (!IsDisposed)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (IsDisposed || (sampledByAgent &&
                    (!ReferenceEquals(agentClient, _localAgentPipeClient) || _agentLifecycleRecovery.IsRecoveryScheduled)))
                {
                    return;
                }

                if (sampledByAgent && AgentConnectionState != "CONNECTED")
                {
                    _agentLifecycleRecovery.RecordConnected();
                    AgentConnectionState = "CONNECTED";
                }

                // The resume handler runs on the same dispatcher, so it cannot reset
                // the clock baseline midway through processing this snapshot.
                var continuity = _telemetryContinuityTracker.Observe(
                    snapshot.CapturedAt,
                    _runtimeSettings.SamplingInterval);
                if (continuity.Kind is TelemetryContinuityKind.Gap or TelemetryContinuityKind.ClockReset)
                {
                    ApplyTelemetryContinuityEvent(snapshot.CapturedAt, continuity);
                }

                // Agent frames are already paced by the Agent. Visual updates are coalesced
                // independently, especially when the sampling interval is 250 ms.
                if (ShouldRefreshVisuals(snapshot.CapturedAt))
                {
                    ApplySnapshot(snapshot);
                }
            }, DispatcherPriority.Background);
        }

        return sampledByAgent ? TimeSpan.Zero : _runtimeSettings.SamplingInterval;
    }

    private async Task ReportSamplingFailureAsync(Exception exception)
    {
        if (IsDisposed)
        {
            return;
        }

        ApplicationRuntimeLog.Write("TelemetrySampling", $"Sampling failed with {exception.GetType().Name}; retrying.");
        try
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!IsDisposed)
                {
                    ProviderHealthText = "STREAM ERROR";
                    LastSampleText = exception.GetType().Name.ToUpperInvariant();
                }
            }, DispatcherPriority.Background);
        }
        catch (Exception) when (IsDisposed)
        {
            // The dispatcher can shut down between the pre-check and the queued update.
        }
    }

    private async Task RunSystemInventoryAsync(
        ISystemInventoryService inventoryService,
        CancellationToken cancellationToken)
    {
        try
        {
            var inventory = await inventoryService
                .CaptureAsync(cancellationToken)
                .ConfigureAwait(false);

            if (IsDisposed)
            {
                return;
            }

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!IsDisposed)
                {
                    ApplySystemInventory(inventory);
                }
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The window closed before the one-time read-only inventory completed.
        }
        catch (Exception exception)
        {
            if (IsDisposed || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!IsDisposed)
                {
                    LocalInventoryStatusText = "FAILED";
                    LocalInventoryCapturedText = exception.GetType().Name.ToUpperInvariant();
                }
            });
        }
    }

    private bool IsDisposed => Volatile.Read(ref _disposeState) != 0;

    private void ApplyTelemetryContinuityEvent(
        DateTimeOffset capturedAt,
        TelemetryContinuityObservation observation)
    {
        if (IsDisposed)
        {
            return;
        }

        if (observation.Kind == TelemetryContinuityKind.ClockReset)
        {
            _historySamples.Clear();
            _lastHistorySample = null;
            _lastVisualSnapshotAt = DateTimeOffset.MinValue;
            _telemetryGapCount++;
        _liveLoadStartsSegment = true;
            DismissLiveLoadHover();
            TelemetryContinuityState = "CLOCK RESET";
            LastTelemetryGap = TimeSpan.Zero;
            AddAlertEvent(
                capturedAt,
                "INFO",
                IsEnglishLanguage
                    ? "Telemetry source clock moved backwards; the live baseline was refreshed."
                    : "遥测来源时钟发生回退；实时基线已刷新。");
            return;
        }

        _telemetryGapCount++;
        _liveLoadStartsSegment = true;
        LastTelemetryGap = observation.Gap;
        TelemetryContinuityState = "RESUMED";
        AddAlertEvent(
            capturedAt,
            "INFO",
            IsEnglishLanguage
                ? $"Telemetry resumed after a {FormatTelemetryGap()} sampling gap."
                : $"遥测在 {FormatTelemetryGap()} 采样间隙后恢复。");
    }

    private bool ShouldRefreshVisuals(DateTimeOffset capturedAt)
    {
        if (_runtimeSettings.SamplingInterval >= MinimumVisualRefreshInterval ||
            _lastVisualSnapshotAt == DateTimeOffset.MinValue ||
            capturedAt - _lastVisualSnapshotAt >= MinimumVisualRefreshInterval)
        {
            _lastVisualSnapshotAt = capturedAt;
            return true;
        }

        return false;
    }

    private void ApplySnapshot(HardwareSnapshot snapshot)
    {
        _totalSampleFramesObserved++;
        if (TelemetryContinuityState == "WAITING")
        {
            TelemetryContinuityState = "CONTINUOUS";
        }

        var nextQualities = new Dictionary<string, SensorQuality>(snapshot.Readings.Count, StringComparer.Ordinal);
        foreach (var reading in snapshot.Readings)
        {
            nextQualities[reading.SensorId] = reading.Quality;
        }
        // Immutable snapshot swap eliminates cross-thread Dictionary races with GameOverlayCoordinator.
        Volatile.Write(ref _readingQualities, nextQualities);

        _activeCpuTemperatureSensorId = PreferredSensorId(
            RuntimeLenovoLegionTelemetryProvider.CpuTemperatureSensorId,
            RuntimeLibreHardwareMonitorProvider.CpuTemperatureSensorId,
            LibreHardwareMonitorLoopbackProvider.CpuTemperatureSensorId,
            CpuTemperatureSensorId);
        _activeCpuPowerSensorId = PreferredSensorId(
            RuntimeLibreHardwareMonitorProvider.CpuPowerSensorId,
            RuntimeProcessorClockTelemetryProvider.CpuPackagePowerSensorId,
            LibreHardwareMonitorLoopbackProvider.CpuPowerSensorId,
            CpuPowerSensorId);
        _activeCpuClockSensorId = PreferredSensorId(
            RuntimeProcessorClockTelemetryProvider.CpuClockSensorId,
            RuntimeLibreHardwareMonitorProvider.CpuClockSensorId,
            RuntimeLibreHardwareMonitorProvider.CpuClockSensorId);
        _activeGpuTemperatureSensorId = PreferredSensorId(
            RuntimeGpuTelemetryProvider.GpuTemperatureSensorId,
            RuntimeLenovoLegionTelemetryProvider.GpuTemperatureSensorId,
            RuntimeLenovoLegionTelemetryProvider.GpuTemperatureSensorId);
        _activeGpuPowerSensorId = PreferredSensorId(
            RuntimeGpuTelemetryProvider.GpuPowerSensorId,
            RuntimeLibreHardwareMonitorProvider.GpuPowerSensorId,
            RuntimeLibreHardwareMonitorProvider.GpuPowerSensorId);
        _activeGpuFanRpmSensorId = PreferredSensorId(
            RuntimeGpuTelemetryProvider.GpuFanRpmSensorId,
            RuntimeLenovoLegionTelemetryProvider.GpuFanRpmSensorId,
            RuntimeLibreHardwareMonitorProvider.GpuFanSensorId);
        var memoryTemperatureSelection = MemoryTemperatureSelector.Select(snapshot);
        _activeMemoryTemperatureSensorId = memoryTemperatureSelection?.SensorId ?? string.Empty;
        _memoryTemperatureSourceText = memoryTemperatureSelection?.SourceText ?? string.Empty;
        _activeStorageTemperatureSensorId = PreferredSensorId(
            RuntimeStorageHealthTelemetryProvider.TemperatureSensorId,
            RuntimeLibreHardwareMonitorProvider.StorageTemperatureSensorId,
            LibreHardwareMonitorLoopbackProvider.StorageTemperatureSensorId,
            StorageTemperatureSensorId);
        _activeCpuFanSensorId = PreferredSensorId(
            RuntimeLenovoLegionTelemetryProvider.CpuFanRpmSensorId,
            RuntimeLibreHardwareMonitorProvider.CpuFanSensorId,
            LibreHardwareMonitorLoopbackProvider.CpuFanSensorId);
        _activeChassisFanSensorId = PreferredSensorId(
            RuntimeLibreHardwareMonitorProvider.ChassisFanSensorId,
            LibreHardwareMonitorLoopbackProvider.ChassisFanSensorId,
            FrontIntakeFanSensorId);

        (CpuTemperatureDiagnosticState, CpuTemperatureDiagnosticDetailText) =
            BuildCpuTemperatureDiagnostics(snapshot);

        CpuUsage = ReadingValue(snapshot, CpuUtilizationSensorId);
        CpuTemperature = RoundedReading(snapshot, _activeCpuTemperatureSensorId);
        CpuPower = ReadingValue(snapshot, _activeCpuPowerSensorId);
        CpuClockMegahertz = ReadingValue(snapshot, _activeCpuClockSensorId);
        CpuMaxCoreUsage = ReadingValue(snapshot, CpuMaxCoreUsageSensorId);
        CpuFanRpm = RoundedReading(snapshot, _activeCpuFanSensorId);
        GpuUsage = ReadingValue(snapshot, GpuUtilizationSensorId);
        GpuTemperature = RoundedReading(snapshot, _activeGpuTemperatureSensorId);
        GpuPower = ReadingValue(snapshot, _activeGpuPowerSensorId);
        GpuClockMegahertz = ReadingValue(snapshot, GpuClockSensorId);
        GpuFanRpm = RoundedReading(snapshot, _activeGpuFanRpmSensorId);
        GpuFanPercent = IsCurrentReading(GpuFanPercentSensorId)
            ? RoundedReading(snapshot, GpuFanPercentSensorId)
            : 0;
        GpuDedicatedMemoryUsageBytes = ReadingValue(snapshot, GpuDedicatedMemoryUsageSensorId);
        GpuDedicatedMemoryCapacityBytes = ReadingValue(snapshot, GpuDedicatedMemoryCapacitySensorId);
        MemoryUsage = RoundedReading(snapshot, MemoryUtilizationSensorId);
        MemoryTemperature = string.IsNullOrEmpty(_activeMemoryTemperatureSensorId)
            ? 0
            : RoundedReading(snapshot, _activeMemoryTemperatureSensorId);
        MemoryUsedBytes = ReadingValue(snapshot, MemoryUsedBytesSensorId);
        MemoryAvailableBytes = ReadingValue(snapshot, MemoryAvailableBytesSensorId);
        MemoryTotalBytes = ReadingValue(snapshot, MemoryTotalBytesSensorId);
        MemoryCommittedBytes = ReadingValue(snapshot, MemoryCommittedBytesSensorId);
        MemoryCommitLimitBytes = ReadingValue(snapshot, MemoryCommitLimitBytesSensorId);
        MemoryCachedBytes = ReadingValue(snapshot, MemoryCachedBytesSensorId);
        MemoryConfiguredDataRate = ReadingValue(snapshot, MemoryConfiguredDataRateSensorId);
        StorageTemperature = RoundedReading(snapshot, _activeStorageTemperatureSensorId);
        StorageActive = RoundedReading(snapshot, StorageActiveSensorId);
        StorageReadBytesPerSecond = ReadingValue(snapshot, StorageReadSensorId);
        StorageWriteBytesPerSecond = ReadingValue(snapshot, StorageWriteSensorId);
        StorageResponseMilliseconds = ReadingValue(snapshot, StorageResponseTimeSensorId);
        StorageQueueLength = ReadingValue(snapshot, StorageQueueLengthSensorId);
        NetworkReceiveBytesPerSecond = ReadingValue(snapshot, NetworkReceiveSensorId);
        NetworkTransmitBytesPerSecond = ReadingValue(snapshot, NetworkTransmitSensorId);
        SystemDriveFreeSpacePercent = RoundedReading(snapshot, SystemDriveFreeSpaceSensorId);
        FrontIntakeFanRpm = RoundedReading(snapshot, _activeChassisFanSensorId);
        FrontIntakeFanPercent = 0;
        UpdateSystemUptime();
        RetargetMetricMotion();

        var displayedProviders = snapshot.Providers
            .Where(provider => IsSimulationFallbackEnabled || !string.Equals(
                provider.ProviderId,
                SimulatedHardwareProvider.ProviderId,
                StringComparison.Ordinal))
            .ToArray();
        ProviderDisplayName = displayedProviders.Length == 0
            ? "No provider"
            : string.Join(" + ", displayedProviders.Select(static provider => provider.DisplayName));
        ProviderHealthText = AggregateProviderHealth(snapshot.Providers)
            .ToString()
            .ToUpperInvariant();
        SampleSequenceText = $"SEQ {snapshot.Sequence:000000}";
        LastSampleText = snapshot.CapturedAt
            .ToLocalTime()
            .ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        SensorCountText = $"{snapshot.Sensors.Count} SENSORS";
        DeviceCountText = $"{snapshot.Devices.Count} DEVICES";
        _quickOverviewEstimatedSensorCount = snapshot.Readings.Count(reading => reading.Quality == SensorQuality.Estimated);
        _quickOverviewStaleSensorCount = snapshot.Readings.Count(reading => reading.Quality == SensorQuality.Stale);
        _quickOverviewUnavailableSensorCount = snapshot.Readings.Count(reading => reading.Quality == SensorQuality.Unavailable);
        _quickOverviewErrorSensorCount = snapshot.Readings.Count(reading => reading.Quality == SensorQuality.Error);
        GoodSensorCountText =
            $"{snapshot.Readings.Count(reading => reading.Quality == SensorQuality.Good)} / " +
            $"{snapshot.Readings.Count} GOOD";
        OnPropertyChanged(nameof(QuickOverviewSensorQualityDetailText));
        FanControlCapabilityText =
            $"LOCKED / {snapshot.Devices.Count(device => device.Capabilities.HasFlag(HardwareCapability.FanControl))} DEVICES";
        var gpuProviderStatus = snapshot.Providers.FirstOrDefault(provider =>
            string.Equals(provider.ProviderId, RuntimeGpuTelemetryProvider.ProviderId, StringComparison.Ordinal));
        GpuTelemetryCapabilityText = gpuProviderStatus?.Health switch
        {
            ProviderHealth.Healthy => "AVAILABLE / READ ONLY",
            ProviderHealth.Degraded => "DEGRADED / READ ONLY",
            ProviderHealth.Unavailable => "UNAVAILABLE",
            _ => OperatingSystem.IsWindows() ? "CHECKING" : "NOT AVAILABLE / THIS OS",
        };
        var storageProviderStatus = snapshot.Providers.FirstOrDefault(provider =>
            string.Equals(provider.ProviderId, RuntimeStorageTelemetryProvider.ProviderId, StringComparison.Ordinal));
        StorageTelemetryCapabilityText = storageProviderStatus?.Health switch
        {
            ProviderHealth.Healthy => "AVAILABLE / READ ONLY",
            ProviderHealth.Degraded => "DEGRADED / READ ONLY",
            ProviderHealth.Unavailable => "UNAVAILABLE",
            _ => OperatingSystem.IsWindows() ? "CHECKING" : "NOT AVAILABLE / THIS OS",
        };
        var directLhmProviderStatus = snapshot.Providers.FirstOrDefault(provider =>
            string.Equals(provider.ProviderId, RuntimeLibreHardwareMonitorProvider.ProviderId, StringComparison.Ordinal));
        var lhmProviderStatus = snapshot.Providers.FirstOrDefault(provider =>
            string.Equals(provider.ProviderId, LibreHardwareMonitorLoopbackProvider.ProviderId, StringComparison.Ordinal));
        LhmTelemetryCapabilityText = directLhmProviderStatus?.Health switch
        {
            ProviderHealth.Healthy => "AVAILABLE / DIRECT READ",
            ProviderHealth.Degraded => "PARTIAL / DIRECT READ",
            ProviderHealth.Unavailable => lhmProviderStatus?.Health switch
            {
                ProviderHealth.Healthy => "AVAILABLE / LOOPBACK GET",
                ProviderHealth.Degraded => "PARTIAL / LOOPBACK GET",
                _ => "DIRECT SENSORS UNAVAILABLE",
            },
            _ => lhmProviderStatus?.Health switch
            {
                ProviderHealth.Healthy => "AVAILABLE / LOOPBACK GET",
                ProviderHealth.Degraded => "PARTIAL / LOOPBACK GET",
                ProviderHealth.Unavailable => "LHM NOT DETECTED",
                _ => OperatingSystem.IsWindows() ? "CHECKING DIRECT SENSORS" : "NOT AVAILABLE / THIS OS",
            },
        };

        UpdateHardwareDevicesIfChanged(snapshot.Devices);
        UpdateSensorReadings(snapshot);
        UpdateInsights(snapshot);
        _ = PersistSnapshotHistoryAsync(snapshot);

        var historyCapacity = RetainedHistoryCapacity;

        EnqueueCapped(_snapshotHistory, snapshot, Math.Min(historyCapacity, MaximumRetainedSnapshots));

        if (IsCurrentReading(CpuUtilizationSensorId))
        {
            UpdateTrend(_cpuHistory, CpuUsage, historyCapacity);
        }

        if (IsCurrentReading(GpuUtilizationSensorId))
        {
            UpdateTrend(_gpuHistory, GpuUsage, historyCapacity);
        }

        if (IsCurrentReading(_activeCpuTemperatureSensorId))
        {
            UpdateTrend(_cpuTemperatureHistory, CpuTemperature, historyCapacity);
        }

        if (IsCurrentReading(_activeGpuTemperatureSensorId))
        {
            UpdateTrend(_gpuTemperatureHistory, GpuTemperature, historyCapacity);
        }

        if (IsCurrentReading(MemoryUtilizationSensorId))
        {
            UpdateTrend(_memoryHistory, MemoryUsage, historyCapacity);
        }

        if (IsCurrentReading(StorageActiveSensorId))
        {
            UpdateTrend(_storageActivityHistory, StorageActive, historyCapacity);
        }

        if (IsCurrentReading(StorageReadSensorId))
        {
            UpdateTrend(_storageReadHistory, StorageReadBytesPerSecond, historyCapacity);
        }

        if (IsCurrentReading(StorageWriteSensorId))
        {
            UpdateTrend(_storageWriteHistory, StorageWriteBytesPerSecond, historyCapacity);
        }

        if (IsCurrentReading(NetworkReceiveSensorId))
        {
            UpdateTrend(_networkReceiveHistory, NetworkReceiveBytesPerSecond, historyCapacity);
        }

        if (IsCurrentReading(NetworkTransmitSensorId))
        {
            UpdateTrend(_networkTransmitHistory, NetworkTransmitBytesPerSecond, historyCapacity);
        }

        var liveLoadSample = new HistorySample(
            snapshot.CapturedAt,
            CurrentSnapshotValue(snapshot, CpuUtilizationSensorId),
            CurrentSnapshotValue(snapshot, GpuUtilizationSensorId),
            CurrentSnapshotValue(snapshot, MemoryUtilizationSensorId),
            CurrentSnapshotValue(snapshot, StorageActiveSensorId),
            CurrentSnapshotValue(snapshot, StorageReadSensorId),
            CurrentSnapshotValue(snapshot, StorageWriteSensorId),
            CurrentSnapshotValue(snapshot, NetworkReceiveSensorId),
            CurrentSnapshotValue(snapshot, NetworkTransmitSensorId),
            _liveLoadStartsSegment);

        _liveLoadStartsSegment = false;
        EnqueueCapped(_historySamples, liveLoadSample, MaximumLiveLoadSamples);
        _lastHistorySample = liveLoadSample;
        while (_historySamples.TryPeek(out var first) && snapshot.CapturedAt - first.CapturedAt > MaximumLiveLoadWindow)
        {
            _historySamples.Dequeue();
        }
        if (_historySamples.Count == 0)
        {
            _lastHistorySample = null;
        }

        RecordQuickOverviewEnergySample(
            snapshot.CapturedAt,
            CurrentSnapshotValue(snapshot, _activeCpuPowerSensorId),
            CurrentSnapshotValue(snapshot, _activeGpuPowerSensorId));
        RecordThermalBenchmarkSample(snapshot);
        EvaluateAlerts(snapshot);

        // Tray cold-sleep: skip regenerating 10+ Point[] trend arrays and UI bindings while all windows are hidden.
        if (_isTrayColdSleep && !_isQuickOverviewOpen)
        {
            return;
        }

        CpuTrendPoints = ToTrendPoints(_cpuHistory);
        GpuTrendPoints = ToTrendPoints(_gpuHistory);
        CpuTemperatureTrendPoints = ToTrendPoints(_cpuTemperatureHistory, TelemetryVisualScales.TemperatureCelsiusMaximum);
        GpuTemperatureTrendPoints = ToTrendPoints(_gpuTemperatureHistory, TelemetryVisualScales.TemperatureCelsiusMaximum);
        MemoryTrendPoints = ToTrendPoints(_memoryHistory);
        StorageActivityTrendPoints = ToTrendPoints(_storageActivityHistory);
        UpdateLiveLoadTrendPoints();
        UpdateStorageTrendPoints();
        UpdateNetworkTrendPoints();
        HistorySampleCountText = $"{_historySamples.Count} / {MaximumLiveLoadSamples} POINTS";
        HistorySpanText = FormatHistorySpan();
        NotifyReadingDisplayProperties();
    }


}
