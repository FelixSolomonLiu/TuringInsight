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
    private async Task PersistSnapshotHistoryAsync(HardwareSnapshot snapshot)
    {
        if (Interlocked.Exchange(ref _historyWriteInProgress, 1) != 0)
        {
            return;
        }

        try
        {
            var favoriteSnapshot = new HashSet<string>(_favoriteSensorIds, StringComparer.Ordinal);
            // Microsoft.Data.Sqlite executes OpenAsync/Execute* synchronously; offload
            // via TelemetryCoreService so initialization and writes never stall the UI thread.
            var result = await _telemetryCore
                .PersistSnapshotOffThreadAsync(
                    _persistentHistoryStore,
                    snapshot,
                    favoriteSnapshot,
                    _samplingCancellation.Token)
                .ConfigureAwait(false);
            var recovery = _persistentHistoryStore.ConsumeLastRecovery();
            if (IsDisposed)
            {
                return;
            }

            var state = recovery?.Rebuilt == true
                ? "RECOVERED"
                : result.Written
                ? "ACTIVE"
                : result.Diagnostic?.Contains("interval", StringComparison.OrdinalIgnoreCase) == true
                    ? "SKIPPED"
                    : result.Diagnostic?.Contains("numeric", StringComparison.OrdinalIgnoreCase) == true
                        ? "NO DATA"
                        : "ERROR";
            Dispatcher.UIThread.Post(() =>
            {
                if (!IsDisposed)
                {
                    PersistentHistoryState = state;
                    if (recovery?.Rebuilt == true)
                    {
                        HistoryMaintenanceState = "RECOVERED";
                        HistoryMaintenanceDetail = recovery.PreservedDatabasePath ?? recovery.Diagnostic;
                    }
                    if (result.Written && (IsHistoryPage || PersistentHistorySensors.Count == 0))
                    {
                        var refreshCatalog = PersistentHistorySensors.Count == 0 ||
                            DateTimeOffset.UtcNow - _lastHistoryCatalogRefresh > TimeSpan.FromMinutes(1);
                        _ = RefreshPersistentHistoryViewAsync(refreshCatalog);
                    }
                }
            });
        }
        catch (OperationCanceledException) when (_samplingCancellation.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        finally
        {
            Volatile.Write(ref _historyWriteInProgress, 0);
        }
    }

    private async Task RefreshPersistentHistoryViewAsync(bool refreshCatalog, bool userRequested = false)
    {
        if (IsDisposed)
        {
            return;
        }

        var version = userRequested
            ? Interlocked.Increment(ref _historyRefreshVersion)
            : Volatile.Read(ref _historyRefreshVersion);
        var entered = false;
        try
        {
            entered = await _historyRefreshGate.WaitAsync(userRequested ? Timeout.Infinite : 0, _samplingCancellation.Token)
                .ConfigureAwait(false);
            if (!entered || version != Volatile.Read(ref _historyRefreshVersion))
            {
                return;
            }

            var favoriteSnapshot = new HashSet<string>(_favoriteSensorIds, StringComparer.Ordinal);
            var sensorItems = PersistentHistorySensors;
            if (refreshCatalog || sensorItems.Count == 0)
            {
                var aliases = new Dictionary<string, string>(_sensorAliases, StringComparer.Ordinal);
                var catalog = await Task.Run(
                        () => _persistentHistoryStore.ListSensorsAsync(cancellationToken: _samplingCancellation.Token),
                        _samplingCancellation.Token)
                    .ConfigureAwait(false);
                sensorItems = catalog
                    .Select(sensor => PersistentHistorySensorItemViewModel.From(sensor, aliases, IsEnglishLanguage))
                    .OrderByDescending(sensor => favoriteSnapshot.Contains(sensor.Id))
                    .ThenBy(static sensor => sensor.DeviceName, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(static sensor => sensor.DisplayName, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                _lastHistoryCatalogRefresh = DateTimeOffset.UtcNow;
            }

            var previousId = SelectedPersistentHistorySensor?.Id;
            var selected = sensorItems.FirstOrDefault(sensor =>
                    string.Equals(sensor.Id, previousId, StringComparison.Ordinal)) ??
                sensorItems.FirstOrDefault(sensor =>
                    string.Equals(sensor.Id, CpuUtilizationSensorId, StringComparison.Ordinal)) ??
                sensorItems.FirstOrDefault(sensor => favoriteSnapshot.Contains(sensor.Id)) ??
                sensorItems.FirstOrDefault();
            if (selected is null)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (version != Volatile.Read(ref _historyRefreshVersion)) return;
                    PersistentHistorySensors = sensorItems;
                    SelectedPersistentHistorySensor = null;
                    PersistentHistoryTrendPoints = Array.Empty<Point>();
                    PersistentHistoryPointCountText = IsEnglishLanguage ? "0 POINTS" : "采样 0 点";
                    PersistentHistoryMinimumText = "--";
                    PersistentHistoryMaximumText = "--";
                    PersistentHistoryAverageText = "--";
                    PersistentHistoryYAxisMaxText = "--";
                    PersistentHistoryYAxisMidText = "--";
                    PersistentHistoryYAxisMinText = "--";
                    PersistentHistorySeriesStatus = IsEnglishLanguage
                        ? "NO STORED SENSORS"
                        : "暂无已存储传感器";
                });
                return;
            }

            var (from, to) = GetHistoryInterval();
            var usesHourlyAggregation = to - from > TelemetryHistoryStore.RawRetention;
            var points = await Task.Run(
                    () => _persistentHistoryStore.ReadSeriesAsync(
                        selected.Id, from, to, cancellationToken: _samplingCancellation.Token),
                    _samplingCancellation.Token)
                .ConfigureAwait(false);
            var graph = ToPersistentHistoryPoints(points, from, to, out var minimum, out var maximum);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (version != Volatile.Read(ref _historyRefreshVersion)) return;
                PersistentHistorySensors = sensorItems;
                SelectedPersistentHistorySensor = selected;
                PersistentHistoryTrendPoints = graph;
                PersistentHistoryPointCountText = IsEnglishLanguage
                    ? $"{points.Count} POINTS"
                    : $"采样 {points.Count} 点";
                PersistentHistoryMinimumText = minimum is null
                    ? (IsEnglishLanguage ? "MIN --" : "最低 --")
                    : $"{(IsEnglishLanguage ? "MIN" : "最低")} {FormatPersistentHistoryValue(minimum.Value, selected.UnitText)}";
                PersistentHistoryMaximumText = maximum is null
                    ? (IsEnglishLanguage ? "MAX --" : "最高 --")
                    : $"{(IsEnglishLanguage ? "MAX" : "最高")} {FormatPersistentHistoryValue(maximum.Value, selected.UnitText)}";
                var validValues = points
                    .Where(static p => p.Quality is SensorQuality.Good or SensorQuality.Estimated && double.IsFinite(p.Value))
                    .Select(static p => p.Value)
                    .ToArray();
                PersistentHistoryAverageText = validValues.Length == 0
                    ? (IsEnglishLanguage ? "AVG --" : "均值 --")
                    : $"{(IsEnglishLanguage ? "AVG" : "均值")} {FormatPersistentHistoryValue(validValues.Average(), selected.UnitText)}";
                PersistentHistoryYAxisMaxText = maximum is null
                    ? "--"
                    : FormatPersistentHistoryValue(maximum.Value, selected.UnitText);
                PersistentHistoryYAxisMidText = minimum is not null && maximum is not null
                    ? FormatPersistentHistoryValue((minimum.Value + maximum.Value) / 2d, selected.UnitText)
                    : "--";
                PersistentHistoryYAxisMinText = minimum is null
                    ? "--"
                    : FormatPersistentHistoryValue(minimum.Value, selected.UnitText);
                PersistentHistoryStartText = from.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
                PersistentHistoryEndText = to.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
                var sparseStartHint = string.Empty;
                if (points.Count > 0 && points[0].CapturedAt > from + TimeSpan.FromTicks((to - from).Ticks / 3))
                {
                    var firstTime = points[0].CapturedAt.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);
                    sparseStartHint = IsEnglishLanguage ? $" · started {firstTime}" : $" · 有效记录始于 {firstTime}";
                }
                PersistentHistorySeriesStatus = points.Count == 0
                    ? (IsEnglishLanguage ? "No data in range" : "所选范围暂无数据")
                    : IsEnglishLanguage
                        ? (usesHourlyAggregation ? $"Hourly Avg{sparseStartHint}" : $"Raw Samples{sparseStartHint}")
                        : (usesHourlyAggregation ? $"按小时均值{sparseStartHint}" : $"原始采样{sparseStartHint}");
                OnPropertyChanged(nameof(PersistentHistorySpanSummaryText));
            });
        }
        catch (OperationCanceledException) when (_samplingCancellation.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or NotSupportedException
            or Microsoft.Data.Sqlite.SqliteException)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (version != Volatile.Read(ref _historyRefreshVersion)) return;
                PersistentHistoryTrendPoints = Array.Empty<Point>();
                PersistentHistorySeriesStatus = IsEnglishLanguage
                    ? $"HISTORY QUERY FAILED · {exception.GetType().Name}"
                    : $"历史查询失败 · {exception.GetType().Name}";
            });
        }
        finally
        {
            if (entered) _historyRefreshGate.Release();
        }
    }

    private async Task PersistAlertEventAsync(TelemetryAlertEvent alertEvent)
    {
        try
        {
            // Microsoft.Data.Sqlite executes synchronously; offload off the UI thread like snapshot persistence.
            await Task.Run(
                    () => _persistentHistoryStore.AppendAlertEventAsync(alertEvent, _samplingCancellation.Token),
                    _samplingCancellation.Token)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or NotSupportedException
            or ArgumentException
            or ObjectDisposedException
            or Microsoft.Data.Sqlite.SqliteException)
        {
            // Event persistence failure must not affect live alert evaluation.
        }
        catch (OperationCanceledException) when (_samplingCancellation.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    private async Task LoadPersistentAlertEventsAsync()
    {
        if (Interlocked.CompareExchange(ref _persistentAlertEventsLoadState, 1, 0) != 0)
        {
            return;
        }

        try
        {
            var events = await Task.Run(
                    () => _persistentHistoryStore.ReadAlertEventsAsync(
                        RecentEventCapacity, _samplingCancellation.Token),
                    _samplingCancellation.Token)
                .ConfigureAwait(false);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                var loaded = events.Select(alertEvent => new AlertEventItemViewModel(
                    alertEvent.CapturedAt.ToLocalTime().ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    alertEvent.Severity,
                    LocalizeKnownAlertMessage(alertEvent.Message),
                    alertEvent.CapturedAt,
                    alertEvent.SensorId,
                    IsEnglish: IsEnglishLanguage));
                var newest = AlertEventItemViewModel.MergeRecent(
                    _recentAlertEvents.Reverse(), loaded, RecentEventCapacity);
                _recentAlertEvents.Clear();
                foreach (var item in newest.Reverse())
                {
                    _recentAlertEvents.Enqueue(item);
                }

                RecentAlertEventsView = newest;
            });
            Volatile.Write(ref _persistentAlertEventsLoadState, 2);
        }
        catch (OperationCanceledException) when (_samplingCancellation.IsCancellationRequested)
        {
            Volatile.Write(ref _persistentAlertEventsLoadState, 0);
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or NotSupportedException
            or Microsoft.Data.Sqlite.SqliteException)
        {
            Volatile.Write(ref _persistentAlertEventsLoadState, 0);
        }
    }

    private static ProviderHealth AggregateProviderHealth(
        IReadOnlyCollection<ProviderStatus> providers)
    {
        var coreProviders = providers
            .Where(static provider =>
                !string.Equals(provider.ProviderId, LibreHardwareMonitorLoopbackProvider.ProviderId, StringComparison.Ordinal) &&
                !string.Equals(provider.ProviderId, LiquidctlExternalProvider.ProviderId, StringComparison.Ordinal) &&
                !string.Equals(provider.ProviderId, RuntimeLibreHardwareMonitorProvider.ProviderId, StringComparison.Ordinal) &&
                !string.Equals(provider.ProviderId, RuntimeLenovoLegionTelemetryProvider.ProviderId, StringComparison.Ordinal) &&
                !string.Equals(provider.ProviderId, RuntimeStorageHealthTelemetryProvider.ProviderId, StringComparison.Ordinal))
            .ToArray();
        if (coreProviders.Length == 0 ||
            coreProviders.All(static provider => provider.Health == ProviderHealth.Unavailable))
        {
            return ProviderHealth.Unavailable;
        }

        return coreProviders.All(static provider => provider.Health == ProviderHealth.Healthy)
            ? ProviderHealth.Healthy
            : ProviderHealth.Degraded;
    }

    private static bool IsOptionalSupplementalReading(string sensorId) =>
        sensorId.StartsWith(LibreHardwareMonitorLoopbackProvider.ProviderId + "/", StringComparison.Ordinal) ||
        sensorId.StartsWith(LiquidctlExternalProvider.ProviderId + "/", StringComparison.Ordinal) ||
        sensorId.StartsWith(RuntimeLibreHardwareMonitorProvider.ProviderId + "/", StringComparison.Ordinal) ||
        sensorId.StartsWith(RuntimeLenovoLegionTelemetryProvider.ProviderId + "/", StringComparison.Ordinal) ||
        sensorId.StartsWith(RuntimeStorageHealthTelemetryProvider.ProviderId + "/", StringComparison.Ordinal);

    private string FormatHistorySpan()
    {
        if (_historySamples.Count == 0)
        {
            return "WAITING FOR DATA";
        }

        var first = _historySamples.Peek().CapturedAt;
        var last = (_lastHistorySample ?? _historySamples.Last()).CapturedAt;
        var seconds = Math.Max(0, (int)Math.Round((last - first).TotalSeconds));
        return $"{seconds / 60:00}:{seconds % 60:00} IN MEMORY / MAX {HistoryMaximumClockText}";
    }

    private string FormatTelemetryGap()
    {
        if (LastTelemetryGap < TimeSpan.FromMinutes(1))
        {
            return $"{Math.Max(1, Math.Round(LastTelemetryGap.TotalSeconds)):0} s";
        }

        if (LastTelemetryGap < TimeSpan.FromHours(1))
        {
            return $"{LastTelemetryGap.TotalMinutes:0.#} min";
        }

        return $"{LastTelemetryGap.TotalHours:0.#} h";
    }

    private void NotifyRuntimeHistoryProperties()
    {
        OnPropertyChanged(nameof(SamplingIntervalRuntimeText));
        OnPropertyChanged(nameof(SamplingHeaderText));
        OnPropertyChanged(nameof(HistoryCapacityRuntimeText));
        OnPropertyChanged(nameof(HistoryMaximumClockText));
        OnPropertyChanged(nameof(OverviewHistoryKickerText));
        OnPropertyChanged(nameof(PerformanceHistoryKickerText));
        OnPropertyChanged(nameof(HistoryPageKickerText));
        OnPropertyChanged(nameof(HistoryStartLabelText));
        OnPropertyChanged(nameof(HistoryWindowStatusText));
        OnPropertyChanged(nameof(HistorySpanText));
    }

    private void TrimHistoryBuffers()
    {
        var capacity = RetainedHistoryCapacity;
        TrimQueue(_cpuHistory, capacity);
        TrimQueue(_gpuHistory, capacity);
        TrimQueue(_cpuTemperatureHistory, capacity);
        TrimQueue(_gpuTemperatureHistory, capacity);
        TrimQueue(_memoryHistory, capacity);
        TrimQueue(_storageActivityHistory, capacity);
        TrimQueue(_storageReadHistory, capacity);
        TrimQueue(_storageWriteHistory, capacity);
        TrimQueue(_networkReceiveHistory, capacity);
        TrimQueue(_networkTransmitHistory, capacity);
        TrimQueue(_snapshotHistory, Math.Min(capacity, MaximumRetainedSnapshots));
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
        NotifyRuntimeHistoryProperties();
    }

    private void SavePreferences()
    {
        var result = _preferencesStore.Save(CreateCurrentPreferences());
        SettingsPersistenceState = result.Saved ? "SAVED" : "ERROR";
    }

    private DashboardUserPreferences CreateCurrentPreferences() => new(
            DashboardUserPreferences.CurrentSchemaVersion,
            Text.Language == UiLanguage.English ? "English" : "Chinese",
            _runtimeSettings.SamplingInterval.TotalSeconds,
            (int)_runtimeSettings.HistoryWindow.TotalMinutes,
            IsSimulationFallbackEnabled,
            MinimizeToTrayEnabled,
            DesktopNotificationsEnabled,
            StartWithWindowsEnabled,
            AgentIpcEnabled,
            MinimizeToTrayDecisionRemembered,
            SelectedTheme,
            int.Parse(SelectedLiveLoadRange, CultureInfo.InvariantCulture),
            CaptureGameHudPreferences(),
            SelectedMetricMotionProfile,
            CaptureQuickOverviewPreferences(),
            _gameHudProfiles,
            PersistentHistoryRetentionDays,
            UseLightweightDaemon);

    private ConfigurationBackup CaptureConfigurationBackup() => new(
        ConfigurationBackup.CurrentSchemaVersion,
        DateTimeOffset.UtcNow,
        CreateCurrentPreferences(),
        new SensorCatalogPreferences(
            SensorCatalogPreferences.CurrentSchemaVersion,
            _favoriteSensorIds.Order(StringComparer.Ordinal).ToArray(),
            new Dictionary<string, string>(_sensorAliases, StringComparer.Ordinal)),
        new SensorAlertRuleSet(
            SensorAlertRuleSet.CurrentSchemaVersion,
            _alertRules.Values.OrderBy(static rule => rule.SensorId, StringComparer.Ordinal).ToArray()));

    private void ApplyConfigurationBackup(ConfigurationBackup backup, bool preserveLocalIntegration = false)
    {
        if (!ConfigurationBackup.TryNormalize(backup, out var normalized))
        {
            throw new InvalidDataException("Configuration backup validation failed.");
        }

        var preferences = normalized.Preferences;
        _runtimeSettings.SetSamplingInterval(TimeSpan.FromSeconds(preferences.SamplingIntervalSeconds));
        _runtimeSettings.SetHistoryWindow(TimeSpan.FromMinutes(preferences.HistoryWindowMinutes));
        SelectedSamplingInterval = preferences.SamplingIntervalSeconds.ToString("0.##", CultureInfo.InvariantCulture);
        SelectedHistoryWindow = preferences.HistoryWindowMinutes.ToString(CultureInfo.InvariantCulture);
        SelectedLiveLoadRange = preferences.LiveLoadRangeMinutes.ToString(CultureInfo.InvariantCulture);
        Text.SetLanguage(preferences.Language == "English" ? UiLanguage.English : UiLanguage.Chinese);
        NotifyLanguageChanged();
        SelectedTheme = preferences.Theme;
        SelectedMetricMotionProfile = preferences.MetricMotionProfile;
        _simulatedProvider.SetEnabled(preferences.SimulationFallbackEnabled);
        _simulatedProvider.SetScenario(SimulatedHardwareScenario.Normal);
        SelectedTelemetryMode = preferences.SimulationFallbackEnabled ? "MixedDemo" : "RealOnly";
        SelectedSimulationScenario = SimulatedHardwareScenario.Normal.ToString();
        SelectedPreviewProfile = "Balanced";
        MinimizeToTrayEnabled = preferences.MinimizeToTrayEnabled;
        MinimizeToTrayDecisionRemembered = preferences.MinimizeToTrayDecisionRemembered;
        DesktopNotificationsEnabled = preferences.DesktopNotificationsEnabled;
        DesktopNotificationsPaused = false;
        ApplyGameHudPreferences((preferences.GameOverlay ?? GameOverlayPreferences.Default).Normalize());
        LoadGameHudProfiles(preferences.GameHudProfiles);
        ApplyQuickOverviewPreferences((preferences.QuickOverview ?? QuickOverviewPreferences.Default).Normalize());

        // A restore is explicit user intent, so it also reconciles the current-user
        // startup registration. Agent mode remains restart-gated by design.
        UseLightweightDaemon = preferences.UseLightweightDaemon && OperatingSystem.IsWindows();
        if (!preserveLocalIntegration && _startupRegistrationService.IsSupported)
        {
            var startup = _startupRegistrationService is StartupRegistrationService concrete
                ? concrete.SetEnabled(preferences.StartWithWindowsEnabled, UseLightweightDaemon)
                : _startupRegistrationService.SetEnabled(preferences.StartWithWindowsEnabled);
            StartWithWindowsEnabled = startup.Succeeded && preferences.StartWithWindowsEnabled;
            DesktopIntegrationState = startup.Succeeded ? "SAVED" : "ERROR";
        }
        else if (!preserveLocalIntegration)
        {
            StartWithWindowsEnabled = false;
            DesktopIntegrationState = "UNSUPPORTED";
        }

        if (!preserveLocalIntegration)
        {
            AgentIpcEnabled = preferences.AgentIpcEnabled && IsAgentIpcSupported;
            AgentConnectionState = AgentIpcEnabled ? "RESTART REQUIRED" : "LOCAL";
        }

        _favoriteSensorIds.Clear();
        foreach (var id in normalized.SensorCatalog.FavoriteSensorIds)
        {
            _favoriteSensorIds.Add(id);
        }

        _sensorAliases.Clear();
        foreach (var (id, alias) in normalized.SensorCatalog.SensorAliases)
        {
            _sensorAliases[id] = alias;
        }

        _alertRules.Clear();
        foreach (var rule in normalized.AlertRules.Rules)
        {
            _alertRules[rule.SensorId] = rule;
        }

        foreach (var sensor in AllSensorReadings)
        {
            sensor.IsFavorite = _favoriteSensorIds.Contains(sensor.Id);
            sensor.AliasText = _sensorAliases.GetValueOrDefault(sensor.Id, string.Empty);
        }

        OnPropertyChanged(nameof(FavoriteSensorCountText));
        OnPropertyChanged(nameof(FavoriteSensorReadings));
        OnPropertyChanged(nameof(PinnedFavoriteSensors));
        OnPropertyChanged(nameof(HasPinnedFavorites));
        OnPropertyChanged(nameof(HasNoPinnedFavorites));
        UpdateSensorFilter();
        LoadAlertRuleEditor(SelectedPersistentHistorySensor);
        NotifyAlertRuleProperties();
        TrimHistoryBuffers();
        SavePreferences();
        SaveSensorCatalogPreferences();
        SaveAlertRules();
    }

    private void RaiseDesktopAlertNotification(SensorAlertTransition transition)
    {
        if (!double.IsFinite(transition.Value) ||
            transition.PreviousWasAcknowledged ||
            !DesktopNotificationsEnabled ||
            DesktopNotificationsPaused)
        {
            return;
        }

        var isRecovery = transition.CurrentSeverity == SensorAlertSeverity.None;
        var severity = transition.CurrentSeverity switch
        {
            SensorAlertSeverity.Critical => DesktopAlertNotificationSeverity.Critical,
            SensorAlertSeverity.Warning => DesktopAlertNotificationSeverity.Warning,
            _ => DesktopAlertNotificationSeverity.Information,
        };
        var title = isRecovery
            ? IsEnglishLanguage ? "Hardware alert recovered" : "硬件告警已恢复"
            : IsEnglishLanguage ? "Hardware alert" : "硬件告警";
        RaiseDesktopAlertNotification(
            transition.SensorId,
            title,
            FormatCustomAlertTransition(transition),
            severity,
            transition.CapturedAt,
            isRecovery);
    }

    private void RaiseDesktopAlertNotification(
        string sensorId,
        string title,
        string message,
        DesktopAlertNotificationSeverity severity,
        DateTimeOffset capturedAt,
        bool isRecovery)
    {
        if (!DesktopNotificationsEnabled || DesktopNotificationsPaused)
        {
            return;
        }

        AlertNotificationRequested?.Invoke(
            this,
            new DesktopAlertNotification(
                sensorId,
                title,
                message,
                severity,
                capturedAt,
                isRecovery));
    }

    private void SaveSensorCatalogPreferences()
    {
        var result = _sensorCatalogPreferencesStore.Save(new SensorCatalogPreferences(
            SensorCatalogPreferences.CurrentSchemaVersion,
            _favoriteSensorIds.Order(StringComparer.Ordinal).ToArray(),
            new Dictionary<string, string>(_sensorAliases, StringComparer.Ordinal)));
        SensorCatalogPersistenceState = result.Saved ? "SAVED" : "ERROR";
    }

    private void LoadAlertRuleEditor(PersistentHistorySensorItemViewModel? sensor)
    {
        if (sensor is null)
        {
            AlertRuleEditorState = "NO SENSOR";
            return;
        }

        if (_alertRules.TryGetValue(sensor.Id, out var rule))
        {
            AlertRuleDirection = rule.Direction == SensorAlertDirection.Below ? "Below" : "Above";
            AlertRuleWarningThreshold = rule.WarningThreshold.ToString("0.###", CultureInfo.InvariantCulture);
            AlertRuleCriticalThreshold = rule.CriticalThreshold.ToString("0.###", CultureInfo.InvariantCulture);
            AlertRuleDurationSeconds = rule.DurationSeconds.ToString(CultureInfo.InvariantCulture);
            AlertRuleRecoveryHysteresis = rule.RecoveryHysteresis.ToString("0.###", CultureInfo.InvariantCulture);
            AlertRuleEnabled = rule.Enabled;
            AlertRuleEditorState = "LOADED";
        }
        else
        {
            var defaults = DefaultAlertThresholds(sensor.Unit);
            AlertRuleDirection = defaults.Direction == SensorAlertDirection.Below ? "Below" : "Above";
            AlertRuleWarningThreshold = defaults.Warning.ToString("0.###", CultureInfo.InvariantCulture);
            AlertRuleCriticalThreshold = defaults.Critical.ToString("0.###", CultureInfo.InvariantCulture);
            AlertRuleDurationSeconds = "5";
            AlertRuleRecoveryHysteresis = defaults.Hysteresis.ToString("0.###", CultureInfo.InvariantCulture);
            AlertRuleEnabled = true;
            AlertRuleEditorState = "READY";
        }

        NotifyAlertRuleProperties();
    }

    private void SaveAlertRules()
    {
        var result = _alertRuleStore.Save(new SensorAlertRuleSet(
            SensorAlertRuleSet.CurrentSchemaVersion,
            _alertRules.Values.OrderBy(static rule => rule.SensorId, StringComparer.Ordinal).ToArray()));
        AlertRulesPersistenceState = result.Saved ? "SAVED" : "ERROR";
    }

    private void NotifyAlertRuleProperties()
    {
        OnPropertyChanged(nameof(AlertRuleCountText));
        OnPropertyChanged(nameof(ActiveCustomAlertCountText));
        OnPropertyChanged(nameof(AlertRuleMuteText));
        OnPropertyChanged(nameof(AlertRuleTargetText));
        OnPropertyChanged(nameof(AlertRuleUnitText));
        OnPropertyChanged(nameof(AlertWarningThresholdLabelText));
        OnPropertyChanged(nameof(AlertCriticalThresholdLabelText));
        OnPropertyChanged(nameof(AlertHysteresisLabelText));
        OnPropertyChanged(nameof(AlertRuleEditorStatusText));
        OnPropertyChanged(nameof(AlertRulesPersistenceText));
        OnPropertyChanged(nameof(HasAlertRuleStatusSummary));
        OnPropertyChanged(nameof(CustomAlertRulesSettingSummaryText));
        NotifySavedAlertRulesChanged();
    }

    private static bool TryParseFinite(string value, out double parsed) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) &&
        double.IsFinite(parsed);

    private static (SensorAlertDirection Direction, double Warning, double Critical, double Hysteresis)
        DefaultAlertThresholds(SensorUnit unit) => unit switch
        {
            SensorUnit.RevolutionsPerMinute => (SensorAlertDirection.Below, 500d, 100d, 100d),
            SensorUnit.Percent => (SensorAlertDirection.Above, 80d, 95d, 5d),
            SensorUnit.Celsius => (SensorAlertDirection.Above, 80d, 90d, 2d),
            SensorUnit.Watt => (SensorAlertDirection.Above, 250d, 300d, 10d),
            _ => (SensorAlertDirection.Above, 80d, 90d, 2d),
        };

    private static void EnqueueCapped<T>(Queue<T> queue, T item, int capacity)
    {
        queue.Enqueue(item);
        TrimQueue(queue, capacity);
    }

    private static void TrimQueue<T>(Queue<T> queue, int capacity)
    {
        while (queue.Count > capacity)
        {
            queue.Dequeue();
        }
    }

    private double? CurrentSnapshotValue(HardwareSnapshot snapshot, string sensorId) => IsCurrentReading(sensorId)
        ? ReadingValue(snapshot, sensorId)
        : null;

    private sealed record HistorySample(
        DateTimeOffset CapturedAt,
        double? CpuUtilization,
        double? GpuUtilization,
        double? MemoryUtilization,
        double? StorageActivity,
        double? StorageReadBytesPerSecond,
        double? StorageWriteBytesPerSecond,
        double? NetworkReceiveBytesPerSecond,
        double? NetworkTransmitBytesPerSecond,
        bool StartsSegment);

    private sealed record BuiltInAlert(string Id, string State, string Message);

}
