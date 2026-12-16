using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using HardwareDashboard.Domain;

namespace HardwareDashboard.UI.ViewModels;

public sealed partial class SensorReadingItemViewModel : ObservableObject
{
    private string _baseSearchIndex;
    private readonly SensorUnit _unit;
    private readonly string _deviceId;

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
    [ObservableProperty] private string _valueText;
    [ObservableProperty] private string _sampledAtText;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SearchIndex))]
    private string _sourceDetail;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGood), nameof(IsProblem), nameof(IsEstimated), nameof(IsStale), nameof(IsUnavailable), nameof(IsError), nameof(IsWarningQuality), nameof(IsErrorQuality))]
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
    private bool _isFavorite;

    [ObservableProperty]
    private bool _isInspected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    [NotifyPropertyChangedFor(nameof(HasAlias))]
    [NotifyPropertyChangedFor(nameof(SensorSecondaryText))]
    [NotifyPropertyChangedFor(nameof(SearchIndex))]
    private string _aliasText;

    public string DisplayName => string.IsNullOrWhiteSpace(AliasText) ? SensorName : AliasText;

    public bool HasAlias => !string.IsNullOrWhiteSpace(AliasText);

    // Avoid repeating the same sensor name twice in the dense table. The original
    // sensor name stays visible under a user alias; otherwise show its type.
    public string SensorSecondaryText => HasAlias ? SensorName : SensorKind;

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
}
