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
    private void UpdateSensorReadings(HardwareSnapshot snapshot)
    {
        var devices = snapshot.Devices.ToDictionary(static device => device.Id, StringComparer.Ordinal);
        var readings = snapshot.Readings.ToDictionary(static reading => reading.SensorId, StringComparer.Ordinal);
        var active = new HashSet<string>(StringComparer.Ordinal);
        var rows = new List<SensorReadingItemViewModel>(snapshot.Sensors.Count);
        foreach (var sensor in snapshot.Sensors)
        {
            if (!devices.TryGetValue(sensor.DeviceId, out var device) || !readings.TryGetValue(sensor.Id, out var reading)) continue;
            active.Add(sensor.Id);
            var favorite = _favoriteSensorIds.Contains(sensor.Id);
            var alias = _sensorAliases.GetValueOrDefault(sensor.Id);
            if (!_sensorItemsById.TryGetValue(sensor.Id, out var item) || !item.MatchesMetadata(sensor, device))
                _sensorItemsById[sensor.Id] = item = SensorReadingItemViewModel.From(sensor, reading, device, favorite, alias);
            else item.UpdateReading(reading, favorite, alias);
            item.SetLanguage(IsEnglishLanguage);
            rows.Add(item);
        }
        foreach (var removed in _sensorItemsById.Keys.Where(id => !active.Contains(id)).ToArray())
            _sensorItemsById.Remove(removed);
        var ordered = rows.OrderByDescending(static item => item.IsFavorite)
            .ThenBy(static item => item.DeviceKind, StringComparer.Ordinal)
            .ThenBy(static item => item.DeviceName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static item => item.SensorName, StringComparer.OrdinalIgnoreCase).ToArray();
        if (!AllSensorReadings.SequenceEqual(ordered)) AllSensorReadings = ordered;
        UpdateSensorFilter();
    }

    private void UpdateSensorFilter()
    {
        var query = SensorSearchText.Trim();
        var visible = AllSensorReadings
            .Where(sensor => !ShowFavoriteSensorsOnly || sensor.IsFavorite)
            .Where(sensor => !ShowSensorIssuesOnly || !sensor.IsGood)
            .Where(sensor => !ShowGoodSensorsOnly || sensor.IsGood)
            .Where(sensor => SelectedSensorTypeFilter == "All" ||
                string.Equals(sensor.SensorKind, SelectedSensorTypeFilter, StringComparison.Ordinal))
            .Where(sensor => SelectedSensorDeviceFilter == "All" ||
                string.Equals(sensor.DeviceKind, SelectedSensorDeviceFilter, StringComparison.Ordinal) ||
                (SelectedSensorDeviceFilter == "COOLINGDEVICE" && sensor.DeviceKind == "FANCONTROLLER"))
            .Where(sensor => string.IsNullOrEmpty(SensorProviderFilter) || string.Equals(sensor.Provider, SensorProviderFilter, StringComparison.OrdinalIgnoreCase))
            .Where(sensor => SensorQualityFilterIndex switch
            {
                1 => sensor.IsGood,
                2 => sensor.IsEstimated,
                3 => sensor.IsStale,
                4 => sensor.IsUnavailable,
                5 => sensor.IsError,
                _ => true,
            })
            .Where(sensor => query.Length == 0 ||
                sensor.SearchIndex.Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(static sensor => sensor.IsFavorite)
            .ThenBy(static sensor => sensor.DeviceKind, StringComparer.Ordinal)
            .ThenBy(static sensor => sensor.DeviceName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static sensor => sensor.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (!VisibleSensorReadings.SequenceEqual(visible)) VisibleSensorReadings = visible;
    }

    private void ApplyAliasToCurrentItems(string sensorId, string alias)
    {
        foreach (var item in AllSensorReadings.Where(item =>
                     string.Equals(item.Id, sensorId, StringComparison.Ordinal)))
        {
            item.AliasText = alias;
        }
    }

    private bool IsCurrentReading(string sensorId) =>
        Volatile.Read(ref _readingQualities).TryGetValue(sensorId, out var quality) &&
        quality is SensorQuality.Good or SensorQuality.Estimated;

    private string PreferredSensorId(
        string preferredSensorId,
        string secondarySensorId,
        string fallbackSensorId) =>
        IsCurrentReading(preferredSensorId)
            ? preferredSensorId
            : IsCurrentReading(secondarySensorId)
                ? secondarySensorId
                : fallbackSensorId;

    private string PreferredSensorId(
        string preferredSensorId,
        string secondarySensorId,
        string tertiarySensorId,
        string fallbackSensorId) =>
        IsCurrentReading(preferredSensorId)
            ? preferredSensorId
            : IsCurrentReading(secondarySensorId)
                ? secondarySensorId
                : IsCurrentReading(tertiarySensorId)
                    ? tertiarySensorId
                    : fallbackSensorId;

    private string FormatIntegerReading(string sensorId, int value, string suffix) =>
        IsCurrentReading(sensorId) ? $"{value}{suffix}" : "--";

    private string FormatPowerReading(string sensorId, double watts) =>
        IsCurrentReading(sensorId) ? FormatMeasuredPower(watts, " W") : "--";

    private static string FormatMeasuredPower(double watts, string suffix)
    {
        if (watts > 0 && watts < 0.01d)
        {
            return $"<0.01{suffix}";
        }

        var format = watts > 0 && watts < 0.5d ? "0.##" : "0";
        return $"{watts.ToString(format, CultureInfo.InvariantCulture)}{suffix}";
    }

    private string FormatDecimalReading(string sensorId, double value, string suffix) =>
        IsCurrentReading(sensorId)
            ? $"{value.ToString("0.0", CultureInfo.InvariantCulture)}{suffix}"
            : "--";

    private string FormatClockReading(string sensorId, double megahertz) =>
        IsCurrentReading(sensorId)
            ? $"{(megahertz / 1_000d).ToString("0.00", CultureInfo.InvariantCulture)} GHz"
            : "-- GHz";

    private string FormatGaugePercentage(string sensorId, double value) =>
        IsCurrentReading(sensorId)
            ? $"{Math.Clamp((int)Math.Round(value, MidpointRounding.AwayFromZero), 0, 100)}%"
            : "--";

    private string FormatGaugeNumber(string sensorId, double value) =>
        IsCurrentReading(sensorId)
            ? Math.Clamp((int)Math.Round(value, MidpointRounding.AwayFromZero), 0, 100)
                .ToString(CultureInfo.InvariantCulture)
            : "--";

    private string FormatGaugeUnit(string sensorId) => IsCurrentReading(sensorId) ? "%" : string.Empty;

    private string FormatByteReading(string sensorId, double value) =>
        IsCurrentReading(sensorId) && value >= 0d
            ? FormatBytes(ToByteCount(value))
            : "--";

    private (string State, string Detail) BuildCpuTemperatureDiagnostics(HardwareSnapshot snapshot)
    {
        var diagnosis = CpuTemperatureDiagnosis.Diagnose(snapshot, _localSensorAccessReadiness, AgentIpcEnabled, AgentConnectionState);
        return (diagnosis.State, diagnosis.Detail);
    }

    private void NotifyReadingDisplayProperties()
    {
        OnPropertyChanged(nameof(CpuUsageText));
        OnPropertyChanged(nameof(CpuGaugeValueText));
        OnPropertyChanged(nameof(QuickOverviewTrendSummaryCpuText));
        OnPropertyChanged(nameof(CpuGaugeNumberText));
        OnPropertyChanged(nameof(CpuGaugeUnitText));
        OnPropertyChanged(nameof(CpuUsageValueText));
        OnPropertyChanged(nameof(CpuUsageUnitText));
        OnPropertyChanged(nameof(CpuUsageSourceText));
        OnPropertyChanged(nameof(CpuTemperatureText));
        OnPropertyChanged(nameof(CpuPowerText));
        OnPropertyChanged(nameof(CpuPowerTooltipText));
        OnPropertyChanged(nameof(IsCpuPowerAvailable));
        OnPropertyChanged(nameof(CpuPowerMeterMaximum));
        OnPropertyChanged(nameof(CpuClockText));
        OnPropertyChanged(nameof(IsCpuClockAvailable));
        OnPropertyChanged(nameof(CpuClockSourceText));
        OnPropertyChanged(nameof(CpuClockTooltipText));
        OnPropertyChanged(nameof(IsCpuCoreLoadAvailable));
        OnPropertyChanged(nameof(CpuCoreLoadText));
        OnPropertyChanged(nameof(CpuCoreLoadTooltipText));
        OnPropertyChanged(nameof(CpuCoolingFanRpmText));
        OnPropertyChanged(nameof(IsCpuCoolingFanRpmAvailable));
        OnPropertyChanged(nameof(OverviewCpuFanMeterValue));
        OnPropertyChanged(nameof(IsOverviewCpuFanMeterAvailable));
        OnPropertyChanged(nameof(ShowQuickOverviewCpuFan));
        OnPropertyChanged(nameof(ShowQuickOverviewCpuCoreLoad));
        OnPropertyChanged(nameof(CpuCoolingFanTooltipText));
        OnPropertyChanged(nameof(CpuTemperatureSourceText));
        OnPropertyChanged(nameof(CpuTemperatureSourceValueText));
        OnPropertyChanged(nameof(CpuTemperatureAvailabilityText));
        OnPropertyChanged(nameof(IsCpuTemperatureAvailable));
        OnPropertyChanged(nameof(LocalSensorAccessStatusText));
        OnPropertyChanged(nameof(LocalSensorAccessDetailText));
        OnPropertyChanged(nameof(CpuPowerSourceValueText));
        OnPropertyChanged(nameof(GpuUsageText));
        OnPropertyChanged(nameof(GpuGaugeValueText));
        OnPropertyChanged(nameof(QuickOverviewTrendSummaryGpuText));
        OnPropertyChanged(nameof(GpuGaugeNumberText));
        OnPropertyChanged(nameof(GpuGaugeUnitText));
        OnPropertyChanged(nameof(GpuUsageValueText));
        OnPropertyChanged(nameof(GpuUsageUnitText));
        OnPropertyChanged(nameof(GpuUsageSourceText));
        OnPropertyChanged(nameof(GpuTemperatureText));
        OnPropertyChanged(nameof(GpuPowerText));
        OnPropertyChanged(nameof(IsGpuPowerAvailable));
        OnPropertyChanged(nameof(ShowQuickOverviewGpuPower));
        OnPropertyChanged(nameof(GpuPowerMeterMaximum));
        OnPropertyChanged(nameof(GpuClockText));
        OnPropertyChanged(nameof(IsGpuClockAvailable));
        OnPropertyChanged(nameof(GpuClockSourceText));
        OnPropertyChanged(nameof(GpuClockTooltipText));
        OnPropertyChanged(nameof(GpuFanText));
        OnPropertyChanged(nameof(GpuFanRpmOnlyText));
        OnPropertyChanged(nameof(IsGpuFanRpmAvailable));
        OnPropertyChanged(nameof(ShowQuickOverviewGpuFan));
        OnPropertyChanged(nameof(GpuFanTooltipText));
        OnPropertyChanged(nameof(GpuSensorSourceText));
        OnPropertyChanged(nameof(IsGpuTemperatureAvailable));
        OnPropertyChanged(nameof(GpuFanSourceText));
        OnPropertyChanged(nameof(GpuFanDutyText));
        OnPropertyChanged(nameof(IsGpuFanPercentAvailable));
        OnPropertyChanged(nameof(GpuMemoryUsageText));
        OnPropertyChanged(nameof(GpuMemoryCompactText));
        OnPropertyChanged(nameof(GpuMemorySourceText));
        OnPropertyChanged(nameof(IsGpuMemoryMeterAvailable));
        OnPropertyChanged(nameof(GpuMemoryMeterMaximum));
        OnPropertyChanged(nameof(MemoryUsageText));
        OnPropertyChanged(nameof(QuickOverviewTrendSummaryMemText));
        OnPropertyChanged(nameof(MemoryTemperatureText));
        OnPropertyChanged(nameof(IsMemoryTemperatureAvailable));
        OnPropertyChanged(nameof(IsMemoryTemperatureUnavailable));
        OnPropertyChanged(nameof(MemoryTemperatureUnavailableText));
        OnPropertyChanged(nameof(MemoryTemperatureSourceText));
        OnPropertyChanged(nameof(MemoryUsageValueText));
        OnPropertyChanged(nameof(MemoryGaugeNumberText));
        OnPropertyChanged(nameof(MemoryGaugeUnitText));
        OnPropertyChanged(nameof(MemoryUsageUnitText));
        OnPropertyChanged(nameof(MemoryUsageSourceText));
        OnPropertyChanged(nameof(MemoryUsedBytesText));
        OnPropertyChanged(nameof(MemoryCapacityUsageText));
        OnPropertyChanged(nameof(MemoryAvailableBytesText));
        OnPropertyChanged(nameof(MemoryCapacityText));
        OnPropertyChanged(nameof(MemoryCommittedText));
        OnPropertyChanged(nameof(MemoryCachedText));
        OnPropertyChanged(nameof(MemoryConfiguredDataRateText));
        OnPropertyChanged(nameof(MemoryConfiguredDataRateSourceText));
        OnPropertyChanged(nameof(MemoryConfiguredDataRateTooltipText));
        OnPropertyChanged(nameof(IsMemoryUsedMeterAvailable));
        OnPropertyChanged(nameof(IsMemoryAvailableMeterAvailable));
        OnPropertyChanged(nameof(IsMemoryCapacityMeterAvailable));
        OnPropertyChanged(nameof(IsMemoryDataRateMeterAvailable));
        OnPropertyChanged(nameof(IsMemoryCommitMeterAvailable));
        OnPropertyChanged(nameof(IsMemoryCacheMeterAvailable));
        OnPropertyChanged(nameof(MemoryCapacityMeterMaximum));
        OnPropertyChanged(nameof(MemoryDataRateMeterMaximum));
        OnPropertyChanged(nameof(MemoryCommitMeterMaximum));
        OnPropertyChanged(nameof(MemoryCacheMeterMaximum));
        OnPropertyChanged(nameof(StorageSummaryText));
        OnPropertyChanged(nameof(StorageTemperatureText));
        OnPropertyChanged(nameof(IsStorageTemperatureAvailable));
        OnPropertyChanged(nameof(StorageSensorSourceText));
        OnPropertyChanged(nameof(StorageActiveText));
        OnPropertyChanged(nameof(QuickOverviewTrendSummaryDiskText));
        OnPropertyChanged(nameof(StorageGaugeNumberText));
        OnPropertyChanged(nameof(StorageGaugeUnitText));
        OnPropertyChanged(nameof(StorageReadText));
        OnPropertyChanged(nameof(StorageWriteText));
        OnPropertyChanged(nameof(TaskbarStorageCompactText));
        OnPropertyChanged(nameof(StorageResponseTimeText));
        OnPropertyChanged(nameof(StorageQueueLengthText));
        OnPropertyChanged(nameof(IsStorageActiveMeterAvailable));
        OnPropertyChanged(nameof(IsStorageReadMeterAvailable));
        OnPropertyChanged(nameof(IsStorageWriteMeterAvailable));
        OnPropertyChanged(nameof(IsStorageResponseTimeAvailable));
        OnPropertyChanged(nameof(IsStorageQueueLengthAvailable));
        OnPropertyChanged(nameof(StorageThroughputMeterMaximum));
        OnPropertyChanged(nameof(NetworkReceiveText));
        OnPropertyChanged(nameof(NetworkTransmitText));
        OnPropertyChanged(nameof(TaskbarNetworkCompactText));
        OnPropertyChanged(nameof(SystemDriveFreeSpaceText));
        OnPropertyChanged(nameof(SystemDriveFreeSpaceValueText));
        OnPropertyChanged(nameof(SystemDriveGaugeNumberText));
        OnPropertyChanged(nameof(SystemDriveGaugeUnitText));
        OnPropertyChanged(nameof(FrontIntakeFanText));
        OnPropertyChanged(nameof(ChassisFanSourceText));
        OnPropertyChanged(nameof(ChassisFanDutyText));
        OnPropertyChanged(nameof(CombinedPowerText));
        OnPropertyChanged(nameof(CombinedPowerSourceText));
        OnPropertyChanged(nameof(CpuThermalMarginText));
        OnPropertyChanged(nameof(GpuThermalMarginText));
        OnPropertyChanged(nameof(ThermalStateText));
        OnPropertyChanged(nameof(IsThermalNormal));
        OnPropertyChanged(nameof(IsThermalElevated));
        OnPropertyChanged(nameof(IsThermalDataMissing));
    }

    private void UpdateSystemUptime()
    {
        var snapshot = SystemUptimeProbe.Capture();
        if (snapshot.KernelUptimeMinutes == _lastSystemUptimeMinutes &&
            snapshot.SignInUptimeMinutes == _lastSessionUptimeMinutes &&
            snapshot.FastStartupEnabled == _fastStartupEnabled)
        {
            return;
        }

        _lastSystemUptimeMinutes = snapshot.KernelUptimeMinutes;
        _lastSessionUptimeMinutes = snapshot.SignInUptimeMinutes;
        _fastStartupEnabled = snapshot.FastStartupEnabled;
        OnPropertyChanged(nameof(SystemUptimeText));
        OnPropertyChanged(nameof(SessionUptimeText));
        OnPropertyChanged(nameof(SystemUptimeExplanationText));
    }

    private static int RoundedReading(HardwareSnapshot snapshot, string sensorId) =>
        (int)Math.Round(ReadingValue(snapshot, sensorId), MidpointRounding.AwayFromZero);

    private static int RoundedDisplay(double value) =>
        (int)Math.Round(value, MidpointRounding.AwayFromZero);

    private void ExpandStorageThroughputMeterMaximum()
    {
        var value = Math.Max(StorageReadBytesPerSecond, StorageWriteBytesPerSecond);
        ExpandMeterMaximum(
            ref _storageThroughputMeterMaximum,
            value,
            1024d * 1024d,
            nameof(StorageThroughputMeterMaximum));
    }

    private void ExpandMeterMaximum(
        ref double currentMaximum,
        double value,
        double minimum,
        string propertyName)
    {
        if (!double.IsFinite(value) || value < 0d)
        {
            return;
        }

        var expandedMaximum = NiceMeterCeiling(Math.Max(minimum, value * 1.2d));
        if (expandedMaximum <= currentMaximum)
        {
            return;
        }

        currentMaximum = expandedMaximum;
        OnPropertyChanged(propertyName);
    }

    private static double NiceMeterCeiling(double value)
    {
        if (!double.IsFinite(value) || value <= 0d)
        {
            return 1d;
        }

        var magnitude = Math.Pow(10d, Math.Floor(Math.Log10(value)));
        var normalized = value / magnitude;
        var step = normalized <= 1d ? 1d : normalized <= 2d ? 2d : normalized <= 5d ? 5d : 10d;
        return step * magnitude;
    }

    private static double ReadingValue(HardwareSnapshot snapshot, string sensorId)
    {
        var reading = snapshot.Readings.FirstOrDefault(
            candidate => string.Equals(candidate.SensorId, sensorId, StringComparison.Ordinal));

        return reading?.Value ?? 0d;
    }

    private static string FormatDataRate(double bytesPerSecond)
    {
        if (bytesPerSecond >= 1_000_000d)
        {
            return $"{bytesPerSecond / 1_000_000d:0.0} MB/S";
        }

        if (bytesPerSecond >= 1_000d)
        {
            return $"{bytesPerSecond / 1_000d:0.0} KB/S";
        }

        return $"{bytesPerSecond:0} B/S";
    }

    private static string JoinAvailableValues(
        string? first,
        InventoryReadStatus firstStatus,
        string? second,
        InventoryReadStatus secondStatus)
    {
        var values = new[]
        {
            firstStatus.IsAvailable ? first : null,
            secondStatus.IsAvailable ? second : null,
        }.Where(static value => !string.IsNullOrWhiteSpace(value));
        var result = string.Join(" · ", values);

        return result.Length > 0
            ? result
            : $"{firstStatus.State.ToString().ToUpperInvariant()} / " +
              secondStatus.State.ToString().ToUpperInvariant();
    }

    private static string FormatInventoryValue(string? value, InventoryReadStatus status) =>
        status.IsAvailable && !string.IsNullOrWhiteSpace(value)
            ? value
            : status.State.ToString().ToUpperInvariant();

    internal static string FormatBytePair(ulong used, ulong total)
    {
        var left = FormatBytes(used);
        var right = FormatBytes(total);
        var separator = left.LastIndexOf(' ');
        var rightSeparator = right.LastIndexOf(' ');
        if (separator >= 0 && rightSeparator >= 0 &&
            string.Equals(left[(separator + 1)..], right[(rightSeparator + 1)..], StringComparison.Ordinal))
        {
            left = left[..separator];
        }

        return $"{left} / {right}";
    }

    private static string FormatBytes(ulong bytes)
    {
        const double gibibyte = 1024d * 1024d * 1024d;
        const double tebibyte = gibibyte * 1024d;

        return bytes >= tebibyte
            ? $"{bytes / tebibyte:0.00} TiB"
            : $"{bytes / gibibyte:0.0} GiB";
    }

    private static ulong ToByteCount(double value) =>
        value <= 0
            ? 0
            : value >= ulong.MaxValue
                ? ulong.MaxValue
                : (ulong)Math.Round(value, MidpointRounding.AwayFromZero);

    private static string FormatLinkSpeed(long? bitsPerSecond)
    {
        if (bitsPerSecond is null)
        {
            return "SPEED --";
        }

        return bitsPerSecond >= 1_000_000_000L
            ? $"{bitsPerSecond.Value / 1_000_000_000d:0.#} Gb/s"
            : $"{bitsPerSecond.Value / 1_000_000d:0.#} Mb/s";
    }

}
