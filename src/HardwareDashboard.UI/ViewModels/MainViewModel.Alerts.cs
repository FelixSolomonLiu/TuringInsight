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
    private long _lastRootCauseSampleUtcTicks;
    private int _rootCauseSampleGate;
    private string? _cachedRootCauseTopProcName;
    private double? _cachedRootCauseTopProcPct;
    private string? _cachedGpuThrottleTag;

    internal static string BuildThermalRootCauseSuffix(
        bool english,
        double? cpuUsage,
        double? gpuUsage,
        double? cpuPowerW,
        double? gpuPowerW,
        double? fanRpm,
        string? topProcessName,
        double? topProcessCpuPct)
    {
        var tokens = new List<string>(4);
        if (cpuUsage is >= 1d && double.IsFinite(cpuUsage.Value))
        {
            var pwr = cpuPowerW is > 0.5d && double.IsFinite(cpuPowerW.Value)
                ? $"/{cpuPowerW.Value.ToString("0", CultureInfo.InvariantCulture)}W"
                : string.Empty;
            tokens.Add($"CPU {cpuUsage.Value.ToString("0", CultureInfo.InvariantCulture)}%{pwr}");
        }

        if (gpuUsage is >= 5d && double.IsFinite(gpuUsage.Value))
        {
            var pwr = gpuPowerW is > 0.5d && double.IsFinite(gpuPowerW.Value)
                ? $"/{gpuPowerW.Value.ToString("0", CultureInfo.InvariantCulture)}W"
                : string.Empty;
            tokens.Add($"GPU {gpuUsage.Value.ToString("0", CultureInfo.InvariantCulture)}%{pwr}");
        }

        if (!string.IsNullOrWhiteSpace(topProcessName) && topProcessCpuPct is >= 1.0d && double.IsFinite(topProcessCpuPct.Value))
        {
            tokens.Add(english
                ? $"Top {topProcessName} ({topProcessCpuPct.Value.ToString("0.0", CultureInfo.InvariantCulture)}%)"
                : $"Top进程 {topProcessName} ({topProcessCpuPct.Value.ToString("0.0", CultureInfo.InvariantCulture)}%)");
        }

        if (fanRpm is >= 0d && double.IsFinite(fanRpm.Value))
        {
            tokens.Add(english
                ? $"Fan {fanRpm.Value.ToString("0", CultureInfo.InvariantCulture)} RPM"
                : $"风扇 {fanRpm.Value.ToString("0", CultureInfo.InvariantCulture)} RPM");
        }

        if (tokens.Count == 0)
        {
            return string.Empty;
        }

        return english
            ? $" [Cause: {string.Join(" · ", tokens)}]"
            : $"（归因：{string.Join(" · ", tokens)}）";
    }

    private string CaptureLiveThermalRootCauseSuffix(DateTimeOffset now)
    {
        if (now.UtcTicks - Volatile.Read(ref _lastRootCauseSampleUtcTicks) >= TimeSpan.TicksPerSecond * 3 &&
            Interlocked.Exchange(ref _rootCauseSampleGate, 1) == 0)
        {
            Volatile.Write(ref _lastRootCauseSampleUtcTicks, now.UtcTicks);
            _ = Task.Run(() =>
            {
                try
                {
                    var top = _processCpuRankingService.CaptureTop(1, groupByName: true);
                    if (top.Count > 0)
                    {
                        Volatile.Write(ref _cachedRootCauseTopProcName, top[0].ProcessName);
                        _cachedRootCauseTopProcPct = top[0].CpuPercent;
                    }
                    else
                    {
                        Volatile.Write(ref _cachedRootCauseTopProcName, null);
                        _cachedRootCauseTopProcPct = null;
                    }
                    var gpus = HardwareDashboard.Application.Native.TuringNativeInterop.TryReadGpus(4);
                    var primaryGpu = HardwareDashboard.Application.Native.TuringNativeInterop.SelectPrimaryGpu(gpus);
                    Volatile.Write(
                        ref _cachedGpuThrottleTag,
                        primaryGpu is { } pg
                            ? HardwareDashboard.Application.Native.TuringNativeInterop.FormatGpuThrottleSummary(pg.ThrottleFlags, IsEnglishLanguage)
                            : null);
                }
                catch
                {
                    Volatile.Write(ref _cachedRootCauseTopProcName, null);
                    _cachedRootCauseTopProcPct = null;
                    Volatile.Write(ref _cachedGpuThrottleTag, null);
                }
                finally
                {
                    Interlocked.Exchange(ref _rootCauseSampleGate, 0);
                }
            });
        }

        double? cpuU = IsCurrentReading(CpuUtilizationSensorId) ? CpuUsage : null;
        double? gpuU = IsCurrentReading(GpuUtilizationSensorId) ? GpuUsage : null;
        double? cpuW = IsCurrentReading(_activeCpuPowerSensorId) ? CpuPower : null;
        double? gpuW = IsCurrentReading(_activeGpuPowerSensorId) ? GpuPower : null;
        double? fan = IsCurrentReading(_activeCpuFanSensorId) ? CpuFanRpm
            : IsCurrentReading(_activeChassisFanSensorId) ? FrontIntakeFanRpm
            : IsCurrentReading(_activeGpuFanRpmSensorId) ? GpuFanRpm
            : null;

        var suffix = BuildThermalRootCauseSuffix(
            IsEnglishLanguage,
            cpuU,
            gpuU,
            cpuW,
            gpuW,
            fan,
            Volatile.Read(ref _cachedRootCauseTopProcName),
            _cachedRootCauseTopProcPct);
        var throttle = Volatile.Read(ref _cachedGpuThrottleTag);
        if (!string.IsNullOrEmpty(throttle))
        {
            suffix += IsEnglishLanguage ? $" [Limit: {throttle}]" : $" [受限：{throttle}]";
        }
        return suffix;
    }

    private void EvaluateAlerts(HardwareSnapshot snapshot)
    {
        var isCounterWarmUp = snapshot.Readings.Any(static reading =>
            reading.Quality == SensorQuality.Unavailable &&
            reading.Diagnostic?.Contains(
                "second counter sample",
                StringComparison.OrdinalIgnoreCase) == true);
        if (isCounterWarmUp)
        {
            CurrentAlertState = "WAITING";
            CurrentAlertCountText = "0 ACTIVE";
            CurrentAlertSummary = Text.Get("AlertWarmup");
            return;
        }

        var aggregateProviderHealth = AggregateProviderHealth(snapshot.Providers);
        var unavailableReadings = snapshot.Readings
            .Where(static reading => !IsOptionalSupplementalReading(reading.SensorId) &&
                                     reading.Quality is SensorQuality.Stale or SensorQuality.Unavailable or SensorQuality.Error)
            .ToArray();
        var unavailableReadingCount = unavailableReadings.Length;
        if (unavailableReadingCount > 0)
        {
            var sensorNamesById = snapshot.Sensors.ToDictionary(static s => s.Id, static s => s.Name, StringComparer.Ordinal);
            var sampleNames = unavailableReadings
                .Select(r => sensorNamesById.TryGetValue(r.SensorId, out var n)
                    ? (IsEnglishLanguage ? n : SensorReadingItemViewModel.LocalizeCommonSensorName(n))
                    : r.SensorId)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(2)
                .ToArray();
            _lastUnavailableReadingSampleNames = string.Join(IsEnglishLanguage ? ", " : "、", sampleNames);
        }
        else
        {
            _lastUnavailableReadingSampleNames = string.Empty;
        }
        _lastUnavailableReadingCount = unavailableReadingCount;
        var builtInAlerts = new List<BuiltInAlert>();
        if (snapshot.Providers.Count == 0 || aggregateProviderHealth == ProviderHealth.Unavailable)
        {
            builtInAlerts.Add(new BuiltInAlert("provider-unavailable", "ERROR", Text.Get("AlertProviderUnavailable")));
        }

        if (IsCurrentReading(_activeCpuTemperatureSensorId) && CpuTemperature >= 90 ||
            IsCurrentReading(_activeGpuTemperatureSensorId) && GpuTemperature >= 90)
        {
            builtInAlerts.Add(new BuiltInAlert(
                "temperature-critical",
                "CRITICAL",
                Text.Get("AlertCriticalTemperature") + CaptureLiveThermalRootCauseSuffix(snapshot.CapturedAt)));
        }

        if (IsCurrentReading(SystemDriveFreeSpaceSensorId) && SystemDriveFreeSpacePercent <= 2)
        {
            builtInAlerts.Add(new BuiltInAlert("disk-critical", "CRITICAL", Text.Get("AlertCriticalDiskSpace")));
        }

        // A GPU may legitimately use zero-RPM mode at low load. A chassis/CPU cooling fan at
        // zero while the CPU is already warm is different: surface it as a safety-critical
        // read-only alert without attempting any hardware write.
        if (IsCurrentReading(_activeChassisFanSensorId) && FrontIntakeFanRpm <= 0 &&
            IsCurrentReading(_activeCpuTemperatureSensorId) && CpuTemperature >= 50)
        {
            builtInAlerts.Add(new BuiltInAlert(
                "chassis-fan-stopped",
                "CRITICAL",
                Text.Get("AlertCriticalFanStopped") + CaptureLiveThermalRootCauseSuffix(snapshot.CapturedAt)));
        }

        if (IsCurrentReading(_activeCpuTemperatureSensorId) && CpuTemperature is >= 80 and < 90 ||
            IsCurrentReading(_activeGpuTemperatureSensorId) && GpuTemperature is >= 80 and < 90)
        {
            builtInAlerts.Add(new BuiltInAlert(
                "temperature-warning",
                "WARNING",
                Text.Get("AlertWarningTemperature") + CaptureLiveThermalRootCauseSuffix(snapshot.CapturedAt)));
        }

        if (IsCurrentReading(SystemDriveFreeSpaceSensorId) && SystemDriveFreeSpacePercent is > 2 and <= 5)
        {
            builtInAlerts.Add(new BuiltInAlert("disk-warning", "WARNING", Text.Get("AlertWarningDiskSpace")));
        }

        if (aggregateProviderHealth == ProviderHealth.Degraded || unavailableReadingCount > 0)
        {
            builtInAlerts.Add(new BuiltInAlert(
                unavailableReadingCount > 0 ? "reading-not-current" : "provider-degraded",
                "WARNING",
                unavailableReadingCount > 0 ? FormatUnavailableReadingSummary(unavailableReadingCount) : Text.Get("AlertProviderDegraded")));
        }

        _lastBuiltInAlerts = builtInAlerts;
        var leadingBuiltInAlert = builtInAlerts
            .OrderByDescending(static alert => AlertStateRank(alert.State))
            .FirstOrDefault();
        var state = leadingBuiltInAlert?.State ?? "NORMAL";
        var activeCount = builtInAlerts.Count;
        var summary = leadingBuiltInAlert?.Message ?? Text.Get("AlertNormal");

        var customEvaluation = _sensorAlertEvaluator.Evaluate(
            snapshot,
            _alertRules.Values,
            snapshot.CapturedAt);
        _lastCustomActiveAlerts = customEvaluation.ActiveAlerts;
        activeCount += customEvaluation.ActiveAlerts.Count;
        foreach (var transition in customEvaluation.Transitions)
        {
            if (_alertRules.TryGetValue(transition.SensorId, out var transitionRule) &&
                transitionRule.MutedUntil is { } mutedUntil && mutedUntil > snapshot.CapturedAt)
            {
                continue;
            }

            var severity = transition.CurrentSeverity switch
            {
                SensorAlertSeverity.Critical => "CRITICAL",
                SensorAlertSeverity.Warning => "WARNING",
                _ => "INFO",
            };
            AddAlertEvent(
                snapshot.CapturedAt,
                severity,
                FormatCustomAlertTransition(transition),
                transition.SensorId);
            RaiseDesktopAlertNotification(transition);
        }

        var customCritical = customEvaluation.ActiveAlerts.FirstOrDefault(static alert =>
            alert.Severity == SensorAlertSeverity.Critical);
        var customWarning = customEvaluation.ActiveAlerts.FirstOrDefault(static alert =>
            alert.Severity == SensorAlertSeverity.Warning);
        if (customCritical is not null && state != "ERROR")
        {
            state = "CRITICAL";
            summary = FormatCustomActiveAlert(customCritical);
        }
        else if (customWarning is not null && state == "NORMAL")
        {
            state = "WARNING";
            summary = FormatCustomActiveAlert(customWarning);
        }

        CurrentAlertState = state;
        CurrentAlertCountText = $"{activeCount} ACTIVE";
        CurrentAlertSummary = summary;
        NotifyAlertRuleProperties();

        var builtInSignature = string.Join("|", builtInAlerts.Select(static alert => alert.Id));
        if (!string.Equals(builtInSignature, _lastBuiltInAlertSignature, StringComparison.Ordinal))
        {
            var previous = _lastBuiltInAlertSignature;
            _lastBuiltInAlertSignature = builtInSignature;
            if (previous is not null)
            {
                if (leadingBuiltInAlert is null)
                {
                    RaiseDesktopAlertNotification(
                        "builtin",
                        IsEnglishLanguage ? "Hardware alert recovered" : "硬件告警已恢复",
                        IsEnglishLanguage ? "Built-in hardware alert recovered." : "内置硬件告警已恢复。",
                        DesktopAlertNotificationSeverity.Information,
                        snapshot.CapturedAt,
                        isRecovery: true);
                }
                else
                {
                    RaiseDesktopAlertNotification(
                        leadingBuiltInAlert.Id,
                        IsEnglishLanguage ? "Hardware alert" : "硬件告警",
                        leadingBuiltInAlert.Message,
                        ToDesktopNotificationSeverity(leadingBuiltInAlert.State),
                        snapshot.CapturedAt,
                        isRecovery: false);
                }
            }
        }

        // Exclude fluctuating live numbers / root-cause metrics from the dedup signature so a sustained
        // alert writes one event per state/condition transition instead of flooding SQLite every second.
        var customSignature = string.Join("|", customEvaluation.ActiveAlerts.Select(static alert => $"{alert.Rule.SensorId}:{alert.Severity}"));
        var signature = $"{state}|{builtInSignature}|{customSignature}";
        if (!string.Equals(signature, _lastAlertSignature, StringComparison.Ordinal))
        {
            _lastAlertSignature = signature;
            AddAlertEvent(snapshot.CapturedAt, state, summary);
        }
    }

    private static int AlertStateRank(string state) => state switch
    {
        "ERROR" => 4,
        "CRITICAL" => 3,
        "WARNING" => 2,
        _ => 1,
    };

    private static DesktopAlertNotificationSeverity ToDesktopNotificationSeverity(string state) => state switch
    {
        "ERROR" or "CRITICAL" => DesktopAlertNotificationSeverity.Critical,
        "WARNING" => DesktopAlertNotificationSeverity.Warning,
        _ => DesktopAlertNotificationSeverity.Information,
    };

    private string FormatUnavailableReadingSummary(int count)
    {
        if (string.IsNullOrWhiteSpace(_lastUnavailableReadingSampleNames))
        {
            return IsEnglishLanguage
                ? $"{count} sensor readings are not current."
                : $"{count} 个传感器读数不是当前值。";
        }

        return IsEnglishLanguage
            ? $"{count} sensor readings are not current (including {_lastUnavailableReadingSampleNames})."
            : $"{count} 个传感器读数不是当前值（含 {_lastUnavailableReadingSampleNames} 等）。";
    }

    private void RelocalizeAlerts()
    {
        var customCritical = _lastCustomActiveAlerts.FirstOrDefault(static alert =>
            alert.Severity == SensorAlertSeverity.Critical);
        var customWarning = _lastCustomActiveAlerts.FirstOrDefault(static alert =>
            alert.Severity == SensorAlertSeverity.Warning);
        var leadingBuiltInAlert = _lastBuiltInAlerts
            .OrderByDescending(static alert => AlertStateRank(alert.State))
            .FirstOrDefault();
        CurrentAlertSummary = CurrentAlertState != "ERROR" && customCritical is not null
            ? FormatCustomActiveAlert(customCritical)
            : CurrentAlertState != "ERROR" && customWarning is not null
                ? FormatCustomActiveAlert(customWarning)
                : leadingBuiltInAlert is not null
                    ? Text.Get(BuiltInAlertTextKey(leadingBuiltInAlert.Id))
                : CurrentAlertState switch
                {
                    "WAITING" => Text.Get("AlertWarmup"),
                    "ERROR" => Text.Get("AlertProviderUnavailable"),
                    "CRITICAL" when IsCurrentReading(SystemDriveFreeSpaceSensorId) && SystemDriveFreeSpacePercent <= 2 =>
                        Text.Get("AlertCriticalDiskSpace"),
                    "CRITICAL" => Text.Get("AlertCriticalTemperature"),
                    "WARNING" when _lastUnavailableReadingCount > 0 =>
                        FormatUnavailableReadingSummary(_lastUnavailableReadingCount),
                    "WARNING" when IsCurrentReading(SystemDriveFreeSpaceSensorId) && SystemDriveFreeSpacePercent <= 5 =>
                        Text.Get("AlertWarningDiskSpace"),
                    "WARNING" => Text.Get("AlertProviderDegraded"),
                    _ => Text.Get("AlertNormal"),
                };

        var localized = _recentAlertEvents
            .Select(item => item with { Message = LocalizeKnownAlertMessage(item.Message), IsEnglish = IsEnglishLanguage })
            .ToArray();
        _recentAlertEvents.Clear();
        foreach (var item in localized)
        {
            _recentAlertEvents.Enqueue(item);
        }

        RecentAlertEventsView = _recentAlertEvents.Reverse().ToArray();
    }

    private static string BuiltInAlertTextKey(string alertId) => alertId switch
    {
        "provider-unavailable" => "AlertProviderUnavailable",
        "temperature-critical" => "AlertCriticalTemperature",
        "disk-critical" => "AlertCriticalDiskSpace",
        "chassis-fan-stopped" => "AlertCriticalFanStopped",
        "temperature-warning" => "AlertWarningTemperature",
        "disk-warning" => "AlertWarningDiskSpace",
        "reading-not-current" => "AlertProviderDegraded",
        "provider-degraded" => "AlertProviderDegraded",
        _ => "AlertNormal",
    };

    private string LocalizeKnownAlertMessage(string message)
    {
        if (message.Contains("90°C", StringComparison.Ordinal))
        {
            return Text.Get("AlertCriticalTemperature");
        }

        if (message.Contains("80°C", StringComparison.Ordinal))
        {
            return Text.Get("AlertWarningTemperature");
        }

        if (message.Contains("warming", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("预热", StringComparison.Ordinal))
        {
            return Text.Get("AlertWarmup");
        }

        if (message.Contains("not current", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("不是当前值", StringComparison.Ordinal))
        {
            var countText = new string(message.TakeWhile(char.IsDigit).ToArray());
            return int.TryParse(countText, CultureInfo.InvariantCulture, out var count)
                ? FormatUnavailableReadingSummary(count)
                : message;
        }

        if ((message.Contains("unavailable", StringComparison.OrdinalIgnoreCase) &&
             message.Contains("provider", StringComparison.OrdinalIgnoreCase)) ||
            string.Equals(message, "采样源不可用", StringComparison.Ordinal) ||
            message.Contains("硬件采样源不可用", StringComparison.Ordinal))
        {
            return Text.Get("AlertProviderUnavailable");
        }

        if (message.Contains("degraded", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("降级", StringComparison.Ordinal))
        {
            return Text.Get("AlertProviderDegraded");
        }

        return message;
    }

    private string FormatCustomActiveAlert(SensorActiveAlert alert)
    {
        var direction = alert.Rule.Direction == SensorAlertDirection.Above
            ? IsEnglishLanguage ? "above" : "高于"
            : IsEnglishLanguage ? "below" : "低于";
        var acknowledged = alert.IsAcknowledged
            ? IsEnglishLanguage ? " · ACKNOWLEDGED" : " · 已确认"
            : string.Empty;
        return IsEnglishLanguage
            ? $"{alert.Rule.DisplayName}: {alert.Value:0.###} {UnitText(alert.Rule.Unit)} is {direction} the custom {alert.Severity.ToString().ToLowerInvariant()} threshold.{acknowledged}"
            : $"{alert.Rule.DisplayName}：{alert.Value:0.###} {UnitText(alert.Rule.Unit)}{direction}自定义{(alert.Severity == SensorAlertSeverity.Critical ? "严重" : "警告")}阈值。{acknowledged}";
    }

    private string FormatCustomAlertTransition(SensorAlertTransition transition)
    {
        if (!double.IsFinite(transition.Value))
            return IsEnglishLanguage
                ? $"{transition.DisplayName} reading unavailable; custom alert evaluation paused."
                : $"{transition.DisplayName} 读数不可用，自定义告警评估已暂停。";
        if (transition.CurrentSeverity == SensorAlertSeverity.None)
        {
            return IsEnglishLanguage
                ? $"{transition.DisplayName} custom alert recovered."
                : $"{transition.DisplayName} 自定义告警已恢复。";
        }

        var value = double.IsFinite(transition.Value)
            ? transition.Value.ToString("0.###", CultureInfo.InvariantCulture)
            : "--";
        var cause = _alertRules.TryGetValue(transition.SensorId, out var r) &&
                    r.Unit is SensorUnit.Celsius or SensorUnit.Watt or SensorUnit.Percent
            ? CaptureLiveThermalRootCauseSuffix(transition.CapturedAt)
            : string.Empty;
        return IsEnglishLanguage
            ? $"{transition.DisplayName} entered {transition.CurrentSeverity.ToString().ToUpperInvariant()} at {value}.{cause}"
            : $"{transition.DisplayName} 在 {value} 时进入{(transition.CurrentSeverity == SensorAlertSeverity.Critical ? "严重" : "警告")}状态。{cause}";
    }

    private static string UnitText(SensorUnit unit) => unit switch
    {
        SensorUnit.Celsius => "°C",
        SensorUnit.Percent => "%",
        SensorUnit.Hertz => "Hz",
        SensorUnit.Megahertz => "MHz",
        SensorUnit.Watt => "W",
        SensorUnit.Volt => "V",
        SensorUnit.Ampere => "A",
        SensorUnit.RevolutionsPerMinute => "RPM",
        SensorUnit.Byte => "B",
        SensorUnit.BytePerSecond => "B/s",
        SensorUnit.MegaTransfersPerSecond => "MT/s",
        _ => string.Empty,
    };

    private void AddAlertEvent(
        DateTimeOffset capturedAt,
        string severity,
        string message,
        string? sensorId = null)
    {
        EnqueueCapped(
            _recentAlertEvents,
            new AlertEventItemViewModel(
                capturedAt.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                severity,
                message,
                capturedAt,
                sensorId,
                IsEnglish: IsEnglishLanguage),
            RecentEventCapacity);
        RecentAlertEventsView = _recentAlertEvents.Reverse().ToArray();
        _ = PersistAlertEventAsync(new TelemetryAlertEvent(
            capturedAt,
            severity,
            TelemetryAlertEvent.TruncateMessage(message),
            sensorId));
    }
}
