// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Domain;

namespace HardwareDashboard.Application;

/// <summary>
/// Provides read-only aggregate operating-system telemetry without elevation, drivers,
/// external processes, network access, third-party packages, or hardware writes.
/// </summary>
public sealed class RuntimeSystemTelemetryProvider : IHardwareProvider
{
    public const string ProviderId = "runtime-system";
    public const string CpuDeviceId = "runtime-system/cpu/0";
    public const string MemoryDeviceId = "runtime-system/memory/0";
    public const string NetworkDeviceId = "runtime-system/network/aggregate";
    public const string SystemDriveDeviceId = "runtime-system/storage/system-drive";
    public const string CpuUtilizationSensorId = "runtime-system/cpu/0/utilization/total";
    public const string MemoryUtilizationSensorId = "runtime-system/memory/0/utilization/total";
    public const string MemoryUsedBytesSensorId = "runtime-system/memory/0/data-size/used";
    public const string MemoryAvailableBytesSensorId = "runtime-system/memory/0/data-size/available";
    public const string MemoryTotalBytesSensorId = "runtime-system/memory/0/data-size/total";
    public const string NetworkReceiveRateSensorId = "runtime-system/network/aggregate/rate/receive";
    public const string NetworkTransmitRateSensorId = "runtime-system/network/aggregate/rate/transmit";
    public const string SystemDriveFreeSpaceSensorId = "runtime-system/storage/system-drive/free-percent";

    private static readonly HardwareDevice[] Devices =
    [
        new(
            CpuDeviceId,
            ProviderId,
            "System CPU",
            HardwareDeviceKind.Cpu,
            HardwareCapability.Inventory |
            HardwareCapability.Telemetry |
            HardwareCapability.Utilization),
        new(
            MemoryDeviceId,
            ProviderId,
            "Physical Memory",
            HardwareDeviceKind.Memory,
            HardwareCapability.Inventory |
            HardwareCapability.Telemetry |
            HardwareCapability.Utilization),
        new(
            NetworkDeviceId,
            ProviderId,
            "Aggregate Network",
            HardwareDeviceKind.Network,
            HardwareCapability.Inventory |
            HardwareCapability.Telemetry),
        new(
            SystemDriveDeviceId,
            ProviderId,
            "System Drive",
            HardwareDeviceKind.Storage,
            HardwareCapability.Inventory |
            HardwareCapability.Telemetry),
    ];

    private static readonly SensorDescriptor[] Sensors =
    [
        new(
            CpuUtilizationSensorId,
            CpuDeviceId,
            "CPU Total",
            SensorKind.Utilization,
            SensorUnit.Percent,
            0,
            100),
        new(
            MemoryUtilizationSensorId,
            MemoryDeviceId,
            "Memory Used",
            SensorKind.Utilization,
            SensorUnit.Percent,
            0,
            100),
        new(
            MemoryUsedBytesSensorId,
            MemoryDeviceId,
            "Memory Used Bytes",
            SensorKind.DataSize,
            SensorUnit.Byte,
            0),
        new(
            MemoryAvailableBytesSensorId,
            MemoryDeviceId,
            "Memory Available Bytes",
            SensorKind.DataSize,
            SensorUnit.Byte,
            0),
        new(
            MemoryTotalBytesSensorId,
            MemoryDeviceId,
            "Memory Total Bytes",
            SensorKind.DataSize,
            SensorUnit.Byte,
            0),
        new(
            NetworkReceiveRateSensorId,
            NetworkDeviceId,
            "Network Receive",
            SensorKind.DataRate,
            SensorUnit.BytePerSecond,
            0),
        new(
            NetworkTransmitRateSensorId,
            NetworkDeviceId,
            "Network Transmit",
            SensorKind.DataRate,
            SensorUnit.BytePerSecond,
            0),
        new(
            SystemDriveFreeSpaceSensorId,
            SystemDriveDeviceId,
            "System Drive Free",
            SensorKind.Utilization,
            SensorUnit.Percent,
            0,
            100),
    ];

    private const string WarmUpDiagnostic = "Waiting for a second counter sample.";
    // Counter deltas describe the sampling interval, not an arbitrary period of
    // inactivity. After a sleep, debugger pause, or long scheduler stall, reset
    // the baseline instead of presenting a long-window average as live load.
    private static readonly TimeSpan MaximumCounterSamplingGap = TimeSpan.FromSeconds(15);

    private readonly object _captureLock = new();
    private readonly ISystemTelemetryProbe _probe;
    private readonly TimeProvider _timeProvider;
    private TimedCpuCounters? _previousCpuCounters;
    private TimedNetworkCounters? _previousNetworkCounters;
    private long _sequence = -1;

    public RuntimeSystemTelemetryProvider(TimeProvider? timeProvider = null)
        : this(new SystemTelemetryProbe(), timeProvider)
    {
    }

    internal RuntimeSystemTelemetryProvider(
        ISystemTelemetryProbe probe,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(probe);
        _probe = probe;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public string Id => ProviderId;

    public string DisplayName => "Runtime system telemetry";

    public ValueTask<HardwareSnapshot> CaptureAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_captureLock)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var capturedAt = _timeProvider.GetUtcNow();

            var cpuProbe = SafeRead(_probe.ReadCpuTimeCounters, "CPU");
            cancellationToken.ThrowIfCancellationRequested();
            var memoryProbe = SafeRead(_probe.ReadMemoryCounters, "memory");
            cancellationToken.ThrowIfCancellationRequested();
            var networkProbe = SafeRead(_probe.ReadNetworkByteCounters, "network");
            cancellationToken.ThrowIfCancellationRequested();
            var systemDriveProbe = SafeRead(_probe.ReadSystemDriveSpaceCounters, "system drive");
            cancellationToken.ThrowIfCancellationRequested();

            var cpu = CreateCpuReading(cpuProbe, capturedAt);
            var memory = CreateMemoryReading(memoryProbe, capturedAt);
            var network = CreateNetworkReadings(networkProbe, capturedAt);
            var systemDrive = CreateSystemDriveReading(systemDriveProbe, capturedAt);

            var failures = new[]
                { cpu.FailureDiagnostic, memory.FailureDiagnostic, network.FailureDiagnostic, systemDrive.FailureDiagnostic }
                .Where(static diagnostic => diagnostic is not null)
                .Cast<string>()
                .ToArray();
            var successfulSources = 4 - failures.Length;
            var providerHealth = successfulSources switch
            {
                0 => ProviderHealth.Unavailable,
                4 => ProviderHealth.Healthy,
                _ => ProviderHealth.Degraded,
            };
            var providerDiagnostic = failures.Length == 0
                ? null
                : Truncate(string.Join("; ", failures), 1_024);

            SensorReading[] readings =
            [
                cpu.Reading,
                memory.Utilization,
                memory.UsedBytes,
                memory.AvailableBytes,
                memory.TotalBytes,
                network.Receive,
                network.Transmit,
                systemDrive.Reading,
            ];

            var sequence = Interlocked.Increment(ref _sequence);
            return ValueTask.FromResult(new HardwareSnapshot(
                sequence,
                capturedAt,
                Devices,
                Sensors,
                readings,
                [new ProviderStatus(ProviderId, DisplayName, providerHealth, providerDiagnostic)]));
        }
    }

    private CpuReadingResult CreateCpuReading(
        ProbeResult<CpuTimeCounters> result,
        DateTimeOffset capturedAt)
    {
        if (!result.IsSuccess)
        {
            var diagnostic = Diagnostic("CPU", result.Diagnostic);
            return new CpuReadingResult(Unavailable(CpuUtilizationSensorId, capturedAt, diagnostic), diagnostic);
        }

        var current = result.Value!.Value;
        if (!_previousCpuCounters.HasValue)
        {
            _previousCpuCounters = new TimedCpuCounters(current, capturedAt);
            return new CpuReadingResult(
                Unavailable(CpuUtilizationSensorId, capturedAt, WarmUpDiagnostic),
                null);
        }

        var previous = _previousCpuCounters.Value;
        _previousCpuCounters = new TimedCpuCounters(current, capturedAt);
        if (capturedAt <= previous.CapturedAt)
        {
            const string diagnostic = "CPU sampling time did not advance; baseline was reset.";
            return new CpuReadingResult(
                Unavailable(CpuUtilizationSensorId, capturedAt, diagnostic),
                $"CPU: {diagnostic}");
        }

        if (capturedAt - previous.CapturedAt > MaximumCounterSamplingGap)
        {
            const string diagnostic = "CPU sampling gap exceeded 15 seconds; baseline was reset.";
            return new CpuReadingResult(
                Unavailable(CpuUtilizationSensorId, capturedAt, diagnostic),
                $"CPU: {diagnostic}");
        }

        var previousCounters = previous.Counters;
        if (current.Total <= previousCounters.Total || current.Idle < previousCounters.Idle)
        {
            const string diagnostic = "CPU cumulative counters did not advance monotonically.";
            return new CpuReadingResult(
                Unavailable(CpuUtilizationSensorId, capturedAt, diagnostic),
                $"CPU: {diagnostic}");
        }

        var totalDelta = current.Total - previousCounters.Total;
        var idleDelta = current.Idle - previousCounters.Idle;
        if (idleDelta > totalDelta)
        {
            const string diagnostic = "CPU idle-time delta exceeded its total-time delta.";
            return new CpuReadingResult(
                Unavailable(CpuUtilizationSensorId, capturedAt, diagnostic),
                $"CPU: {diagnostic}");
        }

        var utilization = 100d * (totalDelta - idleDelta) / totalDelta;
        if (!double.IsFinite(utilization))
        {
            const string diagnostic = "CPU utilization calculation produced a non-finite value.";
            return new CpuReadingResult(
                Unavailable(CpuUtilizationSensorId, capturedAt, diagnostic),
                $"CPU: {diagnostic}");
        }

        return new CpuReadingResult(
            Good(CpuUtilizationSensorId, utilization, capturedAt),
            null);
    }

    private static MemoryReadingResult CreateMemoryReading(
        ProbeResult<MemoryCounters> result,
        DateTimeOffset capturedAt)
    {
        if (!result.IsSuccess)
        {
            var diagnostic = Diagnostic("memory", result.Diagnostic);
            return new MemoryReadingResult(
                Unavailable(MemoryUtilizationSensorId, capturedAt, diagnostic),
                Unavailable(MemoryUsedBytesSensorId, capturedAt, diagnostic),
                Unavailable(MemoryAvailableBytesSensorId, capturedAt, diagnostic),
                Unavailable(MemoryTotalBytesSensorId, capturedAt, diagnostic),
                diagnostic);
        }

        var counters = result.Value!.Value;
        if (counters.TotalBytes == 0 || counters.AvailableBytes > counters.TotalBytes)
        {
            const string diagnostic = "Physical-memory counters were inconsistent.";
            return new MemoryReadingResult(
                Unavailable(MemoryUtilizationSensorId, capturedAt, diagnostic),
                Unavailable(MemoryUsedBytesSensorId, capturedAt, diagnostic),
                Unavailable(MemoryAvailableBytesSensorId, capturedAt, diagnostic),
                Unavailable(MemoryTotalBytesSensorId, capturedAt, diagnostic),
                $"memory: {diagnostic}");
        }

        var usedBytes = counters.TotalBytes - counters.AvailableBytes;
        var utilization = 100d * usedBytes / counters.TotalBytes;
        return new MemoryReadingResult(
            Good(MemoryUtilizationSensorId, utilization, capturedAt),
            Good(MemoryUsedBytesSensorId, usedBytes, capturedAt),
            Good(MemoryAvailableBytesSensorId, counters.AvailableBytes, capturedAt),
            Good(MemoryTotalBytesSensorId, counters.TotalBytes, capturedAt),
            null);
    }

    private NetworkReadingResult CreateNetworkReadings(
        ProbeResult<NetworkByteCounters> result,
        DateTimeOffset capturedAt)
    {
        if (!result.IsSuccess)
        {
            var diagnostic = Diagnostic("network", result.Diagnostic);
            return new NetworkReadingResult(
                Unavailable(NetworkReceiveRateSensorId, capturedAt, diagnostic),
                Unavailable(NetworkTransmitRateSensorId, capturedAt, diagnostic),
                diagnostic);
        }

        var current = result.Value!.Value;
        if (!_previousNetworkCounters.HasValue)
        {
            _previousNetworkCounters = new TimedNetworkCounters(current, capturedAt);
            return new NetworkReadingResult(
                Unavailable(NetworkReceiveRateSensorId, capturedAt, WarmUpDiagnostic),
                Unavailable(NetworkTransmitRateSensorId, capturedAt, WarmUpDiagnostic),
                null);
        }

        var previous = _previousNetworkCounters.Value;
        _previousNetworkCounters = new TimedNetworkCounters(current, capturedAt);
        if (capturedAt <= previous.CapturedAt)
        {
            const string diagnostic = "Network sampling time did not advance; baseline was reset.";
            return new NetworkReadingResult(
                Unavailable(NetworkReceiveRateSensorId, capturedAt, diagnostic),
                Unavailable(NetworkTransmitRateSensorId, capturedAt, diagnostic),
                $"network: {diagnostic}");
        }

        if (!string.Equals(
                current.InterfaceSetSignature,
                previous.Counters.InterfaceSetSignature,
                StringComparison.Ordinal))
        {
            const string diagnostic = "Network interface membership changed; baseline was reset.";
            return new NetworkReadingResult(
                Unavailable(NetworkReceiveRateSensorId, capturedAt, diagnostic),
                Unavailable(NetworkTransmitRateSensorId, capturedAt, diagnostic),
                $"network: {diagnostic}");
        }

        if (capturedAt - previous.CapturedAt > MaximumCounterSamplingGap)
        {
            const string diagnostic = "Network sampling gap exceeded 15 seconds; baseline was reset.";
            return new NetworkReadingResult(
                Unavailable(NetworkReceiveRateSensorId, capturedAt, diagnostic),
                Unavailable(NetworkTransmitRateSensorId, capturedAt, diagnostic),
                $"network: {diagnostic}");
        }

        if (current.ReceivedBytes < previous.Counters.ReceivedBytes ||
            current.TransmittedBytes < previous.Counters.TransmittedBytes)
        {
            const string diagnostic = "Network cumulative counters moved backwards; baseline was reset.";
            return new NetworkReadingResult(
                Unavailable(NetworkReceiveRateSensorId, capturedAt, diagnostic),
                Unavailable(NetworkTransmitRateSensorId, capturedAt, diagnostic),
                $"network: {diagnostic}");
        }

        var elapsedSeconds = (capturedAt - previous.CapturedAt).TotalSeconds;
        var receiveRate = (current.ReceivedBytes - previous.Counters.ReceivedBytes) / elapsedSeconds;
        var transmitRate = (current.TransmittedBytes - previous.Counters.TransmittedBytes) / elapsedSeconds;
        if (!double.IsFinite(receiveRate) || !double.IsFinite(transmitRate))
        {
            const string diagnostic = "Network rate calculation produced a non-finite value.";
            return new NetworkReadingResult(
                Unavailable(NetworkReceiveRateSensorId, capturedAt, diagnostic),
                Unavailable(NetworkTransmitRateSensorId, capturedAt, diagnostic),
                $"network: {diagnostic}");
        }

        return new NetworkReadingResult(
            Good(NetworkReceiveRateSensorId, receiveRate, capturedAt),
            Good(NetworkTransmitRateSensorId, transmitRate, capturedAt),
            null);
    }

    private static SystemDriveReadingResult CreateSystemDriveReading(
        ProbeResult<DriveSpaceCounters> result,
        DateTimeOffset capturedAt)
    {
        if (!result.IsSuccess)
        {
            var diagnostic = Diagnostic("system drive", result.Diagnostic);
            return new SystemDriveReadingResult(
                Unavailable(SystemDriveFreeSpaceSensorId, capturedAt, diagnostic), diagnostic);
        }

        var counters = result.Value!.Value;
        if (counters.TotalBytes == 0 || counters.AvailableBytes > counters.TotalBytes)
        {
            const string diagnostic = "System-drive space counters were inconsistent.";
            return new SystemDriveReadingResult(
                Unavailable(SystemDriveFreeSpaceSensorId, capturedAt, diagnostic),
                $"system drive: {diagnostic}");
        }

        var freePercent = 100d * counters.AvailableBytes / counters.TotalBytes;
        return !double.IsFinite(freePercent)
            ? new SystemDriveReadingResult(
                Unavailable(SystemDriveFreeSpaceSensorId, capturedAt,
                    "System-drive free-space calculation produced a non-finite value."),
                "system drive: Free-space calculation produced a non-finite value.")
            : new SystemDriveReadingResult(
                Good(SystemDriveFreeSpaceSensorId, freePercent, capturedAt), null);
    }

    private static ProbeResult<T> SafeRead<T>(Func<ProbeResult<T>> read, string source)
        where T : struct
    {
        try
        {
            return read();
        }
        catch (Exception exception)
        {
            return ProbeResult<T>.Unavailable(
                $"{source} probe failed ({exception.GetType().Name}).");
        }
    }

    private static SensorReading Good(string sensorId, double value, DateTimeOffset capturedAt) =>
        new(
            sensorId,
            Math.Round(value, 2, MidpointRounding.AwayFromZero),
            SensorQuality.Good,
            capturedAt);

    private static SensorReading Unavailable(
        string sensorId,
        DateTimeOffset capturedAt,
        string diagnostic) =>
        new(sensorId, null, SensorQuality.Unavailable, capturedAt, Truncate(diagnostic, 1_024));

    private static string Diagnostic(string source, string? diagnostic) =>
        $"{source}: {diagnostic ?? "Telemetry is unavailable."}";

    private static string Truncate(string value, int maximumLength) =>
        value.Length <= maximumLength ? value : value[..maximumLength];

    private readonly record struct TimedNetworkCounters(
        NetworkByteCounters Counters,
        DateTimeOffset CapturedAt);

    private readonly record struct TimedCpuCounters(
        CpuTimeCounters Counters,
        DateTimeOffset CapturedAt);

    private readonly record struct CpuReadingResult(
        SensorReading Reading,
        string? FailureDiagnostic);

    private readonly record struct MemoryReadingResult(
        SensorReading Utilization,
        SensorReading UsedBytes,
        SensorReading AvailableBytes,
        SensorReading TotalBytes,
        string? FailureDiagnostic);

    private readonly record struct NetworkReadingResult(
        SensorReading Receive,
        SensorReading Transmit,
        string? FailureDiagnostic);

    private readonly record struct SystemDriveReadingResult(
        SensorReading Reading,
        string? FailureDiagnostic);
}
