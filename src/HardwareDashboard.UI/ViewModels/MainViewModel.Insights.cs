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

    private string _cachedLocalDataSizeText = string.Empty;
    private long _cachedLocalDataSizeTimestamp;

    private string GetCachedLocalDataSizeText()
    {
        var now = Environment.TickCount64;
        if (!string.IsNullOrEmpty(_cachedLocalDataSizeText) && now - _cachedLocalDataSizeTimestamp < 30_000)
        {
            return _cachedLocalDataSizeText;
        }

        _cachedLocalDataSizeTimestamp = now;
        try
        {
            var dataDir = Path.GetDirectoryName(ProductDataPaths.LocalFile("preferences.json"));
            if (!string.IsNullOrWhiteSpace(dataDir) && Directory.Exists(dataDir))
            {
                var totalBytes = Directory.EnumerateFiles(dataDir, "*", SearchOption.AllDirectories)
                    .Sum(static f => new FileInfo(f).Length);
                _cachedLocalDataSizeText = FormatBytes((ulong)Math.Max(0L, totalBytes));
                return _cachedLocalDataSizeText;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        _cachedLocalDataSizeText = "--";
        return _cachedLocalDataSizeText;
    }

    public string AboutVersionSummaryText
    {
        get
        {
            var size = GetCachedLocalDataSizeText();
            var sizePart = size == "--"
                ? "%LOCALAPPDATA%\\TuringInsight"
                : (IsEnglishLanguage ? $"Local data {size}" : $"本地历史与配置 {size}");
            return IsEnglishLanguage
                ? $"TuringInsight {BuildIdentity.Current}  ·  {sizePart}"
                : $"图灵洞见 {BuildIdentity.Current}  ·  {sizePart}";
        }
    }

    [RelayCommand]
    private void OpenProductDataFolder()
    {
        try
        {
            var dataDir = Path.GetDirectoryName(ProductDataPaths.LocalFile("preferences.json"));
            if (!string.IsNullOrWhiteSpace(dataDir))
            {
                Directory.CreateDirectory(dataDir);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = dataDir,
                    UseShellExecute = true,
                });
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
        }
    }

    [RelayCommand]
    private void OpenConfigurationBackupFolder()
    {
        try
        {
            var dir = _configurationBackupService.DirectoryPath;
            Directory.CreateDirectory(dir);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = dir,
                UseShellExecute = true,
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
        }
    }

    [RelayCommand]
    private void OpenProjectRepository()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "https://github.com/FelixSolomonLiu/TuringInsight",
                UseShellExecute = true,
            });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
        }
    }

    // Settings Game HUD live examples
    public string GameHudLiveExamplesText =>
        $"CPU {CpuUsageText} {CpuTemperatureText} {CpuClockText}  |  GPU {GpuUsageText} {GpuTemperatureText} {GpuMemoryCompactText}  |  RAM {MemoryUsageText} {MemoryCapacityUsageText}";

    [RelayCommand]
    private void SelectPerformanceTab(string? tab)
    {
        SelectedPerformanceTab = tab is "Gpu" or "Memory" or "Io" ? tab : "Cpu";
    }

    [RelayCommand]
    private void SelectSettingsTab(string? tab)
    {
        SelectedSettingsTab = tab is "Sampling" or "QuickOverview" or "GameHud" or "Environment" or "About" ? tab : "General";
    }

    [RelayCommand]
    private void SelectAlertSeverityFilter(string? severity)
    {
        SelectedAlertSeverityFilter = severity is "Warning" or "Critical" ? severity : "All";
    }

    [RelayCommand]
    private void ToggleSensorIssuesOnly()
    {
        ShowSensorIssuesOnly = !ShowSensorIssuesOnly;
        if (ShowSensorIssuesOnly)
        {
            ShowGoodSensorsOnly = false;
        }

        UpdateSensorFilter();
    }

    [RelayCommand]
    private void ToggleGoodSensorsOnly()
    {
        ShowGoodSensorsOnly = !ShowGoodSensorsOnly;
        if (ShowGoodSensorsOnly)
        {
            ShowSensorIssuesOnly = false;
        }

        UpdateSensorFilter();
    }

    [RelayCommand]
    private void InspectSensor(SensorReadingItemViewModel? sensor)
    {
        InspectedSensor = sensor;
        foreach (var item in AllSensorReadings)
        {
            item.IsInspected = sensor is not null && string.Equals(item.Id, sensor.Id, StringComparison.Ordinal);
        }

        if (sensor is not null)
        {
            sensor.IsInspected = true;
            BeginSensorAliasEdit(sensor);
        }

        NotifyInspectedSensorChanged();
    }

    [RelayCommand]
    private void ToggleInspectedSensorFavorite()
    {
        if (InspectedSensor is null)
        {
            return;
        }

        ToggleSensorFavoriteCommand.Execute(InspectedSensor);
        NotifyInspectedSensorChanged();
        OnPropertyChanged(nameof(PinnedFavoriteSensors));
        OnPropertyChanged(nameof(OverviewFocusSensorsHeadingText));
    }

    [RelayCommand]
    private void CreateAlertFromInspectedSensor()
    {
        if (InspectedSensor is null)
        {
            return;
        }

        JumpToPersistentSensor(InspectedSensor.Id);
    }

    [RelayCommand]
    private void ViewHistoryFromInspectedSensor()
    {
        if (InspectedSensor is null)
        {
            return;
        }

        JumpToPersistentSensor(InspectedSensor.Id);
    }

    [RelayCommand]
    private void FocusAlertRow(AlertEventItemViewModel? alert)
    {
        if (alert is null)
        {
            return;
        }

        HistoryFocusAlert = alert;
        JumpToHistoryAlert();
    }

    [RelayCommand]
    private void NavigateToSettingsFromCapabilities()
    {
        NavigateToPage("Settings");
    }

    [RelayCommand]
    private void NavigateToCapabilitiesFromChrome()
    {
        NavigateToPage("Capabilities");
    }

    [RelayCommand]
    private void NavigateToHistoryFromHeader()
    {
        NavigateToPage("History");
    }

    public string BuildSanitizedHardwareSpecSheet()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# {Text.Get("AppName")} · Hardware Spec Sheet");
        sb.AppendLine($"- {Text.Get("Machine")}: {LocalMachineText}");
        sb.AppendLine($"- {Text.Get("OperatingSystem")}: {LocalOperatingSystemText} ({LocalArchitectureText})");
        foreach (var group in LocalHardwareGroups)
        {
            sb.AppendLine($"- {group.Label}: {group.Summary}");
        }

        return sb.ToString().TrimEnd();
    }

    public void MarkHardwareSpecCopied()
    {
        HardwareSpecCopyStatusText = Text.Get("HardwareCopySpecCopied");
    }

    [RelayCommand]
    private void SelectSavedAlertRule(SavedAlertRuleItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        JumpToPersistentSensor(item.SensorId);
    }

    private void NotifySavedAlertRulesChanged()
    {
        OnPropertyChanged(nameof(SavedAlertRuleItems));
        OnPropertyChanged(nameof(HasSavedAlertRules));
        OnPropertyChanged(nameof(HasNoSavedAlertRules));
        OnPropertyChanged(nameof(HasAlertRuleStatusSummary));
        OnPropertyChanged(nameof(AlertRuleStatusSummaryText));
        OnPropertyChanged(nameof(CustomAlertRulesSettingSummaryText));
    }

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

            if (provider.Health == ProviderHealth.Healthy) healthy++;
            else if (provider.Health == ProviderHealth.Degraded) degraded++;
            else if (!isNotApplicable && !isOptionalLoopback) unavailable++;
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

            if (provider.Health == ProviderHealth.Healthy) healthy++;
            else if (provider.Health == ProviderHealth.Degraded) degraded++;
            else if (!isNotApplicable && !isOptionalLoopback) unavailable++;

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

            var isHealthy = provider.Health == ProviderHealth.Healthy;
            var isDegraded = provider.Health == ProviderHealth.Degraded;
            var isUnavailable = provider.Health == ProviderHealth.Unavailable && !isNotApplicable && !isOptionalLoopback;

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
                IsOptional: isOptionalLoopback));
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

    private void UpdateStorageDriveTelemetry(HardwareSnapshot snapshot)
    {
        var readingsById = snapshot.Readings.ToDictionary(static r => r.SensorId, StringComparer.Ordinal);
        var storageDevices = snapshot.Devices
            .Where(static d => d.Kind == HardwareDeviceKind.Storage)
            .Where(d => IsSimulationFallbackEnabled || !d.Id.StartsWith("simulated/", StringComparison.Ordinal))
            .ToArray();

        double? maxWear = null;
        double? minLife = null;
        double? maxHours = null;
        double totalWrittenBytes = 0d;
        var hasWritten = false;

        var items = new List<DriveTelemetryItemViewModel>();
        var smartSnapshots = new List<PerDriveSmartSnapshot>();
        foreach (var device in storageDevices)
        {
            var sensors = snapshot.Sensors.Where(s => string.Equals(s.DeviceId, device.Id, StringComparison.Ordinal)).ToArray();
            double? totalAct = null;
            double? readAct = null;
            double? writeAct = null;
            double? readRateBps = null;
            double? writeRateBps = null;
            double? temp = null;
            double? warnTemp = null;
            double? lifePct = null;
            double? usedPct = null;
            double? writtenBytes = null;
            double? hours = null;
            double? powerCycles = null;

            foreach (var s in sensors)
            {
                if (!readingsById.TryGetValue(s.Id, out var r) ||
                    r.Quality is not (SensorQuality.Good or SensorQuality.Estimated) ||
                    r.Value is not double val)
                {
                    continue;
                }

                if (s.Name.Contains("Total Activity", StringComparison.OrdinalIgnoreCase)) totalAct = val;
                else if (s.Name.Contains("Read Activity", StringComparison.OrdinalIgnoreCase)) readAct = val;
                else if (s.Name.Contains("Write Activity", StringComparison.OrdinalIgnoreCase)) writeAct = val;
                else if (s.Name.Equals("Read Rate", StringComparison.OrdinalIgnoreCase)) readRateBps = val;
                else if (s.Name.Equals("Write Rate", StringComparison.OrdinalIgnoreCase)) writeRateBps = val;
                else if (s.Name.Equals("Life", StringComparison.OrdinalIgnoreCase)) lifePct = val;
                else if (s.Name.Equals("Percentage Used", StringComparison.OrdinalIgnoreCase)) usedPct = val;
                else if (s.Name.Equals("Data Written", StringComparison.OrdinalIgnoreCase)) writtenBytes = val;
                else if (s.Name.Equals("Power On Hours", StringComparison.OrdinalIgnoreCase)) hours = val;
                else if (s.Name.Equals("Power On Count", StringComparison.OrdinalIgnoreCase)) powerCycles = val;
                else if (s.Name.Contains("Warning Temperature", StringComparison.OrdinalIgnoreCase)) warnTemp = val;
                else if (s.Kind == SensorKind.Temperature &&
                         !s.Name.Contains("Critical", StringComparison.OrdinalIgnoreCase) &&
                         !s.Name.Contains("Warning", StringComparison.OrdinalIgnoreCase) &&
                         !s.Id.Equals(RuntimeLibreHardwareMonitorProvider.StorageTemperatureSensorId, StringComparison.Ordinal) &&
                         !s.Id.Equals(RuntimeStorageHealthTelemetryProvider.TemperatureSensorId, StringComparison.Ordinal))
                {
                    temp ??= val;
                }
            }

            if (lifePct.HasValue)
            {
                minLife = minLife.HasValue ? Math.Min(minLife.Value, lifePct.Value) : lifePct.Value;
                var derivedWear = Math.Clamp(100d - lifePct.Value, 0d, 100d);
                maxWear = maxWear.HasValue ? Math.Max(maxWear.Value, derivedWear) : derivedWear;
            }

            if (usedPct.HasValue)
            {
                maxWear = maxWear.HasValue ? Math.Max(maxWear.Value, usedPct.Value) : usedPct.Value;
                var derivedLife = Math.Clamp(100d - usedPct.Value, 0d, 100d);
                minLife = minLife.HasValue ? Math.Min(minLife.Value, derivedLife) : derivedLife;
            }

            if (hours.HasValue)
            {
                maxHours = maxHours.HasValue ? Math.Max(maxHours.Value, hours.Value) : hours.Value;
            }

            if (writtenBytes is > 0)
            {
                totalWrittenBytes += writtenBytes.Value;
                hasWritten = true;
            }

            if (totalAct is null && readAct is null && writeAct is null && temp is null && readRateBps is null)
            {
                continue;
            }

            var actPct = Math.Clamp(totalAct ?? Math.Max(readAct ?? 0d, writeAct ?? 0d), 0d, 100d);
            var rwText = (readAct.HasValue || writeAct.HasValue)
                ? (IsEnglishLanguage
                    ? $"R {readAct ?? 0:0.0}% · W {writeAct ?? 0:0.0}%"
                    : $"读 {readAct ?? 0:0.0}% · 写 {writeAct ?? 0:0.0}%")
                : "--";
            var throughputText = (readRateBps.HasValue || writeRateBps.HasValue)
                ? $"↓ {FormatDataRate(readRateBps ?? 0d)} · ↑ {FormatDataRate(writeRateBps ?? 0d)}"
                : string.Empty;
            var tempText = temp.HasValue ? $"{temp.Value:0}°C" : "--";
            var isSolidState = lifePct.HasValue || usedPct.HasValue || writtenBytes is > 0 ||
                device.Name.Contains("NVMe", StringComparison.OrdinalIgnoreCase) ||
                device.Name.Contains("SSD", StringComparison.OrdinalIgnoreCase);
            var refLimit = isSolidState ? 70d : 55d;
            var headroom = temp.HasValue && warnTemp.HasValue
                ? (IsEnglishLanguage
                    ? $"Limit {warnTemp.Value:0}°C ({Math.Max(0, warnTemp.Value - temp.Value):0}°C left)"
                    : $"告警 {warnTemp.Value:0}°C · 余量 {Math.Max(0, warnTemp.Value - temp.Value):0}°C")
                : (temp.HasValue
                    ? (IsEnglishLanguage
                        ? $"Ref {refLimit:0}°C ({Math.Max(0, refLimit - temp.Value):0}°C left)"
                        : $"参考上限 {refLimit:0}°C · 余量 {Math.Max(0, refLimit - temp.Value):0}°C")
                    : string.Empty);

            var smartParts = new List<string>(3);
            if (lifePct.HasValue || usedPct.HasValue)
            {
                var l = lifePct ?? Math.Clamp(100d - (usedPct ?? 0d), 0d, 100d);
                smartParts.Add(IsEnglishLanguage ? $"Life {l:0}%" : $"寿命 {l:0}%");
            }

            if (writtenBytes is > 0)
            {
                smartParts.Add($"TBW {FormatBytes(ToByteCount(writtenBytes.Value))}");
            }

            if (hours is > 0)
            {
                smartParts.Add(IsEnglishLanguage
                    ? (powerCycles is > 0 ? $"{hours.Value:N0} h ({powerCycles.Value:N0}x)" : $"{hours.Value:N0} h")
                    : (powerCycles is > 0 ? $"通电 {hours.Value:N0} 小时 ({powerCycles.Value:N0} 次)" : $"通电 {hours.Value:N0} 小时"));
            }

            var smartLifeText = (lifePct.HasValue || usedPct.HasValue)
                ? $"{(lifePct ?? Math.Clamp(100d - (usedPct ?? 0d), 0d, 100d)):0}%"
                : (isSolidState ? "--" : (IsEnglishLanguage ? "HDD (mechanical)" : "机械硬盘"));
            var smartWearText = (usedPct.HasValue || lifePct.HasValue)
                ? $"{(usedPct ?? Math.Clamp(100d - (lifePct ?? 100d), 0d, 100d)):0}%"
                : "--";
            var smartTbwText = writtenBytes is > 0
                ? FormatBytes(ToByteCount(writtenBytes.Value))
                : (throughputText.Length > 0 ? throughputText : "--");
            var smartHoursText = hours is > 0
                ? (IsEnglishLanguage ? $"{hours.Value:N0} h" : $"{hours.Value:N0} 小时")
                : "--";
            var smartCyclesText = powerCycles is > 0
                ? (IsEnglishLanguage ? $"{powerCycles.Value:N0} power cycles" : $"通电 {powerCycles.Value:N0} 次")
                : (IsEnglishLanguage ? "S.M.A.R.T. read-only" : "S.M.A.R.T. 只读");
            smartSnapshots.Add(new PerDriveSmartSnapshot(
                device.Name,
                tempText,
                smartLifeText,
                smartWearText,
                smartTbwText,
                smartHoursText,
                smartCyclesText,
                throughputText,
                isSolidState));

            items.Add(new DriveTelemetryItemViewModel(
                device.Name,
                $"{actPct:0.0}%",
                actPct,
                rwText,
                tempText,
                headroom,
                throughputText,
                string.Join(" · ", smartParts)));
        }

        _perDriveSmartSnapshots = smartSnapshots;
        if (SelectedHardwareStorageDriveIndex >= smartSnapshots.Count)
        {
            SelectedHardwareStorageDriveIndex = 0;
        }
        RebuildHardwareStorageDriveOptions();
        _lhmStorageMaxWearPercent = maxWear;
        _lhmStorageMinLifePercent = minLife;
        _lhmStorageMaxPowerOnHours = maxHours;
        _lhmStorageTotalWrittenBytes = hasWritten ? totalWrittenBytes : null;
        StorageDriveTelemetryItems = items;
    }

    private void UpdateLiveThermalZones(HardwareSnapshot snapshot)
    {
        var devicesById = snapshot.Devices.ToDictionary(static d => d.Id, StringComparer.Ordinal);
        var readingsById = snapshot.Readings.ToDictionary(static r => r.SensorId, StringComparer.Ordinal);

        // Pre-index NVMe hardware Warning / Critical thresholds per device
        var warningThresholds = new Dictionary<string, double>(StringComparer.Ordinal);
        var criticalThresholds = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var s in snapshot.Sensors)
        {
            if (s.Kind != SensorKind.Temperature ||
                !readingsById.TryGetValue(s.Id, out var r) ||
                r.Quality != SensorQuality.Good ||
                r.Value is not double val)
            {
                continue;
            }

            if (s.Name.Contains("Warning Temperature", StringComparison.OrdinalIgnoreCase))
            {
                warningThresholds[s.DeviceId] = val;
            }
            else if (s.Name.Contains("Critical Temperature", StringComparison.OrdinalIgnoreCase))
            {
                criticalThresholds[s.DeviceId] = val;
            }
        }

        var zones = new List<ThermalZoneItemViewModel>();
        var cpuDeviceName = snapshot.Devices.FirstOrDefault(static d => d.Kind == HardwareDeviceKind.Cpu)?.Name;
        var gpuDeviceName = snapshot.Devices.FirstOrDefault(static d => d.Kind == HardwareDeviceKind.Gpu)?.Name;

        if (IsCpuTemperatureAvailable)
        {
            zones.Add(BuildThermalZone(
                _activeCpuTemperatureSensorId,
                Text.Get("CpuPackage"),
                !string.IsNullOrWhiteSpace(cpuDeviceName) ? cpuDeviceName : CpuTemperatureAvailabilityText,
                ReadoutCpuTemperature,
                90d,
                100d,
                isHardwareLimit: false,
                accentKey: "cpu"));
        }

        if (IsGpuTemperatureAvailable)
        {
            zones.Add(BuildThermalZone(
                GpuTemperatureSensorId,
                Text.Get("GpuCore"),
                !string.IsNullOrWhiteSpace(gpuDeviceName) ? $"{gpuDeviceName} · {GpuPowerLimitText}" : GpuPowerLimitText,
                ReadoutGpuTemperature,
                83d,
                93d,
                isHardwareLimit: false,
                accentKey: "gpu"));
        }

        if (IsCurrentReading(GpuHotSpotSensorId) && GpuHotSpotTemperature > 0)
        {
            var hsSource = !string.IsNullOrWhiteSpace(gpuDeviceName)
                ? (GpuCoreVoltageText != "--" ? $"{gpuDeviceName} · {GpuCoreVoltageText}" : gpuDeviceName)
                : (GpuCoreVoltageText != "--" ? $"NvAPI · {GpuCoreVoltageText}" : "NVIDIA NvAPI");
            zones.Add(BuildThermalZone(
                GpuHotSpotSensorId,
                Text.Get("PerformanceGpuHotSpot"),
                hsSource,
                GpuHotSpotTemperature,
                95d,
                105d,
                isHardwareLimit: false,
                accentKey: "gpu"));
        }

        if (IsMemoryTemperatureAvailable)
        {
            zones.Add(BuildThermalZone(
                "memory/temperature",
                Text.Get("MemoryTemperature"),
                MemoryTemperatureSourceText,
                ReadoutMemoryTemperature,
                70d,
                85d,
                isHardwareLimit: false,
                accentKey: "memory"));
        }

        // Pre-detect rotational HDDs (expose Power On Count/Hours without SSD Life/Wear/TBW sensors)
        var sensorsByDevice = snapshot.Sensors
            .GroupBy(static s => s.DeviceId, StringComparer.Ordinal)
            .ToDictionary(static g => g.Key, static g => g.ToArray(), StringComparer.Ordinal);

        // Catalog temperatures retain their device semantics; a distance to a limit is not an absolute temperature.
        var driveZonesAdded = 0;
        foreach (var sensor in snapshot.Sensors)
        {
            if (sensor.Kind != SensorKind.Temperature ||
                sensor.Unit != SensorUnit.Celsius ||
                !sensor.Id.Contains("/catalog/", StringComparison.OrdinalIgnoreCase) ||
                sensor.Name.Contains("Distance", StringComparison.OrdinalIgnoreCase) ||
                sensor.Name.Contains("TjMax", StringComparison.OrdinalIgnoreCase) ||
                sensor.Name.Contains("Tjunction", StringComparison.OrdinalIgnoreCase) ||
                sensor.Name.Contains("Thermal Margin", StringComparison.OrdinalIgnoreCase) ||
                sensor.Name.Contains("Warning", StringComparison.OrdinalIgnoreCase) ||
                sensor.Name.Contains("Critical", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!readingsById.TryGetValue(sensor.Id, out var reading) ||
                reading.Quality != SensorQuality.Good ||
                reading.Value is not double temp ||
                temp is <= -20 or > 130)
            {
                continue;
            }

            if (!devicesById.TryGetValue(sensor.DeviceId, out var dev) || zones.Any(zone => zone.SensorId == sensor.Id)) continue;

            // Avoid duplicate cards when primary CPU Package / GPU Core / GPU Hot Spot cards are already present
            if (dev.Kind == HardwareDeviceKind.Cpu && IsCpuTemperatureAvailable &&
                sensor.Name.Equals("CPU Package", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (dev.Kind == HardwareDeviceKind.Gpu && IsGpuTemperatureAvailable &&
                (sensor.Name.Equals("GPU Core", StringComparison.OrdinalIgnoreCase) ||
                 sensor.Name.Equals("GPU Temperature", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (dev.Kind == HardwareDeviceKind.Gpu && IsCurrentReading(GpuHotSpotSensorId) && GpuHotSpotTemperature > 0 &&
                sensor.Name.Contains("Hot Spot", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var deviceName = dev.Name;
            var devSensors = sensorsByDevice.GetValueOrDefault(dev.Id) ?? Array.Empty<SensorDescriptor>();
            var isRotationalHdd = dev.Kind == HardwareDeviceKind.Storage &&
                !deviceName.Contains("SSD", StringComparison.OrdinalIgnoreCase) &&
                !deviceName.Contains("NVMe", StringComparison.OrdinalIgnoreCase) &&
                devSensors.Any(static s => s.Name.Equals("Power On Count", StringComparison.OrdinalIgnoreCase)) &&
                !devSensors.Any(static s =>
                    s.Name.Equals("Life", StringComparison.OrdinalIgnoreCase) ||
                    s.Name.Equals("Percentage Used", StringComparison.OrdinalIgnoreCase) ||
                    s.Name.Equals("Data Written", StringComparison.OrdinalIgnoreCase) ||
                    s.Name.Contains("Warning Temperature", StringComparison.OrdinalIgnoreCase));

            var (accent, fallbackWarning, fallbackCritical) = dev.Kind switch
            {
                HardwareDeviceKind.Cpu => ("cpu", 90d, 100d),
                HardwareDeviceKind.Gpu => ("gpu", 83d, 93d),
                HardwareDeviceKind.Memory => ("memory", 70d, 85d),
                HardwareDeviceKind.Storage => ("storage", isRotationalHdd ? 55d : 70d, isRotationalHdd ? 60d : 80d),
                _ => ("other", 70d, 80d),
            };
            var hasWarning = warningThresholds.TryGetValue(sensor.DeviceId, out var w);
            var hasCritical = criticalThresholds.TryGetValue(sensor.DeviceId, out var c);
            var hasHwLimit = hasWarning && hasCritical && w > 0 && c > w;
            var warn = hasHwLimit ? w : fallbackWarning;
            var crit = hasHwLimit ? c : fallbackCritical;

            // Show the specific zone measurement point as the bold primary Title, and hardware chip/model as SourceText!
            string zoneTitle;
            string zoneSource;
            if (dev.Kind == HardwareDeviceKind.Storage &&
                (sensor.Name.Equals("Temperature", StringComparison.OrdinalIgnoreCase) ||
                 sensor.Name.Equals("Composite Temperature", StringComparison.OrdinalIgnoreCase)))
            {
                zoneTitle = deviceName;
                zoneSource = IsEnglishLanguage
                    ? sensor.Name
                    : (isRotationalHdd ? "机械硬盘盘体温度 · S.M.A.R.T." : SensorReadingItemViewModel.LocalizeCommonSensorName(sensor.Name));
            }
            else
            {
                zoneTitle = IsEnglishLanguage
                    ? sensor.Name
                    : SensorReadingItemViewModel.LocalizeCommonSensorName(sensor.Name);
                zoneSource = deviceName;
            }

            zones.Add(BuildThermalZone(
                sensor.Id,
                zoneTitle,
                zoneSource,
                temp,
                warn,
                crit,
                isHardwareLimit: hasHwLimit,
                accentKey: accent));
            if (dev.Kind == HardwareDeviceKind.Storage) driveZonesAdded++;
        }

        if (driveZonesAdded == 0 && IsStorageTemperatureAvailable)
        {
            zones.Add(BuildThermalZone(
                "storage/temperature",
                Text.Get("SensorStorage"),
                StorageSensorSourceText,
                ReadoutStorageTemperature,
                70d,
                80d,
                isHardwareLimit: false,
                accentKey: "storage"));
        }

        var orderedZones = zones
            .OrderBy(static z => ThermalSubsystemSortOrder(z.AccentKey))
            .ThenBy(static z => ThermalZoneNaturalOrderKey(z.Title))
            .ThenBy(static z => z.Title, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (LiveThermalZones is null || !LiveThermalZones.SequenceEqual(orderedZones))
        {
            LiveThermalZones = orderedZones;
        }

        // Compact honest note for unavailable zones
        var missing = new List<string>();
        if (!IsCpuTemperatureAvailable) missing.Add(IsEnglishLanguage ? "CPU Package" : "CPU 封装");
        if (!IsGpuTemperatureAvailable) missing.Add(IsEnglishLanguage ? "GPU Core" : "GPU 核心");
        if (!IsMemoryTemperatureAvailable) missing.Add(IsEnglishLanguage ? "Memory DIMM" : "内存 DIMM");
        if (driveZonesAdded == 0 && !IsStorageTemperatureAvailable) missing.Add(IsEnglishLanguage ? "Storage" : "磁盘");

        ThermalUnavailableZonesText = missing.Count == 0
            ? string.Empty
            : IsEnglishLanguage
                ? $"{Text.Get("ThermalUnavailableNote")}: {string.Join(", ", missing)} (not exposed by firmware or optional driver)"
                : $"{Text.Get("ThermalUnavailableNote")}：{string.Join("、", missing)}（当前固件或未安装可选驱动未暴露）";
    }

    private ThermalZoneItemViewModel BuildThermalZone(
        string sensorId,
        string title,
        string sourceText,
        double temp,
        double warnLimit,
        double critLimit,
        bool isHardwareLimit,
        string accentKey)
    {
        var margin = Math.Max(0d, warnLimit - temp);
        var limitTag = isHardwareLimit
            ? (IsEnglishLanguage ? $"HW Warn {warnLimit:0}°C / Crit {critLimit:0}°C" : $"硬件告警 {warnLimit:0}°C · 临界 {critLimit:0}°C")
            : (IsEnglishLanguage ? $"Ref warn {warnLimit:0}°C / crit {critLimit:0}°C" : $"参考预警 {warnLimit:0}°C · 临界 {critLimit:0}°C");
        var headroom = IsEnglishLanguage
            ? $"{margin:0}°C headroom"
            : $"余量 {margin:0}°C";

        return new ThermalZoneItemViewModel(
            sensorId,
            title,
            sourceText,
            Math.Clamp(temp, 0d, TelemetryVisualScales.TemperatureCelsiusMaximum),
            $"{temp:0}°C",
            headroom,
            limitTag,
            temp >= warnLimit && temp < critLimit,
            temp >= critLimit,
            accentKey);
    }

    private static int ThermalSubsystemSortOrder(string accentKey) => accentKey switch
    {
        "cpu" => 0,
        "gpu" => 1,
        "storage" => 2,
        "memory" => 3,
        _ => 4,
    };

    private static int ThermalZoneNaturalOrderKey(string title)
    {
        if (title.Contains("封装", StringComparison.OrdinalIgnoreCase) || title.Contains("Package", StringComparison.OrdinalIgnoreCase)) return 0;
        if (title.Contains("最高", StringComparison.OrdinalIgnoreCase) || title.Contains("Max", StringComparison.OrdinalIgnoreCase)) return 1;
        if (title.Contains("平均", StringComparison.OrdinalIgnoreCase) || title.Contains("Average", StringComparison.OrdinalIgnoreCase)) return 2;
        if (title.Contains("热点", StringComparison.OrdinalIgnoreCase) || title.Contains("Hot Spot", StringComparison.OrdinalIgnoreCase)) return 4;
        var hashIdx = title.LastIndexOf('#');
        if (hashIdx >= 0 && int.TryParse(title[(hashIdx + 1)..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var num))
        {
            return 10 + num;
        }

        return 100;
    }

    private void UpdateThermalFanChannels(HardwareSnapshot snapshot)
    {
        var devicesById = snapshot.Devices.ToDictionary(static d => d.Id, StringComparer.Ordinal);
        var readingsById = snapshot.Readings.ToDictionary(static r => r.SensorId, StringComparer.Ordinal);
        var channels = new List<FanChannelItemViewModel>();
        var coveredDevices = new HashSet<string>(StringComparer.Ordinal);

        // If real individual motherboard/catalog non-GPU fan channels exist, hide the cloned aggregate "Fastest Non-GPU Fan"
        var hasCatalogNonGpuFan = snapshot.Sensors.Any(s =>
            s.Kind == SensorKind.FanSpeed &&
            s.Unit == SensorUnit.RevolutionsPerMinute &&
            s.Id.Contains("/catalog/", StringComparison.OrdinalIgnoreCase) &&
            devicesById.TryGetValue(s.DeviceId, out var d) &&
            d.Kind != HardwareDeviceKind.Gpu &&
            readingsById.TryGetValue(s.Id, out var r) &&
            r.Quality == SensorQuality.Good);

        // 1. All live RPM fan channels
        foreach (var sensor in snapshot.Sensors)
        {
            if (sensor.Kind != SensorKind.FanSpeed || sensor.Unit != SensorUnit.RevolutionsPerMinute)
            {
                continue;
            }

            if (hasCatalogNonGpuFan &&
                (string.Equals(sensor.Id, RuntimeLibreHardwareMonitorProvider.ChassisFanSensorId, StringComparison.Ordinal) ||
                 string.Equals(sensor.Id, LibreHardwareMonitorLoopbackProvider.ChassisFanSensorId, StringComparison.Ordinal)))
            {
                continue;
            }

            if (!readingsById.TryGetValue(sensor.Id, out var reading) ||
                reading.Quality != SensorQuality.Good ||
                reading.Value is not double rpm)
            {
                continue;
            }

            if (!IsSimulationFallbackEnabled && sensor.Id.StartsWith("simulated/", StringComparison.Ordinal))
            {
                continue;
            }

            coveredDevices.Add(sensor.DeviceId);
            var rawDeviceName = devicesById.TryGetValue(sensor.DeviceId, out var dev) ? dev.Name : sensor.DeviceId;
            var deviceName = !IsEnglishLanguage && rawDeviceName.Equals("Local cooling sensors", StringComparison.OrdinalIgnoreCase)
                ? "本机散热传感器"
                : rawDeviceName;
            var peakRpmVal = _sensorSessionStats.TryGetValue(sensor.Id, out var stat) && stat.Count > 0 ? Math.Round(stat.Max) : Math.Round(rpm);
            var peak = stat is { Count: > 0 } ? $"{peakRpmVal:0} RPM" : "--";
            var isZeroIdle = Math.Round(rpm) <= 0 && peakRpmVal <= 0;
            var dutyText = isZeroIdle
                ? (IsEnglishLanguage ? "0 RPM (unpopulated or zero-RPM stop)" : "停转或针脚未接风扇")
                : string.Equals(sensor.Id, GpuFanRpmSensorId, StringComparison.Ordinal)
                    ? GpuFanDutyText
                    : (IsEnglishLanguage ? "RPM ONLY" : "仅转速监测");
            var displayName = IsEnglishLanguage
                ? sensor.Name
                : SensorReadingItemViewModel.LocalizeCommonSensorName(sensor.Name);

            channels.Add(new FanChannelItemViewModel(
                sensor.Id,
                displayName,
                deviceName,
                $"{Math.Round(rpm):0} RPM",
                IsEnglishLanguage ? $"Peak {peak}" : $"峰值 {peak}",
                dutyText,
                IsZeroRpm: isZeroIdle));
        }

        // 2. Live Fan Duty % channels (e.g., NVIDIA NVML GPU Fan Duty 35% when driver does not expose RPM)
        foreach (var sensor in snapshot.Sensors)
        {
            if (sensor.Kind != SensorKind.FanSpeed || sensor.Unit != SensorUnit.Percent)
            {
                continue;
            }

            if (coveredDevices.Contains(sensor.DeviceId))
            {
                continue;
            }

            if (!readingsById.TryGetValue(sensor.Id, out var reading) ||
                reading.Quality != SensorQuality.Good ||
                reading.Value is not double duty)
            {
                continue;
            }

            if (!IsSimulationFallbackEnabled && sensor.Id.StartsWith("simulated/", StringComparison.Ordinal))
            {
                continue;
            }

            var deviceName = devicesById.TryGetValue(sensor.DeviceId, out var dev) ? dev.Name : sensor.DeviceId;
            var peak = _sensorSessionStats.TryGetValue(sensor.Id, out var stat) && stat.Count > 0
                ? $"{Math.Round(stat.Max):0}%"
                : "--";
            var displayName = IsEnglishLanguage
                ? sensor.Name
                : SensorReadingItemViewModel.LocalizeCommonSensorName(sensor.Name);

            channels.Add(new FanChannelItemViewModel(
                sensor.Id,
                displayName,
                deviceName,
                $"{Math.Round(duty):0}%",
                IsEnglishLanguage ? $"Peak {peak}" : $"峰值 {peak}",
                IsEnglishLanguage ? "DRIVER DUTY % (RPM N/A)" : "驱动占空比（RPM 未导出）"));
        }

        var orderedChannels = channels
            .OrderBy(static c => c.IsZeroRpm ? 1 : 0)
            .ThenByDescending(static c => c.SensorId.Contains("cpu", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(static c => c.SensorId.Contains("gpu", StringComparison.OrdinalIgnoreCase))
            .ThenBy(static c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .ToArray();
        if (ThermalFanChannels is null || !ThermalFanChannels.SequenceEqual(orderedChannels))
        {
            ThermalFanChannels = orderedChannels;
        }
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
