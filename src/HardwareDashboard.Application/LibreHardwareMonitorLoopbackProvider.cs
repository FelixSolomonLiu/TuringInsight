// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HardwareDashboard.Contracts;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application;

/// <summary>
/// Reads a running LibreHardwareMonitor instance through its fixed loopback-only data.json
/// endpoint. This provider never starts LibreHardwareMonitor, installs a driver, elevates,
/// follows redirects, uses a proxy, sends credentials, or calls the writable Sensor endpoint.
/// </summary>
public sealed class LibreHardwareMonitorLoopbackProvider : IHardwareProvider, IDisposable
{
    public const string ProviderId = "lhm-loopback";
    public const string CpuDeviceId = "lhm-loopback/cpu/aggregate";
    public const string StorageDeviceId = "lhm-loopback/storage/aggregate";
    public const string CoolingDeviceId = "lhm-loopback/cooling/aggregate";
    public const string CpuTemperatureSensorId = "lhm-loopback/cpu/aggregate/temperature/package";
    public const string CpuPowerSensorId = "lhm-loopback/cpu/aggregate/power/package";
    public const string CpuFanSensorId = "lhm-loopback/cpu/aggregate/fan/cpu";
    public const string StorageTemperatureSensorId = "lhm-loopback/storage/aggregate/temperature/max";
    public const string ChassisFanSensorId = "lhm-loopback/cooling/aggregate/fan/fastest";

    private const int MaximumResponseBytes = 2 * 1024 * 1024;
    private static readonly TimeSpan UnavailableRetryDelay = TimeSpan.FromSeconds(5);
    private static readonly Uri Endpoint = new("http://127.0.0.1:8085/data.json");
    private static readonly SensorDescriptor[] Sensors =
    [
        new(
            CpuTemperatureSensorId,
            CpuDeviceId,
            "CPU Package Temperature",
            SensorKind.Temperature,
            SensorUnit.Celsius,
            -20,
            125),
        new(
            CpuPowerSensorId,
            CpuDeviceId,
            "CPU Package Power",
            SensorKind.Power,
            SensorUnit.Watt,
            0,
            2_000),
        new(
            CpuFanSensorId,
            CpuDeviceId,
            "Verified CPU Fan",
            SensorKind.FanSpeed,
            SensorUnit.RevolutionsPerMinute,
            0,
            20_000),
        new(
            StorageTemperatureSensorId,
            StorageDeviceId,
            "Storage Maximum Temperature",
            SensorKind.Temperature,
            SensorUnit.Celsius,
            -20,
            100),
        new(
            ChassisFanSensorId,
            CoolingDeviceId,
            "Fastest Non-GPU Fan",
            SensorKind.FanSpeed,
            SensorUnit.RevolutionsPerMinute,
            0,
            20_000),
    ];

    private readonly HttpClient _httpClient;
    private readonly TimeProvider _timeProvider;
    private long _sequence = -1;
    private long _retryAfterUtcTicks;
    private int _disposeState;

    public LibreHardwareMonitorLoopbackProvider(TimeProvider? timeProvider = null)
        : this(CreateHttpClient(), timeProvider)
    {
    }

    internal LibreHardwareMonitorLoopbackProvider(
        HttpClient httpClient,
        TimeProvider? timeProvider = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public string Id => ProviderId;

    public string DisplayName => "LibreHardwareMonitor loopback sensors";

    public async ValueTask<HardwareSnapshot> CaptureAsync(
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();
        var capturedAt = _timeProvider.GetUtcNow();
        var sequence = Interlocked.Increment(ref _sequence);
        if (capturedAt.UtcTicks < Interlocked.Read(ref _retryAfterUtcTicks))
        {
            return UnavailableSnapshot(
                sequence,
                capturedAt,
                "LibreHardwareMonitor is in a short unavailable retry backoff.");
        }

        try
        {
            using var response = await _httpClient
                .GetAsync(Endpoint, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                return UnavailableSnapshotWithBackoff(
                    sequence,
                    capturedAt,
                    $"LibreHardwareMonitor returned HTTP {(int)response.StatusCode}.");
            }

            if (response.Content.Headers.ContentLength is > MaximumResponseBytes)
            {
                return UnavailableSnapshotWithBackoff(
                    sequence,
                    capturedAt,
                    "LibreHardwareMonitor response exceeded the 2 MiB limit.");
            }

            await using var stream = await response.Content
                .ReadAsStreamAsync(cancellationToken)
                .ConfigureAwait(false);
            using var document = await ParseBoundedJsonAsync(stream, cancellationToken)
                .ConfigureAwait(false);
            var aggregate = LibreHardwareMonitorJsonParser.Parse(document.RootElement);
            var catalog = LibreHardwareMonitorCatalogParser.Parse(document.RootElement);
            Interlocked.Exchange(ref _retryAfterUtcTicks, 0);
            return CreateSnapshot(sequence, capturedAt, aggregate, catalog);
        }
        catch (Exception exception) when (exception is HttpRequestException
            or IOException
            or JsonException
            or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return UnavailableSnapshotWithBackoff(
                sequence,
                capturedAt,
                $"LibreHardwareMonitor loopback data is unavailable ({exception.GetType().Name}).");
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposeState, 1) == 0)
        {
            _httpClient.Dispose();
        }

        GC.SuppressFinalize(this);
    }

    private static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromMilliseconds(350),
            UseCookies = false,
            UseProxy = false,
        };
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromMilliseconds(750),
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(ProductBrand.UserAgent);
        return client;
    }

    private static async Task<JsonDocument> ParseBoundedJsonAsync(
        Stream source,
        CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var bytes = new byte[16 * 1024];
        while (true)
        {
            var read = await source.ReadAsync(bytes, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            if (buffer.Length + read > MaximumResponseBytes)
            {
                throw new IOException("LibreHardwareMonitor response exceeded the 2 MiB limit.");
            }

            buffer.Write(bytes, 0, read);
        }

        buffer.Position = 0;
        return await JsonDocument.ParseAsync(
            buffer,
            new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
                MaxDepth = 32,
            },
            cancellationToken).ConfigureAwait(false);
    }

    private HardwareSnapshot CreateSnapshot(
        long sequence,
        DateTimeOffset capturedAt,
        LibreHardwareMonitorAggregate aggregate,
        IReadOnlyList<LibreHardwareMonitorCatalogSensor> catalog)
    {
        var aggregateReadings = new[]
        {
            CreateReading(
                CpuTemperatureSensorId,
                aggregate.CpuTemperature,
                -20,
                125,
                capturedAt,
                "No CPU temperature sensor was exposed by LibreHardwareMonitor."),
            CreateReading(
                CpuPowerSensorId,
                aggregate.CpuPower,
                0,
                2_000,
                capturedAt,
                "No CPU package-power sensor was exposed by LibreHardwareMonitor."),
            CreateReading(
                CpuFanSensorId,
                aggregate.CpuFan,
                0,
                20_000,
                capturedAt,
                "No verified CPU_FAN sensor was exposed by LibreHardwareMonitor."),
            CreateReading(
                StorageTemperatureSensorId,
                aggregate.StorageTemperature,
                -20,
                100,
                capturedAt,
                "No storage temperature sensor was exposed by LibreHardwareMonitor."),
            CreateReading(
                ChassisFanSensorId,
                aggregate.ChassisFan,
                0,
                20_000,
                capturedAt,
                "No non-GPU fan-speed sensor was exposed by LibreHardwareMonitor."),
        };
        var catalogSnapshot = CreateCatalogSnapshot(catalog, capturedAt);
        var devices = CreateDevices(aggregate)
            .Concat(catalogSnapshot.Devices)
            .ToArray();
        var sensors = Sensors
            .Concat(catalogSnapshot.Sensors)
            .ToArray();
        var readings = aggregateReadings
            .Concat(catalogSnapshot.Readings)
            .ToArray();
        var dashboardReadings = aggregateReadings
            .Where(static reading => reading.SensorId != CpuFanSensorId)
            .ToArray();
        var available = dashboardReadings.Count(static reading => reading.Quality == SensorQuality.Good);
        var cpuFanAvailable = aggregateReadings.Any(static reading =>
            reading.SensorId == CpuFanSensorId && reading.Quality == SensorQuality.Good);
        var health = available == dashboardReadings.Length ? ProviderHealth.Healthy : ProviderHealth.Degraded;
        var diagnostic = health == ProviderHealth.Healthy
            ? null
            : $"LibreHardwareMonitor exposed {available} of {dashboardReadings.Length} dashboard sensors; " +
              $"CPU_FAN {(cpuFanAvailable ? "available" : "not exposed")} and " +
              $"{catalogSnapshot.Sensors.Length} catalog sensors.";

        return new HardwareSnapshot(
            sequence,
            capturedAt,
            devices,
            sensors,
            readings,
            [new ProviderStatus(ProviderId, DisplayName, health, diagnostic)]);
    }

    private HardwareSnapshot UnavailableSnapshot(
        long sequence,
        DateTimeOffset capturedAt,
        string diagnostic)
    {
        var readings = Sensors
            .Select(sensor => new SensorReading(
                sensor.Id,
                null,
                SensorQuality.Unavailable,
                capturedAt,
                diagnostic))
            .ToArray();
        return new HardwareSnapshot(
            sequence,
            capturedAt,
            CreateDevices(new LibreHardwareMonitorAggregate()),
            Sensors,
            readings,
            [new ProviderStatus(ProviderId, DisplayName, ProviderHealth.Unavailable, diagnostic)]);
    }

    private HardwareSnapshot UnavailableSnapshotWithBackoff(
        long sequence,
        DateTimeOffset capturedAt,
        string diagnostic)
    {
        Interlocked.Exchange(
            ref _retryAfterUtcTicks,
            capturedAt.Add(UnavailableRetryDelay).UtcTicks);
        return UnavailableSnapshot(sequence, capturedAt, diagnostic);
    }

    private static HardwareDevice[] CreateDevices(LibreHardwareMonitorAggregate aggregate) =>
    [
        CreateDevice(
            CpuDeviceId,
            "LibreHardwareMonitor CPU sensors",
            HardwareDeviceKind.Cpu,
            aggregate.CpuTemperature,
            aggregate.CpuPower,
            aggregate.CpuFan),
        CreateDevice(
            StorageDeviceId,
            "LibreHardwareMonitor storage sensors",
            HardwareDeviceKind.Storage,
            aggregate.StorageTemperature),
        CreateDevice(
            CoolingDeviceId,
            "LibreHardwareMonitor cooling sensors",
            HardwareDeviceKind.CoolingDevice,
            aggregate.ChassisFan),
    ];

    private static HardwareDevice CreateDevice(
        string id,
        string name,
        HardwareDeviceKind kind,
        params LibreHardwareMonitorValue[] values)
    {
        var capabilities = HardwareCapability.Inventory | HardwareCapability.Telemetry;
        if (values.Any(static value => value.Value.HasValue && value.SensorType == "Temperature"))
        {
            capabilities |= HardwareCapability.Temperature;
        }

        if (values.Any(static value => value.Value.HasValue && value.SensorType == "Power"))
        {
            capabilities |= HardwareCapability.Power;
        }

        if (values.Any(static value => value.Value.HasValue && value.SensorType == "Fan"))
        {
            capabilities |= HardwareCapability.FanSpeed;
        }

        var properties = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["source"] = "LibreHardwareMonitor GET http://127.0.0.1:8085/data.json",
            ["access"] = "Loopback read-only; no POST or control endpoint",
        };
        var sourceNames = values
            .Where(static value => value.Value.HasValue)
            .Select(static value => value.SensorName)
            .Where(static name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (sourceNames.Length > 0)
        {
            properties["mapped-sensors"] = string.Join("; ", sourceNames);
        }

        return new HardwareDevice(
            id,
            ProviderId,
            name,
            kind,
            capabilities,
            "LibreHardwareMonitor",
            properties: properties);
    }

    private static CatalogSnapshot CreateCatalogSnapshot(
        IReadOnlyList<LibreHardwareMonitorCatalogSensor> catalog,
        DateTimeOffset capturedAt)
    {
        var deviceGroups = catalog
            .GroupBy(EffectiveHardwareId, StringComparer.Ordinal)
            .OrderBy(static group => group.Key, StringComparer.Ordinal)
            .Take(128)
            .ToArray();
        var allowedHardwareIds = deviceGroups
            .Select(static group => group.Key)
            .ToHashSet(StringComparer.Ordinal);
        var selectedSensors = catalog
            .Where(sensor => allowedHardwareIds.Contains(EffectiveHardwareId(sensor)))
            .OrderBy(static sensor => sensor.HardwareId, StringComparer.Ordinal)
            .ThenBy(static sensor => sensor.SensorType, StringComparer.Ordinal)
            .ThenBy(static sensor => sensor.SensorId, StringComparer.Ordinal)
            .Take(1_024)
            .ToArray();

        var devices = deviceGroups
            .Select(group => CreateCatalogDevice(group.Key, group))
            .ToArray();
        var descriptors = new List<SensorDescriptor>(selectedSensors.Length);
        var readings = new List<SensorReading>(selectedSensors.Length);
        var emittedIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var sensor in selectedSensors)
        {
            if (!TryMapSensorType(
                    sensor.SensorType,
                    out var kind,
                    out var unit,
                    out var minimum,
                    out var maximum))
            {
                continue;
            }

            var hardwareId = EffectiveHardwareId(sensor);
            var sensorId = StableCatalogId("sensor", string.Concat(hardwareId, "|", sensor.SensorId));
            if (!emittedIds.Add(sensorId))
            {
                continue;
            }

            descriptors.Add(new SensorDescriptor(
                sensorId,
                StableCatalogId("device", hardwareId),
                NormalizeDisplayText(sensor.SensorName, sensor.SensorId),
                kind,
                unit,
                minimum,
                maximum));

            var diagnostic = NormalizeDisplayText(
                $"LibreHardwareMonitor raw sensor {sensor.SensorId} ({sensor.SensorType}).",
                "LibreHardwareMonitor raw sensor.",
                1_024);
            readings.Add(sensor.Value < minimum || sensor.Value > maximum
                ? new SensorReading(
                    sensorId,
                    null,
                    SensorQuality.Error,
                    capturedAt,
                    $"Out-of-range value rejected. {diagnostic}")
                : new SensorReading(
                    sensorId,
                    sensor.Value,
                    SensorQuality.Good,
                    capturedAt,
                    diagnostic));
        }

        var referencedDeviceIds = descriptors
            .Select(static descriptor => descriptor.DeviceId)
            .ToHashSet(StringComparer.Ordinal);
        return new CatalogSnapshot(
            devices.Where(device => referencedDeviceIds.Contains(device.Id)).ToArray(),
            descriptors.ToArray(),
            readings.ToArray());
    }

    private static HardwareDevice CreateCatalogDevice(
        string hardwareId,
        IEnumerable<LibreHardwareMonitorCatalogSensor> sensors)
    {
        var sensorArray = sensors.ToArray();
        var capabilities = HardwareCapability.Inventory | HardwareCapability.Telemetry;
        foreach (var sensor in sensorArray)
        {
            capabilities |= sensor.SensorType.ToLowerInvariant() switch
            {
                "temperature" => HardwareCapability.Temperature,
                "load" => HardwareCapability.Utilization,
                "clock" => HardwareCapability.Clock,
                "power" => HardwareCapability.Power,
                "voltage" => HardwareCapability.Voltage,
                "fan" => HardwareCapability.FanSpeed,
                _ => HardwareCapability.None,
            };
        }

        var first = sensorArray[0];
        var name = NormalizeDisplayText(first.HardwareName, hardwareId);
        return new HardwareDevice(
            StableCatalogId("device", hardwareId),
            ProviderId,
            name,
            InferDeviceKind(hardwareId, name),
            capabilities,
            "LibreHardwareMonitor",
            properties: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["source-hardware-id"] = NormalizeDisplayText(hardwareId, "unknown", 1_024),
                ["source"] = "Loopback GET /data.json; read-only catalog",
            });
    }

    private static HardwareDeviceKind InferDeviceKind(string hardwareId, string name)
    {
        var scope = string.Concat(hardwareId, " ", name).ToLowerInvariant();
        if (scope.Contains("gpu", StringComparison.Ordinal))
        {
            return HardwareDeviceKind.Gpu;
        }

        if (scope.Contains("cpu", StringComparison.Ordinal))
        {
            return HardwareDeviceKind.Cpu;
        }

        if (scope.Contains("nvme", StringComparison.Ordinal) ||
            scope.Contains("storage", StringComparison.Ordinal) ||
            scope.Contains("ssd", StringComparison.Ordinal) ||
            scope.Contains("hdd", StringComparison.Ordinal))
        {
            return HardwareDeviceKind.Storage;
        }

        if (scope.Contains("memory", StringComparison.Ordinal))
        {
            return HardwareDeviceKind.Memory;
        }

        if (scope.Contains("battery", StringComparison.Ordinal))
        {
            return HardwareDeviceKind.Battery;
        }

        if (scope.Contains("psu", StringComparison.Ordinal) ||
            scope.Contains("power supply", StringComparison.Ordinal))
        {
            return HardwareDeviceKind.PowerSupply;
        }

        return scope.Contains("lpc", StringComparison.Ordinal) ||
               scope.Contains("mainboard", StringComparison.Ordinal) ||
               scope.Contains("motherboard", StringComparison.Ordinal) ||
               scope.Contains("super i/o", StringComparison.Ordinal)
            ? HardwareDeviceKind.Motherboard
            : HardwareDeviceKind.Unknown;
    }

    private static bool TryMapSensorType(
        string sensorType,
        out SensorKind kind,
        out SensorUnit unit,
        out double minimum,
        out double maximum)
    {
        (kind, unit, minimum, maximum) = sensorType.ToLowerInvariant() switch
        {
            "temperature" => (SensorKind.Temperature, SensorUnit.Celsius, -50d, 200d),
            "load" => (SensorKind.Utilization, SensorUnit.Percent, 0d, 100d),
            "clock" => (SensorKind.Clock, SensorUnit.Megahertz, 0d, 1_000_000d),
            "power" => (SensorKind.Power, SensorUnit.Watt, 0d, 5_000d),
            "voltage" => (SensorKind.Voltage, SensorUnit.Volt, -1_000d, 1_000d),
            "current" => (SensorKind.Current, SensorUnit.Ampere, -10_000d, 10_000d),
            "fan" => (SensorKind.FanSpeed, SensorUnit.RevolutionsPerMinute, 0d, 100_000d),
            _ => (SensorKind.Unknown, SensorUnit.None, 0d, 0d),
        };
        return kind != SensorKind.Unknown;
    }

    private static string EffectiveHardwareId(LibreHardwareMonitorCatalogSensor sensor) =>
        string.IsNullOrWhiteSpace(sensor.HardwareId)
            ? string.Concat("unassigned:", sensor.SensorId)
            : sensor.HardwareId;

    private static string StableCatalogId(string category, string sourceId)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(sourceId));
        return $"{ProviderId}/catalog/{category}/{Convert.ToHexString(hash.AsSpan(0, 10)).ToLowerInvariant()}";
    }

    private static string NormalizeDisplayText(
        string? value,
        string fallback,
        int maximumLength = 256)
    {
        var candidate = string.IsNullOrWhiteSpace(value) ? fallback : value;
        var builder = new StringBuilder(Math.Min(candidate.Length, maximumLength));
        foreach (var character in candidate)
        {
            if (builder.Length >= maximumLength)
            {
                break;
            }

            builder.Append(char.IsControl(character) ? ' ' : character);
        }

        var normalized = builder.ToString().Trim();
        return normalized.Length == 0 ? "Unnamed LibreHardwareMonitor item" : normalized;
    }

    private static SensorReading CreateReading(
        string sensorId,
        LibreHardwareMonitorValue source,
        double minimum,
        double maximum,
        DateTimeOffset capturedAt,
        string missingDiagnostic)
    {
        if (source.Value is not { } value)
        {
            return new SensorReading(
                sensorId,
                null,
                SensorQuality.Unavailable,
                capturedAt,
                missingDiagnostic);
        }

        if (!double.IsFinite(value) || value < minimum || value > maximum)
        {
            return new SensorReading(
                sensorId,
                null,
                SensorQuality.Error,
                capturedAt,
                $"LibreHardwareMonitor returned an out-of-range {source.SensorType} value.");
        }

        return new SensorReading(
            sensorId,
            value,
            SensorQuality.Good,
            capturedAt,
            $"Mapped from {source.SensorId} ({source.SensorName}).");
    }

    private sealed record CatalogSnapshot(
        HardwareDevice[] Devices,
        SensorDescriptor[] Sensors,
        SensorReading[] Readings);
}

internal sealed record LibreHardwareMonitorValue(
    double? Value = null,
    string SensorId = "",
    string SensorName = "",
    string SensorType = "");

internal sealed record LibreHardwareMonitorAggregate(
    LibreHardwareMonitorValue? CpuTemperatureValue = null,
    LibreHardwareMonitorValue? CpuPowerValue = null,
    LibreHardwareMonitorValue? CpuFanValue = null,
    LibreHardwareMonitorValue? StorageTemperatureValue = null,
    LibreHardwareMonitorValue? ChassisFanValue = null)
{
    public LibreHardwareMonitorValue CpuTemperature { get; } =
        CpuTemperatureValue ?? new(SensorType: "Temperature");

    public LibreHardwareMonitorValue CpuPower { get; } =
        CpuPowerValue ?? new(SensorType: "Power");

    public LibreHardwareMonitorValue CpuFan { get; } =
        CpuFanValue ?? new(SensorType: "Fan");

    public LibreHardwareMonitorValue StorageTemperature { get; } =
        StorageTemperatureValue ?? new(SensorType: "Temperature");

    public LibreHardwareMonitorValue ChassisFan { get; } =
        ChassisFanValue ?? new(SensorType: "Fan");
}

internal static class LibreHardwareMonitorJsonParser
{
    public static LibreHardwareMonitorAggregate Parse(JsonElement root)
    {
        var values = new List<ParsedSensor>();
        Traverse(root, string.Empty, values, 0);

        var cpuTemperatures = values.Where(static value =>
            value.Type == "Temperature" && IsCpu(value.Scope)).ToArray();
        var cpuPowers = values.Where(static value =>
            value.Type == "Power" && IsCpu(value.Scope)).ToArray();
        var storageTemperatures = values.Where(static value =>
            value.Type == "Temperature" && IsStorage(value.Scope)).ToArray();
        var fans = values.Where(static value =>
            value.Type == "Fan" && !IsGpu(value.Scope)).ToArray();
        var cpuFans = fans.Where(static value => FanTelemetryIdentity.IsVerifiedCpuFan(value.Name)).ToArray();
        var chassisFans = fans.Where(static value => !FanTelemetryIdentity.IsVerifiedCpuFan(value.Name)).ToArray();

        return new LibreHardwareMonitorAggregate(
            SelectCpuTemperature(cpuTemperatures)?.ToValue(),
            SelectByNameThenMaximum(cpuPowers, "package")?.ToValue(),
            cpuFans.MaxBy(static value => value.Value)?.ToValue(),
            storageTemperatures.MaxBy(static value => value.Value)?.ToValue(),
            chassisFans.MaxBy(static value => value.Value)?.ToValue());
    }

    private static void Traverse(
        JsonElement element,
        string inheritedHardwareId,
        ICollection<ParsedSensor> values,
        int depth)
    {
        if (depth > 32 || element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var hardwareId = ReadString(element, "HardwareId") ?? inheritedHardwareId;
        var sensorId = ReadString(element, "SensorId");
        var type = ReadString(element, "Type");
        if (!string.IsNullOrWhiteSpace(sensorId) &&
            !string.IsNullOrWhiteSpace(type) &&
            TryReadValue(element, out var value))
        {
            values.Add(new ParsedSensor(
                sensorId,
                ReadString(element, "Text") ?? sensorId,
                type,
                string.Concat(hardwareId, " ", sensorId).ToLowerInvariant(),
                value));
        }

        if (!element.TryGetProperty("Children", out var children) ||
            children.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var child in children.EnumerateArray())
        {
            Traverse(child, hardwareId, values, depth + 1);
        }
    }

    private static ParsedSensor? SelectCpuTemperature(IReadOnlyCollection<ParsedSensor> values) =>
        values
            .OrderByDescending(static value => TemperatureNameScore(value.Name))
            .ThenByDescending(static value => value.Value)
            .FirstOrDefault();

    private static ParsedSensor? SelectByNameThenMaximum(
        IReadOnlyCollection<ParsedSensor> values,
        string preferredName)
    {
        var preferred = values
            .Where(value => value.Name.Contains(preferredName, StringComparison.OrdinalIgnoreCase))
            .MaxBy(static value => value.Value);
        return preferred ?? values.MaxBy(static value => value.Value);
    }

    private static int TemperatureNameScore(string name)
    {
        if (name.Contains("tctl", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("tdie", StringComparison.OrdinalIgnoreCase))
        {
            return 300;
        }

        if (name.Contains("package", StringComparison.OrdinalIgnoreCase))
        {
            return 200;
        }

        if (name.Contains("core max", StringComparison.OrdinalIgnoreCase))
        {
            return 100;
        }

        return 0;
    }

    private static bool IsCpu(string scope) =>
        scope.Contains("cpu", StringComparison.Ordinal) &&
        !scope.Contains("gpu", StringComparison.Ordinal);

    private static bool IsGpu(string scope) =>
        scope.Contains("gpu", StringComparison.Ordinal);

    private static bool IsStorage(string scope) =>
        scope.Contains("storage", StringComparison.Ordinal) ||
        scope.Contains("nvme", StringComparison.Ordinal) ||
        scope.Contains("ssd", StringComparison.Ordinal) ||
        scope.Contains("hdd", StringComparison.Ordinal);

    internal static string? ReadString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var property))
        {
            return null;
        }

        return property.ValueKind == JsonValueKind.String ? property.GetString() : null;
    }

    internal static bool TryReadValue(JsonElement element, out double value)
    {
        value = 0;
        if (!element.TryGetProperty("RawValue", out var raw) &&
            !element.TryGetProperty("Value", out raw))
        {
            return false;
        }

        if (raw.ValueKind == JsonValueKind.Number)
        {
            return raw.TryGetDouble(out value) && double.IsFinite(value);
        }

        if (raw.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var formatted = raw.GetString();
        if (string.IsNullOrWhiteSpace(formatted))
        {
            return false;
        }

        var numericLength = 0;
        foreach (var character in formatted.TrimStart())
        {
            if (char.IsDigit(character) || character is '+' or '-' or '.' or ',')
            {
                numericLength++;
                continue;
            }

            break;
        }

        if (numericLength == 0)
        {
            return false;
        }

        var token = formatted.TrimStart()[..numericLength];
        const NumberStyles styles = NumberStyles.Float | NumberStyles.AllowThousands;
        return (double.TryParse(token, styles, CultureInfo.CurrentCulture, out value) ||
                double.TryParse(token, styles, CultureInfo.InvariantCulture, out value)) &&
               double.IsFinite(value);
    }

    private sealed record ParsedSensor(
        string Id,
        string Name,
        string Type,
        string Scope,
        double Value)
    {
        public LibreHardwareMonitorValue ToValue() => new(Value, Id, Name, Type);
    }
}

internal sealed record LibreHardwareMonitorCatalogSensor(
    string HardwareId,
    string HardwareName,
    string SensorId,
    string SensorName,
    string SensorType,
    double Value);

internal static class LibreHardwareMonitorCatalogParser
{
    private const int MaximumCatalogSensors = 1_024;

    private static readonly HashSet<string> SupportedTypes = new(
        ["Temperature", "Load", "Clock", "Power", "Voltage", "Current", "Fan"],
        StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<LibreHardwareMonitorCatalogSensor> Parse(JsonElement root)
    {
        var sensors = new List<LibreHardwareMonitorCatalogSensor>();
        Traverse(root, string.Empty, string.Empty, sensors, 0);
        return sensors
            .GroupBy(
                static sensor => string.Concat(sensor.HardwareId, "|", sensor.SensorId),
                StringComparer.Ordinal)
            .Select(static group => group.First())
            .OrderBy(static sensor => sensor.HardwareId, StringComparer.Ordinal)
            .ThenBy(static sensor => sensor.SensorId, StringComparer.Ordinal)
            .Take(MaximumCatalogSensors)
            .ToArray();
    }

    private static void Traverse(
        JsonElement element,
        string inheritedHardwareId,
        string inheritedHardwareName,
        ICollection<LibreHardwareMonitorCatalogSensor> sensors,
        int depth)
    {
        if (depth > 32 || element.ValueKind != JsonValueKind.Object ||
            sensors.Count >= MaximumCatalogSensors)
        {
            return;
        }

        var declaredHardwareId = LibreHardwareMonitorJsonParser.ReadString(element, "HardwareId");
        var hardwareId = string.IsNullOrWhiteSpace(declaredHardwareId)
            ? inheritedHardwareId
            : declaredHardwareId;
        var hardwareName = string.IsNullOrWhiteSpace(declaredHardwareId)
            ? inheritedHardwareName
            : LibreHardwareMonitorJsonParser.ReadString(element, "Text") ?? declaredHardwareId;
        var sensorId = LibreHardwareMonitorJsonParser.ReadString(element, "SensorId");
        var sensorType = LibreHardwareMonitorJsonParser.ReadString(element, "Type");
        if (!string.IsNullOrWhiteSpace(sensorId) &&
            !string.IsNullOrWhiteSpace(sensorType) &&
            SupportedTypes.Contains(sensorType) &&
            LibreHardwareMonitorJsonParser.TryReadValue(element, out var value))
        {
            sensors.Add(new LibreHardwareMonitorCatalogSensor(
                hardwareId,
                hardwareName,
                sensorId,
                LibreHardwareMonitorJsonParser.ReadString(element, "Text") ?? sensorId,
                sensorType,
                value));
        }

        if (!element.TryGetProperty("Children", out var children) ||
            children.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var child in children.EnumerateArray())
        {
            Traverse(child, hardwareId, hardwareName, sensors, depth + 1);
            if (sensors.Count >= MaximumCatalogSensors)
            {
                break;
            }
        }
    }
}
