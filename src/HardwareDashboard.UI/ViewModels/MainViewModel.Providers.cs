// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Input.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HardwareDashboard.Application;
using HardwareDashboard.Domain;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.UI.ViewModels;

public sealed partial class MainViewModel
{
    private HardwareSnapshot? _latestSnapshot;
    private IReadOnlyList<HardwareDevice>? _lastHardwareDeviceModels;

    private void UpdateHardwareDevicesIfChanged(IReadOnlyList<HardwareDevice> devices)
    {
        if (_lastHardwareDeviceModels is { } prev && prev.Count == devices.Count)
        {
            var same = true;
            for (var i = 0; i < devices.Count; i++)
            {
                if (!string.Equals(prev[i].Id, devices[i].Id, StringComparison.Ordinal) ||
                    !string.Equals(prev[i].ProviderId, devices[i].ProviderId, StringComparison.Ordinal) ||
                    !string.Equals(prev[i].Name, devices[i].Name, StringComparison.Ordinal) ||
                    prev[i].Kind != devices[i].Kind)
                {
                    same = false;
                    break;
                }
            }

            if (same)
            {
                return;
            }
        }

        _lastHardwareDeviceModels = devices.ToArray();
        HardwareDevices = _lastHardwareDeviceModels
            .Select(static device => HardwareDeviceItemViewModel.From(device))
            .ToArray();
    }

    private void RefreshActivePageInsights()
    {
        if (_latestSnapshot is not { } snapshot)
        {
            return;
        }

        if (IsCapabilitiesPage)
        {
            UpdateProviderHealthRows(snapshot);
        }

        if (IsPerformancePage)
        {
            UpdatePerformanceWindowStats();
            if (IsPerformanceTabCpu)
            {
                UpdateCpuCoreLoads(snapshot);
            }
            else if (IsPerformanceTabGpu)
            {
                UpdateGpuEngineTrendPoints();
            }
            else if (IsPerformanceTabIo)
            {
                UpdateStorageDriveTelemetry(snapshot);
            }
        }
        else if (IsQuickOverviewDetailDisk)
        {
            UpdateStorageDriveTelemetry(snapshot);
        }

        if (IsThermalPage)
        {
            StorageTemperatureTrendPoints = ToGapAwareSeriesPoints(_storageTemperatureHistory, TelemetryVisualScales.TemperatureCelsiusMaximum);
            UpdateLiveThermalZones(snapshot);
            UpdateThermalFanChannels(snapshot);
        }
        else if (IsOverviewPage)
        {
            UpdateLiveThermalZones(snapshot);
        }

        if (IsHardwarePage)
        {
            UpdateSelectedHardwareLiveHealth();
        }
    }

    private void UpdateGpuEngineTrendPoints()
    {
        GpuEngine3DTrendPoints = ToGapAwareSeriesPoints(_gpuEngine3DHistory, 100d);
        GpuEngineCopyTrendPoints = ToGapAwareSeriesPoints(_gpuEngineCopyHistory, 100d);
        GpuEngineDecodeTrendPoints = ToGapAwareSeriesPoints(_gpuEngineDecodeHistory, 100d);
        GpuEngineEncodeTrendPoints = ToGapAwareSeriesPoints(_gpuEngineEncodeHistory, 100d);
    }

    private void UpdateProviderHealthCounts(HardwareSnapshot snapshot)
    {
        _collectionStatus = CollectionStatus.Evaluate(snapshot.Providers);
        NotifyCollectionStatus();

        var hasActiveDirectLhm = false;
        foreach (var provider in snapshot.Providers)
        {
            if (string.Equals(provider.ProviderId, RuntimeLibreHardwareMonitorProvider.ProviderId, StringComparison.Ordinal) &&
                provider.Health != ProviderHealth.Unavailable)
            {
                hasActiveDirectLhm = true;
                break;
            }
        }

        var healthy = 0;
        var degraded = 0;
        var unavailable = 0;
        foreach (var provider in snapshot.Providers)
        {
            if (!IsSimulationFallbackEnabled &&
                string.Equals(provider.ProviderId, SimulatedHardwareProvider.ProviderId, StringComparison.Ordinal))
            {
                continue;
            }

            var isNotApplicable = CollectionStatus.IsNotApplicable(provider);
            var isOptionalLoopback =
                string.Equals(provider.ProviderId, LibreHardwareMonitorLoopbackProvider.ProviderId, StringComparison.Ordinal) &&
                provider.Health == ProviderHealth.Unavailable &&
                hasActiveDirectLhm;
            var isOptionalLiquidctl =
                string.Equals(provider.ProviderId, LiquidctlExternalProvider.ProviderId, StringComparison.Ordinal) &&
                provider.Health == ProviderHealth.Unavailable;

            if (provider.Health == ProviderHealth.Healthy) healthy++;
            else if (provider.Health == ProviderHealth.Degraded) degraded++;
            else if (!isNotApplicable && !isOptionalLoopback && !isOptionalLiquidctl) unavailable++;
        }

        _healthyProviderCount = healthy;
        _degradedProviderCount = degraded;
        _unavailableProviderCount = unavailable;
    }

    private void UpdateInsights(HardwareSnapshot snapshot)
    {
        _latestSnapshot = snapshot;
        _goodSensorCount = snapshot.Readings.Count(static reading => reading.Quality == SensorQuality.Good);
        _totalSensorCount = snapshot.Readings.Count;

        GpuEngine3DUsage = ReadingValue(snapshot, GpuEngine3DSensorId);
        GpuEngineCopyUsage = ReadingValue(snapshot, GpuEngineCopySensorId);
        GpuEngineVideoDecodeUsage = ReadingValue(snapshot, GpuEngineVideoDecodeSensorId);
        GpuEngineVideoEncodeUsage = ReadingValue(snapshot, GpuEngineVideoEncodeSensorId);
        GpuSharedMemoryUsageBytes = ReadingValue(snapshot, GpuSharedMemorySensorId);
        GpuMemoryClockMegahertz = ReadingValue(snapshot, GpuMemoryClockSensorId);
        GpuPowerLimitWatts = ReadingValue(snapshot, GpuPowerLimitSensorId);
        GpuHotSpotTemperature = ReadingValue(snapshot, GpuHotSpotSensorId);
        GpuCoreVoltageVolts = ReadingValue(snapshot, GpuCoreVoltageSensorId);
        GpuMemCtrlLoadPercent = ReadingValue(snapshot, GpuMemCtrlLoadSensorId);
        GpuBusLoadPercent = ReadingValue(snapshot, GpuBusLoadSensorId);
        CpuCoresPowerWatts = ReadingValue(snapshot, CpuCoresPowerSensorId);
        MemoryKernelPagedBytes = ReadingValue(snapshot, MemoryKernelPagedSensorId);
        MemoryKernelNonpagedBytes = ReadingValue(snapshot, MemoryKernelNonpagedSensorId);
        OsProcessCount = ReadingValue(snapshot, ProcessCountSensorId);
        OsThreadCount = ReadingValue(snapshot, ThreadCountSensorId);
        OsHandleCount = ReadingValue(snapshot, HandleCountSensorId);
        StorageWearPercent = ReadingValue(snapshot, StorageWearSensorId);
        StoragePowerOnHours = ReadingValue(snapshot, StoragePowerOnHoursSensorId);

        // Extract CPU boost ratio from runtime-processor-clock diagnostic if present
        var clockProvider = snapshot.Providers.FirstOrDefault(static p =>
            string.Equals(p.ProviderId, RuntimeProcessorClockTelemetryProvider.ProviderId, StringComparison.Ordinal));
        CpuBoostRatioText = ExtractBoostSummary(clockProvider?.Diagnostic);

        // Record session min/avg/max for all good readings
        foreach (var reading in snapshot.Readings)
        {
            if (reading.Quality == SensorQuality.Good && reading.Value is double val)
            {
                if (!_sensorSessionStats.TryGetValue(reading.SensorId, out var stat))
                {
                    stat = new SensorSessionAccumulator();
                    _sensorSessionStats[reading.SensorId] = stat;
                }

                stat.Record(val);
            }
        }

        // Update specialized rolling trends (SSD temperature + WDDM 4 GPU engines)
        EnqueueOptionalSeries(_storageTemperatureHistory, IsStorageTemperatureAvailable ? ReadoutStorageTemperature : null);
        EnqueueOptionalSeries(_gpuEngine3DHistory, IsCurrentReading(GpuEngine3DSensorId) ? GpuEngine3DUsage : null);
        EnqueueOptionalSeries(_gpuEngineCopyHistory, IsCurrentReading(GpuEngineCopySensorId) ? GpuEngineCopyUsage : null);
        EnqueueOptionalSeries(_gpuEngineDecodeHistory, IsCurrentReading(GpuEngineVideoDecodeSensorId) ? GpuEngineVideoDecodeUsage : null);
        EnqueueOptionalSeries(_gpuEngineEncodeHistory, IsCurrentReading(GpuEngineVideoEncodeSensorId) ? GpuEngineVideoEncodeUsage : null);

        if (IsThermalPage)
        {
            StorageTemperatureTrendPoints = ToGapAwareSeriesPoints(_storageTemperatureHistory, TelemetryVisualScales.TemperatureCelsiusMaximum);
        }

        if (IsPerformancePage && IsPerformanceTabGpu)
        {
            UpdateGpuEngineTrendPoints();
        }

        RefreshInspectedSensor();

        UpdateProviderHealthCounts(snapshot);
        if (IsCapabilitiesPage)
        {
            UpdateProviderHealthRows(snapshot);
        }

        if (IsPerformancePage && IsPerformanceTabCpu)
        {
            UpdateCpuCoreLoads(snapshot);
        }

        if ((IsPerformancePage && IsPerformanceTabIo) || IsQuickOverviewDetailDisk)
        {
            UpdateStorageDriveTelemetry(snapshot);
        }

        if (IsOverviewPage || IsThermalPage)
        {
            UpdateLiveThermalZones(snapshot);
        }

        if (IsThermalPage)
        {
            UpdateThermalFanChannels(snapshot);
        }

        UpdateOverviewDynamicFocus();
        if (IsPerformancePage)
        {
            UpdatePerformanceWindowStats();
        }

        if (IsHardwarePage)
        {
            UpdateSelectedHardwareLiveHealth();
        }

        NotifyInsightsProperties();
    }

    private void RefreshInspectedSensor()
    {
        if (InspectedSensor is null) return;
        var refreshed = AllSensorReadings.FirstOrDefault(sensor => sensor.Id == InspectedSensor.Id);
        if (refreshed is not null)
        {
            refreshed.IsInspected = true;
            InspectedSensor = refreshed;
        }
        else if (!string.Equals(InspectedSensor.Quality, "UNAVAILABLE", StringComparison.Ordinal))
        {
            InspectedSensor.MarkUnavailable(IsEnglishLanguage
                ? $"Sensor disconnected. Last sample: {InspectedSensor.SampledAtText}."
                : $"传感器已断开。最后采样：{InspectedSensor.SampledAtText}。");
        }
    }

    private void UpdateProviderHealthRows(HardwareSnapshot snapshot)
    {
        _collectionStatus = CollectionStatus.Evaluate(snapshot.Providers);
        NotifyCollectionStatus();
        var devicesByProvider = snapshot.Devices
            .GroupBy(static d => d.ProviderId, StringComparer.Ordinal)
            .ToDictionary(static g => g.Key, static g => g.Select(d => d.Id).ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
        var readingsById = snapshot.Readings.ToDictionary(static r => r.SensorId, StringComparer.Ordinal);

        var rows = new List<ProviderHealthItemViewModel>();
        var healthy = 0;
        var degraded = 0;
        var unavailable = 0;

        var hasActiveDirectLhm = snapshot.Providers.Any(static p =>
            string.Equals(p.ProviderId, RuntimeLibreHardwareMonitorProvider.ProviderId, StringComparison.Ordinal) &&
            p.Health != ProviderHealth.Unavailable);

        foreach (var provider in snapshot.Providers)
        {
            if (!IsSimulationFallbackEnabled &&
                string.Equals(provider.ProviderId, SimulatedHardwareProvider.ProviderId, StringComparison.Ordinal))
            {
                continue;
            }

            var isNotApplicable = CollectionStatus.IsNotApplicable(provider);
            var isOptionalLoopback =
                string.Equals(provider.ProviderId, LibreHardwareMonitorLoopbackProvider.ProviderId, StringComparison.Ordinal) &&
                provider.Health == ProviderHealth.Unavailable &&
                hasActiveDirectLhm;
            var isOptionalLiquidctl =
                string.Equals(provider.ProviderId, LiquidctlExternalProvider.ProviderId, StringComparison.Ordinal) &&
                provider.Health == ProviderHealth.Unavailable;
            var isOptionalSupplemental = isOptionalLoopback || isOptionalLiquidctl;

            if (provider.Health == ProviderHealth.Healthy) healthy++;
            else if (provider.Health == ProviderHealth.Degraded) degraded++;
            else if (!isNotApplicable && !isOptionalSupplemental) unavailable++;

            var providerDeviceIds = devicesByProvider.GetValueOrDefault(provider.ProviderId);
            var providerSensors = providerDeviceIds is null
                ? Array.Empty<SensorDescriptor>()
                : snapshot.Sensors.Where(s => providerDeviceIds.Contains(s.DeviceId)).ToArray();
            var good = providerSensors.Count(s =>
                readingsById.TryGetValue(s.Id, out var r) && r.Quality == SensorQuality.Good);

            var healthText = provider.Health switch
            {
                ProviderHealth.Healthy => IsEnglishLanguage ? "HEALTHY" : "正常",
                ProviderHealth.Degraded => IsEnglishLanguage ? "DEGRADED" : "降级",
                _ => IsEnglishLanguage ? "UNAVAILABLE" : "未就绪",
            };
            var diagnostic = FriendlyProviderDiagnostic(provider);
            if (isNotApplicable)
            {
                healthText = IsEnglishLanguage ? "N/A" : "不适用";
                diagnostic = IsEnglishLanguage ? "This firmware provider does not apply to this PC." : "非联想拯救者固件机型，本机不适用此模块。";
            }
            else if (isOptionalLoopback)
            {
                healthText = IsEnglishLanguage ? "OPTIONAL" : "可选后备";
                diagnostic = IsEnglishLanguage
                    ? "Optional external LibreHardwareMonitor web endpoint is off; built-in direct sensor read is active."
                    : "可选外部 LHM Web 回环未开启（内置直采已正常工作）。";
            }
            else if (isOptionalLiquidctl)
            {
                healthText = IsEnglishLanguage ? "OPTIONAL" : "可选增强";
                diagnostic = IsEnglishLanguage
                    ? "Optional external liquidctl AIO liquid-cooling bridge (install liquidctl for USB AIO pump/liquid sensors)."
                    : "可选外部 liquidctl 水冷桥接（安装 liquidctl 后自动识别 USB 水冷液温与水泵转速）。";
            }

            var isHealthy = provider.Health == ProviderHealth.Healthy;
            var isDegraded = provider.Health == ProviderHealth.Degraded;
            var isUnavailable = provider.Health == ProviderHealth.Unavailable && !isNotApplicable && !isOptionalSupplemental;

            rows.Add(new ProviderHealthItemViewModel(
                provider.ProviderId,
                FriendlyProviderDisplayName(provider),
                healthText,
                isHealthy,
                isDegraded,
                isUnavailable,
                $"{good} / {providerSensors.Length}",
                diagnostic,
                IsNeutral: isNotApplicable,
                IsOptional: isOptionalSupplemental));
        }

        _healthyProviderCount = healthy;
        _degradedProviderCount = degraded;
        _unavailableProviderCount = unavailable;
        ProviderHealthRows = rows;
    }

    private string FriendlyProviderDisplayName(ProviderStatus provider)
    {
        if (IsEnglishLanguage)
        {
            return provider.DisplayName;
        }

        return provider.ProviderId switch
        {
            RuntimeSystemTelemetryProvider.ProviderId => "Windows 系统核心与内存遥测",
            RuntimeLibreHardwareMonitorProvider.ProviderId => "LibreHardwareMonitor 内置硬件直采",
            RuntimeProcessorClockTelemetryProvider.ProviderId => "Windows 处理器频率与睿频遥测",
            RuntimeGpuTelemetryProvider.ProviderId => "Windows GPU 引擎与显卡驱动遥测",
            RuntimeStorageTelemetryProvider.ProviderId => "Windows 物理磁盘吞吐与延迟遥测",
            RuntimeStorageHealthTelemetryProvider.ProviderId => "Windows 存储可靠性与 SMART 遥测",
            RuntimeMemoryModuleTelemetryProvider.ProviderId => "SMBIOS 物理内存模组规格探针",
            LibreHardwareMonitorLoopbackProvider.ProviderId => "LibreHardwareMonitor 外部回环（可选）",
            LiquidctlExternalProvider.ProviderId => "liquidctl 一体式水冷与控制器桥接（可选）",
            RuntimeLenovoLegionTelemetryProvider.ProviderId => "联想拯救者专属固件遥测",
            SimulatedHardwareProvider.ProviderId => "演示模拟传感器源 (SIM)",
            _ => provider.DisplayName,
        };
    }

    private string FriendlyProviderDiagnostic(ProviderStatus provider)
    {
        var raw = provider.Diagnostic ?? string.Empty;
        if (!IsEnglishLanguage && provider.Health == ProviderHealth.Healthy)
        {
            var healthyBoost = ExtractBoostSummary(raw);
            return provider.ProviderId switch
            {
                RuntimeSystemTelemetryProvider.ProviderId => "覆盖 CPU 总负载、物理/虚拟内存池与活动网卡吞吐",
                RuntimeProcessorClockTelemetryProvider.ProviderId => healthyBoost != "--"
                    ? $"覆盖分核实时频率与睿频倍率（{healthyBoost}）"
                    : "覆盖处理器分核实时频率与调度规模",
                RuntimeGpuTelemetryProvider.ProviderId => raw.Contains("NVML", StringComparison.OrdinalIgnoreCase)
                    ? "覆盖 GPU 分引擎负载、显存、核心/热点温度、功耗与风扇"
                    : "覆盖 GPU 分引擎负载与专用/共享显存计数器",
                RuntimeStorageTelemetryProvider.ProviderId => "覆盖物理磁盘读写吞吐、活动率、响应延迟与队列深度",
                RuntimeStorageHealthTelemetryProvider.ProviderId => "覆盖物理磁盘健康状态、温度与硬件告警阈值",
                RuntimeMemoryModuleTelemetryProvider.ProviderId => "覆盖 SMBIOS 物理内存条容量、代数、速率与工作电压",
                RuntimeLibreHardwareMonitorProvider.ProviderId => "覆盖主板芯片、物理磁盘 SMART 与底层核心硬件传感器",
                _ => "核心硬件指标采集中",
            };
        }

        if (string.IsNullOrWhiteSpace(raw))
        {
            return IsEnglishLanguage ? "Active telemetry coverage." : "核心指标采集中。";
        }

        if (IsEnglishLanguage)
        {
            return raw;
        }

        if (raw.Contains("PawnIO", StringComparison.OrdinalIgnoreCase))
        {
            return "未安装可选 PawnIO 驱动，主板/CPU 封装温度不可读；其余分核与磁盘传感器正常。";
        }

        if (raw.Contains("InvalidClass", StringComparison.OrdinalIgnoreCase) &&
            provider.ProviderId.Contains("lenovo", StringComparison.OrdinalIgnoreCase))
        {
            return "非联想拯救者固件机型，已自动跳过专用 WMI。";
        }

        if (raw.Contains("backoff", StringComparison.OrdinalIgnoreCase))
        {
            return "未检测到外部 LibreHardwareMonitor Web 端点（已使用内置直采）。";
        }

        if (raw.Contains("no storage reliability", StringComparison.OrdinalIgnoreCase))
        {
            return "Windows 存储可靠性计数未暴露（已由内置直采补齐 SMART 数据）。";
        }

        var metricsMatch = MetricsSummaryRegex.Match(raw);
        if (metricsMatch.Success)
        {
            return $"已就绪 {metricsMatch.Groups["ok"].Value}/{metricsMatch.Groups["all"].Value} 项核心看板指标，只读采集中。";
        }

        var driveMatch = DriveSummaryRegex.Match(raw);
        if (driveMatch.Success)
        {
            return $"已识别 {driveMatch.Groups["ok"].Value}/{driveMatch.Groups["all"].Value} 块物理磁盘健康与温度信息。";
        }

        var moduleMatch = DimmSummaryRegex.Match(raw);
        if (moduleMatch.Success)
        {
            return $"已读取 {moduleMatch.Groups["count"].Value} 条物理内存 SMBIOS 速率与规格。";
        }

        if (raw.Contains("NVML", StringComparison.OrdinalIgnoreCase) || raw.Contains("WDDM", StringComparison.OrdinalIgnoreCase))
        {
            var boostOrDetail = ExtractBoostSummary(raw);
            if (boostOrDetail != "--")
            {
                return boostOrDetail;
            }
            return raw.Contains("NVML", StringComparison.OrdinalIgnoreCase)
                ? "WDDM 分引擎负载与 NVIDIA NVML 温度/功耗/风扇只读采集中。"
                : "Windows WDDM 图形引擎与显存计数器只读采集中。";
        }

        var boost = ExtractBoostSummary(raw);
        if (boost != "--")
        {
            return $"处理器性能计数器正常（{boost}）。";
        }

        if (raw.Contains("PhysicalDisk", StringComparison.OrdinalIgnoreCase) || raw.Contains("disk", StringComparison.OrdinalIgnoreCase))
        {
            return "Windows 物理磁盘读写吞吐、活动率与响应队列只读采集中。";
        }

        if (raw.Contains("LibreHardwareMonitor", StringComparison.OrdinalIgnoreCase) || raw.Contains("direct", StringComparison.OrdinalIgnoreCase))
        {
            return "内置只读硬件传感器目录运行正常（Control 写入节点已隔离）。";
        }

        return raw;
    }
}
