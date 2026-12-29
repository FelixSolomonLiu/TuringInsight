// SPDX-License-Identifier: GPL-3.0-or-later

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HardwareDashboard.UI.Services;
using Microsoft.Data.Sqlite;

namespace HardwareDashboard.UI.ViewModels;

public partial class MainViewModel
{
    private readonly TelemetryCoreService _telemetryCore = new();
    [ObservableProperty] private int _persistentHistoryRetentionDays = 30;
    private bool _initializingHistoryRetention;

    public TelemetryCoreService TelemetryCore => _telemetryCore;

    private volatile bool _isTrayColdSleep;
    private volatile bool _isQuickOverviewOpen;

    public void SetTrayColdSleep(bool coldSleep)
    {
        _isTrayColdSleep = coldSleep;
        if (coldSleep)
        {
            while (_snapshotHistory.Count > 5)
            {
                _snapshotHistory.Dequeue();
            }
        }
    }

    public void SetQuickOverviewOpen(bool open) => _isQuickOverviewOpen = open;

    public void SyncFromNativeRing()
    {
        // Reserved hook for ring catch-up on restore; avoid allocating unused ring buffers.
        _ = _telemetryCore.TryReadLatestNativeSnapshot(out _);
    }

    public bool IsHistoryRetention7Days => PersistentHistoryRetentionDays == 7;
    public bool IsHistoryRetention14Days => PersistentHistoryRetentionDays == 14;
    public bool IsHistoryRetention30Days => PersistentHistoryRetentionDays == 30;

    private void InitializeHistoryRetention(int days)
    {
        _initializingHistoryRetention = true;
        try
        {
            var normalized = days is 7 or 14 ? days : 30;
            PersistentHistoryRetentionDays = normalized;
            _persistentHistoryStore.UpdateRetention(TimeSpan.FromDays(normalized));
        }
        finally
        {
            _initializingHistoryRetention = false;
        }
    }

    partial void OnPersistentHistoryRetentionDaysChanged(int value)
    {
        OnPropertyChanged(nameof(IsHistoryRetention7Days));
        OnPropertyChanged(nameof(IsHistoryRetention14Days));
        OnPropertyChanged(nameof(IsHistoryRetention30Days));
        OnPropertyChanged(nameof(PersistentHistoryStatusText));
        if (!_initializingHistoryRetention)
        {
            var normalized = value is 7 or 14 ? value : 30;
            _persistentHistoryStore.UpdateRetention(TimeSpan.FromDays(normalized));
            SavePreferences();
        }
    }

    [RelayCommand]
    private void SelectHistoryRetentionDays(string? daysText)
    {
        if (int.TryParse(daysText, out var days))
        {
            PersistentHistoryRetentionDays = days is 7 or 14 ? days : 30;
        }
    }

    [RelayCommand]
    private async Task CompactHistoryDatabaseAsync()
    {
        if (HistoryMaintenanceBusy)
        {
            return;
        }

        HistoryMaintenanceBusy = true;
        HistoryMaintenanceState = "COMPACTING";
        HistoryMaintenanceDetail = _persistentHistoryStore.FilePath;
        try
        {
            var result = await Task.Run(
                    () => _persistentHistoryStore.CompactAsync(_samplingCancellation.Token),
                    _samplingCancellation.Token)
                .ConfigureAwait(true);
            HistoryMaintenanceState = result.Healthy ? "COMPACTED" : "ERROR";
            HistoryMaintenanceDetail = result.Diagnostic;
            await RefreshPersistentHistoryViewAsync(refreshCatalog: false).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or NotSupportedException
            or SqliteException)
        {
            HistoryMaintenanceState = "ERROR";
            HistoryMaintenanceDetail = exception.GetType().Name;
        }
        catch (OperationCanceledException) when (_samplingCancellation.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        finally
        {
            HistoryMaintenanceBusy = false;
        }
    }
}
