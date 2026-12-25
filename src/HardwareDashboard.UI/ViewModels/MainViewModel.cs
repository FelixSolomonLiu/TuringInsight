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

public partial class MainViewModel : ViewModelBase, IDisposable
{
    private const int RecentEventCapacity = 40;
    // Full hardware snapshots contain every sensor/device object and are retained only for
    // diagnostics/export. Trend charts use compact numeric samples, so retaining thousands of
    // full snapshots caused unnecessary long-session memory growth.
    private const int MaximumRetainedSnapshots = 60;
    // One hour at the fastest visual refresh plus the first boundary sample.
    private const int MaximumLiveLoadSamples = 7_201;
    private static readonly TimeSpan MaximumLiveLoadWindow = TimeSpan.FromHours(1);
    // A chart only has a finite number of horizontal pixels.  Rendering every
    // high-frequency sample produces a noisy, visually solid line without
    // adding information, so cap the presentation layer while retaining the
    // first, last, minimum, and maximum reading for each time bucket.
    private const int MaximumRenderedTrendPoints = 180;
    // Sampling may run at 250 ms, but redraw large charts and sensor rows at a
    // stable 500 ms cadence so the UI stays readable and responsive.
    private static readonly TimeSpan MinimumVisualRefreshInterval = TimeSpan.FromMilliseconds(500);
    private const string CpuTemperatureSensorId = "simulated/cpu/0/temperature/package";
    private const string CpuUtilizationSensorId = RuntimeSystemTelemetryProvider.CpuUtilizationSensorId;
    private const string CpuPowerSensorId = "simulated/cpu/0/power/package";
    private const string CpuClockSensorId = RuntimeProcessorClockTelemetryProvider.CpuClockSensorId;
    private const string CpuMaxCoreUsageSensorId = RuntimeLibreHardwareMonitorProvider.CpuMaxCoreUsageSensorId;
    private const string GpuTemperatureSensorId = RuntimeGpuTelemetryProvider.GpuTemperatureSensorId;
    private const string GpuUtilizationSensorId = RuntimeGpuTelemetryProvider.GpuUtilizationSensorId;
    private const string GpuDedicatedMemoryUsageSensorId =
        RuntimeGpuTelemetryProvider.DedicatedMemoryUsageSensorId;
    private const string GpuDedicatedMemoryCapacitySensorId =
        RuntimeGpuTelemetryProvider.DedicatedMemoryCapacitySensorId;
    private const string GpuPowerSensorId = RuntimeGpuTelemetryProvider.GpuPowerSensorId;
    private const string GpuFanPercentSensorId = RuntimeGpuTelemetryProvider.GpuFanPercentSensorId;
    private const string GpuFanRpmSensorId = RuntimeGpuTelemetryProvider.GpuFanRpmSensorId;
    private const string GpuClockSensorId = RuntimeGpuTelemetryProvider.GpuClockSensorId;
    private const string MemoryUtilizationSensorId = RuntimeSystemTelemetryProvider.MemoryUtilizationSensorId;
    private const string MemoryUsedBytesSensorId = RuntimeSystemTelemetryProvider.MemoryUsedBytesSensorId;
    private const string MemoryAvailableBytesSensorId = RuntimeSystemTelemetryProvider.MemoryAvailableBytesSensorId;
    private const string MemoryTotalBytesSensorId = RuntimeSystemTelemetryProvider.MemoryTotalBytesSensorId;
    private const string MemoryCommittedBytesSensorId = RuntimeSystemTelemetryProvider.MemoryCommittedBytesSensorId;
    private const string MemoryCommitLimitBytesSensorId = RuntimeSystemTelemetryProvider.MemoryCommitLimitBytesSensorId;
    private const string MemoryCachedBytesSensorId = RuntimeSystemTelemetryProvider.MemoryCachedBytesSensorId;
    private const string MemoryConfiguredDataRateSensorId =
        RuntimeMemoryModuleTelemetryProvider.ConfiguredDataRateSensorId;
    private const string StorageTemperatureSensorId = "simulated/storage/0/temperature/controller";
    private const string StorageActiveSensorId = RuntimeStorageTelemetryProvider.ActivitySensorId;
    private const string StorageReadSensorId = RuntimeStorageTelemetryProvider.ReadRateSensorId;
    private const string StorageWriteSensorId = RuntimeStorageTelemetryProvider.WriteRateSensorId;
    private const string StorageResponseTimeSensorId = RuntimeStorageTelemetryProvider.ResponseTimeSensorId;
    private const string StorageQueueLengthSensorId = RuntimeStorageTelemetryProvider.QueueLengthSensorId;
    private const string NetworkReceiveSensorId = RuntimeSystemTelemetryProvider.NetworkReceiveRateSensorId;
    private const string NetworkTransmitSensorId = RuntimeSystemTelemetryProvider.NetworkTransmitRateSensorId;
    private const string SystemDriveFreeSpaceSensorId = RuntimeSystemTelemetryProvider.SystemDriveFreeSpaceSensorId;
    private const string FrontIntakeFanSensorId = "simulated/cooling/0/fan/0";

    private string _activeCpuTemperatureSensorId = CpuTemperatureSensorId;
    private string _activeCpuPowerSensorId = CpuPowerSensorId;
    private string _activeCpuClockSensorId = CpuClockSensorId;
    private string _activeGpuTemperatureSensorId = GpuTemperatureSensorId;
    private string _activeGpuPowerSensorId = GpuPowerSensorId;
    private string _activeGpuFanRpmSensorId = GpuFanRpmSensorId;
    private string _activeMemoryTemperatureSensorId = string.Empty;
    private string _memoryTemperatureSourceText = string.Empty;
    private string _activeStorageTemperatureSensorId = StorageTemperatureSensorId;
    private string _activeCpuFanSensorId = string.Empty;
    private string _activeChassisFanSensorId = FrontIntakeFanSensorId;

    private readonly CancellationTokenSource _samplingCancellation = new();
    private readonly InMemoryTelemetrySettings _runtimeSettings;
    private readonly DashboardUserPreferencesStore _preferencesStore;
    private readonly SensorCatalogPreferencesStore _sensorCatalogPreferencesStore;
    private readonly TelemetryHistoryExporter _historyExporter;
    private readonly DiagnosticReportExporter _diagnosticReportExporter = new();
    private DiagnosticReportInput? _pendingDiagnosticReport;
    private readonly TelemetryComparisonExporter _telemetryComparisonExporter = new();
    private readonly TelemetryReferenceComparisonService _telemetryReferenceComparisonService = new();
    private readonly TelemetryHistoryStore _persistentHistoryStore;
    private readonly SensorAlertRuleStore _alertRuleStore;
    private readonly ConfigurationBackupService _configurationBackupService;
    private readonly TelemetryContinuityTracker _telemetryContinuityTracker = new();
    private readonly AgentLifecycleRecovery _agentLifecycleRecovery = new();
    private readonly ISystemResumeMonitor _systemResumeMonitor = SystemResumeMonitor.Create();
    private readonly IStartupRegistrationService _startupRegistrationService =
        new StartupRegistrationService();
    private readonly SensorAlertEvaluator _sensorAlertEvaluator = new();
    private readonly SamplingCoordinator _samplingCoordinator;
    private readonly RuntimeSystemTelemetryProvider _systemProvider;
    private readonly SemaphoreSlim _agentLifecycleGate = new(1, 1);
    private LocalAgentProcessHost? _localAgentHost;
    private LocalAgentPipeClient? _localAgentPipeClient;
    private int _agentGeneration;
    private bool _agentIsElevated;
    private readonly SimulatedHardwareProvider _simulatedProvider;
    private readonly RuntimeGpuTelemetryProvider? _gpuProvider;
    private readonly RuntimeProcessorClockTelemetryProvider? _processorClockProvider;
    private readonly RuntimeStorageTelemetryProvider? _storageProvider;
    private readonly RuntimeLibreHardwareMonitorProvider? _runtimeLhmProvider;
    private readonly LibreHardwareMonitorLoopbackProvider? _lhmProvider;
    private readonly LocalSensorAccessReadiness _localSensorAccessReadiness =
        LocalSensorAccessReadinessProbe.Inspect();
    private readonly Queue<double> _cpuHistory = new();
    private readonly Queue<double> _gpuHistory = new();
    private readonly Queue<double> _cpuTemperatureHistory = new();
    private readonly Queue<double> _gpuTemperatureHistory = new();
    private readonly Queue<double> _memoryHistory = new();
    private readonly Queue<double> _storageActivityHistory = new();
    private readonly Queue<double> _storageReadHistory = new();
    private readonly Queue<double> _storageWriteHistory = new();
    private readonly Queue<double> _networkReceiveHistory = new();
    private readonly Queue<double> _networkTransmitHistory = new();
    private readonly Queue<HistorySample> _historySamples = new();
    private HistorySample? _lastHistorySample;
    private bool _liveLoadStartsSegment;
    private readonly Queue<HardwareSnapshot> _snapshotHistory = new();
    private readonly Queue<AlertEventItemViewModel> _recentAlertEvents = new();
    private Dictionary<string, SensorQuality> _readingQualities =
        new(StringComparer.Ordinal);
    private readonly HashSet<string> _favoriteSensorIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _sensorAliases = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SensorAlertRule> _alertRules = new(StringComparer.Ordinal);
    private readonly Task _samplingTask;
    private readonly Task _inventoryTask;
    private readonly Task _lifetimeTask;
    private int _disposeState;
    private int _historyWriteInProgress;
    private int _persistentAlertEventsLoadState;
    private DateTimeOffset _lastHistoryCatalogRefresh = DateTimeOffset.MinValue;
    private DateTimeOffset _lastVisualSnapshotAt = DateTimeOffset.MinValue;
    private long _lastSystemUptimeMinutes = -1;
    private long? _lastSessionUptimeMinutes;
    private bool? _fastStartupEnabled;
    private string? _lastAlertSignature;
    private string? _lastBuiltInAlertSignature;
    private string? _agentLogPath;
    private int _lastUnavailableReadingCount;
    private IReadOnlyList<SensorActiveAlert> _lastCustomActiveAlerts = Array.Empty<SensorActiveAlert>();
    private IReadOnlyList<BuiltInAlert> _lastBuiltInAlerts = Array.Empty<BuiltInAlert>();

    public UiTextCatalog Text { get; }

    public event EventHandler<DesktopAlertNotification>? AlertNotificationRequested;

    [ObservableProperty]
    private string _selectedPreviewProfile = "Balanced";

    [ObservableProperty]
    private string _selectedPage = "Overview";

    [ObservableProperty]
    private double _cpuUsage;

    [ObservableProperty]
    private int _cpuTemperature;

    [ObservableProperty]
    private string _cpuTemperatureDiagnosticState = "WAITING";

    [ObservableProperty]
    private string _cpuTemperatureDiagnosticDetailText = "Waiting for the first local sensor snapshot.";

    [ObservableProperty]
    private double _cpuPower;

    [ObservableProperty]
    private double _cpuClockMegahertz;

    [ObservableProperty]
    private double _cpuMaxCoreUsage;

    [ObservableProperty]
    private int _cpuFanRpm;

    [ObservableProperty]
    private double _gpuUsage;

    [ObservableProperty]
    private int _gpuTemperature;

    [ObservableProperty]
    private double _gpuPower;

    [ObservableProperty]
    private double _gpuClockMegahertz;

    [ObservableProperty]
    private int _gpuFanRpm;

    [ObservableProperty]
    private int _gpuFanPercent;

    [ObservableProperty]
    private double _gpuDedicatedMemoryUsageBytes;

    [ObservableProperty]
    private double _gpuDedicatedMemoryCapacityBytes;

    [ObservableProperty]
    private int _memoryUsage;

    [ObservableProperty]
    private int _memoryTemperature;

    [ObservableProperty]
    private double _memoryUsedBytes;

    [ObservableProperty]
    private double _memoryAvailableBytes;

    [ObservableProperty]
    private double _memoryTotalBytes;

    [ObservableProperty]
    private double _memoryCommittedBytes;

    [ObservableProperty]
    private double _memoryCommitLimitBytes;

    [ObservableProperty]
    private double _memoryCachedBytes;

    [ObservableProperty]
    private double _memoryConfiguredDataRate;

    [ObservableProperty]
    private int _storageTemperature;

    [ObservableProperty]
    private int _storageActive;

    [ObservableProperty]
    private double _storageReadBytesPerSecond;

    [ObservableProperty]
    private double _storageWriteBytesPerSecond;

    [ObservableProperty]
    private double _storageResponseMilliseconds;

    [ObservableProperty]
    private double _storageQueueLength;

    [ObservableProperty]
    private double _networkReceiveBytesPerSecond;

    [ObservableProperty]
    private double _networkTransmitBytesPerSecond;

    private double _cpuPowerMeterMaximum = 100d;
    private double _gpuPowerMeterMaximum = 100d;
    private double _storageThroughputMeterMaximum = 1024d * 1024d;

    [ObservableProperty]
    private int _systemDriveFreeSpacePercent;

    [ObservableProperty]
    private int _frontIntakeFanRpm;

    [ObservableProperty]
    private int _frontIntakeFanPercent;

    [ObservableProperty]
    private string _providerHealthText = "CONNECTING";

    [ObservableProperty]
    private string _providerDisplayName = "Runtime system + simulator";

    [ObservableProperty]
    private bool _agentIpcEnabled;

    [ObservableProperty]
    private string _agentConnectionState = "IN-PROCESS";

    [ObservableProperty]
    private string _diagnosticReportStatusText = "READY";

    [ObservableProperty]
    private string _diagnosticReportDetailText = string.Empty;

    [ObservableProperty] private bool _isDiagnosticReportPreviewOpen;
    [ObservableProperty] private string _diagnosticReportPreviewText = string.Empty;

    [ObservableProperty]
    private string _comparisonCaptureStatusText = "READY";

    [ObservableProperty]
    private string _comparisonCaptureDetailText = string.Empty;

    [ObservableProperty]
    private string _sampleSequenceText = "SEQ ------";

    [ObservableProperty]
    private string _lastSampleText = "WAITING";

    [ObservableProperty]
    private string _sensorCountText = "0 SENSORS";

    [ObservableProperty]
    private string _deviceCountText = "0 DEVICES";

    [ObservableProperty]
    private string _goodSensorCountText = "0 / 0 GOOD";

    [ObservableProperty]
    private string _fanControlCapabilityText = "LOCKED / 0 DEVICES";

    [ObservableProperty]
    private string _gpuTelemetryCapabilityText = OperatingSystem.IsWindows()
        ? "CHECKING"
        : "NOT AVAILABLE / THIS OS";

    [ObservableProperty]
    private string _storageTelemetryCapabilityText = OperatingSystem.IsWindows()
        ? "CHECKING"
        : "NOT AVAILABLE / THIS OS";

    [ObservableProperty]
    private string _lhmTelemetryCapabilityText = OperatingSystem.IsWindows()
        ? "CHECKING LOOPBACK"
        : "NOT AVAILABLE / THIS OS";

    [ObservableProperty]
    private IReadOnlyList<HardwareDeviceItemViewModel> _hardwareDevices =
        Array.Empty<HardwareDeviceItemViewModel>();

    [ObservableProperty]
    private IReadOnlyList<SensorReadingItemViewModel> _allSensorReadings =
        Array.Empty<SensorReadingItemViewModel>();

    [ObservableProperty]
    private IReadOnlyList<SensorReadingItemViewModel> _visibleSensorReadings =
        Array.Empty<SensorReadingItemViewModel>();

    [ObservableProperty]
    private string _sensorSearchText = string.Empty;

    [ObservableProperty]
    private string _selectedSensorTypeFilter = "All";

    [ObservableProperty]
    private string _selectedSensorDeviceFilter = "All";

    public IReadOnlyList<string> SensorQualityOptions => new[] { Text.Get("SensorAll"), Text.Get("SensorQualityGood"), Text.Get("SensorQualityEstimated"), Text.Get("SensorQualityStale"), Text.Get("SensorQualityUnavailable"), Text.Get("SensorQualityError") };
    [ObservableProperty] private int _sensorQualityFilterIndex;
    [ObservableProperty] private string? _sensorProviderFilter;
    [ObservableProperty] private IReadOnlyList<string> _sensorProviderOptions = Array.Empty<string>();

    [ObservableProperty]
    private bool _showFavoriteSensorsOnly;

    [ObservableProperty]
    private string _sensorAliasTargetId = string.Empty;

    [ObservableProperty]
    private string _sensorAliasTargetText = "NO SENSOR SELECTED";

    [ObservableProperty]
    private string _sensorAliasDraft = string.Empty;

    [ObservableProperty]
    private string _sensorCatalogPersistenceState = "DEFAULT";

    [ObservableProperty]
    private string _persistentHistoryState = "INITIALIZING";

    [ObservableProperty]
    private IReadOnlyList<PersistentHistorySensorItemViewModel> _persistentHistorySensors =
        Array.Empty<PersistentHistorySensorItemViewModel>();

    [ObservableProperty]
    private PersistentHistorySensorItemViewModel? _selectedPersistentHistorySensor;

    [ObservableProperty]
    private string _selectedPersistentHistoryRange = "1H";

    [ObservableProperty]
    private IList<Point> _persistentHistoryTrendPoints = Array.Empty<Point>();

    [ObservableProperty]
    private string _persistentHistorySeriesStatus = "WAITING";

    [ObservableProperty]
    private string _persistentHistoryPointCountText = "采样 0 点";

    [ObservableProperty]
    private string _persistentHistoryMinimumText = "--";

    [ObservableProperty]
    private string _persistentHistoryMaximumText = "--";

    [ObservableProperty]
    private string _persistentHistoryStartText = "-1H";

    [ObservableProperty]
    private string _persistentHistoryEndText = "NOW";

    [ObservableProperty]
    private string _persistentHistoryExportText = "";

    [ObservableProperty]
    private bool _historyMaintenanceBusy;

    [ObservableProperty]
    private string _historyMaintenanceState = "READY";

    [ObservableProperty]
    private string _historyMaintenanceDetail = string.Empty;

    [ObservableProperty]
    private string _alertRuleDirection = "Above";

    [ObservableProperty]
    private string _alertRuleWarningThreshold = "80";

    [ObservableProperty]
    private string _alertRuleCriticalThreshold = "90";

    [ObservableProperty]
    private string _alertRuleDurationSeconds = "5";

    [ObservableProperty]
    private string _alertRuleRecoveryHysteresis = "2";

    [ObservableProperty]
    private bool _alertRuleEnabled = true;

    [ObservableProperty]
    private string _alertRuleEditorState = "NO SENSOR";

    [ObservableProperty]
    private string _alertRulesPersistenceState = "DEFAULT";

    [ObservableProperty]
    private string _localInventoryStatusText = "LOADING";

    [ObservableProperty]
    private string _localInventoryCapturedText = "WAITING";

    [ObservableProperty]
    private string _localOperatingSystemText = "--";

    [ObservableProperty]
    private string _localArchitectureText = "--";

    [ObservableProperty]
    private string _localMachineText = "--";

    [ObservableProperty]
    private string _localProcessorText = "--";

    [ObservableProperty]
    private string _localMemoryText = "--";

    [ObservableProperty]
    private IReadOnlyList<SystemDriveItemViewModel> _localFixedDrives =
        Array.Empty<SystemDriveItemViewModel>();

    [ObservableProperty]
    private IReadOnlyList<SystemNetworkItemViewModel> _localNetworkAdapters =
        Array.Empty<SystemNetworkItemViewModel>();

    [ObservableProperty]
    private IReadOnlyList<SystemHardwareGroupViewModel> _localHardwareGroups =
        Array.Empty<SystemHardwareGroupViewModel>();

    [ObservableProperty]
    private SystemHardwareGroupViewModel? _selectedHardwareGroup;

    public IReadOnlyList<SystemHardwareGroupViewModel> OtherHardwareGroups => LocalHardwareGroups
        .Where(group => group.Category != SelectedHardwareGroup?.Category).ToArray();

    partial void OnSelectedHardwareGroupChanged(SystemHardwareGroupViewModel? value)
    {
        OnPropertyChanged(nameof(OtherHardwareGroups));
        UpdateSelectedHardwareLiveHealth();
    }

    partial void OnLocalHardwareGroupsChanged(IReadOnlyList<SystemHardwareGroupViewModel> value)
    {
        OnPropertyChanged(nameof(OtherHardwareGroups));
        UpdateSelectedHardwareLiveHealth();
    }

    private SystemInventorySnapshot? _latestSystemInventory;

    [ObservableProperty]
    private IList<Point> _cpuTrendPoints = Array.Empty<Point>();

    [ObservableProperty]
    private IList<Point> _gpuTrendPoints = Array.Empty<Point>();

    [ObservableProperty]
    private IList<Point> _cpuTemperatureTrendPoints = Array.Empty<Point>();

    [ObservableProperty]
    private IList<Point> _gpuTemperatureTrendPoints = Array.Empty<Point>();

    [ObservableProperty]
    private IList<Point> _memoryTrendPoints = Array.Empty<Point>();

    [ObservableProperty]
    private IList<Point> _storageActivityTrendPoints = Array.Empty<Point>();

    [ObservableProperty]
    private IList<Point> _storageReadTrendPoints = Array.Empty<Point>();

    [ObservableProperty]
    private IList<Point> _storageWriteTrendPoints = Array.Empty<Point>();

    [ObservableProperty]
    private IList<Point> _networkReceiveTrendPoints = Array.Empty<Point>();

    [ObservableProperty]
    private IList<Point> _networkTransmitTrendPoints = Array.Empty<Point>();

    [ObservableProperty]
    private string _storageTrendScaleText = "AUTO SCALE / PEAK --";

    [ObservableProperty]
    private string _networkTrendScaleText = "AUTO SCALE / --";

    [ObservableProperty]
    private IReadOnlyList<AlertEventItemViewModel> _recentAlertEventsView =
        Array.Empty<AlertEventItemViewModel>();

    [ObservableProperty]
    private string _currentAlertState = "WAITING";

    [ObservableProperty]
    private string _currentAlertSummary = "等待首个只读遥测快照。";

    [ObservableProperty]
    private string _currentAlertCountText = "0 ACTIVE";

    [ObservableProperty]
    private string _historySampleCountText = "0 / 300 POINTS";

    [ObservableProperty]
    private string _historySpanText = "WAITING FOR DATA";

    [ObservableProperty]
    private string _csvPreviewText =
        "captured_at,cpu_utilization_percent,gpu_utilization_percent\n";

    [ObservableProperty]
    private string _csvPreviewStatusText = "";

    [ObservableProperty]
    private string _settingsPersistenceState = "DEFAULT";

    private long _totalSampleFramesObserved;
    private int _telemetryGapCount;
    private string _lastUnavailableReadingSampleNames = string.Empty;
    [ObservableProperty]
    private string _telemetryContinuityState = "WAITING";

    [ObservableProperty]
    private TimeSpan _lastTelemetryGap = TimeSpan.Zero;

    [ObservableProperty]
    private bool _configurationBackupBusy;

    [ObservableProperty]
    private string _configurationBackupState = "READY";

    [ObservableProperty]
    private string _configurationBackupDetail = string.Empty;

    [ObservableProperty]
    private bool _minimizeToTrayEnabled = true;

    [ObservableProperty]
    private bool _minimizeToTrayDecisionRemembered;

    [ObservableProperty]
    private bool _desktopNotificationsEnabled = true;

    [ObservableProperty]
    private bool _desktopNotificationsPaused;

    [ObservableProperty]
    private bool _startWithWindowsEnabled;

    [ObservableProperty]
    private string _desktopIntegrationState = "READY";

    [ObservableProperty]
    private string _selectedSamplingInterval = "1.0";

    [ObservableProperty]
    private string _selectedHistoryWindow = "5";

    [ObservableProperty]
    private string _selectedLiveLoadRange = "5";

    [ObservableProperty]
    private IList<Point> _liveCpuTrendPoints = Array.Empty<Point>();

    [ObservableProperty]
    private IList<Point> _liveGpuTrendPoints = Array.Empty<Point>();

    [ObservableProperty]
    private IList<Point> _liveMemoryTrendPoints = Array.Empty<Point>();

    [ObservableProperty]
    private IList<Point> _liveStorageActivityTrendPoints = Array.Empty<Point>();

    [ObservableProperty]
    private bool _isLiveLoadHoverActive;

    [ObservableProperty]
    private bool _isLiveLoadHoverLocked;

    private int _liveLoadHoverColumn = -1;
    private HistorySample[] _liveLoadRenderedSamples = [];
    private DateTimeOffset[] _liveLoadRenderedTimestamps = [];

    private IReadOnlyList<int> _liveLoadRenderIndices = Array.Empty<int>();

    [ObservableProperty]
    private double _liveLoadHoverX;

    [ObservableProperty]
    private double _liveLoadHoverY;

    [ObservableProperty]
    private double _liveLoadHoverCpuY;

    [ObservableProperty]
    private double _liveLoadHoverGpuY;

    [ObservableProperty]
    private double _liveLoadHoverMemoryY;

    [ObservableProperty]
    private double _liveLoadHoverStorageY;

    [ObservableProperty]
    private string _liveLoadHoverTimeText = "--:--:--";

    [ObservableProperty]
    private string _liveLoadHoverValueText = "--";

    [ObservableProperty]
    private string _liveLoadHoverCpuText = "--";

    [ObservableProperty]
    private string _liveLoadHoverGpuText = "--";

    [ObservableProperty]
    private string _liveLoadHoverMemoryText = "--";

    [ObservableProperty]
    private string _liveLoadHoverStorageText = "--";

    [ObservableProperty]
    private string _liveLoadHoverReadText = "--";

    [ObservableProperty]
    private string _liveLoadHoverWriteText = "--";

    [ObservableProperty]
    private string _liveLoadHoverReceiveText = "--";

    [ObservableProperty]
    private string _liveLoadHoverTransmitText = "--";

    [ObservableProperty]
    private string _selectedTheme = ThemePackCatalog.DefaultId;

    [ObservableProperty]
    private string _selectedMetricMotionProfile = "Balanced";

    [ObservableProperty]
    private string _selectedSimulationScenario = "Normal";

    [ObservableProperty]
    private string _selectedTelemetryMode = "RealOnly";

    public MainViewModel()
        : this(
            new DashboardUserPreferencesStore(),
            new TelemetryHistoryExporter(),
            new SensorCatalogPreferencesStore(),
            new TelemetryHistoryStore(),
            new SensorAlertRuleStore())
    {
    }

    public MainViewModel(
        DashboardUserPreferencesStore preferencesStore,
        TelemetryHistoryExporter historyExporter)
        : this(
            preferencesStore,
            historyExporter,
            new SensorCatalogPreferencesStore(),
            new TelemetryHistoryStore(),
            new SensorAlertRuleStore())
    {
    }

    public MainViewModel(
        DashboardUserPreferencesStore preferencesStore,
        TelemetryHistoryExporter historyExporter,
        SensorCatalogPreferencesStore sensorCatalogPreferencesStore)
        : this(
            preferencesStore,
            historyExporter,
            sensorCatalogPreferencesStore,
            new TelemetryHistoryStore(),
            new SensorAlertRuleStore())
    {
    }

    public MainViewModel(
        DashboardUserPreferencesStore preferencesStore,
        TelemetryHistoryExporter historyExporter,
        SensorCatalogPreferencesStore sensorCatalogPreferencesStore,
        TelemetryHistoryStore persistentHistoryStore)
        : this(
            preferencesStore,
            historyExporter,
            sensorCatalogPreferencesStore,
            persistentHistoryStore,
            new SensorAlertRuleStore())
    {
    }

    public MainViewModel(
        DashboardUserPreferencesStore preferencesStore,
        TelemetryHistoryExporter historyExporter,
        SensorCatalogPreferencesStore sensorCatalogPreferencesStore,
        TelemetryHistoryStore persistentHistoryStore,
        SensorAlertRuleStore alertRuleStore,
        ConfigurationBackupService? configurationBackupService = null)
    {
        _preferencesStore = preferencesStore ?? throw new ArgumentNullException(nameof(preferencesStore));
        _historyExporter = historyExporter ?? throw new ArgumentNullException(nameof(historyExporter));
        _sensorCatalogPreferencesStore = sensorCatalogPreferencesStore ??
            throw new ArgumentNullException(nameof(sensorCatalogPreferencesStore));
        _persistentHistoryStore = persistentHistoryStore ??
            throw new ArgumentNullException(nameof(persistentHistoryStore));
        _alertRuleStore = alertRuleStore ?? throw new ArgumentNullException(nameof(alertRuleStore));
        _configurationBackupService = configurationBackupService ?? new ConfigurationBackupService();
        HistoryMaintenanceDetail = _persistentHistoryStore.FilePath;

        var loadedPreferences = _preferencesStore.Load();
        var preferences = loadedPreferences.Preferences;
        _runtimeSettings = new InMemoryTelemetrySettings(
            TimeSpan.FromSeconds(preferences.SamplingIntervalSeconds),
            TimeSpan.FromMinutes(preferences.HistoryWindowMinutes));
        SelectedSamplingInterval = preferences.SamplingIntervalSeconds.ToString(
            "0.##",
            CultureInfo.InvariantCulture);
        SelectedHistoryWindow = preferences.HistoryWindowMinutes.ToString(
            CultureInfo.InvariantCulture);
        SelectedLiveLoadRange = preferences.LiveLoadRangeMinutes.ToString(
            CultureInfo.InvariantCulture);
        Text = new UiTextCatalog();
        Text.SetLanguage(string.Equals(preferences.Language, "English", StringComparison.Ordinal)
            ? UiLanguage.English
            : UiLanguage.Chinese);
        SelectedTheme = preferences.Theme;
        SelectedMetricMotionProfile = preferences.MetricMotionProfile;
        SelectedTelemetryMode = preferences.SimulationFallbackEnabled
            ? "MixedDemo"
            : "RealOnly";
        MinimizeToTrayEnabled = preferences.MinimizeToTrayEnabled;
        MinimizeToTrayDecisionRemembered = preferences.MinimizeToTrayDecisionRemembered;
        DesktopNotificationsEnabled = preferences.DesktopNotificationsEnabled;
        StartWithWindowsEnabled = preferences.StartWithWindowsEnabled &&
            _startupRegistrationService.IsEnabled();
        InitializeGameHud(preferences.GameOverlay);
        LoadGameHudProfiles(preferences.GameHudProfiles);
        InitializeQuickOverview(preferences.QuickOverview);
        var commandLineAgentEnabled = Environment.GetCommandLineArgs().Any(static argument =>
            string.Equals(argument, "--agent", StringComparison.OrdinalIgnoreCase));
        AgentIpcEnabled = (preferences.AgentIpcEnabled || commandLineAgentEnabled) && OperatingSystem.IsWindows();
        if ((preferences.AgentIpcEnabled || commandLineAgentEnabled) && !OperatingSystem.IsWindows())
        {
            AgentConnectionState = "UNSUPPORTED";
        }
        _systemResumeMonitor.Resumed += OnSystemResumed;
        SettingsPersistenceState = loadedPreferences.LoadedFromDisk
            ? "LOADED"
            : loadedPreferences.Diagnostic is null ? "DEFAULT" : "RECOVERED";
        var loadedSensorPreferences = _sensorCatalogPreferencesStore.Load();
        foreach (var id in loadedSensorPreferences.Preferences.FavoriteSensorIds)
        {
            _favoriteSensorIds.Add(id);
        }

        foreach (var (id, alias) in loadedSensorPreferences.Preferences.SensorAliases)
        {
            _sensorAliases[id] = alias;
        }

        SensorCatalogPersistenceState = loadedSensorPreferences.LoadedFromDisk
            ? "LOADED"
            : loadedSensorPreferences.Diagnostic is null ? "DEFAULT" : "RECOVERED";
        var loadedAlertRules = _alertRuleStore.Load();
        foreach (var rule in loadedAlertRules.RuleSet.Rules)
        {
            _alertRules[rule.SensorId] = rule;
        }

        AlertRulesPersistenceState = loadedAlertRules.LoadedFromDisk
            ? "LOADED"
            : loadedAlertRules.Diagnostic is null ? "DEFAULT" : "RECOVERED";

        _simulatedProvider = new SimulatedHardwareProvider(
            seed: 42,
            scope: SimulatedHardwareScope.UnsupportedFallbacksOnly);
        _simulatedProvider.SetEnabled(preferences.SimulationFallbackEnabled);
        _gpuProvider = OperatingSystem.IsWindows() || OperatingSystem.IsLinux()
            ? new RuntimeGpuTelemetryProvider()
            : null;
        _processorClockProvider = OperatingSystem.IsWindows() || OperatingSystem.IsLinux()
            ? new RuntimeProcessorClockTelemetryProvider()
            : null;
        _storageProvider = OperatingSystem.IsWindows() || OperatingSystem.IsLinux()
            ? new RuntimeStorageTelemetryProvider()
            : null;
        _runtimeLhmProvider = OperatingSystem.IsWindows()
            ? new RuntimeLibreHardwareMonitorProvider()
            : null;
        _lhmProvider = OperatingSystem.IsWindows()
            ? new LibreHardwareMonitorLoopbackProvider()
            : null;
        _systemProvider = new RuntimeSystemTelemetryProvider();
        var providers = new List<IHardwareProvider>
        {
            _systemProvider,
            _simulatedProvider,
        };
        if (_gpuProvider is not null)
        {
            providers.Add(_gpuProvider);
            if (OperatingSystem.IsWindows())
            {
                providers.Add(new RuntimeMemoryModuleTelemetryProvider());
            }
        }

        if (_processorClockProvider is not null)
        {
            providers.Add(_processorClockProvider);
            if (OperatingSystem.IsWindows())
            {
                providers.Add(new RuntimeLenovoLegionTelemetryProvider());
            }
        }

        if (_storageProvider is not null)
        {
            providers.Add(_storageProvider);
            providers.Add(OperatingSystem.IsLinux()
                ? new HardwareDashboard.Application.Linux.LinuxStorageHealthProvider()
                : new RuntimeStorageHealthTelemetryProvider());
        }

        if (OperatingSystem.IsLinux())
        {
            providers.Add(new HardwareDashboard.Application.Linux.LinuxHwmonTelemetryProvider());
        }

        if (_runtimeLhmProvider is not null)
        {
            providers.Add(_runtimeLhmProvider);
        }

        if (_lhmProvider is not null)
        {
            providers.Add(_lhmProvider);
        }

        _samplingCoordinator = new SamplingCoordinator(
            providers,
            samplingInterval: TimeSpan.FromSeconds(1));

        if (AgentIpcEnabled)
        {
            StartLocalAgent(requestElevation: true);
        }

        InitializeMetricMotion();
        _samplingTask = Task.Run(() => RunSamplingAsync(_samplingCancellation.Token));
        var inventoryService = new SystemInventoryService();
        _inventoryTask = Task.Run(
            () => RunSystemInventoryAsync(inventoryService, _samplingCancellation.Token));
        _lifetimeTask = Task.WhenAll(_samplingTask, _inventoryTask);
        _ = _lifetimeTask.ContinueWith(
            static task => _ = task.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    public string CpuUsageText => FormatDecimalReading(CpuUtilizationSensorId, ReadoutCpuUsage, "%");

    public string CpuGaugeValueText => FormatGaugePercentage(CpuUtilizationSensorId, ReadoutCpuUsage);

    public string CpuGaugeNumberText => FormatGaugeNumber(CpuUtilizationSensorId, ReadoutCpuUsage);

    public string CpuGaugeUnitText => FormatGaugeUnit(CpuUtilizationSensorId);

    public string CpuUsageValueText => FormatDecimalReading(CpuUtilizationSensorId, ReadoutCpuUsage, string.Empty);

    public string CpuUsageUnitText => IsCurrentReading(CpuUtilizationSensorId) ? "%" : string.Empty;

    public string CpuUsageSourceText => IsCurrentReading(CpuUtilizationSensorId)
        ? IsEnglishLanguage
            ? $"WIN PROC UTILITY / {_runtimeSettings.SamplingInterval.TotalSeconds:0.##} S"
            : $"WIN 处理器效用 / {_runtimeSettings.SamplingInterval.TotalSeconds:0.##} 秒"
        : IsEnglishLanguage ? "WIN PROC UTILITY / --" : "WIN 处理器效用 / --";

    public string CpuTemperatureText => FormatIntegerReading(
        _activeCpuTemperatureSensorId,
        RoundedDisplay(ReadoutCpuTemperature),
        "°C");

    public bool IsCpuTemperatureAvailable => IsCurrentReading(_activeCpuTemperatureSensorId);

    public bool IsCpuPowerAvailable => IsCurrentReading(_activeCpuPowerSensorId);

    public double CpuPowerMeterMaximum => _cpuPowerMeterMaximum;

    public string CpuPowerText => FormatPowerReading(_activeCpuPowerSensorId, ReadoutCpuPower);

    public string CpuClockText => FormatClockReading(_activeCpuClockSensorId, ReadoutCpuClockMegahertz);

    public bool IsCpuClockAvailable => IsCurrentReading(_activeCpuClockSensorId);

    public bool IsCpuCoreLoadAvailable => IsCurrentReading(CpuUtilizationSensorId);

    public string CpuCoreLoadText => IsCpuCoreLoadAvailable
        ? $"{Math.Clamp((int)Math.Round(ReadoutCpuUsage), 0, 100)}%"
        : "--";

    public string CpuCoreLoadTooltipText => IsEnglishLanguage
        ? "Overall real-time CPU utilization (same source as the ring gauge)."
        : "Windows 总体 CPU 实时利用率（与左侧圆环同源一致）。";

    public string CpuClockSourceText => IsCurrentReading(RuntimeProcessorClockTelemetryProvider.CpuClockSensorId)
        ? "WINDOWS PDH / EFFECTIVE CLOCK"
        : IsCurrentReading(RuntimeLibreHardwareMonitorProvider.CpuClockSensorId)
        ? "LHM / CORES AVERAGE"
        : "CPU CLOCK NOT EXPOSED";

    public string CpuClockTooltipText => CpuClockSourceText;

    public string CpuCoolingFanRpmText => IsCurrentReading(_activeCpuFanSensorId)
        ? $"{CpuFanRpm:0} RPM"
        : (IsCurrentReading(_activeChassisFanSensorId) && FrontIntakeFanRpm > 0
            ? (IsEnglishLanguage ? $"MB {FrontIntakeFanRpm:0}" : $"主板 {FrontIntakeFanRpm:0}")
            : "-- RPM");

    public bool IsCpuCoolingFanRpmAvailable => IsCurrentReading(_activeCpuFanSensorId);

    public double OverviewCpuFanMeterValue => IsCurrentReading(_activeCpuFanSensorId)
        ? DisplayCpuFanRpm
        : (IsCurrentReading(_activeChassisFanSensorId) && FrontIntakeFanRpm > 0
            ? FrontIntakeFanRpm
            : 0d);

    public bool IsOverviewCpuFanMeterAvailable =>
        IsCurrentReading(_activeCpuFanSensorId) ||
        (IsCurrentReading(_activeChassisFanSensorId) && FrontIntakeFanRpm > 0);

    public string CpuCoolingFanTooltipText => IsCurrentReading(RuntimeLenovoLegionTelemetryProvider.CpuFanRpmSensorId)
        ? (IsEnglishLanguage ? "LENOVO CPU FAN · FIRMWARE READ ONLY" : "联想固件 CPU 风扇 · 只读")
        : IsCurrentReading(RuntimeLibreHardwareMonitorProvider.CpuFanSensorId)
        ? (IsEnglishLanguage ? "CPU_FAN · LHM DIRECT READ ONLY" : "主板认证 CPU_FAN · 内置只读直采")
        : IsCurrentReading(LibreHardwareMonitorLoopbackProvider.CpuFanSensorId)
        ? (IsEnglishLanguage ? "CPU_FAN · LHM LOOPBACK READ ONLY" : "主板认证 CPU_FAN · LHM 回环只读")
        : (IsCurrentReading(_activeChassisFanSensorId) && FrontIntakeFanRpm > 0
            ? (IsEnglishLanguage
                ? $"Motherboard SuperIO did not expose a dedicated CPU_FAN label; showing active motherboard fan ({FrontIntakeFanRpm:0} RPM)."
                : $"主板未单独标记 CPU_FAN 针脚；此处提示已检出的主板转速传感器（{FrontIntakeFanRpm:0} RPM，详见散热监控页）。")
            : AdvancedCpuSensorUnavailableHint);

    public string CpuPowerTooltipText => IsCurrentReading(RuntimeLibreHardwareMonitorProvider.CpuPowerSensorId)
        || IsCurrentReading(RuntimeProcessorClockTelemetryProvider.CpuPackagePowerSensorId)
        || IsCurrentReading(LibreHardwareMonitorLoopbackProvider.CpuPowerSensorId)
            ? CpuPowerSourceValueText
            : AdvancedCpuSensorUnavailableHint;

    private string AdvancedCpuSensorUnavailableHint => !AgentIpcEnabled
        ? IsEnglishLanguage ? "Enable the read-only Agent in Settings for restricted CPU sensors." : "请在设置中启用只读 Agent，读取受限的 CPU 传感器。"
        : AgentConnectionState != "CONNECTED"
            ? IsEnglishLanguage ? "Read-only Agent is not connected. Check its status in Settings." : "只读 Agent 未连接；请在设置中查看状态。"
        : !_agentIsElevated
            ? IsEnglishLanguage ? "Current-user Agent cannot read restricted firmware sensors. Retry elevation in Settings." : "普通权限无法读取受限固件传感器；请在设置中重试管理员只读授权。"
            : IsEnglishLanguage ? "No verified reading was exposed by this CPU, firmware, or driver." : "当前 CPU、固件或驱动未提供经确认的有效读数。";

    public string CpuTemperatureSourceText =>
        IsCurrentReading(RuntimeLenovoLegionTelemetryProvider.CpuTemperatureSensorId)
            ? "LENOVO FIRMWARE / READ ONLY"
            : IsCurrentReading(RuntimeLibreHardwareMonitorProvider.CpuTemperatureSensorId)
            ? "LOCAL LHM / DIRECT READ"
            : IsCurrentReading(LibreHardwareMonitorLoopbackProvider.CpuTemperatureSensorId)
            ? "LOCAL LHM / LOOPBACK GET"
            : IsCurrentReading(CpuTemperatureSensorId)
                ? "SIMULATED SENSOR / DEMO MODE"
                : "UNAVAILABLE / REAL DATA ONLY";

    public string CpuTemperatureDiagnosticText => CpuTemperatureDiagnosticState switch
    {
        "DIRECT" => Text.Get("CpuTemperatureDirectRead"),
        "LOOPBACK" => Text.Get("CpuTemperatureLoopbackRead"),
        "SIMULATED" => Text.Get("CpuTemperatureSimulationRead"),
        "PERMISSION_REQUIRED" => Text.Get("CpuTemperatureFirmwarePermission"),
        "DRIVER_MISSING" => Text.Get("CpuTemperatureDriverMissing"),
        "AGENT_DISABLED" => Text.Get("CpuTemperatureAgentDisabled"),
        "AGENT_UNAVAILABLE" => Text.Get("CpuTemperatureAgentUnavailable"),
        "FIRMWARE_UNAVAILABLE" => Text.Get("CpuTemperatureFirmwareUnavailable"),
        _ => Text.Get("CpuTemperatureWaiting"),
    };

    public string CpuTemperatureAvailabilityText => CpuTemperatureDiagnosticText;

    public string LocalSensorAccessStatusText => _localSensorAccessReadiness.IsHardwareAccessDriverDetected
        ? Text.Get("HardwareAccessDriverDetected")
        : Text.Get("HardwareAccessDriverMissing");

    public string LocalSensorAccessDetailText => _localSensorAccessReadiness.IsHardwareAccessDriverDetected
        ? Text.Get("HardwareAccessDriverDetectedDescription")
        : Text.Get("HardwareAccessDriverMissingDescription");

    public string CpuTemperatureSourceValueText =>
        IsCurrentReading(RuntimeLenovoLegionTelemetryProvider.CpuTemperatureSensorId)
            ? $"LENOVO {CpuTemperatureText}"
            : IsCurrentReading(RuntimeLibreHardwareMonitorProvider.CpuTemperatureSensorId)
            ? $"LHM {CpuTemperatureText}"
            : IsCurrentReading(LibreHardwareMonitorLoopbackProvider.CpuTemperatureSensorId)
            ? $"LHM {CpuTemperatureText}"
            : IsCurrentReading(CpuTemperatureSensorId)
                ? $"SIM {CpuTemperatureText}"
                : "REAL --";

    public string CpuPowerSourceValueText =>
        IsCurrentReading(RuntimeLibreHardwareMonitorProvider.CpuPowerSensorId)
            ? $"LHM / {CpuPowerText}"
            : IsCurrentReading(RuntimeProcessorClockTelemetryProvider.CpuPackagePowerSensorId)
            ? $"RAPL / {CpuPowerText}"
            : IsCurrentReading(LibreHardwareMonitorLoopbackProvider.CpuPowerSensorId)
            ? $"LHM / {CpuPowerText}"
            : IsCurrentReading(CpuPowerSensorId)
                ? $"SIMULATED POWER / {CpuPowerText}"
                : "REAL POWER / --";

    public string GpuUsageText => FormatDecimalReading(GpuUtilizationSensorId, ReadoutGpuUsage, "%");

    public string GpuGaugeValueText => FormatGaugePercentage(GpuUtilizationSensorId, ReadoutGpuUsage);

    public string GpuGaugeNumberText => FormatGaugeNumber(GpuUtilizationSensorId, ReadoutGpuUsage);

    public string GpuGaugeUnitText => FormatGaugeUnit(GpuUtilizationSensorId);

    public string GpuUsageValueText => FormatDecimalReading(GpuUtilizationSensorId, ReadoutGpuUsage, string.Empty);

    public string GpuUsageUnitText => IsCurrentReading(GpuUtilizationSensorId) ? "%" : string.Empty;

    public string GpuUsageSourceText => IsEnglishLanguage
        ? "GPU / WDDM ENGINE / EST"
        : "GPU / WDDM 引擎 / 估算";

    public string GpuTemperatureText => FormatIntegerReading(
        _activeGpuTemperatureSensorId,
        RoundedDisplay(ReadoutGpuTemperature),
        "°C");

    public bool IsGpuTemperatureAvailable => IsCurrentReading(_activeGpuTemperatureSensorId);

    public bool IsGpuPowerAvailable => IsCurrentReading(_activeGpuPowerSensorId);

    public double GpuPowerMeterMaximum => _gpuPowerMeterMaximum;

    public string GpuPowerText => FormatPowerReading(_activeGpuPowerSensorId, ReadoutGpuPower);

    public string GpuClockText => FormatClockReading(GpuClockSensorId, ReadoutGpuClockMegahertz);

    public bool IsGpuClockAvailable => IsCurrentReading(GpuClockSensorId);

    public string GpuClockSourceText => IsCurrentReading(GpuClockSensorId)
        ? "NVIDIA NVML / GRAPHICS CLOCK"
        : "GPU CLOCK NOT EXPOSED";

    public string GpuClockTooltipText => GpuClockSourceText;

    public string GpuFanRpmOnlyText => IsCurrentReading(_activeGpuFanRpmSensorId)
        ? $"{RoundedDisplay(ReadoutGpuFanRpm)} RPM"
        : IsCurrentReading(GpuFanPercentSensorId)
            ? $"{GpuFanPercent}%"
            : "-- RPM";

    public bool IsGpuFanRpmAvailable => IsCurrentReading(_activeGpuFanRpmSensorId);

    public string GpuFanTooltipText => GpuFanSourceText;

    public string GpuFanText => IsCurrentReading(_activeGpuFanRpmSensorId)
        ? $"{RoundedDisplay(ReadoutGpuFanRpm)} RPM"
        : IsCurrentReading(GpuFanPercentSensorId)
            ? $"{GpuFanPercent}%"
            : "--";

    public string GpuSensorSourceText =>
        IsCurrentReading(GpuTemperatureSensorId) || IsCurrentReading(GpuPowerSensorId)
            ? "LOCAL NVML"
            : IsCurrentReading(RuntimeLibreHardwareMonitorProvider.GpuPowerSensorId)
                ? "LOCAL LHM / READ ONLY"
            : IsCurrentReading(RuntimeLenovoLegionTelemetryProvider.GpuTemperatureSensorId)
                ? "LENOVO FIRMWARE / READ ONLY"
            : "UNAVAILABLE";

    public string GpuFanSourceText =>
        IsCurrentReading(_activeGpuFanRpmSensorId) &&
        _activeGpuFanRpmSensorId == RuntimeLibreHardwareMonitorProvider.GpuFanSensorId
            ? "LOCAL LHM / READ ONLY"
            : IsCurrentReading(GpuFanRpmSensorId) || IsCurrentReading(GpuFanPercentSensorId)
            ? "LOCAL NVML / READ ONLY"
            : IsCurrentReading(RuntimeLenovoLegionTelemetryProvider.GpuFanRpmSensorId)
                ? "LENOVO FIRMWARE / READ ONLY"
            : "NOT EXPOSED BY DRIVER";

    public bool IsGpuFanPercentAvailable => IsCurrentReading(GpuFanPercentSensorId);

    public string GpuFanDutyText => IsGpuFanPercentAvailable
        ? (IsEnglishLanguage ? $"DRIVER DUTY / {GpuFanPercent}%" : $"驱动占空比 {GpuFanPercent}%")
        : (IsEnglishLanguage ? "RPM ONLY / DUTY --" : "仅转速");

    public string GpuMemoryUsageText =>
        IsCurrentReading(GpuDedicatedMemoryUsageSensorId) &&
        IsCurrentReading(GpuDedicatedMemoryCapacitySensorId)
            ? $"{FormatBytes(ToByteCount(ReadoutGpuDedicatedMemoryUsageBytes))} / " +
              FormatBytes(ToByteCount(GpuDedicatedMemoryCapacityBytes))
            : "--";

    public string GpuMemoryCompactText =>
        IsCurrentReading(GpuDedicatedMemoryUsageSensorId) &&
        IsCurrentReading(GpuDedicatedMemoryCapacitySensorId)
            ? string.Format(CultureInfo.CurrentCulture, "{0:0.0} / {1:0.0} GiB",
                ReadoutGpuDedicatedMemoryUsageBytes / (1024d * 1024d * 1024d),
                GpuDedicatedMemoryCapacityBytes / (1024d * 1024d * 1024d))
            : "--";

    public bool IsGpuMemoryMeterAvailable =>
        IsCurrentReading(GpuDedicatedMemoryUsageSensorId) &&
        IsCurrentReading(GpuDedicatedMemoryCapacitySensorId) &&
        GpuDedicatedMemoryCapacityBytes > 0d;

    public double GpuMemoryMeterMaximum => Math.Max(1d, GpuDedicatedMemoryCapacityBytes);

    public string GpuMemorySourceText => IsEnglishLanguage
        ? "WDDM VRAM / ESTIMATED"
        : "WDDM 显存 / 估算";

    public string MemoryUsageText => FormatIntegerReading(
        MemoryUtilizationSensorId,
        RoundedDisplay(ReadoutMemoryUsage),
        "%");

    public string MemoryUsageValueText => FormatIntegerReading(
        MemoryUtilizationSensorId,
        RoundedDisplay(ReadoutMemoryUsage),
        string.Empty);

    public string MemoryGaugeNumberText => FormatGaugeNumber(MemoryUtilizationSensorId, ReadoutMemoryUsage);

    public string MemoryGaugeUnitText => FormatGaugeUnit(MemoryUtilizationSensorId);

    public string MemoryUsageUnitText => IsCurrentReading(MemoryUtilizationSensorId) ? "%" : string.Empty;

    public string MemoryUsageSourceText => IsEnglishLanguage
        ? "WIN MEMORY STATUS / DIRECT"
        : "WIN 内存状态 / 直接读取";

    public string MemoryTemperatureText => FormatIntegerReading(
        _activeMemoryTemperatureSensorId,
        RoundedDisplay(ReadoutMemoryTemperature),
        "°C");

    public bool IsMemoryTemperatureAvailable =>
        !string.IsNullOrEmpty(_activeMemoryTemperatureSensorId) &&
        IsCurrentReading(_activeMemoryTemperatureSensorId);

    public bool IsMemoryTemperatureUnavailable => !IsMemoryTemperatureAvailable;

    public string MemoryTemperatureUnavailableText => IsEnglishLanguage
        ? "NOT EXPOSED"
        : "硬件未暴露";

    public string MemoryTemperatureSourceText =>
        !string.IsNullOrWhiteSpace(_memoryTemperatureSourceText)
            ? _memoryTemperatureSourceText
            : IsEnglishLanguage
                ? "No DIMM, DRAM, SPD, or PMIC temperature sensor is exposed. CPU/GPU temperatures are not substituted."
                : "未检测到 DIMM、DRAM、SPD 或 PMIC 温度传感器；不会使用 CPU/GPU 温度冒充。";

    public string MemoryUsedBytesText => FormatByteReading(MemoryUsedBytesSensorId, ReadoutMemoryUsedBytes);

    public string MemoryCapacityUsageText =>
        IsCurrentReading(MemoryUsedBytesSensorId) && IsCurrentReading(MemoryTotalBytesSensorId)
            ? FormatBytePair(ToByteCount(ReadoutMemoryUsedBytes), ToByteCount(MemoryTotalBytes))
            : "-- / --";

    public string MemoryAvailableBytesText => FormatByteReading(MemoryAvailableBytesSensorId, ReadoutMemoryAvailableBytes);

    public string MemoryCapacityText => FormatByteReading(MemoryTotalBytesSensorId, MemoryTotalBytes);

    public string MemoryCommittedText =>
        IsMemoryCommitMeterAvailable
            ? FormatBytePair(ToByteCount(ReadoutMemoryCommittedBytes), ToByteCount(MemoryCommitLimitBytes))
            : "-- / --";

    public string MemoryCachedText =>
        IsMemoryCacheMeterAvailable
            ? FormatBytes(ToByteCount(ReadoutMemoryCachedBytes))
            : "--";

    public string MemoryConfiguredDataRateText =>
        IsCurrentReading(MemoryConfiguredDataRateSensorId)
            ? MemoryConfiguredDataRate >= 1_000
                ? $"{(MemoryConfiguredDataRate / 1_000d).ToString("0.0", CultureInfo.InvariantCulture)} GT/s"
                : $"{MemoryConfiguredDataRate.ToString("0", CultureInfo.InvariantCulture)} MT/s"
            : "-- GT/s";

    public string MemoryConfiguredDataRateSourceText =>
        IsCurrentReading(MemoryConfiguredDataRateSensorId)
            ? "WIN32_PHYSICALMEMORY / SMBIOS"
            : "DRAM RATE NOT EXPOSED";

    public string MemoryConfiguredDataRateTooltipText => MemoryConfiguredDataRateSourceText;

    public bool IsMemoryUsedMeterAvailable =>
        IsCurrentReading(MemoryUsedBytesSensorId) && IsMemoryCapacityMeterAvailable;

    public bool IsMemoryAvailableMeterAvailable =>
        IsCurrentReading(MemoryAvailableBytesSensorId) && IsMemoryCapacityMeterAvailable;

    public bool IsMemoryCapacityMeterAvailable =>
        IsCurrentReading(MemoryTotalBytesSensorId) && MemoryTotalBytes > 0d;

    public bool IsMemoryDataRateMeterAvailable =>
        IsCurrentReading(MemoryConfiguredDataRateSensorId) && MemoryConfiguredDataRate > 0d;

    public bool IsMemoryCommitMeterAvailable =>
        IsCurrentReading(MemoryCommittedBytesSensorId) &&
        IsCurrentReading(MemoryCommitLimitBytesSensorId) &&
        MemoryCommitLimitBytes > 0d;

    public bool IsMemoryCacheMeterAvailable =>
        IsCurrentReading(MemoryCachedBytesSensorId) &&
        IsCurrentReading(MemoryTotalBytesSensorId) &&
        MemoryCachedBytes >= 0d &&
        MemoryTotalBytes > 0d;

    public double MemoryCapacityMeterMaximum => Math.Max(1d, MemoryTotalBytes);

    public double MemoryDataRateMeterMaximum => Math.Max(8_400d, MemoryConfiguredDataRate);

    public double MemoryCommitMeterMaximum => Math.Max(1d, MemoryCommitLimitBytes);

    public double MemoryCacheMeterMaximum => Math.Max(1d, MemoryTotalBytes);

    public string SystemUptimeText
    {
        get => SystemUptimeProbe.FormatDuration(_lastSystemUptimeMinutes, IsEnglishLanguage);
    }

    public string SessionUptimeText => _lastSessionUptimeMinutes is { } minutes
        ? (IsEnglishLanguage ? "SIGNED IN " : "本次登录 ") + SystemUptimeProbe.FormatDuration(minutes, IsEnglishLanguage)
        : (IsEnglishLanguage ? "SIGN-IN UNAVAILABLE" : "本次登录未读取");

    public string SystemUptimeExplanationText => IsEnglishLanguage
        ? _fastStartupEnabled == true
            ? "Windows kernel uptime since the last full restart. Fast Startup is enabled, so a normal shutdown may not reset it. Sign-in duration is shown separately."
            : "Windows kernel uptime since the last full restart, not necessarily time since pressing the power button. Sign-in duration is shown separately."
        : _fastStartupEnabled == true
            ? "Windows 内核自上次完整重启以来的运行时间。已启用快速启动，普通关机后该时间可能不归零；下方另列本次登录时长。"
            : "Windows 内核自上次完整重启以来的运行时间，不等同于按下电源键后的时长；下方另列本次登录时长。";

    public string StorageSummaryText =>
        $"{FormatIntegerReading(_activeStorageTemperatureSensorId, RoundedDisplay(ReadoutStorageTemperature), "°C")} / " +
        $"{FormatIntegerReading(StorageActiveSensorId, RoundedDisplay(ReadoutStorageActive), "%")} ACTIVE";

    public string StorageTemperatureText =>
        FormatIntegerReading(_activeStorageTemperatureSensorId, RoundedDisplay(ReadoutStorageTemperature), "°C");

    public bool IsStorageTemperatureAvailable => IsCurrentReading(_activeStorageTemperatureSensorId);

    public bool IsStorageActiveMeterAvailable => IsCurrentReading(StorageActiveSensorId);

    public bool IsStorageReadMeterAvailable => IsCurrentReading(StorageReadSensorId);

    public bool IsStorageWriteMeterAvailable => IsCurrentReading(StorageWriteSensorId);

    public double StorageThroughputMeterMaximum => _storageThroughputMeterMaximum;

    public string StorageSensorSourceText =>
        IsCurrentReading(RuntimeStorageHealthTelemetryProvider.TemperatureSensorId)
            ? "SYSTEM DISK / WINDOWS HEALTH · ACT LOCAL"
            : IsCurrentReading(RuntimeLibreHardwareMonitorProvider.StorageTemperatureSensorId)
            ? "SYSTEM DISK / TEMP LHM DIRECT · ACT LOCAL"
            : IsCurrentReading(LibreHardwareMonitorLoopbackProvider.StorageTemperatureSensorId)
            ? "SYSTEM DISK / TEMP LHM · ACT LOCAL"
            : IsCurrentReading(StorageTemperatureSensorId)
                ? "SYSTEM DISK / TEMP SIM · ACT LOCAL"
                : "SYSTEM DISK / TEMP -- · ACT LOCAL";

    public string StorageActiveText => FormatIntegerReading(
        StorageActiveSensorId,
        RoundedDisplay(ReadoutStorageActive),
        "%");

    public string StorageGaugeNumberText => FormatGaugeNumber(StorageActiveSensorId, ReadoutStorageActive);

    public string StorageGaugeUnitText => FormatGaugeUnit(StorageActiveSensorId);

    public string StorageReadText => IsCurrentReading(StorageReadSensorId)
        ? FormatDataRate(ReadoutStorageReadBytesPerSecond)
        : "--";

    public string StorageWriteText => IsCurrentReading(StorageWriteSensorId)
        ? FormatDataRate(ReadoutStorageWriteBytesPerSecond)
        : "--";

    public string StorageResponseTimeText => IsCurrentReading(StorageResponseTimeSensorId)
        ? $"{ReadoutStorageResponseMilliseconds.ToString("0.0", CultureInfo.InvariantCulture)} ms"
        : "--";

    public string StorageQueueLengthText => IsCurrentReading(StorageQueueLengthSensorId)
        ? ReadoutStorageQueueLength.ToString("0.00", CultureInfo.InvariantCulture)
        : "--";

    public bool IsStorageResponseTimeAvailable => IsCurrentReading(StorageResponseTimeSensorId);

    public bool IsStorageQueueLengthAvailable => IsCurrentReading(StorageQueueLengthSensorId);

    public string StorageScopeText => _perDriveSmartSnapshots.Count > 0
        ? (IsEnglishLanguage ? $"{_perDriveSmartSnapshots.Count} Physical Disk(s)" : $"{_perDriveSmartSnapshots.Count} 块物理盘")
        : (IsEnglishLanguage ? "Physical Disks" : "物理磁盘");

    public string NetworkReceiveText => IsCurrentReading(NetworkReceiveSensorId)
        ? FormatDataRate(ReadoutNetworkReceiveBytesPerSecond)
        : "--";

    public string NetworkTransmitText => IsCurrentReading(NetworkTransmitSensorId)
        ? FormatDataRate(ReadoutNetworkTransmitBytesPerSecond)
        : "--";

    public string SystemDriveFreeSpaceText =>
        FormatIntegerReading(
            SystemDriveFreeSpaceSensorId,
            RoundedDisplay(ReadoutSystemDriveFreeSpacePercent),
            "% FREE");

    public string SystemDriveFreeSpaceValueText =>
        FormatIntegerReading(
            SystemDriveFreeSpaceSensorId,
            RoundedDisplay(ReadoutSystemDriveFreeSpacePercent),
            "%");

    public string SystemDriveGaugeNumberText =>
        FormatGaugeNumber(SystemDriveFreeSpaceSensorId, ReadoutSystemDriveFreeSpacePercent);

    public string SystemDriveGaugeUnitText => FormatGaugeUnit(SystemDriveFreeSpaceSensorId);

    public string FrontIntakeFanText =>
        FormatIntegerReading(
            _activeChassisFanSensorId,
            RoundedDisplay(ReadoutFrontIntakeFanRpm),
            " RPM");

    public string ChassisFanSourceText =>
        IsCurrentReading(RuntimeLenovoLegionTelemetryProvider.CpuFanRpmSensorId)
            ? "LENOVO CPU FAN · FIRMWARE READ ONLY"
            : IsCurrentReading(RuntimeLibreHardwareMonitorProvider.ChassisFanSensorId)
            ? "FASTEST NON-GPU FAN · LHM DIRECT READ ONLY"
            : IsCurrentReading(LibreHardwareMonitorLoopbackProvider.ChassisFanSensorId)
            ? "FASTEST NON-GPU FAN · LHM READ ONLY"
            : IsCurrentReading(FrontIntakeFanSensorId)
                ? "SIMULATED RPM · DEMO MODE"
                : "NOT EXPOSED / REAL DATA ONLY";

    public string ChassisFanDutyText => "RPM ONLY / DUTY --";

    public string CombinedPowerText => IsCurrentReading(_activeCpuPowerSensorId) && IsCurrentReading(_activeGpuPowerSensorId)
        ? FormatMeasuredPower(ReadoutCpuPower + ReadoutGpuPower, " W")
        : IsCurrentReading(_activeCpuPowerSensorId)
            ? $"CPU {FormatMeasuredPower(ReadoutCpuPower, " W")}"
            : IsCurrentReading(_activeGpuPowerSensorId)
                ? $"GPU {FormatMeasuredPower(ReadoutGpuPower, " W")}"
                : "--";

    public string CombinedPowerSourceText => IsCurrentReading(_activeCpuPowerSensorId) && IsCurrentReading(_activeGpuPowerSensorId)
        ? $"CPU {CpuPowerSourceValueText} · GPU {(IsCurrentReading(GpuPowerSensorId) ? "NVML" : "LHM")}"
        : IsEnglishLanguage ? "BOTH POWER READINGS REQUIRED" : "需要 CPU 与 GPU 的有效功耗读数";

    public string CpuThermalMarginText => IsCurrentReading(_activeCpuTemperatureSensorId)
        ? IsEnglishLanguage
            ? $"VISUAL SCALE · {TelemetryVisualScales.TemperatureCelsiusMaximum:0}°C MAX"
            : $"可视刻度 · 最高 {TelemetryVisualScales.TemperatureCelsiusMaximum:0}°C"
        : "-- / DATA NOT CURRENT";

    public string GpuThermalMarginText => IsCurrentReading(_activeGpuTemperatureSensorId)
        ? IsEnglishLanguage
            ? $"VISUAL SCALE · {TelemetryVisualScales.TemperatureCelsiusMaximum:0}°C MAX"
            : $"可视刻度 · 最高 {TelemetryVisualScales.TemperatureCelsiusMaximum:0}°C"
        : "-- / DATA NOT CURRENT";

    private string ThermalStateCode
    {
        get
        {
            var hasCpu = IsCurrentReading(_activeCpuTemperatureSensorId);
            var hasGpu = IsCurrentReading(_activeGpuTemperatureSensorId);
            var hasStorage = IsCurrentReading(_activeStorageTemperatureSensorId);
            var hasMem = IsMemoryTemperatureAvailable;
            if (!hasCpu && !hasGpu && !hasStorage && !hasMem && LiveThermalZones.Count == 0)
            {
                return "MISSING";
            }

            if ((hasCpu && CpuTemperature >= 85) ||
                (hasGpu && GpuTemperature >= 85) ||
                (hasStorage && StorageTemperature >= 75) ||
                LiveThermalZones.Any(static z => z.IsElevated || z.IsCritical))
            {
                return "ELEVATED";
            }

            return "NORMAL";
        }
    }

    public string ThermalStateText => ThermalStateCode switch
    {
        "NORMAL" => IsEnglishLanguage ? "NORMAL" : "散热正常",
        "ELEVATED" => IsEnglishLanguage ? "ELEVATED" : "温度偏高",
        _ => IsEnglishLanguage ? "DATA --" : "暂无温区",
    };

    public string OperatingSystemText => RuntimeInformation.OSDescription;

    public bool IsThermalNormal => ThermalStateCode == "NORMAL";
    public bool IsThermalElevated => ThermalStateCode == "ELEVATED";
    public bool IsThermalDataMissing => ThermalStateCode == "MISSING";

    public string ArchitectureText => RuntimeInformation.OSArchitecture.ToString().ToUpperInvariant();

    public string FrameworkText => RuntimeInformation.FrameworkDescription;

    public bool IsProviderHealthy => ProviderHealthText == "HEALTHY";

    public bool IsProviderWarning => ProviderHealthText is "CONNECTING" or "DEGRADED";

    public bool IsProviderError => ProviderHealthText is "UNAVAILABLE" or "STREAM ERROR";

    public bool IsQuietPreview => SelectedPreviewProfile == "Quiet";

    public bool IsBalancedPreview => SelectedPreviewProfile == "Balanced";

    public bool IsPerformancePreview => SelectedPreviewProfile == "Performance";

    public string SelectedPreviewProfileDisplay => SelectedPreviewProfile switch
    {
        "Quiet" => Text.Get("ProfileQuietDisplay"),
        "Performance" => Text.Get("ProfilePerformanceDisplay"),
        _ => Text.Get("ProfileBalancedDisplay"),
    };

    public string PreviewProfileDescription => SelectedPreviewProfile switch
    {
        "Quiet" => Text.Get("ProfileQuietDescription"),
        "Performance" => Text.Get("ProfilePerformanceDescription"),
        _ => Text.Get("ProfileBalancedDescription"),
    };

    public string PreviewProfilePolicyText => SelectedPreviewProfile switch
    {
        "Quiet" => "40°C · 20%   /   60°C · 35%   /   80°C · 65%",
        "Performance" => "35°C · 45%   /   55°C · 70%   /   75°C · 100%",
        _ => "40°C · 30%   /   60°C · 50%   /   80°C · 80%",
    };

    public IList<Point> PreviewProfileCurvePoints => SelectedPreviewProfile switch
    {
        "Quiet" => [new(0, 52), new(75, 47), new(150, 34), new(225, 13)],
        "Performance" => [new(0, 39), new(75, 25), new(150, 8), new(225, 4)],
        _ => [new(0, 47), new(75, 38), new(150, 24), new(225, 8)],
    };

    public Avalonia.Thickness NavigationIndicatorMargin => new(12, 18 + 54 * (SelectedPage switch
    {
        "Performance" => 1,
        "Thermal" => 2,
        "Hardware" => 3,
        "Sensors" => 4,
        "Capabilities" => 5,
        "History" => 6,
        _ => 0,
    }), 0, 0);

    public bool IsOverviewPage => SelectedPage == "Overview";

    public bool HasPageHeaderMetadata => true;

    public bool IsPerformancePage => SelectedPage == "Performance";

    public bool IsThermalPage => SelectedPage == "Thermal";

    public bool IsHardwarePage => SelectedPage == "Hardware";

    public bool IsSensorsPage => SelectedPage == "Sensors";

    public bool IsCapabilitiesPage => SelectedPage == "Capabilities";

    public bool IsHistoryPage => SelectedPage == "History";

    public bool IsSettingsPage => SelectedPage == "Settings";

    public IReadOnlyList<string> SensorProviderFilterOptions =>
        new[] { Text.Get("SensorAll") }.Concat(SensorProviderOptions).ToArray();

    public int SensorProviderFilterIndex
    {
        get
        {
            if (string.IsNullOrWhiteSpace(SensorProviderFilter))
            {
                return 0;
            }

            for (var i = 0; i < SensorProviderOptions.Count; i++)
            {
                if (string.Equals(SensorProviderOptions[i], SensorProviderFilter, StringComparison.OrdinalIgnoreCase))
                {
                    return i + 1;
                }
            }

            return 0;
        }
        set
        {
            if (value <= 0 || value - 1 >= SensorProviderOptions.Count)
            {
                SensorProviderFilter = null;
            }
            else
            {
                SensorProviderFilter = SensorProviderOptions[value - 1];
            }
        }
    }

    public string VisibleSensorCountText => IsEnglishLanguage
        ? $"Showing {VisibleSensorReadings.Count} / {AllSensorReadings.Count}"
        : $"显示 {VisibleSensorReadings.Count} / {AllSensorReadings.Count} 项";

    private readonly Dictionary<string, SensorDisplayGroup> _sensorDisplayGroups = new(StringComparer.Ordinal);
    private readonly ObservableCollection<SensorDisplayGroup> _visibleSensorDisplayGroups = new();
    private readonly Dictionary<string, SensorReadingItemViewModel> _sensorItemsById = new(StringComparer.Ordinal);

    public IReadOnlyList<SensorDisplayGroup> SensorDisplayGroups
    {
        get
        {
            var desired = new List<SensorDisplayGroup>();
            foreach (var group in VisibleSensorReadings.GroupBy(static sensor => sensor.DeviceKind))
            {
                if (!_sensorDisplayGroups.TryGetValue(group.Key, out var existing))
                {
                    existing = new SensorDisplayGroup(group.Key, group.ToArray());
                    _sensorDisplayGroups.Add(group.Key, existing);
                }
                else existing.Items = group.ToArray();
                existing.DisplayName = group.Key switch
                {
                    "COOLINGDEVICE" or "FANCONTROLLER" => Text.Get("SensorCooling"),
                    "CPU" => "CPU", "GPU" => "GPU",
                    "MEMORY" => Text.Get("SensorMemory"), "STORAGE" => Text.Get("SensorStorage"),
                    "NETWORK" => Text.Get("SensorNetwork"), "MOTHERBOARD" => Text.Get("SensorMotherboard"),
                    "BATTERY" or "POWERSUPPLY" => Text.Get("SensorBattery"),
                    _ => group.Key,
                };
                desired.Add(existing);
            }
            foreach (var hidden in _sensorDisplayGroups.Values.Where(group => !desired.Contains(group)))
                hidden.Items = Array.Empty<SensorReadingItemViewModel>();
            StableCollection.Update(_visibleSensorDisplayGroups, desired);
            return _visibleSensorDisplayGroups;
        }
    }

    public bool HasVisibleSensors => VisibleSensorReadings.Count > 0;

    public bool HasNoVisibleSensors => !HasVisibleSensors;

    public string LhmCatalogCountText =>
        $"{AllSensorReadings.Count(sensor => string.Equals(sensor.Provider, "LHM-LOOPBACK", StringComparison.Ordinal))} LHM RAW";

    public string FavoriteSensorCountText => IsEnglishLanguage
        ? $"{_favoriteSensorIds.Count} FAVORITES"
        : $"已收藏 {_favoriteSensorIds.Count}";

    public IReadOnlyList<SensorReadingItemViewModel> FavoriteSensorReadings =>
        AllSensorReadings.Where(static sensor => sensor.IsFavorite).Take(6).ToArray();

    public bool HasSensorAliasFeedback => SensorCatalogPersistenceState is "SAVED" or "RECOVERED" or "ERROR";

    public string SensorCatalogPersistenceText => SensorCatalogPersistenceState switch
    {
        "LOADED" => IsEnglishLanguage ? "CATALOG LOADED" : "目录配置已加载",
        "SAVED" => IsEnglishLanguage ? "✓ Alias saved" : "✓ 别名已保存",
        "RECOVERED" => IsEnglishLanguage ? "Invalid catalog · restored defaults" : "目录配置异常 · 已恢复默认值",
        "ERROR" => IsEnglishLanguage ? "Save failed" : "别名保存失败",
        _ => string.Empty,
    };

    public string PersistentHistoryStatusText => PersistentHistoryState switch
    {
        "ACTIVE" => IsEnglishLanguage
            ? "SQLITE ACTIVE · 10 SEC · 30 DAYS · MAX 256 MiB"
            : "SQLite 已启用 · 10 秒写入 · 保留 30 天 · 上限 256 MiB",
        "SKIPPED" => IsEnglishLanguage ? "SQLITE ACTIVE · WAITING FOR INTERVAL" : "SQLite 已启用 · 等待写入间隔",
        "NO DATA" => IsEnglishLanguage ? "SQLITE ACTIVE · NO NUMERIC DATA" : "SQLite 已启用 · 暂无数值数据",
        "RECOVERED" => IsEnglishLanguage ? "SQLITE RECOVERED · NEW DATABASE ACTIVE" : "SQLite 已恢复 · 新数据库运行中",
        "ERROR" => IsEnglishLanguage ? "SQLITE HISTORY ERROR · LIVE DATA UNAFFECTED" : "SQLite 历史异常 · 实时数据不受影响",
        _ => IsEnglishLanguage ? "SQLITE HISTORY INITIALIZING" : "SQLite 历史正在初始化",
    };

    public bool IsHistoryMaintenanceAvailable => !HistoryMaintenanceBusy;

    public bool HasHistoryMaintenanceStatus =>
        HistoryMaintenanceState is "CHECKING" or "HEALTHY" or "RECOVERED" or "BACKING UP" or "BACKED UP" or "ERROR";

    public bool HasDiagnosticReportStatus =>
        !string.IsNullOrWhiteSpace(DiagnosticReportStatusText) &&
        DiagnosticReportStatusText is not ("READY" or "--");

    public bool HasDiagnosticReportDetail =>
        !string.IsNullOrWhiteSpace(DiagnosticReportDetailText);

    public bool HasComparisonCaptureStatus =>
        !string.IsNullOrWhiteSpace(ComparisonCaptureStatusText) &&
        ComparisonCaptureStatusText is not ("READY" or "--");

    public string HistoryMaintenanceStatusText => HistoryMaintenanceState switch
    {
        "CHECKING" => IsEnglishLanguage ? "CHECKING SQLITE INTEGRITY..." : "正在检查 SQLite 完整性…",
        "HEALTHY" => IsEnglishLanguage ? "INTEGRITY CHECK PASSED" : "数据库完整性检查通过",
        "RECOVERED" => IsEnglishLanguage ? "CORRUPT DATABASE ISOLATED · NEW DATABASE ACTIVE" : "损坏数据库已隔离 · 新数据库运行中",
        "BACKING UP" => IsEnglishLanguage ? "CREATING CONSISTENT BACKUP..." : "正在创建一致性备份…",
        "BACKED UP" => IsEnglishLanguage ? "BACKUP CREATED" : "数据库备份已创建",
        "ERROR" => IsEnglishLanguage ? "DATABASE MAINTENANCE FAILED" : "数据库维护失败",
        _ => IsEnglishLanguage ? "READY · ORIGINAL FILES ARE NEVER DELETED" : "就绪 · 原始文件不会被删除",
    };

    public bool IsPersistentHistoryFifteenMinutes => SelectedPersistentHistoryRange == "15M";
    public bool IsPersistentHistoryOneHour => SelectedPersistentHistoryRange == "1H";
    public bool IsPersistentHistoryOneDay => SelectedPersistentHistoryRange == "24H";
    public bool IsPersistentHistorySevenDays => SelectedPersistentHistoryRange == "7D";
    public bool IsPersistentHistoryThirtyDays => SelectedPersistentHistoryRange == "30D";

    public string PersistentHistorySelectedSensorText => SelectedPersistentHistorySensor is null
        ? Text.Get("PersistentHistoryNoSensor")
        : SelectedPersistentHistorySensor.SelectorText;

    public bool HasAlertRuleTarget => SelectedPersistentHistorySensor is not null;
    public bool IsAlertRuleAbove => AlertRuleDirection == "Above";
    public bool IsAlertRuleBelow => AlertRuleDirection == "Below";
    public string AlertRuleCountText => IsEnglishLanguage
        ? $"{_alertRules.Count} RULE(S)"
        : $"{_alertRules.Count} 条规则";
    public string ActiveCustomAlertCountText => $"{_lastCustomActiveAlerts.Count} CUSTOM ACTIVE";
    public string AlertRuleTargetText => SelectedPersistentHistorySensor?.SelectorText ??
        Text.Get("PersistentHistoryNoSensor");
    public string AlertRuleUnitText => SelectedPersistentHistorySensor?.UnitText ?? "--";
    public string AlertWarningThresholdLabelText => HasAlertRuleTarget && AlertRuleUnitText is not ("--" or "VALUE" or "数值")
        ? $"{Text.Get("AlertWarningThreshold")} ({AlertRuleUnitText})"
        : Text.Get("AlertWarningThreshold");
    public string AlertCriticalThresholdLabelText => HasAlertRuleTarget && AlertRuleUnitText is not ("--" or "VALUE" or "数值")
        ? $"{Text.Get("AlertCriticalThreshold")} ({AlertRuleUnitText})"
        : Text.Get("AlertCriticalThreshold");
    public string AlertHysteresisLabelText => HasAlertRuleTarget && AlertRuleUnitText is not ("--" or "VALUE" or "数值")
        ? $"{Text.Get("AlertHysteresis")} ({AlertRuleUnitText})"
        : Text.Get("AlertHysteresis");
    public string AlertRuleMuteText
    {
        get
        {
            if (SelectedPersistentHistorySensor is null ||
                !_alertRules.TryGetValue(SelectedPersistentHistorySensor.Id, out var rule) ||
                rule.MutedUntil is null ||
                rule.MutedUntil <= DateTimeOffset.UtcNow)
            {
                return Text.Get("AlertRuleNotMuted");
            }

            return IsEnglishLanguage
                ? $"MUTED UNTIL {rule.MutedUntil.Value.ToLocalTime():HH:mm}"
                : $"已静音至 {rule.MutedUntil.Value.ToLocalTime():HH:mm}";
        }
    }

    public string AlertRulesPersistenceText => AlertRulesPersistenceState switch
    {
        "LOADED" => IsEnglishLanguage ? "RULES LOADED" : "规则已加载",
        "SAVED" => IsEnglishLanguage ? "RULES SAVED" : "规则已保存",
        "RECOVERED" => IsEnglishLanguage ? "INVALID RULE FILE · SAFE DEFAULTS" : "规则文件异常 · 已恢复默认值",
        "ERROR" => IsEnglishLanguage ? "RULE SAVE FAILED" : "规则保存失败",
        _ => IsEnglishLanguage ? "NO SAVED RULES" : "暂无已保存规则",
    };

    public string AlertRuleEditorStatusText => AlertRuleEditorState switch
    {
        "LOADED" => IsEnglishLanguage ? "EXISTING RULE" : "已加载现有规则",
        "SAVED" => IsEnglishLanguage ? "RULE SAVED" : "规则已保存",
        "DELETED" => IsEnglishLanguage ? "RULE DELETED" : "规则已删除",
        "INVALID" => IsEnglishLanguage ? "INVALID VALUES OR THRESHOLD ORDER" : "数值或阈值顺序无效",
        "MUTED" => IsEnglishLanguage ? "MUTED FOR 1 HOUR" : "已静音 1 小时",
        "ACKNOWLEDGED" => IsEnglishLanguage ? "ACTIVE ALERTS ACKNOWLEDGED" : "已确认当前活动告警",
        "READY" => IsEnglishLanguage ? "NEW RULE DEFAULTS" : "新规则默认值",
        _ => IsEnglishLanguage ? "SELECT A STORED SENSOR" : "请选择已存储传感器",
    };

    public bool IsSensorTypeAll => SelectedSensorTypeFilter == "All";
    public bool IsSensorTypeTemperature => SelectedSensorTypeFilter == "Temperature";
    public bool IsSensorTypeUtilization => SelectedSensorTypeFilter == "Utilization";
    public bool IsSensorTypeFan => SelectedSensorTypeFilter == "FanSpeed";
    public bool IsSensorTypePower => SelectedSensorTypeFilter == "Power";

    public IReadOnlyList<string> SensorDeviceOptions => new[]
    {
        Text.Get("SensorAll"),
        Text.Get("SensorCpu"),
        Text.Get("SensorGpu"),
        Text.Get("SensorMemory"),
        Text.Get("SensorStorage"),
        Text.Get("SensorNetwork"),
        Text.Get("SensorMotherboard"),
        Text.Get("SensorCooling"),
    };
    public int SensorDeviceFilterIndex
    {
        get => SelectedSensorDeviceFilter switch
        {
            "CPU" => 1,
            "GPU" => 2,
            "MEMORY" => 3,
            "STORAGE" => 4,
            "NETWORK" => 5,
            "MOTHERBOARD" => 6,
            "COOLINGDEVICE" => 7,
            _ => 0,
        };
        set => SelectedSensorDeviceFilter = value switch
        {
            1 => "CPU",
            2 => "GPU",
            3 => "MEMORY",
            4 => "STORAGE",
            5 => "NETWORK",
            6 => "MOTHERBOARD",
            7 => "COOLINGDEVICE",
            _ => "All",
        };
    }

    public bool IsSensorDeviceAll => SelectedSensorDeviceFilter == "All";
    public bool IsSensorDeviceCpu => SelectedSensorDeviceFilter == "CPU";
    public bool IsSensorDeviceGpu => SelectedSensorDeviceFilter == "GPU";
    public bool IsSensorDeviceStorage => SelectedSensorDeviceFilter == "STORAGE";
    public bool IsSensorDeviceCooling => SelectedSensorDeviceFilter == "COOLINGDEVICE";

    public bool HasSensorAliasTarget => SensorAliasTargetId.Length > 0;

    public bool IsAlertNormal => CurrentAlertState == "NORMAL";

    public bool IsAlertWarning => CurrentAlertState is "WAITING" or "WARNING";

    public bool IsAlertCritical => CurrentAlertState is "CRITICAL" or "ERROR";

    public bool IsSamplingHalfSecond => SelectedSamplingInterval == "0.5";

    public bool IsSamplingQuarterSecond => SelectedSamplingInterval == "0.25";

    public bool IsSamplingOneSecond => SelectedSamplingInterval == "1.0";

    public bool IsSamplingTwoSeconds => SelectedSamplingInterval == "2.0";

    public bool IsHistoryFiveMinutes => SelectedHistoryWindow == "5";

    public bool IsHistoryOneMinute => SelectedHistoryWindow == "1";

    public bool IsHistoryTenMinutes => SelectedHistoryWindow == "10";

    public bool IsHistoryThirtyMinutes => SelectedHistoryWindow == "30";

    public bool IsHistoryOneHour => SelectedHistoryWindow == "60";

    public bool IsConfigurationBackupAvailable => !ConfigurationBackupBusy;

    public string ConfigurationBackupStatusText => ConfigurationBackupState switch
    {
        "SAVED" => IsEnglishLanguage ? "BACKUP SAVED LOCALLY" : "备份已保存到本机文档目录",
        "RESTORED" => IsEnglishLanguage ? "LATEST BACKUP RESTORED" : "已恢复最新本机备份",
        "IMPORTED" => IsEnglishLanguage ? "SELECTED BACKUP RESTORED" : "已恢复所选备份文件",
        "RESET" => IsEnglishLanguage ? "SAFE DEFAULTS APPLIED" : "已应用安全默认设置",
        "WORKING" => IsEnglishLanguage ? "WORKING..." : "正在处理…",
        "ERROR" => IsEnglishLanguage ? "BACKUP OR RESTORE FAILED" : "备份或恢复失败",
        _ => BuildDefaultBackupSummaryText(),
    };

    private string BuildDefaultBackupSummaryText()
    {
        try
        {
            var dir = _configurationBackupService.DirectoryPath;
            if (Directory.Exists(dir))
            {
                var latest = Directory.EnumerateFiles(dir, "*.json")
                    .Select(static p => new FileInfo(p))
                    .OrderByDescending(static f => f.LastWriteTimeUtc)
                    .FirstOrDefault();
                if (latest is not null)
                {
                    return IsEnglishLanguage
                        ? $"Latest backup: {latest.LastWriteTime:yyyy-MM-dd HH:mm} · Documents\\TuringInsight\\Backups"
                        : $"最近备份：{latest.LastWriteTime:yyyy-MM-dd HH:mm} · 文档\\TuringInsight\\Backups";
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return IsEnglishLanguage
            ? "No backup created yet · saved locally to Documents\\TuringInsight\\Backups"
            : "尚未创建备份 · 默认保存至本机「文档\\TuringInsight\\Backups」";
    }

    public string TelemetryContinuityStatusText => TelemetryContinuityState switch
    {
        "CONTINUOUS" => IsEnglishLanguage
            ? $"Continuous · {_totalSampleFramesObserved:N0} frames"
            : $"采样连续 · 本次会话 {_totalSampleFramesObserved:N0} 帧",
        "RESUMED" => IsEnglishLanguage
            ? $"Resumed ({_telemetryGapCount} gap(s)) · {_totalSampleFramesObserved:N0} frames"
            : $"已恢复（休眠/间隙 {_telemetryGapCount} 次）· {_totalSampleFramesObserved:N0} 帧",
        "CLOCK RESET" => IsEnglishLanguage ? "Source clock calibrated" : "系统时钟已校准",
        _ => IsEnglishLanguage ? "Establishing baseline..." : "正在建立采样基线",
    };

    public bool IsLiveLoadOneMinute => SelectedLiveLoadRange == "1";

    public bool IsLiveLoadFiveMinutes => SelectedLiveLoadRange == "5";

    public bool IsLiveLoadTenMinutes => SelectedLiveLoadRange == "10";

    public bool IsLiveLoadThirtyMinutes => SelectedLiveLoadRange == "30";

    public bool IsLiveLoadOneHour => SelectedLiveLoadRange == "60";

    public IReadOnlyList<string> LiveLoadRangeOptions =>
    [
        Text.Get("MinuteOne"),
        Text.Get("MinuteFive"),
        Text.Get("MinuteTen"),
        Text.Get("MinuteThirty"),
        Text.Get("RangeOneHour"),
    ];

    public int SelectedLiveLoadRangeIndex
    {
        get => SelectedLiveLoadRange switch
        {
            "1" => 0,
            "5" => 1,
            "10" => 2,
            "30" => 3,
            "60" => 4,
            _ => 1,
        };
        set
        {
            var selected = value switch
            {
                0 => "1",
                1 => "5",
                2 => "10",
                3 => "30",
                4 => "60",
                _ => "5",
            };

            if (!string.Equals(selected, SelectedLiveLoadRange, StringComparison.Ordinal))
            {
                SelectLiveLoadRange(selected);
            }
        }
    }

    public string LiveLoadRangeText => IsEnglishLanguage
        ? $"{SelectedLiveLoadRange} min"
        : SelectedLiveLoadRange == "60"
            ? "1 小时"
            : $"{SelectedLiveLoadRange} 分钟";

    public double LiveLoadHoverMarkerLeft => Math.Clamp(LiveLoadHoverX - 4d, 0d, 992d);

    public Point LiveLoadHoverHorizontalStart => new(0d, LiveLoadHoverY);

    public Point LiveLoadHoverHorizontalEnd => new(1000d, LiveLoadHoverY);

    public Point LiveLoadHoverVerticalStart => new(LiveLoadHoverX, 0d);

    public Point LiveLoadHoverVerticalEnd => new(LiveLoadHoverX, 220d);

    // Keep the hover card away from the inspected pointer half so it never
    // covers the crosshair or latest curve peaks.
    public bool IsLiveLoadHoverOnRightHalf => LiveLoadHoverX >= 500d;

    public double LiveLoadHoverTooltipX => IsLiveLoadHoverOnRightHalf ? 10d : 798d;

    public double LiveLoadHoverTooltipY => 8d;

    public string LiveLoadHoverModeText => IsEnglishLanguage
        ? IsLiveLoadHoverLocked ? "LOCKED" : "HOVER"
        : IsLiveLoadHoverLocked ? "已固定" : "悬停读取";

    public double LiveLoadHoverCpuMarkerTop => MarkerTop(LiveLoadHoverCpuY);

    public double LiveLoadHoverGpuMarkerTop => MarkerTop(LiveLoadHoverGpuY);

    public double LiveLoadHoverMemoryMarkerTop => MarkerTop(LiveLoadHoverMemoryY);

    public double LiveLoadHoverStorageMarkerTop => MarkerTop(LiveLoadHoverStorageY);

    public bool IsNormalScenario => SelectedSimulationScenario == "Normal";

    public bool IsSensorStaleScenario => SelectedSimulationScenario == "SensorStale";

    public bool IsFanDisconnectedScenario => SelectedSimulationScenario == "FanDisconnected";

    public bool IsRealOnlyMode => SelectedTelemetryMode == "RealOnly";

    public bool IsMixedDemoMode => SelectedTelemetryMode == "MixedDemo";

    public bool IsSimulationFallbackEnabled => IsMixedDemoMode;

    public bool IsChineseLanguage => Text.Language == UiLanguage.Chinese;

    public bool IsEnglishLanguage => Text.Language == UiLanguage.English;

    public bool IsLabScopeTheme => ThemePackCatalog.NormalizeId(SelectedTheme) == "LabScope";
    public bool IsArcticPaperTheme => ThemePackCatalog.NormalizeId(SelectedTheme) == "ArcticPaper";
    public bool IsCloudPaperTheme => ThemePackCatalog.NormalizeId(SelectedTheme) == "CloudPaper";
    public bool IsIceGlassTheme => ThemePackCatalog.NormalizeId(SelectedTheme) == "IceGlass";
    public bool IsFrostGlassTheme => ThemePackCatalog.NormalizeId(SelectedTheme) == "FrostGlass";
    public bool IsAeroHudTheme => ThemePackCatalog.NormalizeId(SelectedTheme) == "AeroHUD";
    public bool IsMonoTermTheme => ThemePackCatalog.NormalizeId(SelectedTheme) == "MonoTerm";

    public IReadOnlyList<ThemePackCardViewModel> ThemePackCards => BuildThemePackCards();

    private ThemePackCardViewModel[] BuildThemePackCards()
    {
        var activeId = ThemePackCatalog.NormalizeId(SelectedTheme);
        var english = IsEnglishLanguage;
        var list = new ThemePackCardViewModel[ThemePackCatalog.All.Count];
        for (var i = 0; i < ThemePackCatalog.All.Count; i++)
        {
            var pack = ThemePackCatalog.All[i];
            list[i] = new ThemePackCardViewModel(
                pack.Id,
                english ? pack.NameEn : pack.NameZh,
                english ? pack.TagEn : pack.TagZh,
                english ? pack.SummaryEn : pack.SummaryZh,
                Avalonia.Media.Brush.Parse(pack.SurfaceColors["AppBackgroundBrush"]),
                Avalonia.Media.Brush.Parse(pack.SurfaceColors["PanelBrush"]),
                Avalonia.Media.Brush.Parse(pack.SurfaceColors["HairlineBrush"]),
                Avalonia.Media.Brush.Parse(pack.SurfaceColors["AccentBrush"]),
                Avalonia.Media.Brush.Parse(pack.SemanticColors["SharedCpuBrush"]),
                Avalonia.Media.Brush.Parse(pack.SemanticColors["SharedGpuBrush"]),
                Avalonia.Media.Brush.Parse(pack.SemanticColors["SharedMemoryBrush"]),
                new Avalonia.CornerRadius(Math.Clamp(pack.CardCornerRadius, 0, 10)),
                string.Equals(pack.Id, activeId, StringComparison.Ordinal));
        }
        return list;
    }

    public bool IsMetricPresentationReadable => SelectedMetricMotionProfile == "Readable";

    public bool IsMetricPresentationBalanced => SelectedMetricMotionProfile == "Balanced";

    public bool IsMetricPresentationRealtime => SelectedMetricMotionProfile == "Realtime";

    public bool IsWindowsStartupSupported => _startupRegistrationService.IsSupported;

    public bool IsAgentIpcSupported => OperatingSystem.IsWindows();
    public bool CanRequestElevatedAgent => IsAgentIpcSupported && AgentIpcEnabled &&
        AgentConnectionState is not ("STARTING" or "RUNNING") &&
        !(AgentConnectionState == "CONNECTED" && _agentIsElevated);

    public string AgentIpcToggleText => AgentIpcEnabled
        ? Text.Get("Enabled")
        : Text.Get("Disabled");

    public string AgentIpcStatusText => AgentConnectionState switch
    {
        "CONNECTED" => _agentIsElevated
            ? IsEnglishLanguage ? "CONNECTED · ELEVATED READ ONLY · REAL SENSORS" : "已连接 · 管理员只读 · 真实传感器"
            : IsEnglishLanguage ? "CONNECTED · CURRENT USER READ ONLY · RESTRICTED SENSORS MAY BE UNAVAILABLE" : "已连接 · 当前用户只读 · 受限传感器可能缺失",
        "STARTING" or "RUNNING" => _agentIsElevated
            ? IsEnglishLanguage ? "WAITING FOR UAC-APPROVED READ-ONLY AGENT..." : "等待 UAC 授权的只读 Agent…"
            : IsEnglishLanguage ? "STARTING CURRENT-USER READ-ONLY AGENT..." : "正在启动当前用户只读 Agent…",
        "RECONNECTING" or "RECOVERING" => IsEnglishLanguage ? "RECOVERING AGENT · LOCAL READ-ONLY FALLBACK ACTIVE" : "正在恢复 Agent · 本机只读采样持续可用",
        "FALLBACK" => IsEnglishLanguage ? "AGENT UNAVAILABLE · IN-PROCESS READ-ONLY FALLBACK ACTIVE" : "Agent 不可用 · 已使用进程内只读回退",
        "RESTART REQUIRED" => IsEnglishLanguage ? "SAVED · RESTART, THEN APPROVE UAC FOR REAL SENSORS" : "已保存 · 重启后请授权 UAC 读取真实传感器",
        "START FAILED" => IsEnglishLanguage ? "AGENT START FAILED · SEE DIAGNOSTIC REPORT" : "Agent 启动失败 · 请查看诊断报告",
        "UNSUPPORTED" => IsEnglishLanguage ? "WINDOWS NAMED PIPE NOT AVAILABLE" : "当前系统不支持 Windows 命名管道",
        _ => IsEnglishLanguage ? "IN-PROCESS READ-ONLY SAMPLING" : "进程内只读采样",
    };

    public string MinimizeToTrayToggleText => MinimizeToTrayEnabled
        ? Text.Get("Enabled")
        : Text.Get("Disabled");

    public string DesktopNotificationsToggleText => DesktopNotificationsEnabled
        ? Text.Get("Enabled")
        : Text.Get("Disabled");

    public string NotificationPauseToggleText => DesktopNotificationsPaused
        ? Text.Get("ResumeNotifications")
        : Text.Get("PauseNotifications");

    public string StartWithWindowsToggleText => StartWithWindowsEnabled
        ? Text.Get("Enabled")
        : Text.Get("Disabled");

    public string DesktopIntegrationStatusText => DesktopIntegrationState switch
    {
        "SAVED" => IsEnglishLanguage ? "SAVED · CURRENT USER" : "已保存 · 当前用户",
        "ERROR" => IsEnglishLanguage ? "STARTUP UPDATE FAILED" : "开机启动更新失败",
        "UNSUPPORTED" => IsEnglishLanguage ? "NOT AVAILABLE ON THIS OS" : "当前系统不支持",
        _ => IsEnglishLanguage ? "TRAY ACTIVE · HARDWARE READ ONLY" : "托盘已启用 · 硬件只读",
    };

    public string SamplingIntervalStatusText => IsEnglishLanguage
        ? IsSamplingQuarterSecond
            ? "Sample every 0.25 sec · UI redraw every 0.5 sec · SAVED"
            : $"Current {SelectedSamplingInterval} sec · SAVED · effective next sample"
        : IsSamplingQuarterSecond
            ? "每 0.25 秒采样 · 界面每 0.5 秒稳定刷新 · 已保存"
            : $"当前 {SelectedSamplingInterval} 秒 · 已保存 · 下一个采样周期生效";

    public string HistoryWindowStatusText => IsEnglishLanguage
        ? $"Current {SelectedHistoryWindow} min · SAVED · up to {_runtimeSettings.HistoryCapacity} points"
        : $"当前 {SelectedHistoryWindow} 分钟 · 已保存 · 最多 {_runtimeSettings.HistoryCapacity} 点";

    public string SettingsPersistenceStatusText => SettingsPersistenceState switch
    {
        "LOADED" => IsEnglishLanguage ? "LOADED FROM DISK" : "已从磁盘加载",
        "SAVED" => IsEnglishLanguage ? "SAVED TO DISK" : "已保存到磁盘",
        "RECOVERED" => IsEnglishLanguage ? "INVALID FILE · SAFE DEFAULTS" : "配置异常 · 已使用安全默认值",
        "ERROR" => IsEnglishLanguage ? "SAVE FAILED · SESSION ACTIVE" : "保存失败 · 当前会话仍有效",
        _ => IsEnglishLanguage ? "DEFAULTS · SAVE ON CHANGE" : "默认设置 · 修改后保存",
    };

    public string SamplingIntervalRuntimeText =>
        $"{_runtimeSettings.SamplingInterval.TotalSeconds:0.##} S";

    public string SamplingHeaderText =>
        IsSimulationFallbackEnabled
            ? $"LOCAL CPU + GPU + DISK / MIXED DEMO / {SamplingIntervalRuntimeText}"
            : $"LOCAL CPU + GPU + DISK / REAL ONLY / {SamplingIntervalRuntimeText}";

    public string TelemetryModeStatusText => IsSimulationFallbackEnabled
        ? Text.Get("MixedDemoStatus")
        : Text.Get("RealOnlyStatus");

    public string TelemetryModeHeaderText => IsSimulationFallbackEnabled
        ? "READ ONLY · MIXED DEMO"
        : "READ ONLY · REAL DATA";

    public string TelemetryModeShortText => IsSimulationFallbackEnabled
        ? "MIXED SOURCES / SIM LABELED"
        : "REAL SOURCES ONLY / READ ONLY";

    public string TelemetryDetailHeaderText => IsSimulationFallbackEnabled
        ? "LOCAL METRICS / MIXED DEMO"
        : "LOCAL METRICS / REAL SENSORS";

    public string DeviceInventorySourceText => IsSimulationFallbackEnabled
        ? "LOCAL SYSTEM + GPU + SIMULATED"
        : "LOCAL SYSTEM + GPU / READ ONLY";

    public string SimulationCapabilityText => IsSimulationFallbackEnabled
        ? "ENABLED / DEMO ONLY"
        : "DISABLED / REAL ONLY";

    public string HistoryCapacityRuntimeText => IsEnglishLanguage
        ? $"Live trend buffer {_runtimeSettings.HistoryCapacity} points · SQLite retains 30 days"
        : $"实时曲线缓存 {_runtimeSettings.HistoryCapacity} 个采样点 · 长期历史由 SQLite 自动保留 30 天";

    public string HistoryMaximumClockText =>
        $"{(int)_runtimeSettings.HistoryWindow.TotalMinutes:00}:00";

    public string OverviewHistoryKickerText =>
        string.Format(CultureInfo.CurrentCulture, Text.Get("LocalCpuGpuHistory"), HistoryMaximumClockText);

    public string PerformanceHistoryKickerText =>
        string.Format(CultureInfo.CurrentCulture, Text.Get("WorkloadHistory"), HistoryMaximumClockText);

    public string HistoryPageKickerText =>
        string.Format(CultureInfo.CurrentCulture, Text.Get("RollingHistoryMax"), HistoryMaximumClockText);

    public string HistoryStartLabelText =>
        string.Format(CultureInfo.CurrentCulture, Text.Get("HistoryMaxLabel"), HistoryMaximumClockText);

    public string SimulationScenarioText => SelectedSimulationScenario switch
    {
        "SensorStale" => IsEnglishLanguage
            ? "Temperature sensor stale · APPLIED IN MEMORY / READ ONLY"
            : "温度传感器过期 · APPLIED IN MEMORY / READ ONLY",
        "FanDisconnected" => IsEnglishLanguage
            ? "Chassis fan disconnected · APPLIED IN MEMORY / READ ONLY"
            : "机箱风扇断连 · APPLIED IN MEMORY / READ ONLY",
        _ => IsEnglishLanguage
            ? "Normal deterministic scenario · APPLIED IN MEMORY / READ ONLY"
            : "正常确定性场景 · APPLIED IN MEMORY / READ ONLY",
    };

    public string CurrentPageKicker => SelectedPage switch
    {
        "Performance" => Text.Get("KickerPerformance"),
        "Thermal" => Text.Get("KickerThermal"),
        "Hardware" => Text.Get("KickerHardware"),
        "Sensors" => Text.Get("KickerSensors"),
        "Capabilities" => Text.Get("KickerCapabilities"),
        "History" => Text.Get("KickerHistory"),
        "Settings" => Text.Get("KickerSettings"),
        _ => IsSimulationFallbackEnabled
            ? Text.Get("KickerOverviewMixed")
            : Text.Get("KickerOverviewReal"),
    };

    public string CurrentPageTitle => SelectedPage switch
    {
        "Performance" => Text.Get("PagePerformanceTitle"),
        "Thermal" => Text.Get("PageThermalTitle"),
        "Hardware" => Text.Get("PageHardwareTitle"),
        "Sensors" => Text.Get("PageSensorsTitle"),
        "Capabilities" => Text.Get("PageCapabilitiesTitle"),
        "History" => Text.Get("PageHistoryTitle"),
        "Settings" => Text.Get("PageSettingsTitle"),
        _ => Text.Get("PageOverviewTitle"),
    };

    public string CurrentPageDescription => string.Empty;

    public bool HasCurrentPageDescription => false;

    public string PersistentHistorySpanSummaryText => SelectedPersistentHistoryRange switch
    {
        "15M" => IsEnglishLanguage ? "Span 15 min" : "跨度 15 分钟",
        "1H" => IsEnglishLanguage ? "Span 1 hour" : "跨度 1 小时",
        "24H" => IsEnglishLanguage ? "Span 24 hours" : "跨度 24 小时",
        "7D" => IsEnglishLanguage ? "Span 7 days" : "跨度 7 天",
        "30D" => IsEnglishLanguage ? "Span 30 days" : "跨度 30 天",
        _ => _historyInterval is { } interval
            ? (IsEnglishLanguage
                ? $"Span {Math.Max(1, (int)(interval.To - interval.From).TotalMinutes)} min"
                : $"自定义跨度 {Math.Max(1, (int)(interval.To - interval.From).TotalMinutes)} 分钟")
            : (IsEnglishLanguage ? "Custom range" : "自定义区间"),
    };

    partial void OnSelectedPreviewProfileChanged(string value)
    {
        OnPropertyChanged(nameof(IsQuietPreview));
        OnPropertyChanged(nameof(IsBalancedPreview));
        OnPropertyChanged(nameof(IsPerformancePreview));
        OnPropertyChanged(nameof(SelectedPreviewProfileDisplay));
        OnPropertyChanged(nameof(PreviewProfileDescription));
        OnPropertyChanged(nameof(PreviewProfilePolicyText));
        OnPropertyChanged(nameof(PreviewProfileCurvePoints));
    }

    partial void OnSelectedPageChanged(string value)
    {
        OnPropertyChanged(nameof(NavigationIndicatorMargin));
        OnPropertyChanged(nameof(IsOverviewPage));
        OnPropertyChanged(nameof(IsPerformancePage));
        OnPropertyChanged(nameof(IsThermalPage));
        OnPropertyChanged(nameof(IsHardwarePage));
        OnPropertyChanged(nameof(IsSensorsPage));
        OnPropertyChanged(nameof(IsCapabilitiesPage));
        OnPropertyChanged(nameof(IsHistoryPage));
        OnPropertyChanged(nameof(IsSettingsPage));
        OnPropertyChanged(nameof(CurrentPageKicker));
        OnPropertyChanged(nameof(CurrentPageTitle));
        OnPropertyChanged(nameof(CurrentPageDescription));
        OnPropertyChanged(nameof(HasCurrentPageDescription));
        OnPropertyChanged(nameof(HasPageHeaderMetadata));
        if (IsHistoryPage)
        {
            _ = RefreshPersistentHistoryViewAsync(refreshCatalog: true);
            _ = LoadPersistentAlertEventsAsync();
        }
        else if (IsSettingsPage)
        {
            EnsureEnvironmentChecksLoadedOnSettingsVisit();
        }
        RefreshActivePageInsights();
        SyncFanControlPolling();
    }

    partial void OnCpuUsageChanged(double value)
    {
        OnPropertyChanged(nameof(CpuUsageText));
        OnPropertyChanged(nameof(CpuGaugeValueText));
        OnPropertyChanged(nameof(QuickOverviewTrendSummaryCpuText));
        OnPropertyChanged(nameof(CpuGaugeNumberText));
        OnPropertyChanged(nameof(CpuGaugeUnitText));
        OnPropertyChanged(nameof(CpuUsageValueText));
        OnPropertyChanged(nameof(CpuUsageUnitText));
        OnPropertyChanged(nameof(CpuUsageSourceText));
        NotifyGameHudHardwareValues();
    }

    partial void OnCpuTemperatureChanged(int value)
    {
        OnPropertyChanged(nameof(CpuTemperatureText));
        OnPropertyChanged(nameof(QuickOverviewCpuTemperatureText));
        OnPropertyChanged(nameof(IsCpuTemperatureAvailable));
        OnPropertyChanged(nameof(CpuThermalMarginText));
        OnPropertyChanged(nameof(ThermalStateText));
        OnPropertyChanged(nameof(IsThermalNormal));
        OnPropertyChanged(nameof(IsThermalElevated));
        OnPropertyChanged(nameof(IsThermalDataMissing));
        NotifyGameHudHardwareValues();
    }

    partial void OnCpuTemperatureDiagnosticStateChanged(string value)
    {
        OnPropertyChanged(nameof(CpuTemperatureDiagnosticText));
        OnPropertyChanged(nameof(CpuTemperatureAvailabilityText));
    }

    partial void OnCpuPowerChanged(double value)
    {
        ExpandMeterMaximum(ref _cpuPowerMeterMaximum, value, 100d, nameof(CpuPowerMeterMaximum));
        OnPropertyChanged(nameof(CpuPowerText));
        OnPropertyChanged(nameof(IsCpuPowerAvailable));
        OnPropertyChanged(nameof(CombinedPowerText));
        OnPropertyChanged(nameof(CombinedPowerSourceText));
        NotifyGameHudHardwareValues();
    }

    partial void OnCpuClockMegahertzChanged(double value)
    {
        OnPropertyChanged(nameof(CpuClockText));
        OnPropertyChanged(nameof(IsCpuClockAvailable));
        OnPropertyChanged(nameof(CpuClockSourceText));
        OnPropertyChanged(nameof(CpuClockTooltipText));
        NotifyGameHudHardwareValues();
    }

    partial void OnGpuUsageChanged(double value)
    {
        OnPropertyChanged(nameof(GpuUsageText));
        OnPropertyChanged(nameof(GpuGaugeValueText));
        OnPropertyChanged(nameof(QuickOverviewTrendSummaryGpuText));
        OnPropertyChanged(nameof(GpuGaugeNumberText));
        OnPropertyChanged(nameof(GpuGaugeUnitText));
        OnPropertyChanged(nameof(GpuUsageValueText));
        OnPropertyChanged(nameof(GpuUsageUnitText));
        OnPropertyChanged(nameof(GpuUsageSourceText));
        NotifyGameHudHardwareValues();
    }

    partial void OnGpuTemperatureChanged(int value)
    {
        OnPropertyChanged(nameof(GpuTemperatureText));
        OnPropertyChanged(nameof(IsGpuTemperatureAvailable));
        OnPropertyChanged(nameof(GpuThermalMarginText));
        OnPropertyChanged(nameof(ThermalStateText));
        OnPropertyChanged(nameof(IsThermalNormal));
        OnPropertyChanged(nameof(IsThermalElevated));
        OnPropertyChanged(nameof(IsThermalDataMissing));
        NotifyGameHudHardwareValues();
    }

    partial void OnGpuPowerChanged(double value)
    {
        ExpandMeterMaximum(ref _gpuPowerMeterMaximum, value, 100d, nameof(GpuPowerMeterMaximum));
        OnPropertyChanged(nameof(GpuPowerText));
        OnPropertyChanged(nameof(IsGpuPowerAvailable));
        OnPropertyChanged(nameof(ShowQuickOverviewGpuPower));
        OnPropertyChanged(nameof(CombinedPowerText));
        OnPropertyChanged(nameof(CombinedPowerSourceText));
        NotifyGameHudHardwareValues();
    }

    partial void OnGpuClockMegahertzChanged(double value)
    {
        OnPropertyChanged(nameof(GpuClockText));
        OnPropertyChanged(nameof(IsGpuClockAvailable));
        OnPropertyChanged(nameof(GpuClockSourceText));
        OnPropertyChanged(nameof(GpuClockTooltipText));
        NotifyGameHudHardwareValues();
    }

    partial void OnGpuFanRpmChanged(int value)
    {
        OnPropertyChanged(nameof(GpuFanText));
        OnPropertyChanged(nameof(GpuFanRpmOnlyText));
        OnPropertyChanged(nameof(IsGpuFanRpmAvailable));
        OnPropertyChanged(nameof(ShowQuickOverviewGpuFan));
        OnPropertyChanged(nameof(GpuFanTooltipText));
        NotifyGameHudHardwareValues();
    }

    partial void OnGpuFanPercentChanged(int value)
    {
        OnPropertyChanged(nameof(GpuFanText));
        OnPropertyChanged(nameof(GpuFanDutyText));
        OnPropertyChanged(nameof(IsGpuFanPercentAvailable));
    }

    partial void OnGpuDedicatedMemoryUsageBytesChanged(double value)
    {
        OnPropertyChanged(nameof(GpuMemoryUsageText));
        OnPropertyChanged(nameof(GpuMemoryCompactText));
        OnPropertyChanged(nameof(GpuMemorySourceText));
        OnPropertyChanged(nameof(IsGpuMemoryMeterAvailable));
        OnPropertyChanged(nameof(QuickOverviewGpuMemoryText));
    }

    partial void OnGpuDedicatedMemoryCapacityBytesChanged(double value)
    {
        OnPropertyChanged(nameof(GpuMemoryUsageText));
        OnPropertyChanged(nameof(GpuMemoryCompactText));
        OnPropertyChanged(nameof(IsGpuMemoryMeterAvailable));
        OnPropertyChanged(nameof(GpuMemoryMeterMaximum));
        OnPropertyChanged(nameof(QuickOverviewGpuMemoryText));
    }

    partial void OnMemoryUsageChanged(int value)
    {
        OnPropertyChanged(nameof(MemoryUsageText));
        OnPropertyChanged(nameof(QuickOverviewTrendSummaryMemText));
        OnPropertyChanged(nameof(MemoryUsageValueText));
        OnPropertyChanged(nameof(MemoryGaugeNumberText));
        OnPropertyChanged(nameof(MemoryGaugeUnitText));
        NotifyGameHudHardwareValues();
        OnPropertyChanged(nameof(MemoryUsageUnitText));
        OnPropertyChanged(nameof(MemoryUsageSourceText));
        OnPropertyChanged(nameof(MemoryUsedBytesText));
        OnPropertyChanged(nameof(MemoryAvailableBytesText));
    }

    partial void OnMemoryTemperatureChanged(int value)
    {
        OnPropertyChanged(nameof(MemoryTemperatureText));
        OnPropertyChanged(nameof(IsMemoryTemperatureAvailable));
        OnPropertyChanged(nameof(IsMemoryTemperatureUnavailable));
        OnPropertyChanged(nameof(MemoryTemperatureUnavailableText));
        OnPropertyChanged(nameof(MemoryTemperatureSourceText));
        OnPropertyChanged(nameof(QuickOverviewMemoryTemperatureText));
        OnPropertyChanged(nameof(QuickOverviewMemoryTemperatureBrush));
    }

    partial void OnMemoryUsedBytesChanged(double value)
    {
        OnPropertyChanged(nameof(MemoryUsedBytesText));
        OnPropertyChanged(nameof(MemoryCapacityUsageText));
        OnPropertyChanged(nameof(IsMemoryUsedMeterAvailable));
        OnPropertyChanged(nameof(QuickOverviewMemoryCapacityText));
        OnPropertyChanged(nameof(QuickOverviewMemoryCapacityFullText));
        NotifyGameHudHardwareValues();
    }

    partial void OnMemoryAvailableBytesChanged(double value)
    {
        OnPropertyChanged(nameof(MemoryAvailableBytesText));
        OnPropertyChanged(nameof(IsMemoryAvailableMeterAvailable));
    }

    partial void OnMemoryTotalBytesChanged(double value)
    {
        OnPropertyChanged(nameof(MemoryCapacityText));
        OnPropertyChanged(nameof(MemoryCapacityUsageText));
        OnPropertyChanged(nameof(IsMemoryUsedMeterAvailable));
        OnPropertyChanged(nameof(IsMemoryAvailableMeterAvailable));
        OnPropertyChanged(nameof(IsMemoryCapacityMeterAvailable));
        OnPropertyChanged(nameof(MemoryCapacityMeterMaximum));
        OnPropertyChanged(nameof(QuickOverviewMemoryCapacityText));
        OnPropertyChanged(nameof(QuickOverviewMemoryCapacityFullText));
        NotifyGameHudHardwareValues();
    }

    partial void OnMemoryCommittedBytesChanged(double value)
    {
        OnPropertyChanged(nameof(MemoryCommittedText));
        OnPropertyChanged(nameof(IsMemoryCommitMeterAvailable));
    }

    partial void OnMemoryCommitLimitBytesChanged(double value)
    {
        OnPropertyChanged(nameof(MemoryCommittedText));
        OnPropertyChanged(nameof(IsMemoryCommitMeterAvailable));
        OnPropertyChanged(nameof(MemoryCommitMeterMaximum));
    }

    partial void OnMemoryConfiguredDataRateChanged(double value)
    {
        OnPropertyChanged(nameof(MemoryConfiguredDataRateText));
        OnPropertyChanged(nameof(MemoryConfiguredDataRateSourceText));
        OnPropertyChanged(nameof(MemoryConfiguredDataRateTooltipText));
        OnPropertyChanged(nameof(IsMemoryDataRateMeterAvailable));
        OnPropertyChanged(nameof(MemoryDataRateMeterMaximum));
        NotifyGameHudHardwareValues();
    }

    partial void OnStorageTemperatureChanged(int value)
    {
        OnPropertyChanged(nameof(StorageSummaryText));
        OnPropertyChanged(nameof(StorageTemperatureText));
        OnPropertyChanged(nameof(QuickOverviewStorageTemperatureText));
        OnPropertyChanged(nameof(IsStorageTemperatureAvailable));
        OnPropertyChanged(nameof(QuickStorageTemperatureBrush));
    }

    partial void OnStorageActiveChanged(int value)
    {
        OnPropertyChanged(nameof(StorageSummaryText));
        OnPropertyChanged(nameof(StorageActiveText));
        OnPropertyChanged(nameof(QuickOverviewTrendSummaryDiskText));
        OnPropertyChanged(nameof(StorageGaugeNumberText));
        OnPropertyChanged(nameof(StorageGaugeUnitText));
        OnPropertyChanged(nameof(IsStorageActiveMeterAvailable));
    }

    partial void OnStorageReadBytesPerSecondChanged(double value)
    {
        ExpandStorageThroughputMeterMaximum();
        OnPropertyChanged(nameof(StorageReadText));
        OnPropertyChanged(nameof(IsStorageReadMeterAvailable));
        OnPropertyChanged(nameof(QuickOverviewStorageReadText));
    }

    partial void OnStorageWriteBytesPerSecondChanged(double value)
    {
        ExpandStorageThroughputMeterMaximum();
        OnPropertyChanged(nameof(StorageWriteText));
        OnPropertyChanged(nameof(IsStorageWriteMeterAvailable));
        OnPropertyChanged(nameof(QuickOverviewStorageWriteText));
    }

    partial void OnStorageResponseMillisecondsChanged(double value)
    {
        OnPropertyChanged(nameof(StorageResponseTimeText));
        OnPropertyChanged(nameof(IsStorageResponseTimeAvailable));
    }

    partial void OnStorageQueueLengthChanged(double value)
    {
        OnPropertyChanged(nameof(StorageQueueLengthText));
        OnPropertyChanged(nameof(IsStorageQueueLengthAvailable));
    }

    partial void OnNetworkReceiveBytesPerSecondChanged(double value) =>
        OnPropertyChanged(nameof(NetworkReceiveText));

    partial void OnNetworkTransmitBytesPerSecondChanged(double value) =>
        OnPropertyChanged(nameof(NetworkTransmitText));

    partial void OnSystemDriveFreeSpacePercentChanged(int value)
    {
        OnPropertyChanged(nameof(SystemDriveFreeSpaceText));
        OnPropertyChanged(nameof(SystemDriveFreeSpaceValueText));
        OnPropertyChanged(nameof(SystemDriveGaugeNumberText));
        OnPropertyChanged(nameof(SystemDriveGaugeUnitText));
    }

    partial void OnFrontIntakeFanRpmChanged(int value)
    {
        OnPropertyChanged(nameof(FrontIntakeFanText));
        OnPropertyChanged(nameof(CpuCoolingFanRpmText));
        OnPropertyChanged(nameof(CpuCoolingFanTooltipText));
    }

    partial void OnCpuFanRpmChanged(int value)
    {
        OnPropertyChanged(nameof(CpuCoolingFanRpmText));
        OnPropertyChanged(nameof(IsCpuCoolingFanRpmAvailable));
        OnPropertyChanged(nameof(OverviewCpuFanMeterValue));
        OnPropertyChanged(nameof(IsOverviewCpuFanMeterAvailable));
        OnPropertyChanged(nameof(ShowQuickOverviewCpuFan));
        OnPropertyChanged(nameof(ShowQuickOverviewCpuCoreLoad));
        OnPropertyChanged(nameof(CpuCoolingFanTooltipText));
        NotifyGameHudHardwareValues();
    }

    partial void OnProviderHealthTextChanged(string value)
    {
        NotifyCollectionStatus();
        OnPropertyChanged(nameof(IsProviderHealthy));
        OnPropertyChanged(nameof(IsProviderWarning));
        OnPropertyChanged(nameof(IsProviderError));
    }

    partial void OnCurrentAlertStateChanged(string value)
    {
        OnPropertyChanged(nameof(IsAlertNormal));
        OnPropertyChanged(nameof(IsAlertWarning));
        OnPropertyChanged(nameof(IsAlertCritical));
        OnPropertyChanged(nameof(QuickOverviewAlertStateText));
        OnPropertyChanged(nameof(IsQuickOverviewAlertActionAvailable));
        OnPropertyChanged(nameof(TaskbarAcknowledgeAlertsText));
    }

    partial void OnSettingsPersistenceStateChanged(string value) =>
        OnPropertyChanged(nameof(SettingsPersistenceStatusText));

    partial void OnConfigurationBackupBusyChanged(bool value) =>
        OnPropertyChanged(nameof(IsConfigurationBackupAvailable));

    partial void OnConfigurationBackupStateChanged(string value) =>
        OnPropertyChanged(nameof(ConfigurationBackupStatusText));

    partial void OnTelemetryContinuityStateChanged(string value) =>
        OnPropertyChanged(nameof(TelemetryContinuityStatusText));

    partial void OnLastTelemetryGapChanged(TimeSpan value) =>
        OnPropertyChanged(nameof(TelemetryContinuityStatusText));

    partial void OnMinimizeToTrayEnabledChanged(bool value) =>
        OnPropertyChanged(nameof(MinimizeToTrayToggleText));

    partial void OnDesktopNotificationsEnabledChanged(bool value) =>
        OnPropertyChanged(nameof(DesktopNotificationsToggleText));

    partial void OnDesktopNotificationsPausedChanged(bool value) =>
        OnPropertyChanged(nameof(NotificationPauseToggleText));

    partial void OnStartWithWindowsEnabledChanged(bool value) =>
        OnPropertyChanged(nameof(StartWithWindowsToggleText));

    partial void OnAgentIpcEnabledChanged(bool value)
    {
        OnPropertyChanged(nameof(CanRequestElevatedAgent));
        OnPropertyChanged(nameof(AgentIpcToggleText));
        OnPropertyChanged(nameof(CpuTemperatureAvailabilityText));
        OnPropertyChanged(nameof(CpuPowerTooltipText));
        OnPropertyChanged(nameof(CpuCoolingFanTooltipText));
    }

    partial void OnAgentConnectionStateChanged(string value)
    {
        OnPropertyChanged(nameof(AgentIpcStatusText));
        OnPropertyChanged(nameof(CanRequestElevatedAgent));
        OnPropertyChanged(nameof(CpuPowerTooltipText));
        OnPropertyChanged(nameof(CpuCoolingFanTooltipText));
    }

    partial void OnDesktopIntegrationStateChanged(string value) =>
        OnPropertyChanged(nameof(DesktopIntegrationStatusText));

    partial void OnSelectedSamplingIntervalChanged(string value)
    {
        OnPropertyChanged(nameof(IsSamplingQuarterSecond));
        OnPropertyChanged(nameof(IsSamplingHalfSecond));
        OnPropertyChanged(nameof(IsSamplingOneSecond));
        OnPropertyChanged(nameof(IsSamplingTwoSeconds));
        OnPropertyChanged(nameof(SamplingIntervalStatusText));
        OnPropertyChanged(nameof(CpuUsageSourceText));
        OnPropertyChanged(nameof(CpuCoreLoadText));
        OnPropertyChanged(nameof(CpuCoreLoadTooltipText));
        OnPropertyChanged(nameof(GpuUsageSourceText));
        OnPropertyChanged(nameof(GpuMemorySourceText));
        OnPropertyChanged(nameof(MemoryUsageSourceText));
        NotifyRuntimeHistoryProperties();
    }

    partial void OnSelectedHistoryWindowChanged(string value)
    {
        OnPropertyChanged(nameof(IsHistoryOneMinute));
        OnPropertyChanged(nameof(IsHistoryFiveMinutes));
        OnPropertyChanged(nameof(IsHistoryTenMinutes));
        OnPropertyChanged(nameof(IsHistoryThirtyMinutes));
        OnPropertyChanged(nameof(IsHistoryOneHour));
        OnPropertyChanged(nameof(HistoryWindowStatusText));
        NotifyRuntimeHistoryProperties();
    }

    partial void OnSelectedLiveLoadRangeChanged(string value)
    {
        OnPropertyChanged(nameof(IsLiveLoadOneMinute));
        OnPropertyChanged(nameof(IsLiveLoadFiveMinutes));
        OnPropertyChanged(nameof(IsLiveLoadTenMinutes));
        OnPropertyChanged(nameof(IsLiveLoadThirtyMinutes));
        OnPropertyChanged(nameof(IsLiveLoadOneHour));
        OnPropertyChanged(nameof(SelectedLiveLoadRangeIndex));
        OnPropertyChanged(nameof(LiveLoadRangeText));
        IsLiveLoadHoverLocked = false;
        ClearLiveLoadHover();
        UpdateLiveLoadTrendPoints();
    }

    partial void OnIsLiveLoadHoverLockedChanged(bool value) =>
        OnPropertyChanged(nameof(LiveLoadHoverModeText));

    partial void OnSelectedThemeChanged(string value)
    {
        OnPropertyChanged(nameof(IsLabScopeTheme));
        OnPropertyChanged(nameof(IsArcticPaperTheme));
        OnPropertyChanged(nameof(IsCloudPaperTheme));
        OnPropertyChanged(nameof(IsIceGlassTheme));
        OnPropertyChanged(nameof(IsFrostGlassTheme));
        OnPropertyChanged(nameof(IsAeroHudTheme));
        OnPropertyChanged(nameof(IsMonoTermTheme));
        OnPropertyChanged(nameof(ThemePackCards));
        OnPropertyChanged(nameof(AboutActiveThemeText));
        OnPropertyChanged(nameof(TaskbarNetworkLabelText));
        OnPropertyChanged(nameof(QuickOverviewMemoryRingBrush));
        OnPropertyChanged(nameof(QuickOverviewDetailAccentBrush));
    }

    partial void OnSelectedMetricMotionProfileChanged(string value)
    {
        ApplyMetricMotionProfile(value);
        OnPropertyChanged(nameof(IsMetricPresentationReadable));
        OnPropertyChanged(nameof(IsMetricPresentationBalanced));
        OnPropertyChanged(nameof(IsMetricPresentationRealtime));
    }

    partial void OnSelectedSimulationScenarioChanged(string value)
    {
        OnPropertyChanged(nameof(IsNormalScenario));
        OnPropertyChanged(nameof(IsSensorStaleScenario));
        OnPropertyChanged(nameof(IsFanDisconnectedScenario));
        OnPropertyChanged(nameof(SimulationScenarioText));
    }

    partial void OnSelectedTelemetryModeChanged(string value)
    {
        OnPropertyChanged(nameof(IsRealOnlyMode));
        OnPropertyChanged(nameof(IsMixedDemoMode));
        OnPropertyChanged(nameof(IsSimulationFallbackEnabled));
        OnPropertyChanged(nameof(TelemetryModeStatusText));
        OnPropertyChanged(nameof(TelemetryModeHeaderText));
        OnPropertyChanged(nameof(TelemetryModeShortText));
        OnPropertyChanged(nameof(TelemetryDetailHeaderText));
        OnPropertyChanged(nameof(DeviceInventorySourceText));
        OnPropertyChanged(nameof(SensorQualityOptions));
        OnPropertyChanged(nameof(SensorDeviceOptions));
        OnPropertyChanged(nameof(SimulationCapabilityText));
        OnPropertyChanged(nameof(SamplingHeaderText));
        OnPropertyChanged(nameof(CurrentPageKicker));
    }

    partial void OnSensorSearchTextChanged(string value) => UpdateSensorFilter();
    partial void OnSensorQualityFilterIndexChanged(int value) => UpdateSensorFilter();
    partial void OnSensorProviderFilterChanged(string? value)
    {
        OnPropertyChanged(nameof(SensorProviderFilterIndex));
        UpdateSensorFilter();
    }


    partial void OnSelectedSensorTypeFilterChanged(string value)
    {
        OnPropertyChanged(nameof(IsSensorTypeAll));
        OnPropertyChanged(nameof(IsSensorTypeTemperature));
        OnPropertyChanged(nameof(IsSensorTypeUtilization));
        OnPropertyChanged(nameof(IsSensorTypeFan));
        OnPropertyChanged(nameof(IsSensorTypePower));
        NotifySensorTypeFilterExtended();
        UpdateSensorFilter();
    }

    partial void OnSelectedSensorDeviceFilterChanged(string value)
    {
        OnPropertyChanged(nameof(SensorDeviceFilterIndex));
        OnPropertyChanged(nameof(IsSensorDeviceAll));
        OnPropertyChanged(nameof(IsSensorDeviceCpu));
        OnPropertyChanged(nameof(IsSensorDeviceGpu));
        OnPropertyChanged(nameof(IsSensorDeviceStorage));
        OnPropertyChanged(nameof(IsSensorDeviceCooling));
        UpdateSensorFilter();
    }

    partial void OnShowFavoriteSensorsOnlyChanged(bool value) => UpdateSensorFilter();

    partial void OnSensorAliasTargetIdChanged(string value) =>
        OnPropertyChanged(nameof(HasSensorAliasTarget));

    partial void OnSensorCatalogPersistenceStateChanged(string value)
    {
        OnPropertyChanged(nameof(SensorCatalogPersistenceText));
        OnPropertyChanged(nameof(HasSensorAliasFeedback));
    }

    partial void OnDiagnosticReportStatusTextChanged(string value) =>
        OnPropertyChanged(nameof(HasDiagnosticReportStatus));

    partial void OnDiagnosticReportDetailTextChanged(string value) =>
        OnPropertyChanged(nameof(HasDiagnosticReportDetail));

    partial void OnComparisonCaptureStatusTextChanged(string value) =>
        OnPropertyChanged(nameof(HasComparisonCaptureStatus));

    partial void OnPersistentHistoryStateChanged(string value) =>
        OnPropertyChanged(nameof(PersistentHistoryStatusText));

    partial void OnHistoryMaintenanceBusyChanged(bool value) =>
        OnPropertyChanged(nameof(IsHistoryMaintenanceAvailable));

    partial void OnHistoryMaintenanceStateChanged(string value)
    {
        OnPropertyChanged(nameof(HistoryMaintenanceStatusText));
        OnPropertyChanged(nameof(HasHistoryMaintenanceStatus));
    }

    partial void OnSelectedPersistentHistoryRangeChanged(string value)
    {
        if (value != "CUSTOM")
        {
            _lastLiveHistoryRange = value;
            _historyInterval = null;
            HistoryRangeError = string.Empty;
        }
        OnPropertyChanged(nameof(IsPersistentHistoryFifteenMinutes));
        OnPropertyChanged(nameof(IsPersistentHistoryOneHour));
        OnPropertyChanged(nameof(IsPersistentHistoryOneDay));
        OnPropertyChanged(nameof(IsPersistentHistorySevenDays));
        OnPropertyChanged(nameof(IsPersistentHistoryThirtyDays));
        OnPropertyChanged(nameof(PersistentHistorySpanSummaryText));
        _ = RefreshPersistentHistoryViewAsync(refreshCatalog: false, userRequested: true);
    }

    partial void OnSelectedPersistentHistorySensorChanged(PersistentHistorySensorItemViewModel? value)
    {
        OnPropertyChanged(nameof(PersistentHistorySelectedSensorText));
        OnPropertyChanged(nameof(HasAlertRuleTarget));
        OnPropertyChanged(nameof(AlertRuleTargetText));
        OnPropertyChanged(nameof(AlertRuleUnitText));
        OnPropertyChanged(nameof(AlertWarningThresholdLabelText));
        OnPropertyChanged(nameof(AlertCriticalThresholdLabelText));
        OnPropertyChanged(nameof(AlertHysteresisLabelText));
        LoadAlertRuleEditor(value);
        _ = RefreshPersistentHistoryViewAsync(refreshCatalog: false, userRequested: true);
    }

    partial void OnAlertRuleDirectionChanged(string value)
    {
        OnPropertyChanged(nameof(IsAlertRuleAbove));
        OnPropertyChanged(nameof(IsAlertRuleBelow));
    }

    partial void OnAlertRuleEditorStateChanged(string value) =>
        OnPropertyChanged(nameof(AlertRuleEditorStatusText));

    partial void OnAlertRulesPersistenceStateChanged(string value) =>
        OnPropertyChanged(nameof(AlertRulesPersistenceText));

    partial void OnAllSensorReadingsChanged(IReadOnlyList<SensorReadingItemViewModel> value)
    {
        var providers = value.Select(static sensor => sensor.Provider).Where(static name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(static name => name, StringComparer.OrdinalIgnoreCase).ToArray();
        if (!SensorProviderOptions.SequenceEqual(providers, StringComparer.OrdinalIgnoreCase))
        {
            SensorProviderOptions = providers;
            OnPropertyChanged(nameof(SensorProviderFilterOptions));
            OnPropertyChanged(nameof(SensorProviderFilterIndex));
        }
        OnPropertyChanged(nameof(LhmCatalogCountText));
        OnPropertyChanged(nameof(VisibleSensorCountText));
        OnPropertyChanged(nameof(FavoriteSensorReadings));
    }

    partial void OnVisibleSensorReadingsChanged(IReadOnlyList<SensorReadingItemViewModel> value)
    {
        OnPropertyChanged(nameof(VisibleSensorCountText));
        OnPropertyChanged(nameof(SensorDisplayGroups));
        OnPropertyChanged(nameof(HasVisibleSensors));
        OnPropertyChanged(nameof(HasNoVisibleSensors));
    }

    [RelayCommand]
    private void SelectPreviewProfile(string? profile)
    {
        SelectedPreviewProfile = profile is "Quiet" or "Performance"
            ? profile
            : "Balanced";
    }

    [RelayCommand]
    private void SelectPage(string? page)
    {
        NavigateToPage(page);
    }

    public void NavigateToPage(string? page)
    {
        SelectedPage = page is "Performance" or "Thermal" or "Hardware" or "Sensors" or "Capabilities" or
            "History" or "Settings"
            ? page
            : "Overview";
    }

    [RelayCommand]
    private void SelectLanguage(string? language)
    {
        Text.SetLanguage(string.Equals(language, "English", StringComparison.Ordinal)
            ? UiLanguage.English
            : UiLanguage.Chinese);
        SavePreferences();
        NotifyLanguageChanged();
    }

    private void NotifyLanguageChanged()
    {
        foreach (var sensor in AllSensorReadings)
        {
            sensor.SetLanguage(IsEnglishLanguage);
        }
        if (_latestSystemInventory is not null)
        {
            ApplySystemInventory(_latestSystemInventory);
        }
        OnPropertyChanged(nameof(SensorProviderFilterOptions));
        OnPropertyChanged(nameof(SensorProviderFilterIndex));
        OnPropertyChanged(nameof(VisibleSensorCountText));
        OnPropertyChanged(nameof(FavoriteSensorCountText));
        OnPropertyChanged(nameof(StorageScopeText));
        OnPropertyChanged(nameof(PersistentHistorySpanSummaryText));
        OnPropertyChanged(nameof(CustomAlertRulesSettingSummaryText));
        OnPropertyChanged(nameof(PerformanceWindowSampleCountText));
        OnPropertyChanged(nameof(SensorDisplayGroups));
        OnPropertyChanged(nameof(GameSessionSummaryText));
        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(QuickOverviewHotkeyStatusText));
        OnPropertyChanged(nameof(FanControlReadinessText));
        OnPropertyChanged(nameof(FanControlDriverText));
        OnPropertyChanged(nameof(QuickOverviewHoverDelayText));
        OnPropertyChanged(nameof(IsChineseLanguage));
        OnPropertyChanged(nameof(IsEnglishLanguage));
        OnPropertyChanged(nameof(CpuUsageSourceText));
        OnPropertyChanged(nameof(GpuUsageSourceText));
        OnPropertyChanged(nameof(GpuMemorySourceText));
        OnPropertyChanged(nameof(MemoryUsageSourceText));
        OnPropertyChanged(nameof(MemoryTemperatureText));
        OnPropertyChanged(nameof(IsMemoryTemperatureAvailable));
        OnPropertyChanged(nameof(IsMemoryTemperatureUnavailable));
        OnPropertyChanged(nameof(MemoryTemperatureUnavailableText));
        OnPropertyChanged(nameof(MemoryTemperatureSourceText));
        OnPropertyChanged(nameof(QuickOverviewMemoryTemperatureText));
        OnPropertyChanged(nameof(QuickOverviewCpuTemperatureText));
        OnPropertyChanged(nameof(QuickOverviewStorageTemperatureText));
        OnPropertyChanged(nameof(QuickOverviewMemoryTemperatureBrush));
        OnPropertyChanged(nameof(QuickStorageTemperatureBrush));
        OnPropertyChanged(nameof(QuickOverviewSensorQualityText));
        OnPropertyChanged(nameof(QuickOverviewAlertStateText));
        OnPropertyChanged(nameof(TaskbarAcknowledgeAlertsText));
        OnPropertyChanged(nameof(QuickOverviewDiskLegendSeriesText));
        OnPropertyChanged(nameof(QuickOverviewLastSampleText));
        OnPropertyChanged(nameof(QuickOverviewMemoryTopBarScaleBadgeText));
        OnPropertyChanged(nameof(QuickOverviewPowerEnergyTooltipText));
        OnPropertyChanged(nameof(QuickOverviewTrendSummaryCpuText));
        OnPropertyChanged(nameof(QuickOverviewTrendSummaryGpuText));
        OnPropertyChanged(nameof(QuickOverviewTrendSummaryMemText));
        OnPropertyChanged(nameof(QuickOverviewTrendSummaryDiskText));
        OnPropertyChanged(nameof(SystemUptimeText));
        OnPropertyChanged(nameof(SessionUptimeText));
        OnPropertyChanged(nameof(SystemUptimeExplanationText));
        OnPropertyChanged(nameof(CpuTemperatureAvailabilityText));
        OnPropertyChanged(nameof(LocalSensorAccessStatusText));
        OnPropertyChanged(nameof(LocalSensorAccessDetailText));
        RefreshEnvironmentLanguage();
        if (_latestSystemInventory is not null)
        {
            RefreshHardwareGroups(_latestSystemInventory);
        }
        UpdateStorageTrendPoints();
        UpdateNetworkTrendPoints();
        OnPropertyChanged(nameof(SelectedPreviewProfileDisplay));
        OnPropertyChanged(nameof(PreviewProfileDescription));
        OnPropertyChanged(nameof(SamplingIntervalStatusText));
        OnPropertyChanged(nameof(HistoryWindowStatusText));
        OnPropertyChanged(nameof(SettingsPersistenceStatusText));
        OnPropertyChanged(nameof(MinimizeToTrayToggleText));
        OnPropertyChanged(nameof(DesktopNotificationsToggleText));
        OnPropertyChanged(nameof(NotificationPauseToggleText));
        OnPropertyChanged(nameof(StartWithWindowsToggleText));
        OnPropertyChanged(nameof(AgentIpcToggleText));
        OnPropertyChanged(nameof(AgentIpcStatusText));
        OnPropertyChanged(nameof(DesktopIntegrationStatusText));
        OnPropertyChanged(nameof(SensorCatalogPersistenceText));
        OnPropertyChanged(nameof(PersistentHistoryStatusText));
        OnPropertyChanged(nameof(PersistentHistorySelectedSensorText));
        OnPropertyChanged(nameof(HistoryMaintenanceStatusText));
        OnPropertyChanged(nameof(AlertRuleTargetText));
        OnPropertyChanged(nameof(AlertRuleMuteText));
        OnPropertyChanged(nameof(AlertRulesPersistenceText));
        OnPropertyChanged(nameof(AlertRuleEditorStatusText));
        OnPropertyChanged(nameof(SimulationScenarioText));
        OnPropertyChanged(nameof(TelemetryModeStatusText));
        OnPropertyChanged(nameof(OverviewHistoryKickerText));
        OnPropertyChanged(nameof(PerformanceHistoryKickerText));
        OnPropertyChanged(nameof(HistoryPageKickerText));
        OnPropertyChanged(nameof(HistoryStartLabelText));
        OnPropertyChanged(nameof(CurrentPageKicker));
        OnPropertyChanged(nameof(CurrentPageTitle));
        OnPropertyChanged(nameof(CurrentPageDescription));
        OnPropertyChanged(nameof(LiveLoadRangeOptions));
        OnPropertyChanged(nameof(ConfigurationBackupStatusText));
        OnPropertyChanged(nameof(TelemetryContinuityStatusText));
        OnPropertyChanged(nameof(ThemePackCards));
        OnPropertyChanged(nameof(AboutActiveThemeText));
        OnPropertyChanged(nameof(TaskbarNetworkLabelText));
        OnPropertyChanged(nameof(QuickOverviewMemoryRingBrush));
        OnPropertyChanged(nameof(QuickOverviewDetailAccentBrush));
        NotifyGameHudPresentation();
        NotifyInsightsProperties();
        RelocalizeAlerts();
    }

    [RelayCommand]
    private void SelectTheme(string? theme)
    {
        SelectedTheme = ThemePackCatalog.NormalizeId(theme);
        SavePreferences();
    }

    [RelayCommand]
    private void SelectMetricMotionProfile(string? profile)
    {
        SelectedMetricMotionProfile = profile is "Readable" or "Realtime" ? profile : "Balanced";
        SavePreferences();
    }

    [RelayCommand]
    private async Task SelectSamplingIntervalAsync(string? interval)
    {
        var selected = interval is "0.25" or "0.5" or "2.0" ? interval : "1.0";
        _runtimeSettings.SetSamplingInterval(
            TimeSpan.FromSeconds(double.Parse(selected, CultureInfo.InvariantCulture)));
        SelectedSamplingInterval = selected;
        TrimHistoryBuffers();
        SavePreferences();
        await RestartLocalAgentAsync(requestElevation: _agentIsElevated).ConfigureAwait(false);
    }

    [RelayCommand]
    private void SelectHistoryWindow(string? minutes)
    {
        var selected = minutes is "1" or "5" or "10" or "30" or "60" ? minutes : "5";
        _runtimeSettings.SetHistoryWindow(
            TimeSpan.FromMinutes(int.Parse(selected, CultureInfo.InvariantCulture)));
        SelectedHistoryWindow = selected;
        TrimHistoryBuffers();
        SavePreferences();
    }

    [RelayCommand]
    private void SelectLiveLoadRange(string? minutes)
    {
        var selected = minutes is "1" or "5" or "10" or "30" or "60" ? minutes : "5";
        SelectedLiveLoadRange = selected;
        TrimHistoryBuffers();
        SavePreferences();
    }

    [RelayCommand]
    private void SelectSimulationScenario(string? scenario)
    {
        var selected = scenario switch
        {
            "SensorStale" => SimulatedHardwareScenario.SensorStale,
            "FanDisconnected" => SimulatedHardwareScenario.FanDisconnected,
            _ => SimulatedHardwareScenario.Normal,
        };

        _simulatedProvider.SetScenario(selected);
        SelectedSimulationScenario = selected.ToString();
    }

    [RelayCommand]
    private void SelectTelemetryMode(string? mode)
    {
        var mixedDemo = string.Equals(mode, "MixedDemo", StringComparison.Ordinal);
        _simulatedProvider.SetEnabled(mixedDemo);
        SelectedTelemetryMode = mixedDemo ? "MixedDemo" : "RealOnly";
        SavePreferences();
    }

    [RelayCommand]
    private void ToggleMinimizeToTray()
    {
        MinimizeToTrayEnabled = !MinimizeToTrayEnabled;
        MinimizeToTrayDecisionRemembered = true;
        DesktopIntegrationState = "SAVED";
        SavePreferences();
    }

    public void ApplyMinimizeToTrayPromptResult(MinimizeToTrayPromptResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.Action == MinimizeToTrayPromptAction.Cancel)
        {
            return;
        }

        MinimizeToTrayEnabled = result.Action == MinimizeToTrayPromptAction.MinimizeToTray;
        if (result.RememberChoice)
        {
            MinimizeToTrayDecisionRemembered = true;
        }

        DesktopIntegrationState = "SAVED";
        SavePreferences();
    }

    [RelayCommand]
    private void ToggleDesktopNotifications()
    {
        DesktopNotificationsEnabled = !DesktopNotificationsEnabled;
        if (!DesktopNotificationsEnabled)
        {
            DesktopNotificationsPaused = false;
        }

        DesktopIntegrationState = "SAVED";
        SavePreferences();
    }

    [RelayCommand]
    private void ToggleNotificationPause()
    {
        if (DesktopNotificationsEnabled)
        {
            DesktopNotificationsPaused = !DesktopNotificationsPaused;
        }
    }

    [RelayCommand]
    private void ToggleStartWithWindows()
    {
        if (!_startupRegistrationService.IsSupported)
        {
            DesktopIntegrationState = "UNSUPPORTED";
            return;
        }

        var requested = !StartWithWindowsEnabled;
        var result = _startupRegistrationService.SetEnabled(requested);
        if (!result.Succeeded)
        {
            DesktopIntegrationState = "ERROR";
            return;
        }

        StartWithWindowsEnabled = requested;
        DesktopIntegrationState = "SAVED";
        SavePreferences();
    }

    [RelayCommand]
    private async Task ToggleAgentIpcAsync()
    {
        if (!IsAgentIpcSupported)
        {
            AgentConnectionState = "UNSUPPORTED";
            return;
        }

        AgentIpcEnabled = !AgentIpcEnabled;
        await RestartLocalAgentAsync(requestElevation: AgentIpcEnabled).ConfigureAwait(false);
        SavePreferences();
    }

    [RelayCommand]
    private async Task RequestElevatedAgentAsync()
    {
        if (CanRequestElevatedAgent)
        {
            ApplicationRuntimeLog.Write("AgentLifecycle", "Read-only elevation retry requested from settings.");
            await RestartLocalAgentAsync(requestElevation: true).ConfigureAwait(false);
        }
    }

    [RelayCommand]
    private void SelectSensorTypeFilter(string? type)
    {
        SelectedSensorTypeFilter = type is "Temperature" or "Utilization" or "FanSpeed" or "Power" or "Clock" or "Voltage" or "Current" or "DataSize" or "DataRate"
            ? type
            : "All";
    }

    [RelayCommand]
    private void SelectSensorDeviceFilter(string? device)
    {
        SelectedSensorDeviceFilter = device is "CPU" or "GPU" or "MEMORY" or "STORAGE" or "NETWORK" or "MOTHERBOARD" or "COOLINGDEVICE"
            ? device
            : "All";
    }

    [RelayCommand]
    private void ToggleFavoriteSensorsOnly() => ShowFavoriteSensorsOnly = !ShowFavoriteSensorsOnly;

    [RelayCommand]
    private void ToggleSensorFavorite(SensorReadingItemViewModel? sensor)
    {
        if (sensor is null)
        {
            return;
        }

        if (!_favoriteSensorIds.Add(sensor.Id))
        {
            _favoriteSensorIds.Remove(sensor.Id);
        }

        sensor.IsFavorite = _favoriteSensorIds.Contains(sensor.Id);
        SaveSensorCatalogPreferences();
        OnPropertyChanged(nameof(FavoriteSensorCountText));
        OnPropertyChanged(nameof(FavoriteSensorReadings));
        OnPropertyChanged(nameof(PinnedFavoriteSensors));
        OnPropertyChanged(nameof(HasPinnedFavorites));
        OnPropertyChanged(nameof(HasNoPinnedFavorites));
        UpdateSensorFilter();
    }

    [RelayCommand]
    private void BeginSensorAliasEdit(SensorReadingItemViewModel? sensor)
    {
        if (sensor is null)
        {
            return;
        }

        SensorAliasTargetId = sensor.Id;
        SensorAliasTargetText = $"{sensor.DeviceName} / {sensor.SensorName}";
        SensorAliasDraft = sensor.AliasText;
    }

    [RelayCommand]
    private void SaveSensorAlias()
    {
        if (SensorAliasTargetId.Length == 0)
        {
            return;
        }

        var alias = SensorCatalogPreferences.NormalizeAlias(SensorAliasDraft);
        if (alias.Length == 0)
        {
            _sensorAliases.Remove(SensorAliasTargetId);
        }
        else
        {
            _sensorAliases[SensorAliasTargetId] = alias;
        }

        SensorAliasDraft = alias;
        ApplyAliasToCurrentItems(SensorAliasTargetId, alias);
        SaveSensorCatalogPreferences();
        UpdateSensorFilter();
    }

    [RelayCommand]
    private void ClearSensorAlias()
    {
        SensorAliasDraft = string.Empty;
        SaveSensorAlias();
    }

    [RelayCommand]
    private void SelectPersistentHistoryRange(string? range)
    {
        SelectedPersistentHistoryRange = range is "24H" or "7D" or "30D" ? range : "1H";
    }

    [RelayCommand]
    private Task RefreshPersistentHistoryAsync() =>
        RefreshPersistentHistoryViewAsync(refreshCatalog: true, userRequested: true);

    [RelayCommand]
    private async Task ExportPersistentHistoryRangeAsync()
    {
        var (from, to) = GetHistoryInterval();
        PersistentHistoryExportText = IsEnglishLanguage ? "EXPORTING..." : "正在导出…";
        try
        {
            var result = await _persistentHistoryStore
                .ExportRangeCsvAsync(from, to, cancellationToken: _samplingCancellation.Token)
                .ConfigureAwait(true);
            PersistentHistoryExportText = IsEnglishLanguage
                ? $"SAVED · {result.ReadingCount} READINGS · {result.CsvPath}"
                : $"已保存 · {result.ReadingCount} 条读数 · {result.CsvPath}";
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or NotSupportedException
            or Microsoft.Data.Sqlite.SqliteException)
        {
            PersistentHistoryExportText = IsEnglishLanguage
                ? $"EXPORT FAILED · {exception.GetType().Name}"
                : $"导出失败 · {exception.GetType().Name}";
        }
        catch (OperationCanceledException) when (_samplingCancellation.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    [RelayCommand]
    private async Task CheckAndRepairHistoryDatabaseAsync()
    {
        if (HistoryMaintenanceBusy)
        {
            return;
        }

        HistoryMaintenanceBusy = true;
        HistoryMaintenanceState = "CHECKING";
        HistoryMaintenanceDetail = _persistentHistoryStore.FilePath;
        try
        {
            var result = await _persistentHistoryStore
                .CheckAndRepairAsync(_samplingCancellation.Token)
                .ConfigureAwait(true);
            HistoryMaintenanceState = result.Rebuilt ? "RECOVERED" : "HEALTHY";
            HistoryMaintenanceDetail = result.PreservedDatabasePath ?? result.Diagnostic;
            if (result.Rebuilt)
            {
                _persistentHistoryStore.ConsumeLastRecovery();
                PersistentHistoryState = "RECOVERED";
                PersistentHistorySensors = Array.Empty<PersistentHistorySensorItemViewModel>();
                SelectedPersistentHistorySensor = null;
                PersistentHistoryTrendPoints = Array.Empty<Point>();
                _lastHistoryCatalogRefresh = DateTimeOffset.MinValue;
            }

            await RefreshPersistentHistoryViewAsync(refreshCatalog: true).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or NotSupportedException
            or Microsoft.Data.Sqlite.SqliteException)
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

    [RelayCommand]
    private async Task BackupHistoryDatabaseAsync()
    {
        if (HistoryMaintenanceBusy)
        {
            return;
        }

        HistoryMaintenanceBusy = true;
        HistoryMaintenanceState = "BACKING UP";
        try
        {
            var result = await _persistentHistoryStore
                .CreateBackupAsync(_samplingCancellation.Token)
                .ConfigureAwait(true);
            HistoryMaintenanceState = result.Created ? "BACKED UP" : "ERROR";
            HistoryMaintenanceDetail = result.BackupPath ?? result.Diagnostic ?? string.Empty;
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

    [RelayCommand]
    private async Task CreateConfigurationBackupAsync()
    {
        if (ConfigurationBackupBusy)
        {
            return;
        }

        ConfigurationBackupBusy = true;
        ConfigurationBackupState = "WORKING";
        ConfigurationBackupDetail = string.Empty;
        try
        {
            var backup = CaptureConfigurationBackup();
            var result = await Task.Run(() => _configurationBackupService.Create(backup))
                .ConfigureAwait(true);
            ConfigurationBackupState = result.Saved ? "SAVED" : "ERROR";
            ConfigurationBackupDetail = result.Path ?? result.Diagnostic ?? string.Empty;
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or NotSupportedException)
        {
            ConfigurationBackupState = "ERROR";
            ConfigurationBackupDetail = exception.GetType().Name;
        }
        finally
        {
            ConfigurationBackupBusy = false;
        }
    }

    [RelayCommand]
    private async Task RestoreLatestConfigurationBackupAsync()
    {
        if (ConfigurationBackupBusy)
        {
            return;
        }

        ConfigurationBackupBusy = true;
        ConfigurationBackupState = "WORKING";
        ConfigurationBackupDetail = string.Empty;
        try
        {
            var result = await Task.Run(_configurationBackupService.RestoreLatest)
                .ConfigureAwait(true);
            if (!result.Restored || result.Backup is null)
            {
                ConfigurationBackupState = "ERROR";
                ConfigurationBackupDetail = result.Diagnostic ?? string.Empty;
                return;
            }

            ApplyConfigurationBackup(result.Backup);
            ConfigurationBackupState = "RESTORED";
            ConfigurationBackupDetail = result.Path ?? string.Empty;
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or NotSupportedException)
        {
            ConfigurationBackupState = "ERROR";
            ConfigurationBackupDetail = exception.GetType().Name;
        }
        finally
        {
            ConfigurationBackupBusy = false;
        }
    }

    /// <summary>
    /// Called only after Settings has obtained a local path through Avalonia's
    /// user-visible file picker.  This keeps cross-device settings transfer
    /// explicit and never scans arbitrary folders at startup.
    /// </summary>
    public async Task ImportConfigurationBackupAsync(string? path)
    {
        if (ConfigurationBackupBusy)
        {
            return;
        }

        ConfigurationBackupBusy = true;
        ConfigurationBackupState = "WORKING";
        ConfigurationBackupDetail = string.Empty;
        try
        {
            var result = await Task.Run(() => _configurationBackupService.RestoreFromFile(path))
                .ConfigureAwait(true);
            if (!result.Restored || result.Backup is null)
            {
                ConfigurationBackupState = "ERROR";
                ConfigurationBackupDetail = result.Diagnostic ?? string.Empty;
                return;
            }

            var knownSensors = _snapshotHistory.LastOrDefault()?.Sensors
                .Select(static sensor => sensor.Id).ToHashSet(StringComparer.Ordinal)
                ?? new HashSet<string>(StringComparer.Ordinal);
            var portableBackup = result.Backup.PrepareForAnotherMachine(CaptureConfigurationBackup(), knownSensors);
            ApplyConfigurationBackup(portableBackup, preserveLocalIntegration: true);
            ConfigurationBackupState = "IMPORTED";
            ConfigurationBackupDetail = result.Path ?? string.Empty;
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or NotSupportedException)
        {
            ConfigurationBackupState = "ERROR";
            ConfigurationBackupDetail = exception.GetType().Name;
        }
        finally
        {
            ConfigurationBackupBusy = false;
        }
    }

    [RelayCommand]
    private void RestoreSafeConfigurationDefaults()
    {
        if (ConfigurationBackupBusy)
        {
            return;
        }

        // This command is user initiated from Settings. It resets only this
        // product's current-user preferences; hardware control remains absent.
        ApplyConfigurationBackup(new ConfigurationBackup(
            ConfigurationBackup.CurrentSchemaVersion,
            DateTimeOffset.UtcNow,
            DashboardUserPreferences.Default,
            SensorCatalogPreferences.Default,
            SensorAlertRuleSet.Default));
        ConfigurationBackupState = "RESET";
        ConfigurationBackupDetail = string.Empty;
    }

    [RelayCommand]
    private void SelectAlertRuleDirection(string? direction)
    {
        AlertRuleDirection = string.Equals(direction, "Below", StringComparison.Ordinal)
            ? "Below"
            : "Above";
    }

    [RelayCommand]
    private void SaveAlertRule()
    {
        var sensor = SelectedPersistentHistorySensor;
        if (sensor is null ||
            !TryParseFinite(AlertRuleWarningThreshold, out var warning) ||
            !TryParseFinite(AlertRuleCriticalThreshold, out var critical) ||
            !int.TryParse(AlertRuleDurationSeconds, NumberStyles.Integer, CultureInfo.InvariantCulture, out var duration) ||
            !TryParseFinite(AlertRuleRecoveryHysteresis, out var hysteresis))
        {
            AlertRuleEditorState = "INVALID";
            return;
        }

        _alertRules.TryGetValue(sensor.Id, out var existing);
        var candidate = new SensorAlertRule(
            sensor.Id,
            sensor.DisplayName,
            sensor.Unit,
            IsAlertRuleBelow ? SensorAlertDirection.Below : SensorAlertDirection.Above,
            warning,
            critical,
            duration,
            hysteresis,
            AlertRuleEnabled,
            existing?.MutedUntil);
        if (!SensorAlertRule.TryNormalize(candidate, out var normalized))
        {
            AlertRuleEditorState = "INVALID";
            return;
        }

        _alertRules[sensor.Id] = normalized;
        AlertRuleEditorState = "SAVED";
        SaveAlertRules();
        NotifyAlertRuleProperties();
    }

    [RelayCommand]
    private void DeleteAlertRule()
    {
        if (SelectedPersistentHistorySensor is null)
        {
            return;
        }

        _alertRules.Remove(SelectedPersistentHistorySensor.Id);
        AlertRuleEditorState = "DELETED";
        SaveAlertRules();
        LoadAlertRuleEditor(SelectedPersistentHistorySensor);
        AlertRuleEditorState = "DELETED";
        NotifyAlertRuleProperties();
    }

    [RelayCommand]
    private void MuteAlertRuleOneHour()
    {
        if (SelectedPersistentHistorySensor is null ||
            !_alertRules.TryGetValue(SelectedPersistentHistorySensor.Id, out var rule))
        {
            AlertRuleEditorState = "INVALID";
            return;
        }

        _alertRules[rule.SensorId] = rule with { MutedUntil = DateTimeOffset.UtcNow.AddHours(1) };
        AlertRuleEditorState = "MUTED";
        SaveAlertRules();
        NotifyAlertRuleProperties();
    }

    [RelayCommand]
    private void AcknowledgeActiveAlerts()
    {
        _sensorAlertEvaluator.AcknowledgeAll();
        AlertRuleEditorState = "ACKNOWLEDGED";
        AddAlertEvent(
            DateTimeOffset.UtcNow,
            "INFO",
            IsEnglishLanguage ? "Active custom alerts acknowledged." : "已确认当前自定义告警。");
    }

    [RelayCommand]
    private async Task ExportHistoryAsync()
    {
        if (_snapshotHistory.Count == 0)
        {
            CsvPreviewText = IsEnglishLanguage
                ? "No telemetry snapshots are available yet."
                : "当前还没有可导出的遥测快照。";
            CsvPreviewStatusText = IsEnglishLanguage ? "NO DATA" : "暂无数据";
            return;
        }

        CsvPreviewStatusText = IsEnglishLanguage ? "EXPORTING..." : "正在导出…";
        try
        {
            var result = await _historyExporter
                .ExportAsync(_snapshotHistory.ToArray())
                .ConfigureAwait(true);
            CsvPreviewText = IsEnglishLanguage
                ? $"CSV: {result.CsvPath}{Environment.NewLine}JSON: {result.JsonPath}"
                : $"CSV：{result.CsvPath}{Environment.NewLine}JSON：{result.JsonPath}";
            CsvPreviewStatusText = IsEnglishLanguage
                ? $"SAVED · RECENT {HistorySpanText} · {result.SnapshotCount} SNAPSHOTS · {result.ReadingCount} READINGS"
                : $"已保存 · 最近 {HistorySpanText} · {result.SnapshotCount} 个快照 · {result.ReadingCount} 条读数";
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or NotSupportedException)
        {
            CsvPreviewText = IsEnglishLanguage
                ? $"Export failed: {exception.GetType().Name}"
                : $"导出失败：{exception.GetType().Name}";
            CsvPreviewStatusText = IsEnglishLanguage ? "EXPORT FAILED" : "导出失败";
        }
    }

    [RelayCommand]
    private void PreviewDiagnosticReport()
    {
        var snapshots = _snapshotHistory.ToArray();
        var sensorCount = snapshots.LastOrDefault()?.Sensors.Count ?? 0;
        _pendingDiagnosticReport = new DiagnosticReportInput(
            snapshots,
            SelectedTelemetryMode,
            CurrentAlertState,
            AgentConnectionState,
            AgentIpcEnabled,
            _agentLogPath,
            SettingsPersistenceState,
            PersistentHistoryState,
            _runtimeSettings.SamplingInterval,
            _runtimeSettings.HistoryWindow,
            _localSensorAccessReadiness.Status,
            CpuTemperatureDiagnosticState);
        DiagnosticReportPreviewText = IsEnglishLanguage
            ? $"{snapshots.Length} recent snapshots · {sensorCount} sensors · Agent {AgentConnectionState}"
            : $"{snapshots.Length} 个近期快照 · {sensorCount} 项传感器 · Agent {AgentConnectionState}";
        IsDiagnosticReportPreviewOpen = true;
    }

    [RelayCommand]
    private void CancelDiagnosticReportPreview()
    {
        IsDiagnosticReportPreviewOpen = false;
        _pendingDiagnosticReport = null;
    }

    [RelayCommand]
    private async Task ExportDiagnosticReportAsync()
    {
        if (_pendingDiagnosticReport is not { } input)
        {
            return;
        }

        CancelDiagnosticReportPreview();
        DiagnosticReportStatusText = IsEnglishLanguage ? "EXPORTING..." : "正在导出…";
        try
        {
            var result = await _diagnosticReportExporter.ExportAsync(input).ConfigureAwait(true);
            DiagnosticReportStatusText = IsEnglishLanguage
                ? $"SAVED · {result.SnapshotCount} SNAPSHOTS · {result.SensorCount} SENSORS"
                : $"已保存 · {result.SnapshotCount} 个快照 · {result.SensorCount} 个传感器";
            DiagnosticReportDetailText = IsEnglishLanguage
                ? $"TEXT: {result.TextPath}{Environment.NewLine}JSON: {result.JsonPath}"
                : $"文本：{result.TextPath}{Environment.NewLine}JSON：{result.JsonPath}";
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or NotSupportedException)
        {
            DiagnosticReportStatusText = IsEnglishLanguage ? "EXPORT FAILED" : "导出失败";
            DiagnosticReportDetailText = exception.GetType().Name;
        }
    }

    [RelayCommand]
    private async Task ExportComparisonCaptureAsync()
    {
        var snapshot = _snapshotHistory.LastOrDefault();
        if (snapshot is null)
        {
            ComparisonCaptureStatusText = IsEnglishLanguage ? "NO SNAPSHOT" : "暂无快照";
            ComparisonCaptureDetailText = IsEnglishLanguage
                ? "Wait for a local snapshot before exporting a comparison capture."
                : "请等待本机快照到达后再导出对照采样。";
            return;
        }

        ComparisonCaptureStatusText = IsEnglishLanguage ? "EXPORTING..." : "正在导出…";
        ComparisonCaptureDetailText = string.Empty;
        try
        {
            var result = await _telemetryComparisonExporter.ExportAsync(
                snapshot,
                _runtimeSettings.SamplingInterval,
                _samplingCancellation.Token).ConfigureAwait(true);
            ComparisonCaptureStatusText = IsEnglishLanguage
                ? $"SAVED · {result.ReadingCount} ROWS · {result.AvailableReadingCount} AVAILABLE"
                : $"已保存 · {result.ReadingCount} 条 · {result.AvailableReadingCount} 条可用";
            ComparisonCaptureDetailText = IsEnglishLanguage
                ? $"CSV: {result.CsvPath}{Environment.NewLine}JSON: {result.JsonPath}{Environment.NewLine}REFERENCE TEMPLATE: {result.ReferenceTemplatePath}"
                : $"CSV：{result.CsvPath}{Environment.NewLine}JSON：{result.JsonPath}{Environment.NewLine}外部参考模板：{result.ReferenceTemplatePath}";
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or NotSupportedException)
        {
            ComparisonCaptureStatusText = IsEnglishLanguage ? "EXPORT FAILED" : "导出失败";
            ComparisonCaptureDetailText = exception.GetType().Name;
        }
    }

    public async Task ImportTelemetryReferenceAsync(string referenceTemplatePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(referenceTemplatePath);
        var snapshot = _snapshotHistory.LastOrDefault();
        if (snapshot is null)
        {
            ComparisonCaptureStatusText = IsEnglishLanguage ? "NO SNAPSHOT" : "暂无快照";
            ComparisonCaptureDetailText = IsEnglishLanguage
                ? "Wait for a local snapshot before importing an external reference."
                : "请等待本机快照到达后再导入外部参考值。";
            return;
        }

        ComparisonCaptureStatusText = IsEnglishLanguage ? "COMPARING..." : "正在对照…";
        ComparisonCaptureDetailText = string.Empty;
        try
        {
            var result = await _telemetryReferenceComparisonService.CompareAsync(
                snapshot,
                referenceTemplatePath,
                _samplingCancellation.Token).ConfigureAwait(true);
            ComparisonCaptureStatusText = IsEnglishLanguage
                ? $"COMPARED {result.ComparedCount} · MATCH {result.MatchCount} · VARIANCE {result.VarianceCount}"
                : $"已对照 {result.ComparedCount} 项 · 匹配 {result.MatchCount} · 偏差 {result.VarianceCount}";
            ComparisonCaptureDetailText = IsEnglishLanguage
                ? $"Skipped {result.SkippedCount}{Environment.NewLine}REPORT: {result.ReportPath}"
                : $"跳过 {result.SkippedCount} 项{Environment.NewLine}报告：{result.ReportPath}";
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or NotSupportedException
            or FormatException)
        {
            ComparisonCaptureStatusText = IsEnglishLanguage ? "COMPARISON FAILED" : "对照失败";
            ComparisonCaptureDetailText = exception.Message;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposeState, 1) != 0)
        {
            return;
        }

        DisposeMetricMotion();
        FlushQuickOverviewEnergyTracker();
        _fanPoll?.Stop();
        _fanPoll = null;
        _fanClient.Dispose();
        _systemResumeMonitor.Resumed -= OnSystemResumed;
        _systemResumeMonitor.Dispose();
        _samplingCancellation.Cancel();
        if (_localAgentPipeClient is not null)
        {
            _ = _localAgentPipeClient.DisposeAsync();
        }

        _localAgentHost?.Dispose();
        _ = _lifetimeTask.ContinueWith(
            async _ =>
            {
                try
                {
                    await _samplingCoordinator.DisposeProvidersWhenIdleAsync().ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    ApplicationRuntimeLog.Write("TelemetryShutdown", exception);
                }
                finally
                {
                    _samplingCancellation.Dispose();
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default).Unwrap();
        GC.SuppressFinalize(this);
    }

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

        CpuTrendPoints = ToTrendPoints(_cpuHistory);
        GpuTrendPoints = ToTrendPoints(_gpuHistory);
        CpuTemperatureTrendPoints = ToTrendPoints(_cpuTemperatureHistory, TelemetryVisualScales.TemperatureCelsiusMaximum);
        GpuTemperatureTrendPoints = ToTrendPoints(_gpuTemperatureHistory, TelemetryVisualScales.TemperatureCelsiusMaximum);
        MemoryTrendPoints = ToTrendPoints(_memoryHistory);
        StorageActivityTrendPoints = ToTrendPoints(_storageActivityHistory);
        UpdateLiveLoadTrendPoints();
        RecordQuickOverviewEnergySample(
            snapshot.CapturedAt,
            CurrentSnapshotValue(snapshot, _activeCpuPowerSensorId),
            CurrentSnapshotValue(snapshot, _activeGpuPowerSensorId));
        UpdateStorageTrendPoints();
        UpdateNetworkTrendPoints();
        HistorySampleCountText = $"{_historySamples.Count} / {MaximumLiveLoadSamples} POINTS";
        HistorySpanText = FormatHistorySpan();
        EvaluateAlerts(snapshot);
        NotifyReadingDisplayProperties();
    }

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
            // to the thread pool so initialization and writes can never stall the UI thread.
            var result = await Task.Run(
                    () => _persistentHistoryStore.AppendSnapshotAsync(
                        snapshot,
                        favoriteSnapshot,
                        _samplingCancellation.Token),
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
                var catalog = await _persistentHistoryStore
                    .ListSensorsAsync(cancellationToken: _samplingCancellation.Token)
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
            var points = await _persistentHistoryStore
                .ReadSeriesAsync(selected.Id, from, to, cancellationToken: _samplingCancellation.Token)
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

    private void ApplySystemInventory(SystemInventorySnapshot inventory)
    {
        _latestSystemInventory = inventory;
        LocalOperatingSystemText =
            $"{inventory.OperatingSystem.Description} · {inventory.OperatingSystem.Version}";
        var archLabel = inventory.OperatingSystem.OperatingSystemArchitecture.ToString().Equals("X64", StringComparison.OrdinalIgnoreCase)
            ? (IsEnglishLanguage ? "64-bit OS" : "64 位系统")
            : inventory.OperatingSystem.OperatingSystemArchitecture.ToString();
        var biosSuffix = !string.IsNullOrWhiteSpace(_fanControlReadiness.BiosVersion) &&
                         !_fanControlReadiness.BiosVersion.Equals("UNKNOWN", StringComparison.OrdinalIgnoreCase)
            ? $" · BIOS {_fanControlReadiness.BiosVersion}"
            : string.Empty;
        LocalArchitectureText = $"{archLabel}{biosSuffix}";
        LocalMachineText = JoinAvailableValues(
            inventory.Machine.Manufacturer,
            inventory.Machine.ManufacturerStatus,
            inventory.Machine.Model,
            inventory.Machine.ModelStatus);
        LocalProcessorText = IsEnglishLanguage
            ? $"{FormatInventoryValue(inventory.Processor.Model, inventory.Processor.ModelStatus)} · {inventory.Processor.LogicalProcessorCount} LOGICAL"
            : $"{FormatInventoryValue(inventory.Processor.Model, inventory.Processor.ModelStatus)} · {inventory.Processor.LogicalProcessorCount} 逻辑线程";
        LocalMemoryText = inventory.Memory.Status.IsAvailable
            ? FormatBytes(inventory.Memory.TotalPhysicalBytes!.Value)
            : inventory.Memory.Status.State.ToString().ToUpperInvariant();
        LocalFixedDrives = inventory.FixedDrives
            .Select(drive =>
            {
                var total = Math.Max(1d, drive.TotalBytes);
                var usedBytes = Math.Max(0L, drive.TotalBytes - drive.AvailableBytes);
                var usedPct = Math.Clamp(usedBytes * 100d / total, 0d, 100d);
                var freePct = 100d - usedPct;
                return new SystemDriveItemViewModel(
                    drive.Name,
                    FormatBytes((ulong)drive.TotalBytes),
                    IsEnglishLanguage
                        ? $"{FormatBytes((ulong)drive.AvailableBytes)} FREE"
                        : $"可用 {FormatBytes((ulong)drive.AvailableBytes)}",
                    usedPct,
                    $"{FormatBytes((ulong)usedBytes)} / {FormatBytes((ulong)drive.TotalBytes)} ({usedPct:0.0}%)",
                    freePct < 15d,
                    freePct < 8d);
            })
            .ToArray();
        LocalNetworkAdapters = inventory.ActiveNetworkAdapters
            .Select(static adapter => new SystemNetworkItemViewModel(
                adapter.Name,
                adapter.State.ToString().ToUpperInvariant(),
                FormatLinkSpeed(adapter.SpeedBitsPerSecond)))
            .ToArray();
        RefreshHardwareGroups(inventory);
        LocalInventoryCapturedText = inventory.CapturedAt
            .ToLocalTime()
            .ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        LocalInventoryStatusText = "AVAILABLE";
    }

    private void RefreshHardwareGroups(SystemInventorySnapshot inventory)
    {
        var selectedCategory = SelectedHardwareGroup?.Category ?? HardwareInventoryCategory.Processor;
        var groups = CreateHardwareGroups(inventory);
        LocalHardwareGroups = groups;
        SelectedHardwareGroup = groups.FirstOrDefault(group => group.Category == selectedCategory) ?? groups.FirstOrDefault();
    }

    private IReadOnlyList<SystemHardwareGroupViewModel> CreateHardwareGroups(
        SystemInventorySnapshot inventory)
    {
        var entries = inventory.DetailedHardware.ToList();
        if (!entries.Any(static entry => entry.Category == HardwareInventoryCategory.Processor) &&
            inventory.Processor.ModelStatus.IsAvailable && inventory.Processor.Model is not null)
        {
            entries.Add(new HardwareInventoryEntry(
                HardwareInventoryCategory.Processor,
                inventory.Processor.Model,
                IsEnglishLanguage
                    ? $"{inventory.Processor.LogicalProcessorCount} logical processors"
                    : $"{inventory.Processor.LogicalProcessorCount} 个逻辑处理器"));
        }

        if (!entries.Any(static entry => entry.Category == HardwareInventoryCategory.Memory) &&
            inventory.Memory.Status.IsAvailable && inventory.Memory.TotalPhysicalBytes is { } totalMemory)
        {
            entries.Add(new HardwareInventoryEntry(
                HardwareInventoryCategory.Memory,
                FormatBytes(totalMemory),
                IsEnglishLanguage ? "Installed physical memory" : "已安装物理内存"));
        }

        if (!entries.Any(static entry => entry.Category == HardwareInventoryCategory.Storage))
        {
            foreach (var drive in inventory.FixedDrives)
            {
                entries.Add(new HardwareInventoryEntry(
                    HardwareInventoryCategory.Storage,
                    IsEnglishLanguage ? $"Volume {drive.Name}" : $"卷 {drive.Name}",
                    IsEnglishLanguage
                        ? $"{FormatBytes((ulong)drive.TotalBytes)} · {FormatBytes((ulong)drive.AvailableBytes)} available"
                        : $"{FormatBytes((ulong)drive.TotalBytes)} · 可用 {FormatBytes((ulong)drive.AvailableBytes)}"));
            }
        }

        foreach (var adapter in inventory.ActiveNetworkAdapters)
        {
            if (entries.Any(entry => entry.Category == HardwareInventoryCategory.Network &&
                string.Equals(entry.Name, adapter.Name, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            entries.Add(new HardwareInventoryEntry(
                HardwareInventoryCategory.Network,
                adapter.Name,
                $"{adapter.State.ToString().ToUpperInvariant()} · {FormatLinkSpeed(adapter.SpeedBitsPerSecond)}"));
        }

        // Filter noisy Windows WAN Miniport / Kernel Debug virtual adapters when real network adapters exist
        var hasRealNetworkAdapters = entries.Any(static entry =>
            entry.Category == HardwareInventoryCategory.Network &&
            !IsVirtualNoiseNetworkAdapter(entry.Name));

        var groups = new List<SystemHardwareGroupViewModel>();
        foreach (var category in Enum.GetValues<HardwareInventoryCategory>())
        {
            var items = entries
                .Where(entry => entry.Category == category)
                .Where(entry => category != HardwareInventoryCategory.Network || !hasRealNetworkAdapters || !IsVirtualNoiseNetworkAdapter(entry.Name))
                .Select(entry => new SystemHardwareDetailItemViewModel(
                    entry.Name,
                    NormalizeAndLocalizeHardwareDetail(entry.Detail),
                    false,
                    IsEnglishLanguage ? "Specification" : "规格"))
                .ToArray();
            if (items.Length == 0)
            {
                // Desktops without a battery or Bluetooth need not clutter the primary hardware directory with [0]
                if (category is HardwareInventoryCategory.Battery or HardwareInventoryCategory.Bluetooth)
                {
                    continue;
                }

                items =
                [
                    new SystemHardwareDetailItemViewModel(
                        IsEnglishLanguage ? "Not detected or not exposed" : "未检测到或系统未暴露",
                        null,
                        true),
                ];
            }

            groups.Add(new SystemHardwareGroupViewModel(HardwareCategoryText(category), items, category));
        }

        return groups;
    }

    private static bool IsVirtualNoiseNetworkAdapter(string name) =>
        name.Contains("WAN Miniport", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Kernel Debug", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("RAS Async", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Teredo", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("6to4", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("IP-HTTPS", StringComparison.OrdinalIgnoreCase);

    private string? NormalizeAndLocalizeHardwareDetail(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail))
        {
            return detail;
        }

        var normalized = detail
            .Replace("Vendor: GenuineIntel", "Vendor: Intel (GenuineIntel)", StringComparison.Ordinal)
            .Replace("Vendor: AuthenticAMD", "Vendor: AMD (AuthenticAMD)", StringComparison.Ordinal)
            .Replace("Socket: U3E1", "Socket: LGA1200 (U3E1)", StringComparison.Ordinal);

        return LocalizeHardwareDetail(normalized);
    }

    private string? LocalizeHardwareDetail(string? detail)
    {
        if (IsEnglishLanguage || string.IsNullOrWhiteSpace(detail)) return detail;
        return detail
            .Replace("Vendor: ", "厂商：", StringComparison.Ordinal)
            .Replace("VRAM: ", "显存容量：", StringComparison.Ordinal)
            .Replace("Driver date: ", "驱动日期：", StringComparison.Ordinal)
            .Replace("Role: Virtual display", "角色：虚拟显示驱动", StringComparison.Ordinal)
            .Replace("Output: Standby", "输出：待机", StringComparison.Ordinal)
            .Replace("Screen size: ", "屏幕尺寸：", StringComparison.Ordinal)
            .Replace("Manufactured: ", "生产周期：", StringComparison.Ordinal)
            .Replace("Bus: ", "总线协议：", StringComparison.Ordinal)
            .Replace("Volumes: ", "挂载分区：", StringComparison.Ordinal)
            .Replace("Health: Healthy", "健康状态：良好", StringComparison.Ordinal)
            .Replace("Health: Warning", "健康状态：警告", StringComparison.Ordinal)
            .Replace("Health: Unhealthy", "健康状态：异常", StringComparison.Ordinal)
            .Replace("Power-on hours: ", "通电时长：", StringComparison.Ordinal)
            .Replace("BIOS date: ", "BIOS 日期：", StringComparison.Ordinal)
            .Replace("SMBIOS: ", "SMBIOS 版本：", StringComparison.Ordinal)
            .Replace("Slots: ", "插槽占用：", StringComparison.Ordinal)
            .Replace("Form factor: ", "封装规格：", StringComparison.Ordinal)
            .Replace("Rated speed: ", "标称速率：", StringComparison.Ordinal)
            .Replace("Voltage: ", "工作电压：", StringComparison.Ordinal)
            .Replace("Board max: ", "主板最大支持：", StringComparison.Ordinal)
            .Replace("Virtualization: Enabled", "虚拟化：已开启", StringComparison.Ordinal)
            .Replace("Virtualization: Disabled", "虚拟化：未开启", StringComparison.Ordinal)
            .Replace("Connection: ", "连接名称：", StringComparison.Ordinal)
            .Replace("Adapter type: ", "适配器类型：", StringComparison.Ordinal)
            .Replace("Link speed: ", "链路速率：", StringComparison.Ordinal)
            .Replace("Status: Enabled", "状态：已启用", StringComparison.Ordinal)
            .Replace("Status: Disabled", "状态：已禁用", StringComparison.Ordinal)
            .Replace("Status: Unknown", "状态：未知", StringComparison.Ordinal)
            .Replace("Cores: ", "核心数：", StringComparison.Ordinal)
            .Replace("Threads: ", "线程数：", StringComparison.Ordinal)
            .Replace("Status: ", "状态：", StringComparison.Ordinal)
            .Replace("Interface: ", "接口：", StringComparison.Ordinal)
            .Replace("Media type: ", "介质类型：", StringComparison.Ordinal)
            .Replace("Partitions: ", "分区数：", StringComparison.Ordinal)
            .Replace("Refresh rate: ", "刷新率：", StringComparison.Ordinal)
            .Replace("Output: ", "输出：", StringComparison.Ordinal)
            .Replace("Socket: ", "插槽：", StringComparison.Ordinal)
            .Replace("Board version: ", "主板版本：", StringComparison.Ordinal)
            .Replace("Slot: ", "槽位：", StringComparison.Ordinal)
            .Replace("Bank: ", "通道：", StringComparison.Ordinal)
            .Replace("Driver: ", "驱动版本：", StringComparison.Ordinal)
            .Replace("Output ", "输出 ", StringComparison.Ordinal)
            .Replace("Firmware: ", "固件版本：", StringComparison.Ordinal)
            .Replace("Manufactured ", "生产于 ", StringComparison.Ordinal)
            .Replace(", week ", " 年第 ", StringComparison.Ordinal)
            .Replace(" partitions", " 个分区", StringComparison.Ordinal)
            .Replace(" cores", " 核心", StringComparison.Ordinal)
            .Replace(" threads", " 线程", StringComparison.Ordinal)
            .Replace(" MHz max", " MHz 最大频率", StringComparison.Ordinal)
            .Replace("Max frequency: ", "基准频率：", StringComparison.Ordinal)
            .Replace("Capacity: ", "容量：", StringComparison.Ordinal)
            .Replace("Memory type: ", "内存类型：", StringComparison.Ordinal)
            .Replace("Configured speed: ", "运行频率：", StringComparison.Ordinal)
            .Replace("Rated ", "标称 ", StringComparison.Ordinal)
            .Replace("Fixed drive", "固定磁盘", StringComparison.Ordinal)
            .Replace("state unavailable", "状态不可用", StringComparison.Ordinal)
            .Replace("disabled", "已禁用", StringComparison.Ordinal)
            .Replace("enabled", "已启用", StringComparison.Ordinal);
    }

    private string HardwareCategoryText(HardwareInventoryCategory category) => category switch
    {
        HardwareInventoryCategory.Processor => Text.Get("HardwareProcessor"),
        HardwareInventoryCategory.Motherboard => Text.Get("HardwareMotherboard"),
        HardwareInventoryCategory.Memory => Text.Get("HardwareMemory"),
        HardwareInventoryCategory.Graphics => Text.Get("HardwareGraphics"),
        HardwareInventoryCategory.Display => Text.Get("HardwareDisplay"),
        HardwareInventoryCategory.Storage => Text.Get("HardwareStorage"),
        HardwareInventoryCategory.Audio => Text.Get("HardwareAudio"),
        HardwareInventoryCategory.Network => Text.Get("HardwareNetwork"),
        HardwareInventoryCategory.Battery => Text.Get("HardwareBattery"),
        HardwareInventoryCategory.Keyboard => Text.Get("HardwareKeyboard"),
        HardwareInventoryCategory.PointingDevice => Text.Get("HardwarePointing"),
        HardwareInventoryCategory.Bluetooth => Text.Get("HardwareBluetooth"),
        HardwareInventoryCategory.UsbController => Text.Get("HardwareUsb"),
        _ => category.ToString(),
    };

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

    private static void UpdateTrend(Queue<double> history, double value, int capacity)
    {
        EnqueueCapped(history, value, capacity);
    }

    private static IList<Point> ToTrendPoints(IEnumerable<double> values, double maximum = 100d)
    {
        var samples = values.ToArray();
        var denominator = Math.Max(1, samples.Length - 1);
        var safeMaximum = double.IsFinite(maximum) && maximum > 0 ? maximum : 100d;

        return GetTrendSampleIndices(samples)
            .Select(index => new Point(
                index * (1000d / denominator),
                210d - (Math.Clamp(samples[index] / safeMaximum, 0d, 1d) * 200d)))
            .ToArray();
    }

    private void UpdateLiveLoadTrendPoints()
    {
        // Hover inspection freezes the rendered time window. Telemetry continues
        // to accumulate in the background, but the sample under the crosshair
        // cannot slide to a different timestamp while the user is reading it.
        if (IsLiveLoadHoverActive)
        {
            return;
        }

        var samples = TakeLiveLoadHistorySamples().ToArray();
        UpdateQuickOverviewTrendTicks(samples);
        var timestamps = samples.Select(static sample => sample.CapturedAt).ToArray();
        _liveLoadRenderedSamples = samples;
        _liveLoadRenderedTimestamps = timestamps;
        var startsSegment = samples.Select(static sample => sample.StartsSegment).ToArray();
        var cpu = samples.Select(static sample => sample.CpuUtilization).ToArray();
        var gpu = samples.Select(static sample => sample.GpuUtilization).ToArray();
        var memory = samples.Select(static sample => sample.MemoryUtilization).ToArray();
        var storage = samples.Select(static sample => sample.StorageActivity).ToArray();
        _liveLoadRenderIndices = LiveLoadChartProjector.SelectRenderIndices(
            new IReadOnlyList<double?>[] { cpu, gpu, memory, storage });
        LiveCpuTrendPoints = LiveLoadChartProjector.ToTimedPercentPoints(cpu, timestamps, startsSegment, _liveLoadRenderIndices, LiveLoadWindow);
        LiveGpuTrendPoints = LiveLoadChartProjector.ToTimedPercentPoints(gpu, timestamps, startsSegment, _liveLoadRenderIndices, LiveLoadWindow);
        LiveMemoryTrendPoints = LiveLoadChartProjector.ToTimedPercentPoints(memory, timestamps, startsSegment, _liveLoadRenderIndices, LiveLoadWindow);
        LiveStorageActivityTrendPoints = LiveLoadChartProjector.ToTimedPercentPoints(storage, timestamps, startsSegment, _liveLoadRenderIndices, LiveLoadWindow);
        OnPropertyChanged(nameof(QuickOverviewTrendStartText));
        OnPropertyChanged(nameof(QuickOverviewTrendEndText));
        OnPropertyChanged(nameof(QuickOverviewTrendCoverageText));
        OnPropertyChanged(nameof(IsQuickOverviewTrendCoverageVisible));
        OnPropertyChanged(nameof(QuickOverviewTrendUncollectedWidth));
        OnPropertyChanged(nameof(QuickOverviewTrendTick0Text));
        OnPropertyChanged(nameof(QuickOverviewTrendTick1Text));
        OnPropertyChanged(nameof(QuickOverviewTrendTick2Text));
        OnPropertyChanged(nameof(QuickOverviewTrendTick3Text));
        OnPropertyChanged(nameof(QuickOverviewTrendTick4Text));
        OnPropertyChanged(nameof(QuickOverviewTrendTick5Text));
    }

    /// <summary>
    /// Updates the chart overlay from a normalized pointer position. The visible
    /// line may be downsampled, but this method reads the un-reduced live buffer
    /// so the hover card always describes a real captured sample.
    /// </summary>
    public void UpdateLiveLoadHover(double normalizedX, double normalizedY)
    {
        if (IsLiveLoadHoverLocked)
        {
            return;
        }

        var historySamples = _liveLoadRenderedSamples;
        if (historySamples.Length == 0 || _liveLoadRenderIndices.Count == 0)
        {
            ClearLiveLoadHover();
            return;
        }

        // The chart and hover now share one set of rendered snapshot columns.
        // This prevents a CPU history index from being used to infer a different
        // sensor's timestamp when a sensor temporarily has no reading.
        var timestamps = _liveLoadRenderedTimestamps;
        var column = LiveLoadChartProjector.SelectRenderColumn(normalizedX, timestamps, _liveLoadRenderIndices, LiveLoadWindow);
        var sampleIndex = _liveLoadRenderIndices[column];
        var snappedX = LiveLoadChartProjector.ToChartX(timestamps[sampleIndex], timestamps[^1], LiveLoadWindow);
        var cursorY = Math.Clamp(normalizedY, 0d, 1d) * 220d;

        if (IsLiveLoadHoverActive && column == _liveLoadHoverColumn)
        {
            UpdateLiveLoadHoverCursor(cursorY);
            return;
        }

        _liveLoadHoverColumn = column;

        LiveLoadHoverX = snappedX;
        UpdateLiveLoadHoverCursor(cursorY);
        var sample = historySamples[sampleIndex];
        LiveLoadHoverCpuText = FormatHoverPercent(sample.CpuUtilization);
        LiveLoadHoverGpuText = FormatHoverPercent(sample.GpuUtilization);
        LiveLoadHoverMemoryText = FormatHoverPercent(sample.MemoryUtilization);
        LiveLoadHoverStorageText = FormatHoverPercent(sample.StorageActivity);
        LiveLoadHoverReadText = FormatHoverRate(sample.StorageReadBytesPerSecond);
        LiveLoadHoverWriteText = FormatHoverRate(sample.StorageWriteBytesPerSecond);
        LiveLoadHoverReceiveText = FormatHoverRate(sample.NetworkReceiveBytesPerSecond);
        LiveLoadHoverTransmitText = FormatHoverRate(sample.NetworkTransmitBytesPerSecond);
        LiveLoadHoverCpuY = ToChartY(sample.CpuUtilization);
        LiveLoadHoverGpuY = ToChartY(sample.GpuUtilization);
        LiveLoadHoverMemoryY = ToChartY(sample.MemoryUtilization);
        LiveLoadHoverStorageY = ToChartY(sample.StorageActivity);
        LiveLoadHoverTimeText = sample.CapturedAt.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        IsLiveLoadHoverActive = true;
        NotifyLiveLoadHoverGeometry();
    }

    public void ToggleLiveLoadHoverLock()
    {
        if (IsLiveLoadHoverActive)
        {
            IsLiveLoadHoverLocked = !IsLiveLoadHoverLocked;
        }
    }

    public void ClearLiveLoadHover()
    {
        if (IsLiveLoadHoverLocked)
        {
            return;
        }

        IsLiveLoadHoverActive = false;
        _liveLoadHoverColumn = -1;
        UpdateLiveLoadTrendPoints();
    }

    public void DismissLiveLoadHover()
    {
        IsLiveLoadHoverLocked = false;
        ClearLiveLoadHover();
    }

    private void UpdateLiveLoadHoverCursor(double cursorY)
    {
        LiveLoadHoverY = cursorY;
        LiveLoadHoverValueText = $"{Math.Clamp((210d - cursorY) / 2d, 0d, 100d):0.0}%";
        OnPropertyChanged(nameof(LiveLoadHoverHorizontalStart));
        OnPropertyChanged(nameof(LiveLoadHoverHorizontalEnd));
    }

    private IEnumerable<HistorySample> TakeLiveLoadHistorySamples()
    {
        if (_historySamples.Count == 0)
        {
            return [];
        }

        var end = (_lastHistorySample ?? _historySamples.Last()).CapturedAt;
        return _historySamples.SkipWhile(sample => end - sample.CapturedAt > LiveLoadWindow);
    }

    private TimeSpan LiveLoadWindow => TimeSpan.FromMinutes(
        int.TryParse(SelectedLiveLoadRange, CultureInfo.InvariantCulture, out var minutes) ? minutes : 5);

    private string FormatHoverRate(double? value) => value is null ? "--" : FormatDataRate(value.Value);

    private static string FormatHoverPercent(double? value) => value is null ? "--" : $"{value.Value:0.0}%";

    private static double ToChartY(double? value) => value is null
        ? -20d
        : 210d - (Math.Clamp(value.Value, 0d, 100d) * 2d);

    private static double MarkerTop(double chartY) => chartY is < 0d or > 220d
        ? -20d
        : Math.Clamp(chartY - 4d, 0d, 212d);

    private void NotifyLiveLoadHoverGeometry()
    {
        OnPropertyChanged(nameof(LiveLoadHoverMarkerLeft));
        OnPropertyChanged(nameof(LiveLoadHoverHorizontalStart));
        OnPropertyChanged(nameof(LiveLoadHoverHorizontalEnd));
        OnPropertyChanged(nameof(LiveLoadHoverVerticalStart));
        OnPropertyChanged(nameof(LiveLoadHoverVerticalEnd));
        OnPropertyChanged(nameof(IsLiveLoadHoverOnRightHalf));
        OnPropertyChanged(nameof(LiveLoadHoverTooltipX));
        OnPropertyChanged(nameof(LiveLoadHoverTooltipY));
        OnPropertyChanged(nameof(LiveLoadHoverCpuMarkerTop));
        OnPropertyChanged(nameof(LiveLoadHoverGpuMarkerTop));
        OnPropertyChanged(nameof(LiveLoadHoverMemoryMarkerTop));
        OnPropertyChanged(nameof(LiveLoadHoverStorageMarkerTop));
    }

    private int LiveLoadRangeCapacity
    {
        get
        {
            var visualInterval = TimeSpan.FromTicks(Math.Max(
                _runtimeSettings.SamplingInterval.Ticks,
                MinimumVisualRefreshInterval.Ticks));
            return Math.Clamp(
                (int)Math.Ceiling(LiveLoadWindow.TotalSeconds / visualInterval.TotalSeconds),
                1,
                10_000);
        }
    }

    private int RetainedHistoryCapacity => Math.Max(_runtimeSettings.HistoryCapacity, LiveLoadRangeCapacity);

    private void UpdateNetworkTrendPoints()
    {
        var peak = Math.Max(
            _networkReceiveHistory.DefaultIfEmpty(0d).Max(),
            _networkTransmitHistory.DefaultIfEmpty(0d).Max());
        NetworkReceiveTrendPoints = ToRateTrendPoints(_networkReceiveHistory, peak);
        NetworkTransmitTrendPoints = ToRateTrendPoints(_networkTransmitHistory, peak);
        NetworkTrendScaleText = string.Format(
            CultureInfo.CurrentCulture,
            Text.Get("NetworkAutoScale"),
            peak > 0d ? FormatDataRate(peak) : "--");
    }

    private void UpdateStorageTrendPoints()
    {
        var peak = Math.Max(
            _storageReadHistory.DefaultIfEmpty(0d).Max(),
            _storageWriteHistory.DefaultIfEmpty(0d).Max());
        StorageReadTrendPoints = ToRateTrendPoints(_storageReadHistory, peak);
        StorageWriteTrendPoints = ToRateTrendPoints(_storageWriteHistory, peak);
        StorageTrendScaleText = string.Format(
            CultureInfo.CurrentCulture,
            Text.Get("NetworkAutoScale"),
            peak > 0d ? FormatDataRate(peak) : "--");
    }

    private static IList<Point> ToRateTrendPoints(IEnumerable<double> values, double peak)
    {
        var samples = values.ToArray();
        var denominator = Math.Max(1, samples.Length - 1);
        var scale = Math.Max(1d, peak);

        return GetTrendSampleIndices(samples)
            .Select(index => new Point(
                index * (1000d / denominator),
                68d - (Math.Clamp(samples[index] / scale, 0d, 1d) * 64d)))
            .ToArray();
    }

    private static IReadOnlyList<int> GetTrendSampleIndices(IReadOnlyList<double> samples)
    {
        if (samples.Count <= MaximumRenderedTrendPoints)
        {
            return Enumerable.Range(0, samples.Count).ToArray();
        }

        // Preserve extrema in chronological order.  This makes short peaks
        // visible after downsampling instead of averaging them away, while
        // keeping the line legible at a 250 ms acquisition cadence.
        var bucketCount = Math.Max(1, (MaximumRenderedTrendPoints - 2) / 2);
        var interiorSampleCount = samples.Count - 2;
        var indices = new List<int>(MaximumRenderedTrendPoints) { 0 };

        for (var bucket = 0; bucket < bucketCount; bucket++)
        {
            var start = 1 + (int)Math.Floor(bucket * interiorSampleCount / (double)bucketCount);
            var endExclusive = Math.Min(
                samples.Count - 1,
                1 + (int)Math.Floor((bucket + 1) * interiorSampleCount / (double)bucketCount));

            if (start >= endExclusive)
            {
                continue;
            }

            var minimumIndex = start;
            var maximumIndex = start;
            for (var index = start + 1; index < endExclusive; index++)
            {
                if (samples[index] < samples[minimumIndex])
                {
                    minimumIndex = index;
                }

                if (samples[index] > samples[maximumIndex])
                {
                    maximumIndex = index;
                }
            }

            if (minimumIndex == maximumIndex)
            {
                indices.Add(minimumIndex);
            }
            else if (minimumIndex < maximumIndex)
            {
                indices.Add(minimumIndex);
                indices.Add(maximumIndex);
            }
            else
            {
                indices.Add(maximumIndex);
                indices.Add(minimumIndex);
            }
        }

        indices.Add(samples.Count - 1);
        return indices;
    }

    private static TimeSpan PersistentHistoryRange(string range) => range switch
    {
        "15M" => TimeSpan.FromMinutes(15),
        "24H" => TimeSpan.FromHours(24),
        "7D" => TimeSpan.FromDays(7),
        "30D" => TimeSpan.FromDays(30),
        _ => TimeSpan.FromHours(1),
    };

    private static IList<Point> ToPersistentHistoryPoints(
        IReadOnlyList<TelemetryHistoryPoint> points,
        DateTimeOffset from,
        DateTimeOffset to,
        out double? minimum,
        out double? maximum)
    {
        if (points.Count == 0)
        {
            minimum = null;
            maximum = null;
            return Array.Empty<Point>();
        }

        // Long ranges keep an hourly average as the line value, while these
        // readouts use the real rollup envelope so short spikes remain visible.
        minimum = points.Min(static point => point.DisplayMinimum);
        maximum = points.Max(static point => point.DisplayMaximum);
        var lower = minimum.Value;
        var upper = maximum.Value;
        var spread = upper - lower;
        if (spread < 0.000_001d)
        {
            var padding = Math.Max(1d, Math.Abs(upper) * 0.05d);
            lower -= padding;
            upper += padding;
            spread = upper - lower;
        }
        else
        {
            var padding = spread * 0.05d;
            lower -= padding;
            upper += padding;
            spread = upper - lower;
        }

        var totalMilliseconds = Math.Max(1d, (to - from).TotalMilliseconds);
        return points.Select(point => new Point(
                Math.Clamp((point.CapturedAt - from).TotalMilliseconds / totalMilliseconds, 0d, 1d) * 1000d,
                210d - (Math.Clamp((point.Value - lower) / spread, 0d, 1d) * 200d)))
            .ToArray();
    }

    private static string FormatPersistentHistoryValue(double value, string unit) =>
        $"{value.ToString("0.###", CultureInfo.InvariantCulture)} {unit}";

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
            builtInAlerts.Add(new BuiltInAlert("temperature-critical", "CRITICAL", Text.Get("AlertCriticalTemperature")));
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
            builtInAlerts.Add(new BuiltInAlert("chassis-fan-stopped", "CRITICAL", Text.Get("AlertCriticalFanStopped")));
        }

        if (IsCurrentReading(_activeCpuTemperatureSensorId) && CpuTemperature is >= 80 and < 90 ||
            IsCurrentReading(_activeGpuTemperatureSensorId) && GpuTemperature is >= 80 and < 90)
        {
            builtInAlerts.Add(new BuiltInAlert("temperature-warning", "WARNING", Text.Get("AlertWarningTemperature")));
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

        var signature = $"{state}|{summary}|{builtInSignature}";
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

        if (message.Contains("unavailable", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("不可用", StringComparison.Ordinal))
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
        return IsEnglishLanguage
            ? $"{transition.DisplayName} entered {transition.CurrentSeverity.ToString().ToUpperInvariant()} at {value}."
            : $"{transition.DisplayName} 在 {value} 时进入{(transition.CurrentSeverity == SensorAlertSeverity.Critical ? "严重" : "警告")}状态。";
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

    private async Task PersistAlertEventAsync(TelemetryAlertEvent alertEvent)
    {
        try
        {
            await _persistentHistoryStore
                .AppendAlertEventAsync(alertEvent, _samplingCancellation.Token)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or NotSupportedException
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
            var events = await _persistentHistoryStore
                .ReadAlertEventsAsync(RecentEventCapacity, _samplingCancellation.Token)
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
            _gameHudProfiles);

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
        if (!preserveLocalIntegration && _startupRegistrationService.IsSupported)
        {
            var startup = _startupRegistrationService.SetEnabled(preferences.StartWithWindowsEnabled);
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
