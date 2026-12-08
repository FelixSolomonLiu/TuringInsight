// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Domain;

namespace HardwareDashboard.Application;

/// <summary>
/// Provides read-only aggregate operating-system telemetry without elevation, drivers,
/// external processes, network access, third-party packages, or hardware writes.
/// </summary>
public sealed class RuntimeSystemTelemetryProvider : IHardwareProvider, IDisposable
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
    public const string MemoryCommittedBytesSensorId = "runtime-system/memory/0/data-size/committed";
    public const string MemoryCommitLimitBytesSensorId = "runtime-system/memory/0/data-size/commit-limit";
    public const string MemoryCachedBytesSensorId = "runtime-system/memory/0/data-size/cached";
    public const string MemoryKernelPagedBytesSensorId = "runtime-system/memory/0/data-size/kernel-paged";
    public const string MemoryKernelNonpagedBytesSensorId = "runtime-system/memory/0/data-size/kernel-nonpaged";
    public const string ProcessCountSensorId = "runtime-system/os/0/count/processes";
    public const string ThreadCountSensorId = "runtime-system/os/0/count/threads";
    public const string HandleCountSensorId = "runtime-system/os/0/count/handles";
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
            HardwareCapability.Utilization,
            properties: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["source"] = "Windows PDH Processor Information / % Processor Utility; fallback GetSystemTimes",
                ["measurement"] = "Task Manager-aligned aggregate processor utility",
            }),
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
            200),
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
            MemoryCommittedBytesSensorId,
            MemoryDeviceId,
            "Memory Committed Bytes",
            SensorKind.DataSize,
            SensorUnit.Byte,
            0),
        new(
            MemoryCommitLimitBytesSensorId,
            MemoryDeviceId,
            "Memory Commit Limit Bytes",
            SensorKind.DataSize,
            SensorUnit.Byte,
            0),
        new(
            MemoryCachedBytesSensorId,
            MemoryDeviceId,
            "Memory System Cache Bytes",
            SensorKind.DataSize,
            SensorUnit.Byte,
            0),
        new(
            MemoryKernelPagedBytesSensorId,
            MemoryDeviceId,
            "Memory Kernel Paged Pool Bytes",
            SensorKind.DataSize,
            SensorUnit.Byte,
            0),
        new(
            MemoryKernelNonpagedBytesSensorId,
            MemoryDeviceId,
            "Memory Kernel Non-Paged Pool Bytes",
            SensorKind.DataSize,
            SensorUnit.Byte,
            0),
        new(
            ProcessCountSensorId,
            CpuDeviceId,
            "OS Process Count",
            SensorKind.Unknown,
            SensorUnit.None,
            0),
        new(
            ThreadCountSensorId,
            CpuDeviceId,
            "OS Thread Count",
            SensorKind.Unknown,
            SensorUnit.None,
            0),
        new(
            HandleCountSensorId,
            CpuDeviceId,
            "OS Handle Count",
            SensorKind.Unknown,
            SensorUnit.None,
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
    private readonly IProcessorUtilityTelemetryProbe _processorUtilityProbe;
    private readonly TimeProvider _timeProvider;
    private TimedCpuCounters? _previousCpuCounters;
    private TimedNetworkCounters? _previousNetworkCounters;
    private long _sequence = -1;
    private int _disposeState;

    public RuntimeSystemTelemetryProvider(TimeProvider? timeProvider = null)
        : this(
            new SystemTelemetryProbe(),
            ProcessorUtilityTelemetryProbeFactory.Create(),
            timeProvider)
    {
    }

    internal RuntimeSystemTelemetryProvider(
        ISystemTelemetryProbe probe,
        TimeProvider? timeProvider = null)
        : this(probe, new UnsupportedProcessorUtilityTelemetryProbe(), timeProvider)
    {
    }

    internal RuntimeSystemTelemetryProvider(
        ISystemTelemetryProbe probe,
        IProcessorUtilityTelemetryProbe processorUtilityProbe,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(processorUtilityProbe);
        _probe = probe;
        _processorUtilityProbe = processorUtilityProbe;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public string Id => ProviderId;

    public string DisplayName => "Runtime system telemetry";

    public ValueTask<HardwareSnapshot> CaptureAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_captureLock)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var capturedAt = _timeProvider.GetUtcNow();

            var cpuProbe = SafeRead(_probe.ReadCpuTimeCounters, "CPU");
            var cpuUtilityProbe = SafeReadProcessorUtility(_processorUtilityProbe);
            cancellationToken.ThrowIfCancellationRequested();
            var memoryProbe = SafeRead(_probe.ReadMemoryCounters, "memory");
            cancellationToken.ThrowIfCancellationRequested();
            var networkProbe = SafeRead(_probe.ReadNetworkByteCounters, "network");
            cancellationToken.ThrowIfCancellationRequested();
            var systemDriveProbe = SafeRead(_probe.ReadSystemDriveSpaceCounters, "system drive");
            cancellationToken.ThrowIfCancellationRequested();

            var cpu = CreateCpuReading(cpuProbe, cpuUtilityProbe, capturedAt);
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
                memory.CommittedBytes,
                memory.CommitLimitBytes,
                memory.CachedBytes,
                memory.KernelPagedBytes,
                memory.KernelNonpagedBytes,
                memory.ProcessCount,
                memory.ThreadCount,
                memory.HandleCount,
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
        ProbeResult<ProcessorUtilityProbeResult> utilityResult,
        DateTimeOffset capturedAt)
    {
        var busyTimeReading = CreateBusyTimeCpuReading(result, capturedAt);
        var utility = utilityResult.Value;
        if (utilityResult.IsSuccess &&
            utility.HasValue &&
            utility.Value.Percent is >= 0 and <= 200 &&
            double.IsFinite(utility.Value.Percent.Value))
        {
            return new CpuReadingResult(
                Good(
                    CpuUtilizationSensorId,
                    utility.Value.Percent.Value,
                    capturedAt,
                    utility.Value.Diagnostic),
                null);
        }

        if (busyTimeReading.Reading.Quality == SensorQuality.Good)
        {
            var diagnostic = utilityResult.IsSuccess
                ? utilityResult.Value?.Diagnostic
                : utilityResult.Diagnostic;
            return busyTimeReading with
            {
                Reading = new SensorReading(
                    busyTimeReading.Reading.SensorId,
                    busyTimeReading.Reading.Value,
                    busyTimeReading.Reading.Quality,
                    busyTimeReading.Reading.SampledAt,
                    diagnostic),
            };
        }

        return busyTimeReading;
    }

    private CpuReadingResult CreateBusyTimeCpuReading(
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

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposeState, 1) != 0)
        {
            return;
        }

        if (_processorUtilityProbe is IDisposable disposable)
        {
            disposable.Dispose();
        }

        GC.SuppressFinalize(this);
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
                Unavailable(MemoryCommittedBytesSensorId, capturedAt, diagnostic),
                Unavailable(MemoryCommitLimitBytesSensorId, capturedAt, diagnostic),
                Unavailable(MemoryCachedBytesSensorId, capturedAt, diagnostic),
                Unavailable(MemoryKernelPagedBytesSensorId, capturedAt, diagnostic),
                Unavailable(MemoryKernelNonpagedBytesSensorId, capturedAt, diagnostic),
                Unavailable(ProcessCountSensorId, capturedAt, diagnostic),
                Unavailable(ThreadCountSensorId, capturedAt, diagnostic),
                Unavailable(HandleCountSensorId, capturedAt, diagnostic),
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
                Unavailable(MemoryCommittedBytesSensorId, capturedAt, diagnostic),
                Unavailable(MemoryCommitLimitBytesSensorId, capturedAt, diagnostic),
                Unavailable(MemoryCachedBytesSensorId, capturedAt, diagnostic),
                Unavailable(MemoryKernelPagedBytesSensorId, capturedAt, diagnostic),
                Unavailable(MemoryKernelNonpagedBytesSensorId, capturedAt, diagnostic),
                Unavailable(ProcessCountSensorId, capturedAt, diagnostic),
                Unavailable(ThreadCountSensorId, capturedAt, diagnostic),
                Unavailable(HandleCountSensorId, capturedAt, diagnostic),
                $"memory: {diagnostic}");
        }

        var usedBytes = counters.TotalBytes - counters.AvailableBytes;
        var utilization = 100d * usedBytes / counters.TotalBytes;
        return new MemoryReadingResult(
            Good(MemoryUtilizationSensorId, utilization, capturedAt),
            Good(MemoryUsedBytesSensorId, usedBytes, capturedAt),
            Good(MemoryAvailableBytesSensorId, counters.AvailableBytes, capturedAt),
            Good(MemoryTotalBytesSensorId, counters.TotalBytes, capturedAt),
            counters.CommittedBytes.HasValue && counters.CommitLimitBytes.HasValue
                ? Good(MemoryCommittedBytesSensorId, counters.CommittedBytes.Value, capturedAt)
                : Unavailable(MemoryCommittedBytesSensorId, capturedAt, "Memory commit counters are unavailable."),
            counters.CommittedBytes.HasValue && counters.CommitLimitBytes.HasValue
                ? Good(MemoryCommitLimitBytesSensorId, counters.CommitLimitBytes.Value, capturedAt)
                : Unavailable(MemoryCommitLimitBytesSensorId, capturedAt, "Memory commit counters are unavailable."),
            counters.CachedBytes.HasValue
                ? Good(MemoryCachedBytesSensorId, counters.CachedBytes.Value, capturedAt)
                : Unavailable(MemoryCachedBytesSensorId, capturedAt, "Memory system-cache counter is unavailable."),
            counters.KernelPagedBytes.HasValue
                ? Good(MemoryKernelPagedBytesSensorId, counters.KernelPagedBytes.Value, capturedAt)
                : Unavailable(MemoryKernelPagedBytesSensorId, capturedAt, "Kernel paged-pool counter is unavailable."),
            counters.KernelNonpagedBytes.HasValue
                ? Good(MemoryKernelNonpagedBytesSensorId, counters.KernelNonpagedBytes.Value, capturedAt)
                : Unavailable(MemoryKernelNonpagedBytesSensorId, capturedAt, "Kernel non-paged-pool counter is unavailable."),
            counters.ProcessCount.HasValue
                ? Good(ProcessCountSensorId, counters.ProcessCount.Value, capturedAt)
                : Unavailable(ProcessCountSensorId, capturedAt, "OS process count is unavailable."),
            counters.ThreadCount.HasValue
                ? Good(ThreadCountSensorId, counters.ThreadCount.Value, capturedAt)
                : Unavailable(ThreadCountSensorId, capturedAt, "OS thread count is unavailable."),
            counters.HandleCount.HasValue
                ? Good(HandleCountSensorId, counters.HandleCount.Value, capturedAt)
                : Unavailable(HandleCountSensorId, capturedAt, "OS handle count is unavailable."),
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

    private static ProbeResult<ProcessorUtilityProbeResult> SafeReadProcessorUtility(
        IProcessorUtilityTelemetryProbe probe)
    {
        try
        {
            var result = probe.Capture();
            return result.Percent is { } percent && (!double.IsFinite(percent) || percent < 0 || percent > 200)
                ? ProbeResult<ProcessorUtilityProbeResult>.Unavailable(
                    "CPU utility probe returned a value outside the supported range.")
                : ProbeResult<ProcessorUtilityProbeResult>.Success(result);
        }
        catch (Exception exception)
        {
            return ProbeResult<ProcessorUtilityProbeResult>.Unavailable(
                $"CPU utility probe failed ({exception.GetType().Name}).");
        }
    }

    private static SensorReading Good(
        string sensorId,
        double value,
        DateTimeOffset capturedAt,
        string? diagnostic = null) =>
        new(
            sensorId,
            Math.Round(value, 2, MidpointRounding.AwayFromZero),
            SensorQuality.Good,
            capturedAt,
            diagnostic);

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
        SensorReading CommittedBytes,
        SensorReading CommitLimitBytes,
        SensorReading CachedBytes,
        SensorReading KernelPagedBytes,
        SensorReading KernelNonpagedBytes,
        SensorReading ProcessCount,
        SensorReading ThreadCount,
        SensorReading HandleCount,
        string? FailureDiagnostic);

    private readonly record struct NetworkReadingResult(
        SensorReading Receive,
        SensorReading Transmit,
        string? FailureDiagnostic);

    private readonly record struct SystemDriveReadingResult(
        SensorReading Reading,
        string? FailureDiagnostic);
}
