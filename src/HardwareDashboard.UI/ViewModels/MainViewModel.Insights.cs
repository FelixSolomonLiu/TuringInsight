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

public sealed record ProviderHealthItemViewModel(
    string ProviderId,
    string DisplayName,
    string HealthText,
    bool IsHealthy,
    bool IsDegraded,
    bool IsUnavailable,
    string SensorCoverageText,
    string DiagnosticText,
    bool IsNeutral = false,
    bool IsOptional = false)
{
    public Avalonia.Media.Geometry StatusIconGeometry =>
        IsHealthy
            ? UiIconCatalog.Healthy
            : IsDegraded
                ? UiIconCatalog.Warning
                : (IsNeutral || IsOptional)
                    ? UiIconCatalog.Info
                    : UiIconCatalog.Critical;
}

public sealed record FanChannelItemViewModel(
    string SensorId,
    string Name,
    string SourceText,
    string RpmText,
    string PeakRpmText,
    string DutyText,
    bool IsZeroRpm = false)
{
    public double CardOpacity => IsZeroRpm ? 0.62d : 1.0d;
}

public sealed record WindowStatItemViewModel(
    string Label,
    string CurrentText,
    string MinText,
    string AvgText,
    string MaxText,
    string P95Text,
    string AccentKey)
{
    public Avalonia.Media.Geometry IconGeometry => UiIconCatalog.ForWindowStat(AccentKey, Label);
    public bool IsCpu => AccentKey == "cpu";
    public bool IsGpu => AccentKey == "gpu";
    public bool IsMemory => AccentKey == "memory";
    public bool IsStorage => AccentKey == "storage";
}

public sealed record LiveHardwareHealthItemViewModel(
    string Label,
    string Value,
    string Detail);

public sealed record HardwarePhysicalDriveOptionViewModel(
    int Index,
    string Title,
    bool IsSelected,
    IRelayCommand SelectCommand);

public sealed record CpuThreadLoadItemViewModel(
    string Label,
    string FullName,
    double UtilizationPercent,
    string ValueText,
    bool IsBusy,
    string ClockText = "")
{
    public bool HasClock => !string.IsNullOrWhiteSpace(ClockText);
}

public sealed record DriveTelemetryItemViewModel(
    string DeviceName,
    string TotalActivityText,
    double TotalActivityPercent,
    string ReadWriteActivityText,
    string TemperatureText,
    string HeadroomText,
    string ThroughputText = "",
    string SmartSummaryText = "")
{
    public bool HasThroughput => !string.IsNullOrWhiteSpace(ThroughputText);
    public bool HasSmartSummary => !string.IsNullOrWhiteSpace(SmartSummaryText);
    public Avalonia.Media.Geometry DriveIconGeometry => UiIconCatalog.ForStorageDriveName(DeviceName, SmartSummaryText);
}

public sealed record SavedAlertRuleItemViewModel(
    string SensorId,
    string SensorName,
    string ThresholdSummary,
    string StatusText);

public sealed record ThermalZoneItemViewModel(
    string SensorId,
    string Title,
    string SourceText,
    double TemperatureCelsius,
    string TemperatureText,
    string HeadroomText,
    string LimitText,
    bool IsElevated,
    bool IsCritical,
    string AccentKey)
{
    public Avalonia.Media.Geometry ZoneIconGeometry => UiIconCatalog.ForThermalZone(SensorId, Title);
    public bool IsCpu => AccentKey == "cpu";
    public bool IsGpu => AccentKey == "gpu";
    public bool IsMemory => AccentKey == "memory";
    public bool IsStorage => AccentKey == "storage";
}

public sealed partial class OverviewFocusItemViewModel : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FocusIconGeometry))]
    private string _label;

    [ObservableProperty] private string _valueText;
    [ObservableProperty] private string _detailText;
    [ObservableProperty] private bool _isWarning;
    [ObservableProperty] private bool _isCritical;

    public OverviewFocusItemViewModel(
        string label,
        string valueText,
        string detailText,
        bool isWarning,
        bool isCritical)
    {
        _label = label;
        _valueText = valueText;
        _detailText = detailText;
        _isWarning = isWarning;
        _isCritical = isCritical;
    }

    public void Update(
        string label,
        string valueText,
        string detailText,
        bool isWarning,
        bool isCritical)
    {
        Label = label;
        ValueText = valueText;
        DetailText = detailText;
        IsWarning = isWarning;
        IsCritical = isCritical;
    }

    public Avalonia.Media.Geometry FocusIconGeometry =>
        Label.Contains("功耗", StringComparison.OrdinalIgnoreCase) || Label.Contains("Power", StringComparison.OrdinalIgnoreCase)
            ? UiIconCatalog.Bolt
            : Label.Contains("热", StringComparison.OrdinalIgnoreCase) || Label.Contains("Thermal", StringComparison.OrdinalIgnoreCase)
                ? UiIconCatalog.Fire
                : Label.Contains("盘", StringComparison.OrdinalIgnoreCase) || Label.Contains("Drive", StringComparison.OrdinalIgnoreCase)
                    ? UiIconCatalog.HardDrive
                    : UiIconCatalog.Shield;
}

public partial class MainViewModel
{
    private const string MemoryKernelPagedSensorId = RuntimeSystemTelemetryProvider.MemoryKernelPagedBytesSensorId;
    private const string MemoryKernelNonpagedSensorId = RuntimeSystemTelemetryProvider.MemoryKernelNonpagedBytesSensorId;
    private const string ProcessCountSensorId = RuntimeSystemTelemetryProvider.ProcessCountSensorId;
    private const string ThreadCountSensorId = RuntimeSystemTelemetryProvider.ThreadCountSensorId;
    private const string HandleCountSensorId = RuntimeSystemTelemetryProvider.HandleCountSensorId;
    private const string GpuSharedMemorySensorId = RuntimeGpuTelemetryProvider.SharedMemoryUsageSensorId;
    private const string GpuEngine3DSensorId = RuntimeGpuTelemetryProvider.GpuEngine3DSensorId;
    private const string GpuEngineCopySensorId = RuntimeGpuTelemetryProvider.GpuEngineCopySensorId;
    private const string GpuEngineVideoDecodeSensorId = RuntimeGpuTelemetryProvider.GpuEngineVideoDecodeSensorId;
    private const string GpuEngineVideoEncodeSensorId = RuntimeGpuTelemetryProvider.GpuEngineVideoEncodeSensorId;
    private const string GpuMemoryClockSensorId = RuntimeGpuTelemetryProvider.GpuMemoryClockSensorId;
    private const string GpuPowerLimitSensorId = RuntimeGpuTelemetryProvider.GpuPowerLimitSensorId;
    private const string GpuHotSpotSensorId = RuntimeGpuTelemetryProvider.GpuHotSpotTemperatureSensorId;
    private const string GpuCoreVoltageSensorId = RuntimeGpuTelemetryProvider.GpuCoreVoltageSensorId;
    private const string GpuMemCtrlLoadSensorId = RuntimeGpuTelemetryProvider.GpuMemoryControllerLoadSensorId;
    private const string GpuBusLoadSensorId = RuntimeGpuTelemetryProvider.GpuBusLoadSensorId;
    private const string CpuCoresPowerSensorId = RuntimeProcessorClockTelemetryProvider.CpuCoresPowerSensorId;
    private const string StorageWearSensorId = RuntimeStorageHealthTelemetryProvider.WearPercentSensorId;
    private const string StoragePowerOnHoursSensorId = RuntimeStorageHealthTelemetryProvider.PowerOnHoursSensorId;

    private static readonly Regex CoreThreadRegex = new(
        @"Core\s*#(?<core>\d+)(?:\s*Thread\s*#(?<thread>\d+))?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private sealed class SensorSessionAccumulator
    {
        public double Min { get; private set; } = double.PositiveInfinity;
        public double Max { get; private set; } = double.NegativeInfinity;
        public double Sum { get; private set; }
        public int Count { get; private set; }
        public Queue<double> Recent { get; } = new();

        public void Record(double value)
        {
            if (!double.IsFinite(value))
            {
                return;
            }

            if (value < Min) Min = value;
            if (value > Max) Max = value;
            Sum += value;
            Count++;
            Recent.Enqueue(value);
            while (Recent.Count > 60)
            {
                Recent.Dequeue();
            }
        }
    }

    private readonly Dictionary<string, SensorSessionAccumulator> _sensorSessionStats = new(StringComparer.Ordinal);
    private readonly Queue<double?> _storageTemperatureHistory = new();
    private readonly Queue<double?> _gpuEngine3DHistory = new();
    private readonly Queue<double?> _gpuEngineCopyHistory = new();
    private readonly Queue<double?> _gpuEngineDecodeHistory = new();
    private readonly Queue<double?> _gpuEngineEncodeHistory = new();
    private int _goodSensorCount;
    private int _totalSensorCount;
    private int _healthyProviderCount;
    private int _degradedProviderCount;
    private int _unavailableProviderCount;

    [ObservableProperty] private string _selectedPerformanceTab = "Cpu";
    [ObservableProperty] private string _selectedSettingsTab = "General";
    [ObservableProperty] private string _selectedAlertSeverityFilter = "All";
    [ObservableProperty] private bool _showSensorIssuesOnly;
    [ObservableProperty] private bool _showGoodSensorsOnly;
    [ObservableProperty] private SensorReadingItemViewModel? _inspectedSensor;
    [ObservableProperty] private bool _thermalShowPowerOverlay = true;
    [ObservableProperty] private bool _thermalShowMemStorageOverlay;
    [ObservableProperty] private string _hardwareSpecCopyStatusText = string.Empty;
    [ObservableProperty] private IReadOnlyList<ProviderHealthItemViewModel> _providerHealthRows = Array.Empty<ProviderHealthItemViewModel>();
    [ObservableProperty] private IReadOnlyList<FanChannelItemViewModel> _thermalFanChannels = Array.Empty<FanChannelItemViewModel>();
    [ObservableProperty] private IReadOnlyList<ThermalZoneItemViewModel> _liveThermalZones = Array.Empty<ThermalZoneItemViewModel>();
    [ObservableProperty] private IReadOnlyList<WindowStatItemViewModel> _performanceWindowStats = Array.Empty<WindowStatItemViewModel>();
    [ObservableProperty] private IReadOnlyList<LiveHardwareHealthItemViewModel> _selectedHardwareLiveHealthItems = Array.Empty<LiveHardwareHealthItemViewModel>();
    [ObservableProperty] private IReadOnlyList<CpuThreadLoadItemViewModel> _cpuCoreLoads = Array.Empty<CpuThreadLoadItemViewModel>();
    [ObservableProperty] private IReadOnlyList<DriveTelemetryItemViewModel> _storageDriveTelemetryItems = Array.Empty<DriveTelemetryItemViewModel>();
    public System.Collections.ObjectModel.ObservableCollection<OverviewFocusItemViewModel> OverviewDynamicFocusItems { get; } = [];
    [ObservableProperty] private IReadOnlyList<SensorReadingItemViewModel> _recommendedFocusSensors = Array.Empty<SensorReadingItemViewModel>();
    [ObservableProperty] private IList<Point> _storageTemperatureTrendPoints = Array.Empty<Point>();
    [ObservableProperty] private IList<Point> _gpuEngine3DTrendPoints = Array.Empty<Point>();
    [ObservableProperty] private IList<Point> _gpuEngineCopyTrendPoints = Array.Empty<Point>();
    [ObservableProperty] private IList<Point> _gpuEngineDecodeTrendPoints = Array.Empty<Point>();
    [ObservableProperty] private IList<Point> _gpuEngineEncodeTrendPoints = Array.Empty<Point>();
    [ObservableProperty] private string _thermalUnavailableZonesText = string.Empty;
    [ObservableProperty] private string _cpuBoostRatioText = "--";
    [ObservableProperty] private string _persistentHistoryAverageText = "--";
    [ObservableProperty] private string _persistentHistoryYAxisMaxText = "--";
    [ObservableProperty] private string _persistentHistoryYAxisMidText = "--";
    [ObservableProperty] private string _persistentHistoryYAxisMinText = "--";

    [ObservableProperty] private double _gpuEngine3DUsage;
    [ObservableProperty] private double _gpuEngineCopyUsage;
    [ObservableProperty] private double _gpuEngineVideoDecodeUsage;
    [ObservableProperty] private double _gpuEngineVideoEncodeUsage;
    [ObservableProperty] private double _gpuSharedMemoryUsageBytes;
    [ObservableProperty] private double _gpuMemoryClockMegahertz;
    [ObservableProperty] private double _gpuPowerLimitWatts;
    [ObservableProperty] private double _memoryKernelPagedBytes;
    [ObservableProperty] private double _memoryKernelNonpagedBytes;
    [ObservableProperty] private double _osProcessCount;
    [ObservableProperty] private double _osThreadCount;
    [ObservableProperty] private double _osHandleCount;
    [ObservableProperty] private double _storageWearPercent;
    [ObservableProperty] private double _storagePowerOnHours;
    [ObservableProperty] private double _gpuHotSpotTemperature;
    [ObservableProperty] private double _gpuCoreVoltageVolts;
    [ObservableProperty] private double _gpuMemCtrlLoadPercent;
    [ObservableProperty] private double _gpuBusLoadPercent;
    [ObservableProperty] private double _cpuCoresPowerWatts;
    private sealed record PerDriveSmartSnapshot(
        string DeviceName,
        string TemperatureText,
        string LifeText,
        string WearText,
        string TbwText,
        string PowerOnHoursText,
        string PowerCyclesText,
        string ThroughputText,
        bool IsSolidState);

    private IReadOnlyList<PerDriveSmartSnapshot> _perDriveSmartSnapshots = Array.Empty<PerDriveSmartSnapshot>();
    [ObservableProperty] private int _selectedHardwareStorageDriveIndex;
    [ObservableProperty] private IReadOnlyList<HardwarePhysicalDriveOptionViewModel> _hardwareStorageDriveOptions = Array.Empty<HardwarePhysicalDriveOptionViewModel>();
    private double? _lhmStorageMaxWearPercent;
    private double? _lhmStorageMinLifePercent;
    private double? _lhmStorageMaxPowerOnHours;
    private double? _lhmStorageTotalWrittenBytes;

    // Performance tab selection
    public bool IsPerformanceTabCpu => SelectedPerformanceTab == "Cpu";
    public bool IsPerformanceTabGpu => SelectedPerformanceTab == "Gpu";
    public bool IsPerformanceTabMemory => SelectedPerformanceTab == "Memory";
    public bool IsPerformanceTabIo => SelectedPerformanceTab == "Io";

    // Settings tab selection
    public bool IsSettingsTabGeneral => SelectedSettingsTab == "General";
    public bool IsSettingsTabSampling => SelectedSettingsTab == "Sampling";
    public bool IsSettingsTabQuickOverview => SelectedSettingsTab == "QuickOverview";
    public bool IsSettingsTabGameHud => SelectedSettingsTab == "GameHud";

    // Alert severity filter selection
    public bool IsAlertSeverityAll => SelectedAlertSeverityFilter == "All";
    public bool IsAlertSeverityWarning => SelectedAlertSeverityFilter == "Warning";
    public bool IsAlertSeverityCritical => SelectedAlertSeverityFilter == "Critical";

    public IReadOnlyList<AlertEventItemViewModel> FilteredRecentAlertEvents => SelectedAlertSeverityFilter switch
    {
        "Warning" => RecentAlertEventsView.Where(static a => a.IsWarning).ToArray(),
        "Critical" => RecentAlertEventsView.Where(static a => a.IsCritical).ToArray(),
        _ => RecentAlertEventsView,
    };

    // Additional sensor type filters (Clock / Voltage / Current / DataSize / DataRate)
    public bool IsSensorTypeClock => SelectedSensorTypeFilter == "Clock";
    public bool IsSensorTypeVoltage => SelectedSensorTypeFilter == "Voltage";
    public bool IsSensorTypeCurrent => SelectedSensorTypeFilter == "Current";
    public bool IsSensorTypeDataSize => SelectedSensorTypeFilter == "DataSize";
    public bool IsSensorTypeDataRate => SelectedSensorTypeFilter == "DataRate";

    // MainWindow slim status pills (no duplicate Machine/OS already shown on HardwarePage)
    public bool HasActiveAlertBadge => CurrentAlertState is "WARNING" or "CRITICAL" or "ERROR";
    public string HeaderRuntimePillText => HasActiveAlertBadge
        ? QuickOverviewAlertStateText
        : $"{(IsEnglishLanguage ? "LIVE" : "实时")} · {SamplingIntervalRuntimeText}";

    public string HeaderProbeSummaryText => IsEnglishLanguage
        ? (_unavailableProviderCount > 0
            ? $"{_healthyProviderCount} OK · {_degradedProviderCount} DEG · {_unavailableProviderCount} N/A"
            : _degradedProviderCount > 0
                ? $"{_healthyProviderCount} OK · {_degradedProviderCount} DEG"
                : $"{_healthyProviderCount} OK · ALL READY")
        : (_unavailableProviderCount > 0
            ? $"{_healthyProviderCount} 正常 · {_degradedProviderCount} 降级 · {_unavailableProviderCount} 未就绪"
            : _degradedProviderCount > 0
                ? $"{_healthyProviderCount} 正常 · {_degradedProviderCount} 受限"
                : $"{_healthyProviderCount} 正常 · 全部就绪");

    public string TelemetryModeShortDisplayText => IsSimulationFallbackEnabled
        ? (IsEnglishLanguage ? "MIXED SOURCES / SIM LABELED" : "混合来源 · 模拟项已标记")
        : (IsEnglishLanguage ? "REAL SOURCES ONLY / READ ONLY" : "仅真实数据源 · 严格只读");

    public string ProviderHealthDisplayText => IsEnglishLanguage
        ? ProviderHealthText
        : ProviderHealthText switch
        {
            "HEALTHY" => "健康",
            "DEGRADED" => "部分受限",
            "CONNECTING" => "正在连接",
            "UNAVAILABLE" => "未就绪",
            "STREAM ERROR" => "数据流异常",
            _ => ProviderHealthText,
        };

    public string LocalInventoryStatusDisplayText => IsEnglishLanguage
        ? LocalInventoryStatusText
        : LocalInventoryStatusText switch
        {
            "AVAILABLE" => "清单已就绪",
            "LOADING" => "正在扫描",
            "FAILED" => "扫描失败",
            _ => LocalInventoryStatusText,
        };

    public string DiagnosticsPipelineSummaryText => IsEnglishLanguage
        ? $"{HeaderProbeSummaryText}  |  {_goodSensorCount}/{_totalSensorCount} good sensors  |  {SamplingIntervalRuntimeText}"
        : $"{HeaderProbeSummaryText}  |  {_goodSensorCount}/{_totalSensorCount} 有效传感器  |  周期 {SamplingIntervalRuntimeText}";

    // Overview high-value focus panel (deduplicated)
    public string OverviewMeasuredPowerBreakdownText
    {
        get
        {
            var parts = new List<string>(2);
            if (IsCpuPowerAvailable) parts.Add($"CPU {CpuPowerText}");
            if (IsGpuPowerAvailable) parts.Add($"GPU {GpuPowerText}");
            return parts.Count == 0
                ? (IsEnglishLanguage ? "Power rail not exposed" : "功耗通道未暴露")
                : string.Join(" · ", parts);
        }
    }

    public string OverviewDiskChartHeaderDetailText
    {
        get
        {
            var parts = new List<string>(3);
            if (IsStorageReadMeterAvailable || IsStorageWriteMeterAvailable)
            {
                parts.Add($"↓ {StorageReadText} · ↑ {StorageWriteText}");
            }

            if (IsStorageResponseTimeAvailable) parts.Add(StorageResponseTimeText);
            if (IsStorageQueueLengthAvailable) parts.Add($"Q {StorageQueueLengthText}");
            return parts.Count == 0 ? "--" : string.Join(" · ", parts);
        }
    }

    public string OverviewThermalHotspotText
    {
        get
        {
            if (LiveThermalZones.Count > 0)
            {
                var hottest = LiveThermalZones[0];
                return $"{hottest.Title} {hottest.TemperatureText} · {hottest.HeadroomText}";
            }

            var candidates = new List<(string Name, double Temp)>();
            if (IsCpuTemperatureAvailable) candidates.Add(("CPU", ReadoutCpuTemperature));
            if (IsGpuTemperatureAvailable) candidates.Add(("GPU", ReadoutGpuTemperature));
            if (IsMemoryTemperatureAvailable) candidates.Add((IsEnglishLanguage ? "RAM" : "内存", ReadoutMemoryTemperature));
            if (IsStorageTemperatureAvailable) candidates.Add((IsEnglishLanguage ? "SSD" : "磁盘", ReadoutStorageTemperature));
            if (candidates.Count == 0)
            {
                return "--";
            }

            var top = candidates.OrderByDescending(static item => item.Temp).First();
            var margin = Math.Max(0, 90 - Math.Round(top.Temp));
            return IsEnglishLanguage
                ? $"{top.Name} {top.Temp:0}°C · {margin:0}°C headroom"
                : $"{top.Name} {top.Temp:0}°C · 余量 {margin:0}°C";
        }
    }

    public bool IsSystemDriveLowSpace =>
        IsCurrentReading(SystemDriveFreeSpaceSensorId) && ReadoutSystemDriveFreeSpacePercent < 15d;

    public string OverviewSystemDriveSummaryText
    {
        get
        {
            var drive = LocalFixedDrives.FirstOrDefault();
            if (IsCurrentReading(SystemDriveFreeSpaceSensorId))
            {
                var pct = $"{ReadoutSystemDriveFreeSpacePercent:0.0}%";
                return drive is not null
                    ? $"{pct} · {drive.AvailableText}"
                    : pct;
            }

            return drive is not null ? drive.AvailableText : "--";
        }
    }

    public string OverviewOsScaleText =>
        IsCurrentReading(ProcessCountSensorId) && IsCurrentReading(ThreadCountSensorId) && IsCurrentReading(HandleCountSensorId)
            ? IsEnglishLanguage
                ? $"{OsProcessCount:0} proc · {OsThreadCount:N0} thr · {FormatCompactCount(OsHandleCount)} hdl"
                : $"{OsProcessCount:0} 进程 · {OsThreadCount:N0} 线程 · {FormatCompactCount(OsHandleCount)} 句柄"
            : "--";

    public string OverviewActiveNetworkLinkText
    {
        get
        {
            var active = LocalNetworkAdapters.FirstOrDefault();
            return active is null
                ? "--"
                : string.IsNullOrWhiteSpace(active.SpeedText) || active.SpeedText == "--"
                    ? active.Name
                    : $"{active.Name} · {active.SpeedText}";
        }
    }

    public string OverviewTelemetryAgentBadgeText
    {
        get
        {
            if (IsMixedDemoMode)
            {
                return IsEnglishLanguage ? "Demo Mode (SIM)" : "演示模式 (SIM)";
            }

            var parts = new List<string>(2);
            parts.Add(IsCpuTemperatureAvailable ? $"CPU {CpuTemperatureText}" : $"CPU {CpuGaugeValueText}");
            parts.Add(IsGpuTemperatureAvailable ? $"GPU {GpuTemperatureText}" : $"GPU {GpuGaugeValueText}");
            var coreSummary = string.Join(" · ", parts);
            return AgentIpcEnabled ? $"Agent · {coreSummary}" : coreSummary;
        }
    }

    public IReadOnlyList<SensorReadingItemViewModel> PinnedFavoriteSensors =>
        FavoriteSensorReadings.Count > 0
            ? FavoriteSensorReadings.Take(3).ToArray()
            : RecommendedFocusSensors;

    public string OverviewFocusSensorsHeadingText => FavoriteSensorReadings.Count > 0
        ? Text.Get("OverviewPinnedFavorites")
        : Text.Get("OverviewRecommendedFocus");

    public bool HasPinnedFavorites => PinnedFavoriteSensors.Count > 0;
    public bool HasNoPinnedFavorites => PinnedFavoriteSensors.Count == 0;

    // Performance deep-analysis formatted strings
    public bool HasCpuCoreLoads => CpuCoreLoads.Count > 0;
    public bool HasNoCpuCoreLoads => CpuCoreLoads.Count == 0;
    public bool HasStorageDriveTelemetry => StorageDriveTelemetryItems.Count > 0;
    public bool HasNoStorageDriveTelemetry => StorageDriveTelemetryItems.Count == 0;

    public string CpuCoreLoadSummaryText => CpuCoreLoads.Count == 0
        ? CpuCoreLoadText
        : IsEnglishLanguage
            ? $"{CpuCoreLoads.Count} threads · total {CpuGaugeValueText}"
            : $"{CpuCoreLoads.Count} 线程在线 · 总体 {CpuGaugeValueText}";

    public string PerformanceTabCpuKpiText => IsCpuClockAvailable ? CpuClockText : CpuUsageText;
    public string PerformanceTabCpuSubText => CpuBoostRatioText != "--" ? CpuBoostRatioText : CpuCoreLoadSummaryText;

    public string PerformanceTabGpuKpiText => IsCurrentReading(GpuEngine3DSensorId) ? $"3D {GpuEngine3DText}" : GpuUsageText;
    public string PerformanceTabGpuSubText => IsCurrentReading(GpuMemoryClockSensorId)
        ? $"{GpuMemoryClockText} · {GpuSharedMemoryText}"
        : GpuMemoryCompactText;

    public double MemoryCommitPercent
    {
        get
        {
            if (!IsCurrentReading(MemoryCommittedBytesSensorId) || !IsCurrentReading(MemoryCommitLimitBytesSensorId) || MemoryCommitLimitBytes <= 0)
            {
                return 0d;
            }

            return Math.Clamp(ReadoutMemoryCommittedBytes * 100d / MemoryCommitLimitBytes, 0d, 100d);
        }
    }

    public double MemoryCachePercent => MemoryTotalBytes > 0 && IsCurrentReading(MemoryCachedBytesSensorId)
        ? Math.Clamp(ReadoutMemoryCachedBytes * 100d / MemoryTotalBytes, 0d, 100d)
        : 0d;

    public double MemoryKernelPoolPercent => MemoryTotalBytes > 0 &&
        (IsCurrentReading(MemoryKernelPagedSensorId) || IsCurrentReading(MemoryKernelNonpagedSensorId))
        ? Math.Clamp((MemoryKernelPagedBytes + MemoryKernelNonpagedBytes) * 100d / MemoryTotalBytes, 0d, 100d)
        : 0d;

    public string MemoryAvailableCompactText =>
        IsCurrentReading(MemoryUsedBytesSensorId) && IsCurrentReading(MemoryTotalBytesSensorId)
            ? FormatBytes(ToByteCount(Math.Max(0d, MemoryTotalBytes - ReadoutMemoryUsedBytes)))
            : "--";

    public string MemoryCommitPercentText => MemoryCommitPercent > 0 ? $"{MemoryCommitPercent:0.0}%" : "--";

    public string PerformanceTabMemoryKpiText => MemoryCommitPercent > 0
        ? $"{MemoryCommitPercent:0}%"
        : MemoryUsageText;

    public string OverviewSamplingFooterText
    {
        get
        {
            var gapSuffix = _telemetryGapCount > 0
                ? (IsEnglishLanguage ? $" · {_telemetryGapCount} recovery" : $" · 恢复 {_telemetryGapCount} 次")
                : string.Empty;
            return IsEnglishLanguage
                ? $"Sampling OK · {SamplingIntervalRuntimeText} · {_historySamples.Count} frames{gapSuffix}"
                : $"采样正常 · 周期 {SamplingIntervalRuntimeText} · 缓存 {_historySamples.Count} 帧{gapSuffix}";
        }
    }

    public string OverviewPersistenceBadgeText => PersistentHistoryState switch
    {
        "ERROR" => IsEnglishLanguage ? "In-memory cache" : "仅内存实时缓存",
        _ => IsEnglishLanguage ? "30-day auto retention" : "自动保留 30 天",
    };

    public string PerformanceWindowSampleCountText => IsEnglishLanguage
        ? $"Samples {_historySamples.Count:N0}"
        : $"样本 {_historySamples.Count:N0} 帧";

    [RelayCommand]
    private void ResetPerformanceWindowStats()
    {
        _sensorSessionStats.Clear();
        if (_historySamples.Count > 1)
        {
            var latest = _historySamples.Last();
            _historySamples.Clear();
            _historySamples.Enqueue(latest);
        }

        UpdatePerformanceWindowStats();
        OnPropertyChanged(nameof(PerformanceWindowSampleCountText));
        NotifyInspectedSensorChanged();
    }

    public string PerformancePercentChartScaleText => $"0% – 100% · {LiveLoadRangeText}";

    public string CpuPeakThreadClockText
    {
        get
        {
            var clocks = CpuCoreLoads
                .Where(static c => c.HasClock)
                .Select(static c => c.ClockText)
                .ToArray();
            if (clocks.Length == 0)
            {
                return CpuClockText;
            }

            var maxGhz = 0d;
            foreach (var c in clocks)
            {
                var numPart = c.Replace(" GHz", string.Empty, StringComparison.Ordinal);
                if (double.TryParse(numPart, NumberStyles.Float, CultureInfo.InvariantCulture, out var ghz) && ghz > maxGhz)
                {
                    maxGhz = ghz;
                }
            }

            return maxGhz > 0d ? $"{maxGhz:0.00} GHz" : CpuClockText;
        }
    }

    public string MemoryCommittedWithPercentText =>
        MemoryCommitPercent > 0
            ? $"{MemoryCommittedText} ({MemoryCommitPercent:0.0}%)"
            : MemoryCommittedText;

    public string MemoryKernelPoolCombinedText
    {
        get
        {
            if (!IsCurrentReading(MemoryKernelPagedSensorId) && !IsCurrentReading(MemoryKernelNonpagedSensorId))
            {
                return "--";
            }

            var total = MemoryKernelPagedBytes + MemoryKernelNonpagedBytes;
            return IsEnglishLanguage
                ? $"{FormatBytes(ToByteCount(total))} (P {MemoryKernelPagedText} · NP {MemoryKernelNonpagedText})"
                : $"{FormatBytes(ToByteCount(total))} (分页 {MemoryKernelPagedText} · 非分页 {MemoryKernelNonpagedText})";
        }
    }

    public string PerformanceTabMemorySubText =>
        IsCurrentReading(MemoryKernelPagedSensorId) || IsCurrentReading(MemoryKernelNonpagedSensorId)
            ? (IsEnglishLanguage
                ? $"Paged {MemoryKernelPagedText} · Non-paged {MemoryKernelNonpagedText}"
                : $"分页池 {MemoryKernelPagedText} · 非分页 {MemoryKernelNonpagedText}")
            : MemoryCapacityUsageText;

    public string PerformanceTabIoKpiText => IsStorageResponseTimeAvailable ? StorageResponseTimeText : StorageActiveText;
    public string PerformanceTabIoSubText => $"{NetworkReceiveText} ↓ · {NetworkTransmitText} ↑";

    public string GpuEngine3DText => FormatOptionalPercent(GpuEngine3DSensorId, GpuEngine3DUsage);
    public string GpuEngineCopyText => FormatOptionalPercent(GpuEngineCopySensorId, GpuEngineCopyUsage);
    public string GpuEngineVideoDecodeText => FormatOptionalPercent(GpuEngineVideoDecodeSensorId, GpuEngineVideoDecodeUsage);
    public string GpuEngineVideoEncodeText => FormatOptionalPercent(GpuEngineVideoEncodeSensorId, GpuEngineVideoEncodeUsage);
    public string GpuSharedMemoryText => IsCurrentReading(GpuSharedMemorySensorId)
        ? FormatBytes(ToByteCount(GpuSharedMemoryUsageBytes))
        : "--";
    public string GpuMemoryClockText => IsCurrentReading(GpuMemoryClockSensorId)
        ? $"{GpuMemoryClockMegahertz:0} MHz"
        : "--";
    public string GpuPowerLimitText => IsCurrentReading(GpuPowerLimitSensorId)
        ? $"{GpuPowerText} / {GpuPowerLimitWatts:0} W"
        : GpuPowerText;
    public double GpuPowerHeadroomPercent => IsGpuPowerAvailable && IsCurrentReading(GpuPowerLimitSensorId) && GpuPowerLimitWatts > 0
        ? Math.Clamp(ReadoutGpuPower * 100d / GpuPowerLimitWatts, 0d, 100d)
        : 0d;
    public double GpuDedicatedMemoryPercent => IsGpuMemoryMeterAvailable && GpuDedicatedMemoryCapacityBytes > 0
        ? Math.Clamp(ReadoutGpuDedicatedMemoryUsageBytes * 100d / GpuDedicatedMemoryCapacityBytes, 0d, 100d)
        : 0d;
    public string GpuHotSpotTemperatureText => IsCurrentReading(GpuHotSpotSensorId)
        ? $"{GpuHotSpotTemperature:0.0}°C"
        : "--";
    public string GpuCoreVoltageText => IsCurrentReading(GpuCoreVoltageSensorId)
        ? $"{GpuCoreVoltageVolts:0.000} V"
        : "--";
    public string GpuMemCtrlLoadText => FormatOptionalPercent(GpuMemCtrlLoadSensorId, GpuMemCtrlLoadPercent);
    public string GpuBusLoadText => FormatOptionalPercent(GpuBusLoadSensorId, GpuBusLoadPercent);
    public string CpuCoresPowerText => IsCurrentReading(CpuCoresPowerSensorId)
        ? $"{CpuCoresPowerWatts:0.0} W"
        : "--";
    public string MemoryCommitLimitText => IsCurrentReading(MemoryCommitLimitBytesSensorId) && MemoryCommitLimitBytes > 0
        ? FormatBytes(ToByteCount(MemoryCommitLimitBytes))
        : "--";
    public string MemoryModuleSummaryText
    {
        get
        {
            var memGroup = LocalHardwareGroups.FirstOrDefault(static g => g.Category == HardwareInventoryCategory.Memory);
            var validItems = memGroup?.Items.Where(static i => !i.IsUnavailable).ToArray() ?? Array.Empty<SystemHardwareDetailItemViewModel>();
            if (validItems.Length == 0)
            {
                return LocalMemoryText;
            }

            var first = validItems[0];
            var countPrefix = validItems.Length > 1 ? $"{validItems.Length} × " : "1 × ";
            var ratePart = IsMemoryDataRateMeterAvailable ? $" · {MemoryConfiguredDataRateText}" : string.Empty;
            return $"{countPrefix}{LocalMemoryText}{ratePart} · {first.Name}";
        }
    }
    public string MemoryKernelPagedText => IsCurrentReading(MemoryKernelPagedSensorId)
        ? FormatBytes(ToByteCount(MemoryKernelPagedBytes))
        : "--";
    public string MemoryKernelNonpagedText => IsCurrentReading(MemoryKernelNonpagedSensorId)
        ? FormatBytes(ToByteCount(MemoryKernelNonpagedBytes))
        : "--";
    public string OsProcessCountText => IsCurrentReading(ProcessCountSensorId) ? $"{OsProcessCount:N0}" : "--";
    public string OsThreadCountText => IsCurrentReading(ThreadCountSensorId) ? $"{OsThreadCount:N0}" : "--";
    public string OsHandleCountText => IsCurrentReading(HandleCountSensorId) ? $"{OsHandleCount:N0}" : "--";
    public string StorageWearText => _lhmStorageMaxWearPercent is { } lhmWear && lhmWear > 0
        ? $"{lhmWear:0}%"
        : IsCurrentReading(StorageWearSensorId)
            ? $"{StorageWearPercent:0}%"
            : _lhmStorageMaxWearPercent is { } zeroWear
                ? $"{zeroWear:0}%"
                : "--";
    public string StorageLifeText => _lhmStorageMinLifePercent is { } life
        ? $"{life:0}%"
        : IsCurrentReading(StorageWearSensorId)
            ? $"{Math.Clamp(100d - StorageWearPercent, 0d, 100d):0}%"
            : "--";
    public string StorageTbwText => _lhmStorageTotalWrittenBytes is { } tbw && tbw > 0
        ? FormatBytes(ToByteCount(tbw))
        : "--";
    public string StoragePowerOnHoursText
    {
        get
        {
            var hours = _lhmStorageMaxPowerOnHours is > 0
                ? Math.Max(_lhmStorageMaxPowerOnHours.Value, IsCurrentReading(StoragePowerOnHoursSensorId) ? StoragePowerOnHours : 0d)
                : (IsCurrentReading(StoragePowerOnHoursSensorId) ? StoragePowerOnHours : (double?)null);
            return hours.HasValue
                ? (IsEnglishLanguage ? $"{hours.Value:N0} h" : $"{hours.Value:N0} 小时")
                : "--";
        }
    }

    public IReadOnlyList<SavedAlertRuleItemViewModel> SavedAlertRuleItems => _alertRules.Values
        .OrderBy(static r => r.DisplayName, StringComparer.OrdinalIgnoreCase)
        .Select(rule =>
        {
            var dir = rule.Direction == SensorAlertDirection.Below
                ? (IsEnglishLanguage ? "<" : "低于")
                : (IsEnglishLanguage ? ">" : "高于");
            var unit = PersistentHistorySensorItemViewModel.From(
                new TelemetryHistorySensorInfo(rule.SensorId, rule.DisplayName, string.Empty, rule.Unit, DateTimeOffset.UtcNow)).UnitText;
            var unitSuffix = unit == "VALUE" ? string.Empty : $" {unit}";
            var thresh = IsEnglishLanguage
                ? $"{dir} Warn {rule.WarningThreshold:0.##}{unitSuffix} / Crit {rule.CriticalThreshold:0.##}{unitSuffix}"
                : $"{dir} 警告 {rule.WarningThreshold:0.##}{unitSuffix} · 严重 {rule.CriticalThreshold:0.##}{unitSuffix}";
            var state = !rule.Enabled
                ? (IsEnglishLanguage ? "DISABLED" : "已停用")
                : rule.MutedUntil is { } until && until > DateTimeOffset.UtcNow
                    ? (IsEnglishLanguage ? $"MUTED {until.ToLocalTime():HH:mm}" : $"静音至 {until.ToLocalTime():HH:mm}")
                    : (IsEnglishLanguage ? "ACTIVE" : "监控中");
            return new SavedAlertRuleItemViewModel(rule.SensorId, rule.DisplayName, thresh, state);
        })
        .ToArray();

    public bool HasSavedAlertRules => _alertRules.Count > 0;
    public bool HasNoSavedAlertRules => _alertRules.Count == 0;

    public bool HasAlertRuleStatusSummary =>
        _alertRules.Count > 0 || !string.Equals(AlertRuleMuteText, Text.Get("AlertRuleNotMuted"), StringComparison.Ordinal);

    public string AlertRuleStatusSummaryText
    {
        get
        {
            var isMuted = !string.Equals(AlertRuleMuteText, Text.Get("AlertRuleNotMuted"), StringComparison.Ordinal);
            if (isMuted)
            {
                return _alertRules.Count > 0
                    ? $"{AlertRuleMuteText}  ·  {AlertRuleCountText}"
                    : AlertRuleMuteText;
            }

            return _alertRules.Count > 0
                ? (IsEnglishLanguage ? $"Active: {_alertRules.Count} custom rule(s)" : $"当前已生效 {_alertRules.Count} 条自定义规则")
                : string.Empty;
        }
    }

    public string CustomAlertRulesSettingSummaryText => _alertRules.Count > 0
        ? (IsEnglishLanguage ? $"{_alertRules.Count} custom alert rule(s) configured" : $"当前已配置 {_alertRules.Count} 条自定义告警规则")
        : (IsEnglishLanguage ? "No custom rules · built-in thermal alerts active" : "暂未添加自定义规则 · 默认高温保护运行中");

    public string PerformanceMemoryDetailText => MemoryCapacityUsageText;
    public string PerformanceStorageDetailText =>
        IsStorageResponseTimeAvailable
            ? $"{StorageResponseTimeText} · Q {StorageQueueLengthText}"
            : $"{StorageReadText} / {StorageWriteText}";

    // Thermal upgraded metrics
    public bool HasThermalFanChannels => ThermalFanChannels.Count > 0;
    public bool HasNoThermalFanChannels => ThermalFanChannels.Count == 0;
    public bool HasLiveThermalZones => LiveThermalZones.Count > 0;
    public bool HasNoLiveThermalZones => LiveThermalZones.Count == 0;
    public bool HasThermalUnavailableZones => !string.IsNullOrWhiteSpace(ThermalUnavailableZonesText);

    public string ThermalLegendCpuText => IsCpuTemperatureAvailable
        ? $"— CPU {CpuTemperatureText}"
        : "— CPU";

    public string ThermalLegendGpuText => IsGpuTemperatureAvailable
        ? $"— GPU {GpuTemperatureText}"
        : "— GPU";

    public string ThermalLegendStorageText => IsStorageTemperatureAvailable
        ? $"{Text.Get("ThermalSsdSeries")} {StorageTemperatureText}"
        : Text.Get("ThermalSsdSeries");

    public string ThermalBalanceDetailText
    {
        get
        {
            var zones = LiveThermalZones.Count;
            var fans = ThermalFanChannels.Count;
            return IsEnglishLanguage
                ? $"{zones} live zone(s) · {fans} fan channel(s) · {CombinedPowerText}"
                : $"{zones} 个实时温区 · {fans} 个风扇通道 · {CombinedPowerText}";
        }
    }

    // Hardware copy spec & asset health
    public bool HasHardwareSpecCopyStatus => !string.IsNullOrWhiteSpace(HardwareSpecCopyStatusText);
    public bool HasSelectedHardwareLiveHealth => SelectedHardwareLiveHealthItems.Count > 0;
    public bool ShowHardwareVolumeUsage => SelectedHardwareGroup?.Category == HardwareInventoryCategory.Storage && LocalFixedDrives.Count > 0;
    public bool ShowHardwareStorageDriveSelector => SelectedHardwareGroup?.Category == HardwareInventoryCategory.Storage && HardwareStorageDriveOptions.Count > 1;

    // QuickOverview smart Memory fallback (replaces dead "未暴露" row with Available RAM)
    public string QuickOverviewMemoryThirdLabelText => IsMemoryTemperatureAvailable
        ? Text.Get("QuickOverviewTemperature")
        : Text.Get("QuickOverviewAvailableRam");

    public string QuickOverviewMemoryThirdValueText => IsMemoryTemperatureAvailable
        ? MemoryTemperatureText
        : MemoryAvailableCompactText;

    // Sensor inspector (unified with favorite toggle & alias)
    public bool HasInspectedSensor => InspectedSensor is not null;
    public bool HasNoInspectedSensor => InspectedSensor is null;
    public bool HasInspectedSensorIssue => InspectedSensor is { IsGood: false };
    public bool InspectedSensorIsFavorite => InspectedSensor?.IsFavorite == true;
    public string InspectedSensorFavoriteButtonText => InspectedSensorIsFavorite
        ? Text.Get("SensorUnstarToggle")
        : Text.Get("SensorStarToggle");
    public string InspectedSensorTitleText => InspectedSensor?.LocalizedDisplayName ?? "--";
    public string InspectedSensorSubtitleText => InspectedSensor is null
        ? string.Empty
        : $"{InspectedSensor.DeviceName} · {InspectedSensor.ProviderDisplayText}";
    public string InspectedSensorValueText => InspectedSensor?.ValueText ?? "--";
    public string InspectedSensorValueWithUnitText => InspectedSensor?.ValueWithUnitText ?? "--";
    public string InspectedSensorDiagnosticText => InspectedSensor?.LocalizedSourceDetail ?? "--";

    [RelayCommand]
    private async Task CopyInspectedSensorIdAsync()
    {
        if (InspectedSensor is null)
        {
            return;
        }

        if (Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime { MainWindow: { } window } &&
            Avalonia.Controls.TopLevel.GetTopLevel(window)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(InspectedSensor.Id).ConfigureAwait(true);
        }
    }

    public string InspectedSensorMinText => FormatInspectedStat(static stat => stat.Min);
    public string InspectedSensorAvgText => FormatInspectedStat(static stat => stat.Count > 0 ? stat.Sum / stat.Count : double.NaN);
    public string InspectedSensorMaxText => FormatInspectedStat(static stat => stat.Max);

    public IList<Point> InspectedSensorSparklinePoints
    {
        get
        {
            if (InspectedSensor is null ||
                !_sensorSessionStats.TryGetValue(InspectedSensor.Id, out var stat) ||
                stat.Recent.Count < 2)
            {
                return Array.Empty<Point>();
            }

            var values = stat.Recent.ToArray();
            var min = values.Min();
            var max = values.Max();
            var range = Math.Max(1e-3, max - min);
            var points = new Point[values.Length];
            for (var i = 0; i < values.Length; i++)
            {
                var x = i * 1000d / (values.Length - 1);
                var y = 76d - ((values[i] - min) / range) * 68d;
                points[i] = new Point(x, Math.Clamp(y, 4d, 76d));
            }

            return points;
        }
    }

    // History unified export status + game session structured recap
    public string UnifiedHistoryExportStatusText
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(PersistentHistoryExportText) &&
                PersistentHistoryExportText is not ("--" or "NOT EXPORTED"))
            {
                return PersistentHistoryExportText;
            }

            if (!string.IsNullOrWhiteSpace(CsvPreviewStatusText) &&
                CsvPreviewStatusText is not ("--" or "NOT PREPARED"))
            {
                return CsvPreviewStatusText;
            }

            return IsEnglishLanguage
                ? "Ready · exports save locally to Documents\\TuringInsight\\Exports"
                : "尚未导出 · 导出文件将保存至本机「文档\\TuringInsight\\Exports」";
        }
    }

    public string GameSessionRecapHeadlineText => LastGameSession is { } session
        ? $"{session.ProcessName} · {Math.Max(1, (int)(session.EndedAt - session.StartedAt).TotalMinutes)} min"
        : Text.Get("GameSessionEmpty");

    public string GameSessionRecapMetricsText => LastGameSession is { } session
        ? $"FPS {session.MeanFpsSample?.ToString("0.0", CultureInfo.InvariantCulture) ?? "--"} · " +
          $"1%L {session.LowestRollingOnePercentLow?.ToString("0.0", CultureInfo.InvariantCulture) ?? "--"} · " +
          $"CPU {session.PeakCpuUtilizationPercent?.ToString("0", CultureInfo.InvariantCulture) ?? "--"}%/{session.PeakCpuTemperatureCelsius?.ToString("0", CultureInfo.InvariantCulture) ?? "--"}°C · " +
          $"GPU {session.PeakGpuUtilizationPercent?.ToString("0", CultureInfo.InvariantCulture) ?? "--"}%/{session.PeakGpuTemperatureCelsius?.ToString("0", CultureInfo.InvariantCulture) ?? "--"}°C"
        : (IsEnglishLanguage
            ? "Launch and exit any foreground game to auto-generate mean FPS, 1% Low, and peak thermal recap here."
            : "运行全屏或前台游戏并退出后，此处将自动生成平均 FPS、1% Low 与最高温度复盘摘要。");


    private void JumpToPersistentSensor(string sensorId)
    {
        var match = PersistentHistorySensors.FirstOrDefault(s =>
            string.Equals(s.Id, sensorId, StringComparison.Ordinal));
        if (match is null)
        {
            var latestSnap = _snapshotHistory.LastOrDefault();
            var descriptor = latestSnap?.Sensors.FirstOrDefault(s => string.Equals(s.Id, sensorId, StringComparison.Ordinal));
            var device = descriptor is null
                ? null
                : latestSnap?.Devices.FirstOrDefault(d => string.Equals(d.Id, descriptor.DeviceId, StringComparison.Ordinal));
            var liveItem = AllSensorReadings.FirstOrDefault(s => string.Equals(s.Id, sensorId, StringComparison.Ordinal));

            if (descriptor is not null)
            {
                match = PersistentHistorySensorItemViewModel.From(
                    new TelemetryHistorySensorInfo(
                        descriptor.Id,
                        descriptor.Name,
                        device?.Name ?? liveItem?.DeviceName ?? "Local Device",
                        descriptor.Unit,
                        DateTimeOffset.UtcNow),
                    _sensorAliases);
            }
            else if (liveItem is not null)
            {
                match = new PersistentHistorySensorItemViewModel(
                    liveItem.Id,
                    liveItem.DisplayName,
                    liveItem.SensorName,
                    liveItem.DeviceName,
                    SensorUnit.None,
                    string.IsNullOrWhiteSpace(liveItem.UnitText) ? "VALUE" : liveItem.UnitText,
                    DateTimeOffset.UtcNow);
            }

            if (match is not null)
            {
                PersistentHistorySensors = new[] { match }.Concat(PersistentHistorySensors).ToArray();
            }
        }

        if (match is not null)
        {
            SelectedPersistentHistorySensor = match;
        }

        NavigateToPage("History");
    }

    partial void OnSelectedPerformanceTabChanged(string value)
    {
        OnPropertyChanged(nameof(IsPerformanceTabCpu));
        OnPropertyChanged(nameof(IsPerformanceTabGpu));
        OnPropertyChanged(nameof(IsPerformanceTabMemory));
        OnPropertyChanged(nameof(IsPerformanceTabIo));
        RefreshActivePageInsights();
    }

    partial void OnSelectedSettingsTabChanged(string value)
    {
        OnPropertyChanged(nameof(IsSettingsTabGeneral));
        OnPropertyChanged(nameof(IsSettingsTabSampling));
        OnPropertyChanged(nameof(IsSettingsTabQuickOverview));
        OnPropertyChanged(nameof(IsSettingsTabGameHud));
        OnPropertyChanged(nameof(IsSettingsTabEnvironment));
        OnPropertyChanged(nameof(IsSettingsTabAbout));
        if (value == "Environment")
        {
            EnsureEnvironmentChecksLoadedOnSettingsVisit();
        }
        else if (value == "About")
        {
            NotifyAboutProperties();
        }
    }

    partial void OnSelectedAlertSeverityFilterChanged(string value)
    {
        OnPropertyChanged(nameof(IsAlertSeverityAll));
        OnPropertyChanged(nameof(IsAlertSeverityWarning));
        OnPropertyChanged(nameof(IsAlertSeverityCritical));
        OnPropertyChanged(nameof(FilteredRecentAlertEvents));
    }

    partial void OnHardwareSpecCopyStatusTextChanged(string value) =>
        OnPropertyChanged(nameof(HasHardwareSpecCopyStatus));

    partial void OnThermalFanChannelsChanged(IReadOnlyList<FanChannelItemViewModel> value)
    {
        OnPropertyChanged(nameof(HasThermalFanChannels));
        OnPropertyChanged(nameof(HasNoThermalFanChannels));
        OnPropertyChanged(nameof(ThermalBalanceDetailText));
        OnPropertyChanged(nameof(ThermalLegendCpuText));
        OnPropertyChanged(nameof(ThermalLegendGpuText));
        OnPropertyChanged(nameof(ThermalLegendStorageText));
    }

    public int CpuCoreMatrixColumns => CpuCoreLoads.Count switch
    {
        <= 4 => Math.Max(1, CpuCoreLoads.Count),
        <= 8 => 4,
        _ => 6,
    };

    public int ThermalZoneColumns => LiveThermalZones.Count switch
    {
        <= 1 => 1,
        2 => 2,
        3 => 3,
        _ => 4,
    };

    partial void OnLiveThermalZonesChanged(IReadOnlyList<ThermalZoneItemViewModel> value)
    {
        OnPropertyChanged(nameof(HasLiveThermalZones));
        OnPropertyChanged(nameof(HasNoLiveThermalZones));
        OnPropertyChanged(nameof(ThermalZoneColumns));
        OnPropertyChanged(nameof(ThermalBalanceDetailText));
        OnPropertyChanged(nameof(ThermalLegendCpuText));
        OnPropertyChanged(nameof(ThermalLegendGpuText));
        OnPropertyChanged(nameof(ThermalLegendStorageText));
        OnPropertyChanged(nameof(OverviewThermalHotspotText));
    }

    partial void OnThermalUnavailableZonesTextChanged(string value) =>
        OnPropertyChanged(nameof(HasThermalUnavailableZones));

    partial void OnCpuCoreLoadsChanged(IReadOnlyList<CpuThreadLoadItemViewModel> value)
    {
        OnPropertyChanged(nameof(HasCpuCoreLoads));
        OnPropertyChanged(nameof(HasNoCpuCoreLoads));
        OnPropertyChanged(nameof(CpuCoreMatrixColumns));
        OnPropertyChanged(nameof(CpuCoreLoadSummaryText));
        OnPropertyChanged(nameof(PerformanceTabCpuSubText));
    }

    partial void OnStorageDriveTelemetryItemsChanged(IReadOnlyList<DriveTelemetryItemViewModel> value)
    {
        OnPropertyChanged(nameof(HasStorageDriveTelemetry));
        OnPropertyChanged(nameof(HasNoStorageDriveTelemetry));
    }

    partial void OnSelectedHardwareLiveHealthItemsChanged(IReadOnlyList<LiveHardwareHealthItemViewModel> value)
    {
        OnPropertyChanged(nameof(HasSelectedHardwareLiveHealth));
        OnPropertyChanged(nameof(ShowHardwareVolumeUsage));
        OnPropertyChanged(nameof(ShowHardwareStorageDriveSelector));
    }


    private void UpdateCpuCoreLoads(HardwareSnapshot snapshot)
    {
        var readingsById = snapshot.Readings.ToDictionary(static r => r.SensorId, StringComparer.Ordinal);
        var items = new List<(int Core, int Thread, CpuThreadLoadItemViewModel Item)>();

        foreach (var sensor in snapshot.Sensors)
        {
            if (sensor.Kind != SensorKind.Utilization || sensor.Unit != SensorUnit.Percent)
            {
                continue;
            }

            if (!IsSimulationFallbackEnabled && sensor.Id.StartsWith("simulated/", StringComparison.Ordinal))
            {
                continue;
            }

            var match = CoreThreadRegex.Match(sensor.Name);
            if (!match.Success)
            {
                continue;
            }

            if (!readingsById.TryGetValue(sensor.Id, out var reading) ||
                reading.Quality is not (SensorQuality.Good or SensorQuality.Estimated) ||
                reading.Value is not double pct ||
                !double.IsFinite(pct))
            {
                continue;
            }

            var core = int.Parse(match.Groups["core"].Value, CultureInfo.InvariantCulture);
            var thread = match.Groups["thread"].Success
                ? int.Parse(match.Groups["thread"].Value, CultureInfo.InvariantCulture)
                : 0;
            var label = thread > 0 ? $"C{core}·T{thread}" : $"Core {core}";
            var clamped = Math.Clamp(pct, 0d, 100d);
            items.Add((core, thread, new CpuThreadLoadItemViewModel(
                label,
                sensor.Name,
                clamped,
                $"{clamped:0.0}%",
                clamped >= 70d)));
        }

        var sorted = items
            .OrderBy(static x => x.Core)
            .ThenBy(static x => x.Thread)
            .Take(32)
            .ToArray();

        var withClocks = new CpuThreadLoadItemViewModel[sorted.Length];
        for (var i = 0; i < sorted.Length; i++)
        {
            var baseItem = sorted[i].Item;
            var clockSensorId = RuntimeProcessorClockTelemetryProvider.ThreadClockSensorId(i);
            var clockText = readingsById.TryGetValue(clockSensorId, out var clockReading) &&
                            clockReading.Quality is SensorQuality.Good or SensorQuality.Estimated &&
                            clockReading.Value is double mhz && mhz > 0
                ? $"{mhz / 1000d:0.00} GHz"
                : string.Empty;
            withClocks[i] = baseItem with { ClockText = clockText };
        }

        CpuCoreLoads = withClocks;
    }


    private void UpdateOverviewDynamicFocus()
    {
        var items = new List<OverviewFocusItemViewModel>();

        // 1. System drive free space (elevate warning when < 15%, critical when < 8%)
        if (IsCurrentReading(SystemDriveFreeSpaceSensorId))
        {
            var freePct = ReadoutSystemDriveFreeSpacePercent;
            items.Add(new OverviewFocusItemViewModel(
                Text.Get("OverviewSystemDrive"),
                OverviewSystemDriveSummaryText,
                freePct < 8d
                    ? (IsEnglishLanguage ? "Critically low space" : "空间告急，建议清理")
                    : freePct < 15d
                        ? (IsEnglishLanguage ? "Low disk space" : "剩余空间偏低")
                        : (IsEnglishLanguage ? "Healthy margin" : "空间充裕"),
                freePct < 15d && freePct >= 8d,
                freePct < 8d));
        }

        // 2. Thermal hotspot (using live thermal zones with real NVMe/GPU headroom)
        items.Add(new OverviewFocusItemViewModel(
            Text.Get("OverviewThermalHotspot"),
            OverviewThermalHotspotText,
            LiveThermalZones.Count > 0 ? LiveThermalZones[0].LimitText : ThermalStateText,
            LiveThermalZones.Any(static z => z.IsElevated),
            LiveThermalZones.Any(static z => z.IsCritical)));

        // 3. Single deduplicated Measured Power / Top Fan row
        if (IsCpuPowerAvailable || IsGpuPowerAvailable)
        {
            var topFan = ThermalFanChannels.FirstOrDefault();
            string fanDetail;
            if (topFan is not null)
            {
                fanDetail = $"{(IsEnglishLanguage ? topFan.Name : SensorReadingItemViewModel.LocalizeCommonSensorName(topFan.Name))} {topFan.RpmText}";
            }
            else if (IsCurrentReading(_activeCpuFanSensorId))
            {
                fanDetail = IsEnglishLanguage ? $"CPU fan {CpuFanRpm:0} RPM" : $"CPU 风扇 {CpuFanRpm:0} RPM";
            }
            else if (IsCurrentReading(_activeGpuFanRpmSensorId))
            {
                fanDetail = IsEnglishLanguage ? $"GPU fan {GpuFanRpm:0} RPM" : $"GPU 风扇 {GpuFanRpm:0} RPM";
            }
            else
            {
                fanDetail = Text.Get("ReadOnly");
            }
            items.Add(new OverviewFocusItemViewModel(
                Text.Get("OverviewMeasuredPower"),
                OverviewMeasuredPowerBreakdownText,
                fanDetail,
                false,
                false));
        }

        // 4. Session Peak Summary (replaces 100% duplicate Committed/Cached row)
        var peakParts = new List<string>(2);
        if (_sensorSessionStats.TryGetValue(_activeCpuTemperatureSensorId, out var cpuTempStat) && cpuTempStat.Count > 0)
        {
            peakParts.Add($"CPU {cpuTempStat.Max:0}°C");
        }
        if (_sensorSessionStats.TryGetValue(_activeGpuTemperatureSensorId, out var gpuTempStat) && gpuTempStat.Count > 0)
        {
            peakParts.Add($"GPU {gpuTempStat.Max:0}°C");
        }

        if (peakParts.Count > 0)
        {
            var peakCpuW = _sensorSessionStats.TryGetValue(_activeCpuPowerSensorId, out var cpw) && cpw.Count > 0 ? cpw.Max : 0d;
            var peakGpuW = _sensorSessionStats.TryGetValue(_activeGpuPowerSensorId, out var gpw) && gpw.Count > 0 ? gpw.Max : 0d;
            var peakPowerSum = peakCpuW + peakGpuW;
            var powerDetail = peakPowerSum > 0.5d
                ? (IsEnglishLanguage ? $"Session peak power {peakPowerSum:0} W" : $"本次会话峰值功耗 {peakPowerSum:0} W")
                : (IsEnglishLanguage ? "Session peak temperatures" : "本次会话最高温度记录");
            items.Add(new OverviewFocusItemViewModel(
                Text.Get("OverviewSessionPeaks"),
                string.Join(" · ", peakParts),
                powerDetail,
                false,
                false));
        }

        // Update ObservableCollection in-place so Avalonia keeps the 4 ContentPresenter
        // subtrees alive instead of destroying & recreating them every sampling tick.
        var targetCount = Math.Min(4, items.Count);
        for (var i = 0; i < targetCount; i++)
        {
            var next = items[i];
            if (i < OverviewDynamicFocusItems.Count)
            {
                OverviewDynamicFocusItems[i].Update(
                    next.Label,
                    next.ValueText,
                    next.DetailText,
                    next.IsWarning,
                    next.IsCritical);
            }
            else
            {
                OverviewDynamicFocusItems.Add(next);
            }
        }
        while (OverviewDynamicFocusItems.Count > targetCount)
        {
            OverviewDynamicFocusItems.RemoveAt(OverviewDynamicFocusItems.Count - 1);
        }

        // Populate smart auto-focus sensors when user hasn't starred favorites yet,
        // replacing the array only when the selected sensor set changes.
        var nextRecommended = AllSensorReadings
            .Where(static s => s.IsGood && !s.Id.StartsWith("simulated/", StringComparison.Ordinal))
            .OrderByDescending(static s => s.SensorKind == "Temperature" ? 3 : s.SensorKind == "FanSpeed" ? 2 : 1)
            .ThenByDescending(static s => s.Id.Contains("composite", StringComparison.OrdinalIgnoreCase) || s.Id.Contains("core", StringComparison.OrdinalIgnoreCase))
            .Take(3)
            .ToArray();
        var recommendedChanged = RecommendedFocusSensors is null || nextRecommended.Length != RecommendedFocusSensors.Count;
        if (!recommendedChanged && RecommendedFocusSensors is not null)
        {
            for (var i = 0; i < nextRecommended.Length; i++)
            {
                if (!string.Equals(nextRecommended[i].Id, RecommendedFocusSensors[i].Id, StringComparison.Ordinal))
                {
                    recommendedChanged = true;
                    break;
                }
            }
        }
        if (recommendedChanged)
        {
            RecommendedFocusSensors = nextRecommended;
        }
    }

    private void UpdatePerformanceWindowStats()
    {
        var samples = _historySamples.ToArray();
        var rows = new List<WindowStatItemViewModel>
        {
            BuildWindowStat("CPU", CpuUsageText, samples.Select(static s => s.CpuUtilization), "%", "cpu"),
            BuildSessionStat(Text.Get("MetricFrequency"), CpuClockText, _activeCpuClockSensorId, " GHz", 0.001d, "cpu"),
            BuildWindowStat("GPU", GpuUsageText, samples.Select(static s => s.GpuUtilization), "%", "gpu"),
            BuildSessionStat(Text.Get("GpuCore"), GpuTemperatureText, _activeGpuTemperatureSensorId, "°C", 1d, "gpu"),
            BuildWindowStat(Text.Get("Memory"), MemoryUsageText, samples.Select(static s => s.MemoryUtilization), "%", "memory"),
            BuildWindowStat(Text.Get("OverviewDiskActivity"), StorageActiveText, samples.Select(static s => s.StorageActivity), "%", "storage"),
        };
        PerformanceWindowStats = rows;
    }

    private WindowStatItemViewModel BuildSessionStat(
        string label,
        string current,
        string sensorId,
        string unit,
        double scale,
        string accentKey)
    {
        if (!_sensorSessionStats.TryGetValue(sensorId, out var stat) || stat.Recent.Count == 0)
        {
            return new WindowStatItemViewModel(label, current, "--", "--", "--", "--", accentKey);
        }

        var valid = stat.Recent.Select(v => v * scale).OrderBy(static v => v).ToArray();
        var p95Index = Math.Clamp((int)Math.Ceiling(valid.Length * 0.95d) - 1, 0, valid.Length - 1);
        var fmt = unit == "°C" ? "0" : unit == " GHz" ? "0.00" : "0.0";
        return new WindowStatItemViewModel(
            label,
            current,
            $"{valid[0].ToString(fmt, CultureInfo.InvariantCulture)}{unit}",
            $"{valid.Average().ToString(fmt, CultureInfo.InvariantCulture)}{unit}",
            $"{valid[^1].ToString(fmt, CultureInfo.InvariantCulture)}{unit}",
            $"{valid[p95Index].ToString(fmt, CultureInfo.InvariantCulture)}{unit}",
            accentKey);
    }

    private static WindowStatItemViewModel BuildWindowStat(
        string label,
        string current,
        IEnumerable<double?> values,
        string unit,
        string accentKey)
    {
        var valid = values.Where(static v => v.HasValue && double.IsFinite(v.Value))
            .Select(static v => v!.Value)
            .OrderBy(static v => v)
            .ToArray();
        if (valid.Length == 0)
        {
            return new WindowStatItemViewModel(label, current, "--", "--", "--", "--", accentKey);
        }

        var p95Index = Math.Clamp((int)Math.Ceiling(valid.Length * 0.95d) - 1, 0, valid.Length - 1);
        return new WindowStatItemViewModel(
            label,
            current,
            $"{valid[0]:0.0}{unit}",
            $"{valid.Average():0.0}{unit}",
            $"{valid[^1]:0.0}{unit}",
            $"{valid[p95Index]:0.0}{unit}",
            accentKey);
    }

    private void UpdateSelectedHardwareLiveHealth()
    {
        var items = new List<LiveHardwareHealthItemViewModel>();
        var category = SelectedHardwareGroup?.Category;
        switch (category)
        {
            case HardwareInventoryCategory.Processor:
                items.Add(new(Text.Get("MetricFrequency"), CpuClockText, CpuBoostRatioText));
                items.Add(new(Text.Get("MetricPower"), CpuPowerText, $"{Text.Get("PerformanceCpuCorePower")}: {CpuCoresPowerText}"));
                items.Add(new(Text.Get("PerformanceCpuCoreMatrix"), CpuCoreLoadSummaryText, OverviewOsScaleText));
                items.Add(new(
                    Text.Get("HardwareThermalAndCooling"),
                    IsCpuTemperatureAvailable ? CpuTemperatureText : Text.Get("QuickOverviewNotRead"),
                    $"{CpuTemperatureAvailabilityText} · {CpuCoolingFanRpmText}"));
                break;
            case HardwareInventoryCategory.Graphics:
                items.Add(new(Text.Get("PerformanceGpuDedicatedVram"), GpuMemoryCompactText, $"{Text.Get("PerformanceGpuSharedVram")}: {GpuSharedMemoryText}"));
                items.Add(new(Text.Get("PerformanceGpuMemClock"), GpuMemoryClockText, $"{Text.Get("PerformanceGpuCoreClock")}: {GpuClockText}"));
                items.Add(new(Text.Get("PerformanceGpuHotSpot"), GpuHotSpotTemperatureText, $"{Text.Get("PerformanceGpuCoreVoltage")}: {GpuCoreVoltageText}"));
                items.Add(new(Text.Get("PerformanceGpuPowerLimit"), GpuPowerLimitText, GpuFanText));
                break;
            case HardwareInventoryCategory.Memory:
                items.Add(new(Text.Get("MetricMemoryRate"), MemoryConfiguredDataRateText, LocalMemoryText));
                items.Add(new(Text.Get("PerformanceMemoryCommitRatio"), $"{MemoryCommitPercentText} ({MemoryCommittedText})", $"{Text.Get("QuickOverviewAvailableRam")}: {MemoryAvailableCompactText}"));
                items.Add(new(Text.Get("PerformanceKernelPaged"), MemoryKernelPagedText, $"{Text.Get("PerformanceKernelNonpaged")}: {MemoryKernelNonpagedText}"));
                break;
            case HardwareInventoryCategory.Storage:
                items.Add(new(Text.Get("OverviewSystemDrive"), OverviewSystemDriveSummaryText, $"{LocalFixedDrives.Count} {(IsEnglishLanguage ? "volumes" : "个逻辑分区")}"));
                if (_perDriveSmartSnapshots.Count > 0)
                {
                    var idx = Math.Clamp(SelectedHardwareStorageDriveIndex, 0, _perDriveSmartSnapshots.Count - 1);
                    var driveSnap = _perDriveSmartSnapshots[idx];
                    items.Add(new(
                        Text.Get("HardwareSsdLife"),
                        driveSnap.LifeText,
                        driveSnap.WearText != "--" ? $"{Text.Get("HardwareSsdWear")}: {driveSnap.WearText}" : driveSnap.DeviceName));
                    items.Add(new(
                        driveSnap.IsSolidState ? Text.Get("HardwareSsdTbw") : (IsEnglishLanguage ? "Live Throughput" : "当前盘吞吐"),
                        driveSnap.TbwText,
                        $"{Text.Get("MetricTemperature")}: {driveSnap.TemperatureText}"));
                    items.Add(new(
                        Text.Get("HardwareSsdPowerOnHours"),
                        driveSnap.PowerOnHoursText,
                        driveSnap.PowerCyclesText));
                }
                else
                {
                    items.Add(new(Text.Get("HardwareSsdLife"), StorageLifeText, $"{Text.Get("HardwareSsdWear")}: {StorageWearText}"));
                    items.Add(new(Text.Get("HardwareSsdTbw"), StorageTbwText, $"{Text.Get("MetricTemperature")}: {StorageTemperatureText}"));
                    items.Add(new(Text.Get("HardwareSsdPowerOnHours"), StoragePowerOnHoursText, IsEnglishLanguage ? "S.M.A.R.T. read-only" : "S.M.A.R.T. 只读"));
                }
                break;
            case HardwareInventoryCategory.Network:
                items.Add(new(Text.Get("OverviewNetworkLink"), OverviewActiveNetworkLinkText, LocalNetworkAdapters.FirstOrDefault()?.StateText ?? "--"));
                items.Add(new(Text.Get("NetworkThroughput"), $"{NetworkReceiveText} ↓ / {NetworkTransmitText} ↑", $"{LocalNetworkAdapters.Count} {(IsEnglishLanguage ? "active" : "活动接口")}"));
                break;
            default:
                items.Add(new(Text.Get("DiagnosticsSummaryTitle"), HeaderProbeSummaryText, OverviewTelemetryAgentBadgeText));
                items.Add(new(Text.Get("OverviewThermalHotspot"), OverviewThermalHotspotText, ThermalStateText));
                break;
        }

        SelectedHardwareLiveHealthItems = items;
    }

    private void NotifyInsightsProperties()
    {
        NotifyCollectionStatus();
        OnPropertyChanged(nameof(HasActiveAlertBadge));
        OnPropertyChanged(nameof(HeaderRuntimePillText));
        OnPropertyChanged(nameof(HeaderProbeSummaryText));
        OnPropertyChanged(nameof(DiagnosticsPipelineSummaryText));
        OnPropertyChanged(nameof(TelemetryModeShortDisplayText));
        OnPropertyChanged(nameof(ProviderHealthDisplayText));
        OnPropertyChanged(nameof(LocalInventoryStatusDisplayText));
        OnPropertyChanged(nameof(OverviewMeasuredPowerBreakdownText));
        OnPropertyChanged(nameof(OverviewDiskChartHeaderDetailText));
        OnPropertyChanged(nameof(OverviewThermalHotspotText));
        OnPropertyChanged(nameof(IsSystemDriveLowSpace));
        OnPropertyChanged(nameof(OverviewSystemDriveSummaryText));
        OnPropertyChanged(nameof(OverviewOsScaleText));
        OnPropertyChanged(nameof(OverviewActiveNetworkLinkText));
        OnPropertyChanged(nameof(OverviewTelemetryAgentBadgeText));
        OnPropertyChanged(nameof(OverviewSamplingFooterText));
        OnPropertyChanged(nameof(OverviewPersistenceBadgeText));
        OnPropertyChanged(nameof(StorageScopeText));
        OnPropertyChanged(nameof(PerformanceWindowSampleCountText));
        OnPropertyChanged(nameof(PerformancePercentChartScaleText));
        OnPropertyChanged(nameof(CpuPeakThreadClockText));
        OnPropertyChanged(nameof(MemoryCommittedWithPercentText));
        OnPropertyChanged(nameof(MemoryKernelPoolCombinedText));
        OnPropertyChanged(nameof(PinnedFavoriteSensors));
        OnPropertyChanged(nameof(OverviewFocusSensorsHeadingText));
        OnPropertyChanged(nameof(HasPinnedFavorites));
        OnPropertyChanged(nameof(HasNoPinnedFavorites));
        OnPropertyChanged(nameof(PerformanceTabCpuKpiText));
        OnPropertyChanged(nameof(PerformanceTabCpuSubText));
        OnPropertyChanged(nameof(PerformanceTabGpuKpiText));
        OnPropertyChanged(nameof(PerformanceTabGpuSubText));
        OnPropertyChanged(nameof(PerformanceTabMemoryKpiText));
        OnPropertyChanged(nameof(PerformanceTabMemorySubText));
        OnPropertyChanged(nameof(PerformanceTabIoKpiText));
        OnPropertyChanged(nameof(PerformanceTabIoSubText));
        OnPropertyChanged(nameof(MemoryCommitPercent));
        OnPropertyChanged(nameof(MemoryCachePercent));
        OnPropertyChanged(nameof(MemoryKernelPoolPercent));
        OnPropertyChanged(nameof(MemoryAvailableCompactText));
        OnPropertyChanged(nameof(MemoryCommitPercentText));
        OnPropertyChanged(nameof(GpuEngine3DText));
        OnPropertyChanged(nameof(GpuEngineCopyText));
        OnPropertyChanged(nameof(GpuEngineVideoDecodeText));
        OnPropertyChanged(nameof(GpuEngineVideoEncodeText));
        OnPropertyChanged(nameof(GpuSharedMemoryText));
        OnPropertyChanged(nameof(GpuMemoryClockText));
        OnPropertyChanged(nameof(GpuPowerLimitText));
        OnPropertyChanged(nameof(GpuPowerHeadroomPercent));
        OnPropertyChanged(nameof(GpuDedicatedMemoryPercent));
        OnPropertyChanged(nameof(GpuHotSpotTemperatureText));
        OnPropertyChanged(nameof(GpuCoreVoltageText));
        OnPropertyChanged(nameof(GpuMemCtrlLoadText));
        OnPropertyChanged(nameof(GpuBusLoadText));
        OnPropertyChanged(nameof(CpuCoresPowerText));
        OnPropertyChanged(nameof(MemoryCommitLimitText));
        OnPropertyChanged(nameof(MemoryModuleSummaryText));
        OnPropertyChanged(nameof(MemoryKernelPagedText));
        OnPropertyChanged(nameof(MemoryKernelNonpagedText));
        OnPropertyChanged(nameof(OsProcessCountText));
        OnPropertyChanged(nameof(OsThreadCountText));
        OnPropertyChanged(nameof(OsHandleCountText));
        OnPropertyChanged(nameof(StorageWearText));
        OnPropertyChanged(nameof(StorageLifeText));
        OnPropertyChanged(nameof(StorageTbwText));
        OnPropertyChanged(nameof(StoragePowerOnHoursText));
        OnPropertyChanged(nameof(PerformanceMemoryDetailText));
        OnPropertyChanged(nameof(PerformanceStorageDetailText));
        OnPropertyChanged(nameof(ThermalBalanceDetailText));
        OnPropertyChanged(nameof(ThermalLegendCpuText));
        OnPropertyChanged(nameof(ThermalLegendGpuText));
        OnPropertyChanged(nameof(ThermalLegendStorageText));
        OnPropertyChanged(nameof(ShowHardwareVolumeUsage));
        OnPropertyChanged(nameof(QuickOverviewMemoryThirdLabelText));
        OnPropertyChanged(nameof(QuickOverviewMemoryThirdValueText));
        OnPropertyChanged(nameof(FilteredRecentAlertEvents));
        OnPropertyChanged(nameof(UnifiedHistoryExportStatusText));
        OnPropertyChanged(nameof(GameSessionRecapHeadlineText));
        OnPropertyChanged(nameof(GameSessionRecapMetricsText));
        OnPropertyChanged(nameof(GameHudLiveExamplesText));
        OnPropertyChanged(nameof(TelemetryContinuityStatusText));
        OnPropertyChanged(nameof(AboutVersionSummaryText));
        NotifyAboutProperties();
        NotifyInspectedSensorChanged();
    }

    private void RebuildHardwareStorageDriveOptions()
    {
        if (_perDriveSmartSnapshots.Count <= 1)
        {
            HardwareStorageDriveOptions = Array.Empty<HardwarePhysicalDriveOptionViewModel>();
            OnPropertyChanged(nameof(ShowHardwareStorageDriveSelector));
            return;
        }

        var options = new HardwarePhysicalDriveOptionViewModel[_perDriveSmartSnapshots.Count];
        for (var i = 0; i < _perDriveSmartSnapshots.Count; i++)
        {
            var index = i;
            var snap = _perDriveSmartSnapshots[i];
            var prefix = IsEnglishLanguage ? $"Disk {i + 1}" : $"盘 {i + 1}";
            options[i] = new HardwarePhysicalDriveOptionViewModel(
                index,
                $"{prefix} · {snap.DeviceName}",
                index == SelectedHardwareStorageDriveIndex,
                new RelayCommand(() => SelectHardwareStorageDrive(index)));
        }

        HardwareStorageDriveOptions = options;
        OnPropertyChanged(nameof(ShowHardwareStorageDriveSelector));
    }

    private void SelectHardwareStorageDrive(int index)
    {
        if (index < 0 || index >= _perDriveSmartSnapshots.Count)
        {
            return;
        }

        SelectedHardwareStorageDriveIndex = index;
        RebuildHardwareStorageDriveOptions();
        UpdateSelectedHardwareLiveHealth();
    }

    private void NotifyInspectedSensorChanged()
    {
        OnPropertyChanged(nameof(HasInspectedSensor));
        OnPropertyChanged(nameof(HasNoInspectedSensor));
        OnPropertyChanged(nameof(HasInspectedSensorIssue));
        OnPropertyChanged(nameof(InspectedSensorIsFavorite));
        OnPropertyChanged(nameof(InspectedSensorFavoriteButtonText));
        OnPropertyChanged(nameof(InspectedSensorTitleText));
        OnPropertyChanged(nameof(InspectedSensorSubtitleText));
        OnPropertyChanged(nameof(InspectedSensorValueText));
        OnPropertyChanged(nameof(InspectedSensorValueWithUnitText));
        OnPropertyChanged(nameof(InspectedSensorDiagnosticText));
        OnPropertyChanged(nameof(InspectedSensorMinText));
        OnPropertyChanged(nameof(InspectedSensorAvgText));
        OnPropertyChanged(nameof(InspectedSensorMaxText));
        OnPropertyChanged(nameof(InspectedSensorSparklinePoints));
    }

    private void NotifySensorTypeFilterExtended()
    {
        OnPropertyChanged(nameof(IsSensorTypeClock));
        OnPropertyChanged(nameof(IsSensorTypeVoltage));
        OnPropertyChanged(nameof(IsSensorTypeCurrent));
        OnPropertyChanged(nameof(IsSensorTypeDataSize));
        OnPropertyChanged(nameof(IsSensorTypeDataRate));
    }

    private static void EnqueueOptionalSeries(Queue<double?> series, double? value)
    {
        series.Enqueue(value);
        while (series.Count > 120)
        {
            series.Dequeue();
        }
    }

    private static IList<Point> ToGapAwareSeriesPoints(Queue<double?> series, double maxValue)
    {
        if (series.Count < 2)
        {
            return Array.Empty<Point>();
        }

        var items = series.ToArray();
        var points = new Point[items.Length];
        var safeMax = Math.Max(1d, maxValue);
        for (var i = 0; i < items.Length; i++)
        {
            var x = i * 1000d / (items.Length - 1);
            if (items[i] is double val && double.IsFinite(val))
            {
                var y = 212d - (Math.Clamp(val, 0d, safeMax) / safeMax) * 204d;
                points[i] = new Point(x, Math.Clamp(y, 4d, 216d));
            }
            else
            {
                points[i] = new Point(double.NaN, double.NaN);
            }
        }

        return points;
    }

    private static readonly Regex MetricsSummaryRegex = new(@"^(?<ok>\d+)/(?<all>\d+)\s+dashboard\s+metrics", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex DriveSummaryRegex = new(@"(?<ok>\d+)\s+of\s+(?<all>\d+)\s+drive\(s\)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex DimmSummaryRegex = new(@"(?<count>\d+)\s+DIMM", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex PercentSummaryRegex = new(@"(\d+(?:\.\d+)?)%", RegexOptions.Compiled);
    private static readonly Regex BaseClockSummaryRegex = new(@"base\s+(\d+)\s*MHz", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private string ExtractBoostSummary(string? diagnostic)
    {
        if (string.IsNullOrWhiteSpace(diagnostic))
        {
            return "--";
        }

        var pctMatch = PercentSummaryRegex.Match(diagnostic);
        var baseMatch = BaseClockSummaryRegex.Match(diagnostic);
        if (pctMatch.Success && baseMatch.Success)
        {
            return IsEnglishLanguage
                ? $"{pctMatch.Groups[1].Value}% × {baseMatch.Groups[1].Value} MHz base"
                : $"睿频 {pctMatch.Groups[1].Value}% · 基准 {baseMatch.Groups[1].Value} MHz";
        }

        return "--";
    }

    private string FormatOptionalPercent(string sensorId, double value) =>
        IsCurrentReading(sensorId) ? $"{value:0.0}%" : "--";

    private string FormatInspectedStat(Func<SensorSessionAccumulator, double> selector)
    {
        if (InspectedSensor is null ||
            !_sensorSessionStats.TryGetValue(InspectedSensor.Id, out var stat) ||
            stat.Count == 0)
        {
            return "--";
        }

        var value = selector(stat);
        if (!double.IsFinite(value))
        {
            return "--";
        }

        var fmt = InspectedSensor.UnitText switch
        {
            "°C" or "%" => "0.0",
            "RPM" or "MHz" or "MT/s" => "0",
            _ => "0.##",
        };
        var formatted = value.ToString(fmt, CultureInfo.InvariantCulture);
        return string.IsNullOrWhiteSpace(InspectedSensor.UnitText)
            ? formatted
            : $"{formatted} {InspectedSensor.UnitText}";
    }

    private static string FormatCompactCount(double value) => value >= 100_000
        ? $"{value / 1_000d:0}K"
        : value >= 10_000
            ? $"{value / 1_000d:0.0}K"
            : $"{value:N0}";
}
