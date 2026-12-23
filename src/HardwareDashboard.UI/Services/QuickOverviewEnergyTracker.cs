// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text.Json;

namespace HardwareDashboard.UI.Services;

public sealed record QuickOverviewEnergySnapshot(
    double? CpuWatts,
    double? GpuWatts,
    double? TotalWatts,
    double SessionWattHours,
    double SessionElapsedSeconds,
    double DailyWattHours,
    double DailyElapsedSeconds,
    DateOnly DailyDate);

/// <summary>
/// Thread-safe trapezoidal energy integrator over real CPU package + GPU board
/// wattage readings. Skips intervals longer than 5 seconds so sleep/resume or
/// debugger pauses never fabricate phantom Wh/kWh consumption.
/// </summary>
public sealed class QuickOverviewEnergyTracker
{
    public const double MaxIntegrationIntervalSeconds = 5d;
    public const double ReferenceYuanPerKwh = 0.60d;
    private static readonly TimeSpan PersistInterval = TimeSpan.FromSeconds(30);

    private readonly object _gate = new();
    private readonly string? _dailyFilePath;
    private readonly TimeProvider _timeProvider;
    private DateTimeOffset? _lastSampleAt;
    private double? _lastTotalWatts;
    private double? _lastCpuWatts;
    private double? _lastGpuWatts;
    private double _sessionWattHours;
    private double _sessionElapsedSeconds;
    private DateOnly _dailyDate;
    private double _dailyWattHours;
    private double _dailyElapsedSeconds;
    private DateTimeOffset _lastPersistedAt = DateTimeOffset.MinValue;
    private bool _dirty;

    public QuickOverviewEnergyTracker(string? dailyFilePath = null, TimeProvider? timeProvider = null)
    {
        _dailyFilePath = dailyFilePath;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _dailyDate = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        LoadDailyUnlocked();
    }

    public static string DefaultDailyFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "TuringInsight",
        "energy-daily.json");

    public QuickOverviewEnergySnapshot RecordSample(
        DateTimeOffset capturedAt,
        double? cpuWatts,
        double? gpuWatts)
    {
        var validCpu = SanitizeWatts(cpuWatts);
        var validGpu = SanitizeWatts(gpuWatts);
        double? totalWatts = validCpu is null && validGpu is null
            ? null
            : (validCpu ?? 0d) + (validGpu ?? 0d);

        bool shouldPersist = false;
        QuickOverviewEnergySnapshot snapshot;

        lock (_gate)
        {
            RolloverDailyIfNeededUnlocked(capturedAt.ToLocalTime());

            if (_lastSampleAt is { } prevAt && _lastTotalWatts is { } prevWatts && totalWatts is { } currWatts)
            {
                var dtSeconds = (capturedAt - prevAt).TotalSeconds;
                if (dtSeconds > 0d && dtSeconds <= MaxIntegrationIntervalSeconds)
                {
                    var deltaWh = (prevWatts + currWatts) * 0.5d * (dtSeconds / 3600d);
                    if (double.IsFinite(deltaWh) && deltaWh >= 0d)
                    {
                        _sessionWattHours += deltaWh;
                        _sessionElapsedSeconds += dtSeconds;
                        _dailyWattHours += deltaWh;
                        _dailyElapsedSeconds += dtSeconds;
                        _dirty = true;
                        if (capturedAt - _lastPersistedAt >= PersistInterval)
                        {
                            shouldPersist = true;
                            _lastPersistedAt = capturedAt;
                        }
                    }
                }
            }

            _lastSampleAt = capturedAt;
            _lastCpuWatts = validCpu;
            _lastGpuWatts = validGpu;
            _lastTotalWatts = totalWatts;

            snapshot = BuildSnapshotUnlocked();
        }

        if (shouldPersist)
        {
            FlushDaily();
        }

        return snapshot;
    }

    public QuickOverviewEnergySnapshot GetSnapshot()
    {
        lock (_gate)
        {
            RolloverDailyIfNeededUnlocked(_timeProvider.GetLocalNow());
            return BuildSnapshotUnlocked();
        }
    }

    public void ResetDaily()
    {
        lock (_gate)
        {
            _dailyDate = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
            _dailyWattHours = 0d;
            _dailyElapsedSeconds = 0d;
            _dirty = true;
        }

        FlushDaily();
    }

    public void FlushDaily()
    {
        if (string.IsNullOrWhiteSpace(_dailyFilePath))
        {
            return;
        }

        DailyEnergyRecord record;
        lock (_gate)
        {
            if (!_dirty)
            {
                return;
            }

            _dirty = false;
            record = new DailyEnergyRecord(
                _dailyDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Math.Round(_dailyWattHours, 6, MidpointRounding.AwayFromZero),
                Math.Round(_dailyElapsedSeconds, 2, MidpointRounding.AwayFromZero));
        }

        try
        {
            var dir = Path.GetDirectoryName(_dailyFilePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var tempPath = _dailyFilePath + ".tmp";
            var json = JsonSerializer.Serialize(record, DailyJsonOptions);
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, _dailyFilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Keep UI telemetry running even if local disk write fails.
        }
    }

    public static string FormatWatts(double? watts) =>
        watts is { } w && double.IsFinite(w) && w >= 0d
            ? $"{w:0} W"
            : "-- W";

    public static string FormatEnergy(double wattHours)
    {
        if (!double.IsFinite(wattHours) || wattHours < 0d)
        {
            return "-- Wh";
        }

        return wattHours >= 1000d
            ? $"{wattHours / 1000d:0.00} kWh"
            : wattHours >= 10d
                ? $"{wattHours:0.0} Wh"
                : wattHours >= 1d
                    ? $"{wattHours:0.00} Wh"
                    : $"{wattHours:0.000} Wh";
    }

    private static double? SanitizeWatts(double? watts) =>
        watts is { } w && double.IsFinite(w) && w is >= 0d and <= 5_000d ? w : null;

    private QuickOverviewEnergySnapshot BuildSnapshotUnlocked() => new(
        _lastCpuWatts,
        _lastGpuWatts,
        _lastTotalWatts,
        _sessionWattHours,
        _sessionElapsedSeconds,
        _dailyWattHours,
        _dailyElapsedSeconds,
        _dailyDate);

    private void RolloverDailyIfNeededUnlocked(DateTimeOffset localTime)
    {
        var today = DateOnly.FromDateTime(localTime.DateTime);
        if (today != _dailyDate)
        {
            _dailyDate = today;
            _dailyWattHours = 0d;
            _dailyElapsedSeconds = 0d;
            _dirty = true;
        }
    }

    private void LoadDailyUnlocked()
    {
        if (string.IsNullOrWhiteSpace(_dailyFilePath) || !File.Exists(_dailyFilePath))
        {
            return;
        }

        try
        {
            var json = File.ReadAllText(_dailyFilePath);
            var record = JsonSerializer.Deserialize<DailyEnergyRecord>(json, DailyJsonOptions);
            if (record is not null &&
                DateOnly.TryParseExact(record.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) &&
                date == _dailyDate &&
                double.IsFinite(record.WattHours) && record.WattHours >= 0d &&
                double.IsFinite(record.ElapsedSeconds) && record.ElapsedSeconds >= 0d)
            {
                _dailyWattHours = record.WattHours;
                _dailyElapsedSeconds = record.ElapsedSeconds;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Ignore malformed local accumulator file and start fresh.
        }
    }

    private sealed record DailyEnergyRecord(string Date, double WattHours, double ElapsedSeconds);

    private static readonly JsonSerializerOptions DailyJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };
}
