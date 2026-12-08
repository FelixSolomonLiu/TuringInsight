// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.UI.ViewModels;

public partial class MainViewModel
{
    private const string HistoryInputFormat = "yyyy-MM-dd HH:mm";
    private static readonly TimeSpan MinimumHistoryRange = TimeSpan.FromMinutes(1);
    private readonly SemaphoreSlim _historyRefreshGate = new(1, 1);
    private int _historyRefreshVersion;
    private HistoryInterval? _historyInterval;
    private string _lastLiveHistoryRange = "1H";

    [ObservableProperty] private string _historyFromLocal = string.Empty;
    [ObservableProperty] private string _historyToLocal = string.Empty;
    [ObservableProperty] private string _historyRangeError = string.Empty;
    [ObservableProperty] private AlertEventItemViewModel? _historyFocusAlert;
    [ObservableProperty] private GameSessionSummary? _lastGameSession;
    [ObservableProperty] private string _gameSessionExportStatus = string.Empty;

    public bool HasHistoryRangeError => !string.IsNullOrWhiteSpace(HistoryRangeError);
    public bool HasGameSessionExportStatus => !string.IsNullOrWhiteSpace(GameSessionExportStatus);
    partial void OnHistoryRangeErrorChanged(string value) => OnPropertyChanged(nameof(HasHistoryRangeError));
    partial void OnGameSessionExportStatusChanged(string value) => OnPropertyChanged(nameof(HasGameSessionExportStatus));

    public bool HasLastGameSession => LastGameSession is not null;

    public string GameSessionSummaryText => LastGameSession is { } session
        ? $"{session.ProcessName} · {session.StartedAt.ToLocalTime():MM-dd HH:mm}–{session.EndedAt.ToLocalTime():HH:mm} · " +
          $"{Text.Get("GameSessionMeanFps")} {session.MeanFpsSample?.ToString("0.0", CultureInfo.InvariantCulture) ?? "—"}"
        : Text.Get("GameSessionEmpty");

    partial void OnLastGameSessionChanged(GameSessionSummary? value)
    {
        OnPropertyChanged(nameof(GameSessionSummaryText));
        OnPropertyChanged(nameof(HasLastGameSession));
        GameSessionExportStatus = string.Empty;
    }

    [RelayCommand]
    private async Task ExportGameSessionAsync()
    {
        if (LastGameSession is not { } session)
        {
            return;
        }

        try
        {
            var token = _samplingCancellation.Token;
            var alerts = await _persistentHistoryStore.ReadAlertEventsAsync(1000, token,
                session.StartedAt, session.EndedAt).ConfigureAwait(true);
            GameSessionExportStatus = await _historyExporter.ExportGameSessionAsync(session, alerts, token)
                .ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (_samplingCancellation.IsCancellationRequested)
        {
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            GameSessionExportStatus = $"{Text.Get("GameSessionExportFailed")} · {error.GetType().Name}";
        }
    }

    private sealed record HistoryInterval(DateTimeOffset From, DateTimeOffset To);

    private HistoryInterval GetHistoryInterval()
    {
        var now = DateTimeOffset.UtcNow;
        return _historyInterval ?? new HistoryInterval(now - PersistentHistoryRange(SelectedPersistentHistoryRange), now);
    }

    private void SetHistoryInterval(DateTimeOffset from, DateTimeOffset to)
    {
        var earliest = DateTimeOffset.UtcNow - TelemetryHistoryStore.DefaultRetention;
        if (from < earliest)
        {
            var span = to - from;
            from = earliest;
            to = from + span;
        }
        _historyInterval = new HistoryInterval(from, to);
        HistoryFromLocal = from.ToLocalTime().ToString(HistoryInputFormat, CultureInfo.InvariantCulture);
        HistoryToLocal = to.ToLocalTime().ToString(HistoryInputFormat, CultureInfo.InvariantCulture);
        HistoryRangeError = string.Empty;
        if (SelectedPersistentHistoryRange == "CUSTOM")
        {
            _ = RefreshPersistentHistoryViewAsync(refreshCatalog: false, userRequested: true);
        }
        else
        {
            SelectedPersistentHistoryRange = "CUSTOM";
        }
    }

    [RelayCommand]
    private void ApplyHistoryInterval()
    {
        var now = DateTimeOffset.UtcNow;
        var validStart = DateTimeOffset.TryParseExact(HistoryFromLocal, HistoryInputFormat,
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var from);
        var validEnd = DateTimeOffset.TryParseExact(HistoryToLocal, HistoryInputFormat,
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var to);
        if (!validStart || !validEnd || to - from < MinimumHistoryRange ||
            from < now - TelemetryHistoryStore.DefaultRetention || to > now)
        {
            HistoryRangeError = Text.Get("HistoryIntervalError");
            return;
        }

        SetHistoryInterval(from, to);
    }

    [RelayCommand]
    private void NavigateHistoryTimeline(string? action)
    {
        var interval = GetHistoryInterval();
        var now = DateTimeOffset.UtcNow;
        var duration = interval.To - interval.From;
        var from = interval.From;
        var to = interval.To;
        switch (action)
        {
            case "Earlier":
                from -= duration / 2;
                to -= duration / 2;
                break;
            case "Later":
                to = interval.To + duration / 2;
                if (to > now) to = now;
                from = to - duration;
                break;
            case "ZoomIn":
            case "ZoomOut":
                var newTicks = Math.Clamp(action == "ZoomIn" ? duration.Ticks / 2 : duration.Ticks * 2,
                    MinimumHistoryRange.Ticks, TelemetryHistoryStore.DefaultRetention.Ticks);
                var span = TimeSpan.FromTicks(newTicks);
                to = interval.From + duration / 2 + span / 2;
                if (to > now) to = now;
                from = to - span;
                break;
            case "Live":
                _historyInterval = null;
                HistoryRangeError = string.Empty;
                if (SelectedPersistentHistoryRange == _lastLiveHistoryRange)
                {
                    _ = RefreshPersistentHistoryViewAsync(refreshCatalog: false, userRequested: true);
                }
                else
                {
                    SelectedPersistentHistoryRange = _lastLiveHistoryRange;
                }
                return;
            default:
                return;
        }
        SetHistoryInterval(from, to);
    }

    [RelayCommand]
    private void JumpToHistoryAlert()
    {
        if (HistoryFocusAlert?.CapturedAt is not { } capturedAt)
        {
            return;
        }

        if (HistoryFocusAlert.SensorId is { } sensorId &&
            PersistentHistorySensors.FirstOrDefault(sensor => sensor.Id == sensorId) is { } sensor)
        {
            SelectedPersistentHistorySensor = sensor;
        }
        var end = capturedAt.AddMinutes(5);
        if (end > DateTimeOffset.UtcNow) end = DateTimeOffset.UtcNow;
        SetHistoryInterval(end.AddMinutes(-10), end);
    }
}
