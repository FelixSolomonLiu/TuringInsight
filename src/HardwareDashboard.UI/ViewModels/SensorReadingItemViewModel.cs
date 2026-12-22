using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using HardwareDashboard.Domain;

namespace HardwareDashboard.UI.ViewModels;

public sealed partial class SensorReadingItemViewModel : ObservableObject
{
    private string _baseSearchIndex;
    private readonly SensorUnit _unit;
    private readonly string _deviceId;
    private bool _isEnglish;

    private SensorReadingItemViewModel(
        string deviceKind,
        string deviceName,
        string sensorKind,
        string sensorName,
        string valueText,
        string unitText,
        string quality,
        string provider,
        string sampledAtText,
        string id,
        string sourceDetail,
        string searchIndex,
        bool isFavorite,
        string aliasText,
        SensorUnit unit,
        string deviceId)
    {
        DeviceKind = deviceKind;
        DeviceName = deviceName;
        SensorKind = sensorKind;
        SensorName = sensorName;
        _valueText = valueText;
        UnitText = unitText;
        _quality = quality;
        Provider = provider;
        _sampledAtText = sampledAtText;
        Id = id;
        _sourceDetail = sourceDetail;
        _baseSearchIndex = searchIndex;
        _isFavorite = isFavorite;
        _aliasText = aliasText;
        _unit = unit;
        _deviceId = deviceId;
    }

    public string DeviceKind { get; }
    public string DeviceName { get; }
    public string SensorKind { get; }
    public string SensorName { get; }
    public string UnitText { get; }
    public string Provider { get; }
    public string Id { get; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ValueWithUnitText))]
    private string _valueText;
    [ObservableProperty] private string _sampledAtText;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SearchIndex), nameof(LocalizedSourceDetail))]
    private string _sourceDetail;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGood), nameof(IsProblem), nameof(IsEstimated), nameof(IsStale), nameof(IsUnavailable), nameof(IsError), nameof(IsWarningQuality), nameof(IsErrorQuality), nameof(QualityDisplayText))]
    private string _quality;
    public bool IsGood => Quality == "GOOD";
    public bool IsProblem => IsStale || IsUnavailable || IsError;
    public bool IsEstimated => Quality == "ESTIMATED";
    public bool IsStale => Quality == "STALE";
    public bool IsUnavailable => Quality == "UNAVAILABLE";
    public bool IsError => Quality == "ERROR";
    public bool IsWarningQuality => IsEstimated || IsStale;
    public bool IsErrorQuality => IsUnavailable || IsError;
    public bool IsCpuDevice => DeviceKind == "CPU";
    public bool IsGpuDevice => DeviceKind == "GPU";
    public bool IsMemoryDevice => DeviceKind == "MEMORY";
    public bool IsStorageDevice => DeviceKind == "STORAGE";
    public bool IsNetworkDevice => DeviceKind == "NETWORK";
    public bool IsCoolingDevice => DeviceKind is "COOLINGDEVICE" or "FANCONTROLLER";
    public bool IsPowerDevice => DeviceKind is "POWERSUPPLY" or "BATTERY";
    public Avalonia.Media.Geometry DeviceIconGeometry => Services.UiIconCatalog.ForDeviceKind(DeviceKind);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PinnedBadgeText))]
    private bool _isFavorite;

    [ObservableProperty]
    private bool _isInspected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    [NotifyPropertyChangedFor(nameof(LocalizedDisplayName))]
    [NotifyPropertyChangedFor(nameof(HasAlias))]
    [NotifyPropertyChangedFor(nameof(SensorSecondaryText))]
    [NotifyPropertyChangedFor(nameof(SensorSecondaryDisplayText))]
    [NotifyPropertyChangedFor(nameof(SearchIndex))]
    private string _aliasText;

    public string DisplayName => string.IsNullOrWhiteSpace(AliasText) ? SensorName : AliasText;

    public string LocalizedDisplayName => HasAlias
        ? AliasText
        : (_isEnglish ? SensorName : LocalizeCommonSensorName(SensorName));

    public string ValueWithUnitText =>
        ValueText == "--" || string.IsNullOrWhiteSpace(UnitText)
            ? ValueText
            : $"{ValueText} {UnitText}";

    public bool HasAlias => !string.IsNullOrWhiteSpace(AliasText);

    // Avoid repeating the same sensor name twice in the dense table. The original
    // sensor name stays visible under a user alias; otherwise show its type.
    public string SensorSecondaryText => HasAlias ? SensorName : SensorKind;

    public string SensorSecondaryDisplayText => HasAlias
        ? SensorName
        : LocalizeSensorKindLabel(SensorKind, SensorName, _isEnglish);

    public string LocalizedSourceDetail => _isEnglish
        ? SourceDetail
        : LocalizeDiagnosticDetail(SourceDetail);

    public string QualityDisplayText => _isEnglish
        ? Quality
        : Quality switch
        {
            "GOOD" => "正常",
            "ESTIMATED" => "估算",
            "STALE" => "已过期",
            "UNAVAILABLE" => "未就绪",
            "ERROR" => "错误",
            _ => Quality,
        };

    public string DeviceKindDisplayText => _isEnglish
        ? DeviceKind
        : DeviceKind switch
        {
            "CPU" => "处理器",
            "GPU" => "显卡",
            "MEMORY" => "内存",
            "STORAGE" => "存储",
            "NETWORK" => "网络",
            "MOTHERBOARD" => "主板",
            "COOLINGDEVICE" or "FANCONTROLLER" => "散热",
            "BATTERY" or "POWERSUPPLY" => "电源",
            _ => DeviceKind,
        };

    public string ProviderDisplayText => Provider switch
    {
        "LHM-RUNTIME" or "LIBREHARDWAREMONITOR" => _isEnglish ? "Built-in Direct" : "内置硬件直采",
        "LHM-LOOPBACK" => _isEnglish ? "LHM Loopback" : "外部 LHM 回环",
        "RUNTIME-SYSTEM" => _isEnglish ? "Windows System" : "系统性能计数",
        "RUNTIME-PROCESSOR-CLOCK" => _isEnglish ? "Processor Clock" : "处理器频率计数",
        "RUNTIME-GPU" => _isEnglish ? "GPU Driver" : "显卡驱动遥测",
        "RUNTIME-STORAGE" => _isEnglish ? "Disk I/O" : "物理磁盘吞吐",
        "RUNTIME-STORAGE-HEALTH" => _isEnglish ? "Disk S.M.A.R.T." : "存储健康探针",
        "RUNTIME-MEMORY-MODULE" => _isEnglish ? "Memory SMBIOS" : "内存模组规格",
        "RUNTIME-LENOVO-LEGION" => _isEnglish ? "Lenovo Firmware" : "联想固件探针",
        "SIMULATED" or "SIM" => _isEnglish ? "Demo (SIM)" : "演示模拟 (SIM)",
        _ => Provider,
    };

    public string PinnedBadgeText => _isEnglish ? "★ Pinned" : "★ 已置顶";

    public void SetLanguage(bool isEnglish)
    {
        if (_isEnglish == isEnglish)
        {
            return;
        }

        _isEnglish = isEnglish;
        OnPropertyChanged(nameof(DeviceKindDisplayText));
        OnPropertyChanged(nameof(ProviderDisplayText));
        OnPropertyChanged(nameof(LocalizedDisplayName));
        OnPropertyChanged(nameof(SensorSecondaryDisplayText));
        OnPropertyChanged(nameof(LocalizedSourceDetail));
        OnPropertyChanged(nameof(QualityDisplayText));
        OnPropertyChanged(nameof(PinnedBadgeText));
    }

    public string SearchIndex => string.Concat(_baseSearchIndex, " ", AliasText);

    public bool MatchesMetadata(SensorDescriptor sensor, HardwareDevice device) =>
        Id == sensor.Id && _deviceId == device.Id && _unit == sensor.Unit && SensorName == sensor.Name &&
        DeviceName == device.Name && DeviceKind == device.Kind.ToString().ToUpperInvariant() &&
        SensorKind == sensor.Kind.ToString() && Provider == device.ProviderId.ToUpperInvariant();

    /// <summary>Keep row identity and bindings while updating the current reading.</summary>
    public void UpdateReading(SensorReading reading, bool favorite, string? alias)
    {
        if (reading.SensorId != Id) throw new ArgumentException("The reading belongs to a different sensor.", nameof(reading));
        ValueText = reading.Value is { } value ? FormatValue(value, _unit) : "--";
        Quality = reading.Quality.ToString().ToUpperInvariant();
        SampledAtText = reading.SampledAt.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
        SetSourceDetail(string.IsNullOrWhiteSpace(reading.Diagnostic) ? "Read-only provider reading" : reading.Diagnostic);
        IsFavorite = favorite;
        AliasText = alias ?? string.Empty;
    }

    public void MarkUnavailable(string diagnostic)
    {
        ValueText = "--";
        Quality = "UNAVAILABLE";
        SetSourceDetail(diagnostic);
    }

    private void SetSourceDetail(string detail)
    {
        if (SourceDetail == detail) return;
        _baseSearchIndex = string.Join(' ', DeviceKind, DeviceName, SensorName, SensorKind, _unit, Provider, Id, detail);
        SourceDetail = detail;
    }

    public static SensorReadingItemViewModel From(
        SensorDescriptor sensor,
        SensorReading reading,
        HardwareDevice device,
        bool isFavorite = false,
        string? alias = null)
    {
        ArgumentNullException.ThrowIfNull(sensor);
        ArgumentNullException.ThrowIfNull(reading);
        ArgumentNullException.ThrowIfNull(device);

        var unitText = UnitTextFor(sensor.Unit);
        var valueText = reading.Value is { } value
            ? FormatValue(value, sensor.Unit)
            : "--";
        var sourceDetail = string.IsNullOrWhiteSpace(reading.Diagnostic)
            ? "Read-only provider reading"
            : reading.Diagnostic;
        var searchIndex = string.Join(
            ' ',
            device.Kind,
            device.Name,
            sensor.Name,
            sensor.Kind,
            sensor.Unit,
            device.ProviderId,
            sensor.Id,
            sourceDetail);

        return new SensorReadingItemViewModel(
            device.Kind.ToString().ToUpperInvariant(),
            device.Name,
            sensor.Kind.ToString(),
            sensor.Name,
            valueText,
            unitText,
            reading.Quality.ToString().ToUpperInvariant(),
            device.ProviderId.ToUpperInvariant(),
            reading.SampledAt.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture),
            sensor.Id,
            sourceDetail,
            searchIndex,
            isFavorite,
            alias ?? string.Empty,
            sensor.Unit,
            device.Id);
    }

    private static string FormatValue(double value, SensorUnit unit) => unit switch
    {
        SensorUnit.Celsius => value.ToString("0.0", CultureInfo.InvariantCulture),
        SensorUnit.Percent => value.ToString("0.0", CultureInfo.InvariantCulture),
        SensorUnit.RevolutionsPerMinute => value.ToString("0", CultureInfo.InvariantCulture),
        SensorUnit.Megahertz => value.ToString("0", CultureInfo.InvariantCulture),
        SensorUnit.MegaTransfersPerSecond => value.ToString("0", CultureInfo.InvariantCulture),
        SensorUnit.Watt or SensorUnit.Volt or SensorUnit.Ampere =>
            value.ToString("0.###", CultureInfo.InvariantCulture),
        SensorUnit.Byte => FormatBytes(value),
        SensorUnit.BytePerSecond => string.Concat(FormatBytes(value), "/s"),
        _ => value.ToString("0.###", CultureInfo.InvariantCulture),
    };

    private static string UnitTextFor(SensorUnit unit) => unit switch
    {
        SensorUnit.Celsius => "°C",
        SensorUnit.Percent => "%",
        SensorUnit.Hertz => "Hz",
        SensorUnit.Megahertz => "MHz",
        SensorUnit.MegaTransfersPerSecond => "MT/s",
        SensorUnit.Watt => "W",
        SensorUnit.Volt => "V",
        SensorUnit.Ampere => "A",
        SensorUnit.RevolutionsPerMinute => "RPM",
        // Byte values carry their scaled unit in ValueText (e.g. 1.5 GB/s).
        // A second raw unit would incorrectly render "1.5 GB/s B/s".
        SensorUnit.Byte or SensorUnit.BytePerSecond => "",
        _ => "",
    };

    private static string FormatBytes(double bytes)
    {
        var magnitude = Math.Abs(bytes);
        if (magnitude >= 1_000_000_000_000d)
        {
            return $"{bytes / 1_000_000_000_000d:0.##} TB";
        }

        if (magnitude >= 1_000_000_000d)
        {
            return $"{bytes / 1_000_000_000d:0.##} GB";
        }

        if (magnitude >= 1_000_000d)
        {
            return $"{bytes / 1_000_000d:0.##} MB";
        }

        if (magnitude >= 1_000d)
        {
            return $"{bytes / 1_000d:0.##} KB";
        }

        return $"{bytes:0} B";
    }

    internal static string LocalizeCommonSensorName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return raw;
        }

        return raw switch
        {
            "CPU Total" => "CPU 总利用率",
            "CPU Max Core" or "Max Core" => "CPU 最高核心负载",
            "CPU Package" => "CPU 封装",
            "Core Average" => "CPU 核心平均",
            "Core Max" => "CPU 核心最高",
            "CPU Cores" => "CPU 核心功耗",
            "GPU Core" => "GPU 核心",
            "GPU Temperature" => "GPU 核心温度",
            "GPU Hot Spot" => "GPU 热点温度",
            "GPU Power" => "GPU 功耗",
            "GPU Fan Speed" => "GPU 风扇转速",
            "GPU Fan Duty" => "GPU 风扇占空比",
            "GPU Core Clock" => "GPU 核心频率",
            "GPU Memory Clock" => "GPU 显存频率",
            "GPU Core Voltage" => "GPU 核心电压",
            "GPU Memory Controller" => "GPU 显存控制器",
            "GPU Bus Interface" => "PCIe 总线接口",
            "Dedicated GPU Memory" => "专用显存已用",
            "Shared GPU Memory" => "共享显存已用",
            "Fastest Non-GPU Fan" => "最快主板/机箱风扇",
            "Memory Used" => "物理已用内存",
            "Memory Available" => "物理可用内存",
            "Committed Memory" => "系统已提交内存",
            "Cached Memory" => "系统缓存内存",
            "Composite Temperature" => "主控复合温度",
            "Warning Temperature" => "硬件告警温度阈值",
            "Critical Temperature" => "硬件临界温度阈值",
            "Storage Maximum Temperature" or "Storage Maximum Current Temperature" => "存储最高实时温度",
            "Total Activity" => "磁盘总活动率",
            "Read Activity" => "磁盘读取活动率",
            "Write Activity" => "磁盘写入活动率",
            "Read Rate" => "磁盘读取速率",
            "Write Rate" => "磁盘写入速率",
            "Life" => "剩余健康寿命",
            "Percentage Used" => "寿命已用百分比",
            "Data Written" => "累计写入数据量",
            "Data Read" => "累计读取数据量",
            "Power On Hours" => "累计通电时长 (h)",
            "Power On Count" => "通电启动次数",
            "System Drive Free" => "系统盘可用空间占比",
            _ => LocalizeIndexedSensorName(raw),
        };
    }

    private static string LocalizeIndexedSensorName(string raw)
    {
        if (raw.StartsWith("CPU Core #", StringComparison.OrdinalIgnoreCase))
        {
            return raw
                .Replace("CPU Core #", "CPU 核心 #", StringComparison.OrdinalIgnoreCase)
                .Replace(" Thread #", " 线程 #", StringComparison.OrdinalIgnoreCase);
        }

        if (raw.StartsWith("Temperature #", StringComparison.OrdinalIgnoreCase))
        {
            return "主板温区 #" + raw["Temperature #".Length..];
        }

        if (raw.StartsWith("Fan #", StringComparison.OrdinalIgnoreCase))
        {
            return "主板风扇 #" + raw["Fan #".Length..];
        }

        if (raw.StartsWith("Voltage #", StringComparison.OrdinalIgnoreCase))
        {
            return "电压通道 #" + raw["Voltage #".Length..];
        }

        return raw;
    }

    internal static string LocalizeSensorKindLabel(string kind, string sensorName, bool isEnglish)
    {
        if (isEnglish)
        {
            if (kind == "Unknown")
            {
                if (sensorName.Contains("Hours", StringComparison.OrdinalIgnoreCase)) return "Hours (h)";
                if (sensorName.Contains("Count", StringComparison.OrdinalIgnoreCase)) return "Counter";
            }

            if (kind == "Utilization" && sensorName.Contains("Free", StringComparison.OrdinalIgnoreCase))
            {
                return "Free Space %";
            }

            return kind;
        }

        if (kind == "Unknown")
        {
            if (sensorName.Contains("Hours", StringComparison.OrdinalIgnoreCase)) return "通电时长 (h)";
            if (sensorName.Contains("Count", StringComparison.OrdinalIgnoreCase)) return "计数";
            return "状态/计数";
        }

        if (kind == "Utilization" && sensorName.Contains("Free", StringComparison.OrdinalIgnoreCase))
        {
            return "可用空间占比";
        }

        return kind switch
        {
            "Temperature" => "温度",
            "Utilization" => "负载/占用",
            "FanSpeed" => "风扇转速",
            "Power" => "功耗",
            "Clock" => "频率",
            "Voltage" => "电压",
            "Current" => "电流",
            "DataSize" => "容量",
            "DataRate" => "吞吐率",
            _ => kind,
        };
    }

    private static string LocalizeDiagnosticDetail(string detail)
    {
        if (string.IsNullOrWhiteSpace(detail) || detail == "Read-only provider reading")
        {
            return "只读探针实时读数";
        }

        return detail
            .Replace("LibreHardwareMonitor raw sensor ", "LHM 原始传感器 ", StringComparison.Ordinal)
            .Replace("Not exposed.", "当前硬件或固件未暴露。", StringComparison.Ordinal);
    }
}
