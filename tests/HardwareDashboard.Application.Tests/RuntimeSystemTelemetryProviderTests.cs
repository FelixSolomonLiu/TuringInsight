// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Application;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application.Tests;

public sealed class RuntimeSystemTelemetryProviderTests
{
    private static readonly DateTimeOffset FixedNow =
        new(2026, 8, 26, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task FirstCapture_ExposesStableReadOnlyShapeAndDoesNotInventRates()
    {
        var probe = new QueueSystemTelemetryProbe(
            [Success(new CpuTimeCounters(1_000, 600))],
            [Success(new MemoryCounters(1_000, 250, 700, 1_500, 320, 64, 32, 180, 2_400, 75_000))],
            [Success(new NetworkByteCounters(100, 200))]);
        var provider = new RuntimeSystemTelemetryProvider(probe, new MutableTimeProvider(FixedNow));

        var snapshot = await provider.CaptureAsync();

        Assert.Equal(RuntimeSystemTelemetryProvider.ProviderId, provider.Id);
        Assert.Equal(0, snapshot.Sequence);
        Assert.Equal(FixedNow, snapshot.CapturedAt);
        Assert.Equal(
            [
                RuntimeSystemTelemetryProvider.CpuDeviceId,
                RuntimeSystemTelemetryProvider.MemoryDeviceId,
                RuntimeSystemTelemetryProvider.NetworkDeviceId,
                RuntimeSystemTelemetryProvider.SystemDriveDeviceId,
            ],
            snapshot.Devices.Select(static device => device.Id));
        Assert.Equal(
            [
                RuntimeSystemTelemetryProvider.CpuUtilizationSensorId,
                RuntimeSystemTelemetryProvider.MemoryUtilizationSensorId,
                RuntimeSystemTelemetryProvider.MemoryUsedBytesSensorId,
                RuntimeSystemTelemetryProvider.MemoryAvailableBytesSensorId,
                RuntimeSystemTelemetryProvider.MemoryTotalBytesSensorId,
                RuntimeSystemTelemetryProvider.MemoryCommittedBytesSensorId,
                RuntimeSystemTelemetryProvider.MemoryCommitLimitBytesSensorId,
                RuntimeSystemTelemetryProvider.MemoryCachedBytesSensorId,
                RuntimeSystemTelemetryProvider.MemoryKernelPagedBytesSensorId,
                RuntimeSystemTelemetryProvider.MemoryKernelNonpagedBytesSensorId,
                RuntimeSystemTelemetryProvider.ProcessCountSensorId,
                RuntimeSystemTelemetryProvider.ThreadCountSensorId,
                RuntimeSystemTelemetryProvider.HandleCountSensorId,
                RuntimeSystemTelemetryProvider.NetworkReceiveRateSensorId,
                RuntimeSystemTelemetryProvider.NetworkTransmitRateSensorId,
                RuntimeSystemTelemetryProvider.SystemDriveFreeSpaceSensorId,
            ],
            snapshot.Sensors.Select(static sensor => sensor.Id));
        Assert.All(snapshot.Devices, static device =>
            Assert.False(device.Capabilities.HasFlag(HardwareCapability.FanControl)));
        Assert.DoesNotContain(snapshot.Sensors, static sensor =>
            sensor.Kind is SensorKind.Temperature or SensorKind.FanSpeed);

        AssertReading(snapshot, RuntimeSystemTelemetryProvider.MemoryUtilizationSensorId, 75, SensorQuality.Good);
        AssertReading(snapshot, RuntimeSystemTelemetryProvider.MemoryUsedBytesSensorId, 750, SensorQuality.Good);
        AssertReading(snapshot, RuntimeSystemTelemetryProvider.MemoryAvailableBytesSensorId, 250, SensorQuality.Good);
        AssertReading(snapshot, RuntimeSystemTelemetryProvider.MemoryTotalBytesSensorId, 1_000, SensorQuality.Good);
        AssertReading(snapshot, RuntimeSystemTelemetryProvider.MemoryCommittedBytesSensorId, 700, SensorQuality.Good);
        AssertReading(snapshot, RuntimeSystemTelemetryProvider.MemoryCommitLimitBytesSensorId, 1_500, SensorQuality.Good);
        AssertReading(snapshot, RuntimeSystemTelemetryProvider.MemoryCachedBytesSensorId, 320, SensorQuality.Good);
        AssertReading(snapshot, RuntimeSystemTelemetryProvider.MemoryKernelPagedBytesSensorId, 64, SensorQuality.Good);
        AssertReading(snapshot, RuntimeSystemTelemetryProvider.MemoryKernelNonpagedBytesSensorId, 32, SensorQuality.Good);
        AssertReading(snapshot, RuntimeSystemTelemetryProvider.ProcessCountSensorId, 180, SensorQuality.Good);
        AssertReading(snapshot, RuntimeSystemTelemetryProvider.ThreadCountSensorId, 2_400, SensorQuality.Good);
        AssertReading(snapshot, RuntimeSystemTelemetryProvider.HandleCountSensorId, 75_000, SensorQuality.Good);
        AssertReading(snapshot, RuntimeSystemTelemetryProvider.SystemDriveFreeSpaceSensorId, 25, SensorQuality.Good);
        AssertUnavailableWarmUp(snapshot, RuntimeSystemTelemetryProvider.CpuUtilizationSensorId);
        AssertUnavailableWarmUp(snapshot, RuntimeSystemTelemetryProvider.NetworkReceiveRateSensorId);
        AssertUnavailableWarmUp(snapshot, RuntimeSystemTelemetryProvider.NetworkTransmitRateSensorId);
        Assert.Equal(ProviderHealth.Healthy, Assert.Single(snapshot.Providers).Health);
    }

    [Fact]
    public async Task SecondCapture_ComputesCpuMemoryAndNetworkDeltas()
    {
        var time = new MutableTimeProvider(FixedNow);
        var probe = new QueueSystemTelemetryProbe(
            [
                Success(new CpuTimeCounters(1_000, 600)),
                Success(new CpuTimeCounters(1_300, 700)),
            ],
            [
                Success(new MemoryCounters(1_000, 250)),
                Success(new MemoryCounters(1_000, 400)),
            ],
            [
                Success(new NetworkByteCounters(100, 200)),
                Success(new NetworkByteCounters(500, 800)),
            ]);
        var provider = new RuntimeSystemTelemetryProvider(probe, time);

        await provider.CaptureAsync();
        time.Advance(TimeSpan.FromSeconds(2));
        var snapshot = await provider.CaptureAsync();

        Assert.Equal(1, snapshot.Sequence);
        AssertReading(snapshot, RuntimeSystemTelemetryProvider.CpuUtilizationSensorId, 66.67, SensorQuality.Good);
        AssertReading(snapshot, RuntimeSystemTelemetryProvider.MemoryUtilizationSensorId, 60, SensorQuality.Good);
        AssertReading(snapshot, RuntimeSystemTelemetryProvider.MemoryUsedBytesSensorId, 600, SensorQuality.Good);
        AssertReading(snapshot, RuntimeSystemTelemetryProvider.MemoryAvailableBytesSensorId, 400, SensorQuality.Good);
        AssertReading(snapshot, RuntimeSystemTelemetryProvider.MemoryTotalBytesSensorId, 1_000, SensorQuality.Good);
        AssertReading(snapshot, RuntimeSystemTelemetryProvider.NetworkReceiveRateSensorId, 200, SensorQuality.Good);
        AssertReading(snapshot, RuntimeSystemTelemetryProvider.NetworkTransmitRateSensorId, 300, SensorQuality.Good);
        AssertReading(snapshot, RuntimeSystemTelemetryProvider.SystemDriveFreeSpaceSensorId, 25, SensorQuality.Good);
        Assert.Equal(ProviderHealth.Healthy, Assert.Single(snapshot.Providers).Health);
    }

    [Fact]
    public async Task ProcessorUtility_IsPreferredWhenWindowsExposesIt()
    {
        var probe = new QueueSystemTelemetryProbe(
            [Success(new CpuTimeCounters(1_000, 600))],
            [Success(new MemoryCounters(1_000, 250))],
            [Success(new NetworkByteCounters(100, 200))]);
        var provider = new RuntimeSystemTelemetryProvider(
            probe,
            new FixedProcessorUtilityProbe(64.25),
            new MutableTimeProvider(FixedNow));

        var snapshot = await provider.CaptureAsync();

        AssertReading(snapshot, RuntimeSystemTelemetryProvider.CpuUtilizationSensorId, 64.25, SensorQuality.Good);
        var cpu = snapshot.Readings.Single(reading =>
            reading.SensorId == RuntimeSystemTelemetryProvider.CpuUtilizationSensorId);
        Assert.Contains("Processor Utility", cpu.Diagnostic, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProcessorUtility_AboveOneHundredIsRetainedAsRawReading()
    {
        var probe = new QueueSystemTelemetryProbe(
            [Success(new CpuTimeCounters(1_000, 600))],
            [Success(new MemoryCounters(1_000, 250))],
            [Success(new NetworkByteCounters(100, 200))]);
        var provider = new RuntimeSystemTelemetryProvider(
            probe, new FixedProcessorUtilityProbe(126.65), new MutableTimeProvider(FixedNow));

        var snapshot = await provider.CaptureAsync();

        AssertReading(snapshot, RuntimeSystemTelemetryProvider.CpuUtilizationSensorId, 126.65, SensorQuality.Good);
    }

    [Fact]
    public async Task CounterRegression_IsUnavailableInsteadOfZeroAndResetsBaseline()
    {
        var time = new MutableTimeProvider(FixedNow);
        var probe = new QueueSystemTelemetryProbe(
            [
                Success(new CpuTimeCounters(1_000, 600)),
                Success(new CpuTimeCounters(900, 500)),
                Success(new CpuTimeCounters(1_100, 550)),
            ],
            [
                Success(new MemoryCounters(1_000, 200)),
                Success(new MemoryCounters(1_000, 200)),
                Success(new MemoryCounters(1_000, 200)),
            ],
            [
                Success(new NetworkByteCounters(500, 500)),
                Success(new NetworkByteCounters(100, 100)),
                Success(new NetworkByteCounters(300, 500)),
            ]);
        var provider = new RuntimeSystemTelemetryProvider(probe, time);

        await provider.CaptureAsync();
        time.Advance(TimeSpan.FromSeconds(1));
        var regressed = await provider.CaptureAsync();

        AssertReading(
            regressed,
            RuntimeSystemTelemetryProvider.CpuUtilizationSensorId,
            null,
            SensorQuality.Unavailable);
        AssertReading(
            regressed,
            RuntimeSystemTelemetryProvider.NetworkReceiveRateSensorId,
            null,
            SensorQuality.Unavailable);
        Assert.Equal(ProviderHealth.Degraded, Assert.Single(regressed.Providers).Health);

        time.Advance(TimeSpan.FromSeconds(1));
        var recovered = await provider.CaptureAsync();

        AssertReading(recovered, RuntimeSystemTelemetryProvider.CpuUtilizationSensorId, 75, SensorQuality.Good);
        AssertReading(recovered, RuntimeSystemTelemetryProvider.NetworkReceiveRateSensorId, 200, SensorQuality.Good);
        AssertReading(recovered, RuntimeSystemTelemetryProvider.NetworkTransmitRateSensorId, 400, SensorQuality.Good);
        Assert.Equal(ProviderHealth.Healthy, Assert.Single(recovered.Providers).Health);
    }

    [Fact]
    public async Task ProbeFailures_AreIsolatedAndReflectedInProviderHealth()
    {
        var probe = new QueueSystemTelemetryProbe(
            [ProbeResult<CpuTimeCounters>.Unavailable("CPU counter denied.")],
            [Success(new MemoryCounters(2_000, 500))],
            [ProbeResult<NetworkByteCounters>.Unavailable("Network counter denied.")]);
        var provider = new RuntimeSystemTelemetryProvider(probe, new MutableTimeProvider(FixedNow));

        var snapshot = await provider.CaptureAsync();

        AssertReading(
            snapshot,
            RuntimeSystemTelemetryProvider.CpuUtilizationSensorId,
            null,
            SensorQuality.Unavailable);
        AssertReading(snapshot, RuntimeSystemTelemetryProvider.MemoryUtilizationSensorId, 75, SensorQuality.Good);
        AssertReading(
            snapshot,
            RuntimeSystemTelemetryProvider.NetworkReceiveRateSensorId,
            null,
            SensorQuality.Unavailable);

        var status = Assert.Single(snapshot.Providers);
        Assert.Equal(ProviderHealth.Degraded, status.Health);
        Assert.Contains("CPU counter denied", status.Diagnostic, StringComparison.Ordinal);
        Assert.Contains("Network counter denied", status.Diagnostic, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SystemDriveSpaceFailure_IsUnavailableInsteadOfPretendingTheDriveIsFull()
    {
        var probe = new QueueSystemTelemetryProbe(
            [Success(new CpuTimeCounters(1_000, 600))],
            [Success(new MemoryCounters(1_000, 250))],
            [Success(new NetworkByteCounters(100, 200))],
            [ProbeResult<DriveSpaceCounters>.Unavailable("System drive is not ready.")]);
        var provider = new RuntimeSystemTelemetryProvider(probe, new MutableTimeProvider(FixedNow));

        var snapshot = await provider.CaptureAsync();

        AssertReading(
            snapshot,
            RuntimeSystemTelemetryProvider.SystemDriveFreeSpaceSensorId,
            null,
            SensorQuality.Unavailable);
        Assert.Equal(ProviderHealth.Degraded, Assert.Single(snapshot.Providers).Health);
    }

    [Fact]
    public async Task ThrowingProbe_IsContainedAndCancellationIsObserved()
    {
        var provider = new RuntimeSystemTelemetryProvider(
            new ThrowingSystemTelemetryProbe(),
            new MutableTimeProvider(FixedNow));

        var snapshot = await provider.CaptureAsync();

        Assert.All(snapshot.Readings, static reading =>
            Assert.Equal(SensorQuality.Unavailable, reading.Quality));
        Assert.Equal(ProviderHealth.Unavailable, Assert.Single(snapshot.Providers).Health);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await provider.CaptureAsync(cancellation.Token));
    }

    [Fact]
    public void LinuxProcParsers_ReadAggregateCountersAndRejectMalformedInput()
    {
        var cpu = LinuxProcTelemetryParser.ParseCpuTimeCounters(
            ["cpu  100 20 30 400 50 5 6 7 0 0", "cpu0 1 2 3 4"]);
        var memory = LinuxProcTelemetryParser.ParseMemoryCounters(
            [
                "MemTotal:       1000 kB",
                "MemFree: 50 kB",
                "MemAvailable: 250 kB",
                "CommitLimit: 2000 kB",
                "Committed_AS: 750 kB",
                "Cached: 125 kB",
            ]);
        var network = LinuxProcTelemetryParser.ParseNetworkByteCounters(
            [
                "Inter-| Receive | Transmit",
                " lo: 900 0 0 0 0 0 0 0 800 0 0 0 0 0 0 0",
                "eth0: 100 1 2 3 4 5 6 7 200 1 2 3 4 5 6 7",
                "wlan0: 300 1 2 3 4 5 6 7 400 1 2 3 4 5 6 7",
            ]);

        Assert.True(cpu.IsSuccess);
        Assert.Equal(new CpuTimeCounters(618, 450), cpu.Value);
        Assert.True(memory.IsSuccess);
        Assert.Equal(new MemoryCounters(1_024_000, 256_000, 768_000, 2_048_000, 128_000), memory.Value);
        Assert.True(network.IsSuccess);
        Assert.Equal(new NetworkByteCounters(400, 600, "eth0\nwlan0"), network.Value);

        Assert.False(LinuxProcTelemetryParser.ParseCpuTimeCounters(["intr 1"]).IsSuccess);
        Assert.False(LinuxProcTelemetryParser.ParseMemoryCounters(["MemTotal: nope kB"]).IsSuccess);
        Assert.False(LinuxProcTelemetryParser.ParseNetworkByteCounters(["eth0: nope"]).IsSuccess);
    }

    [Fact]
    public async Task NetworkInterfaceSetChange_ResetsBaselineInsteadOfCreatingASpike()
    {
        var time = new MutableTimeProvider(FixedNow);
        var probe = new QueueSystemTelemetryProbe(
            [
                Success(new CpuTimeCounters(1_000, 600)),
                Success(new CpuTimeCounters(1_300, 700)),
                Success(new CpuTimeCounters(1_600, 800)),
            ],
            [
                Success(new MemoryCounters(1_000, 250)),
                Success(new MemoryCounters(1_000, 250)),
                Success(new MemoryCounters(1_000, 250)),
            ],
            [
                Success(new NetworkByteCounters(100, 200, "ethernet")),
                Success(new NetworkByteCounters(1_000_000, 2_000_000, "ethernet\nwifi")),
                Success(new NetworkByteCounters(1_000_200, 2_000_300, "ethernet\nwifi")),
            ]);
        var provider = new RuntimeSystemTelemetryProvider(probe, time);

        await provider.CaptureAsync();
        time.Advance(TimeSpan.FromSeconds(1));
        var membershipChanged = await provider.CaptureAsync();
        time.Advance(TimeSpan.FromSeconds(1));
        var recovered = await provider.CaptureAsync();

        AssertReading(
            membershipChanged,
            RuntimeSystemTelemetryProvider.NetworkReceiveRateSensorId,
            null,
            SensorQuality.Unavailable);
        Assert.Contains(
            "membership changed",
            membershipChanged.Readings.Single(reading =>
                reading.SensorId == RuntimeSystemTelemetryProvider.NetworkReceiveRateSensorId).Diagnostic,
            StringComparison.OrdinalIgnoreCase);
        AssertReading(
            recovered,
            RuntimeSystemTelemetryProvider.NetworkReceiveRateSensorId,
            200,
            SensorQuality.Good);
        AssertReading(
            recovered,
            RuntimeSystemTelemetryProvider.NetworkTransmitRateSensorId,
            300,
            SensorQuality.Good);
    }

    [Fact]
    public async Task LongSamplingGap_ResetsCpuAndNetworkBaselinesInsteadOfReportingLongWindowAverages()
    {
        var time = new MutableTimeProvider(FixedNow);
        var probe = new QueueSystemTelemetryProbe(
            [
                Success(new CpuTimeCounters(1_000, 600)),
                Success(new CpuTimeCounters(1_300, 700)),
                Success(new CpuTimeCounters(1_600, 800)),
            ],
            [
                Success(new MemoryCounters(1_000, 250)),
                Success(new MemoryCounters(1_000, 250)),
                Success(new MemoryCounters(1_000, 250)),
            ],
            [
                Success(new NetworkByteCounters(100, 200)),
                Success(new NetworkByteCounters(500, 800)),
                Success(new NetworkByteCounters(700, 1_000)),
            ]);
        var provider = new RuntimeSystemTelemetryProvider(probe, time);

        await provider.CaptureAsync();
        time.Advance(TimeSpan.FromSeconds(16));
        var afterGap = await provider.CaptureAsync();
        time.Advance(TimeSpan.FromSeconds(1));
        var recovered = await provider.CaptureAsync();

        AssertReading(
            afterGap,
            RuntimeSystemTelemetryProvider.CpuUtilizationSensorId,
            null,
            SensorQuality.Unavailable);
        AssertReading(
            afterGap,
            RuntimeSystemTelemetryProvider.NetworkReceiveRateSensorId,
            null,
            SensorQuality.Unavailable);
        Assert.Contains(
            "gap exceeded",
            afterGap.Readings.Single(reading =>
                reading.SensorId == RuntimeSystemTelemetryProvider.NetworkReceiveRateSensorId).Diagnostic,
            StringComparison.OrdinalIgnoreCase);
        AssertReading(recovered, RuntimeSystemTelemetryProvider.CpuUtilizationSensorId, 66.67, SensorQuality.Good);
        AssertReading(recovered, RuntimeSystemTelemetryProvider.NetworkReceiveRateSensorId, 200, SensorQuality.Good);
        AssertReading(recovered, RuntimeSystemTelemetryProvider.NetworkTransmitRateSensorId, 200, SensorQuality.Good);
    }

    private static ProbeResult<T> Success<T>(T value)
        where T : struct => ProbeResult<T>.Success(value);

    private static void AssertUnavailableWarmUp(HardwareSnapshot snapshot, string sensorId)
    {
        var reading = snapshot.Readings.Single(reading => reading.SensorId == sensorId);
        Assert.Null(reading.Value);
        Assert.Equal(SensorQuality.Unavailable, reading.Quality);
        Assert.Contains("second", reading.Diagnostic, StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertReading(
        HardwareSnapshot snapshot,
        string sensorId,
        double? expectedValue,
        SensorQuality expectedQuality)
    {
        var reading = snapshot.Readings.Single(reading => reading.SensorId == sensorId);
        Assert.Equal(expectedValue, reading.Value);
        Assert.Equal(expectedQuality, reading.Quality);
    }

    private sealed class MutableTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan duration) => _now += duration;
    }

    private sealed class QueueSystemTelemetryProbe(
        IEnumerable<ProbeResult<CpuTimeCounters>> cpu,
        IEnumerable<ProbeResult<MemoryCounters>> memory,
        IEnumerable<ProbeResult<NetworkByteCounters>> network,
        IEnumerable<ProbeResult<DriveSpaceCounters>>? systemDrive = null) : ISystemTelemetryProbe
    {
        private readonly Queue<ProbeResult<CpuTimeCounters>> _cpu = new(cpu);
        private readonly Queue<ProbeResult<MemoryCounters>> _memory = new(memory);
        private readonly Queue<ProbeResult<NetworkByteCounters>> _network = new(network);
        private readonly Queue<ProbeResult<DriveSpaceCounters>> _systemDrive = new(systemDrive ??
            Enumerable.Repeat(
                ProbeResult<DriveSpaceCounters>.Success(new DriveSpaceCounters(1_000, 250)),
                16));

        public ProbeResult<CpuTimeCounters> ReadCpuTimeCounters() => _cpu.Dequeue();

        public ProbeResult<MemoryCounters> ReadMemoryCounters() => _memory.Dequeue();

        public ProbeResult<NetworkByteCounters> ReadNetworkByteCounters() => _network.Dequeue();

        public ProbeResult<DriveSpaceCounters> ReadSystemDriveSpaceCounters() => _systemDrive.Dequeue();
    }

    private sealed class ThrowingSystemTelemetryProbe : ISystemTelemetryProbe
    {
        public ProbeResult<CpuTimeCounters> ReadCpuTimeCounters() =>
            throw new InvalidOperationException("CPU failed.");

        public ProbeResult<MemoryCounters> ReadMemoryCounters() =>
            throw new InvalidOperationException("Memory failed.");

        public ProbeResult<NetworkByteCounters> ReadNetworkByteCounters() =>
            throw new InvalidOperationException("Network failed.");

        public ProbeResult<DriveSpaceCounters> ReadSystemDriveSpaceCounters() =>
            throw new InvalidOperationException("System drive failed.");
    }

    private sealed class FixedProcessorUtilityProbe(double percent) : IProcessorUtilityTelemetryProbe
    {
        public ProcessorUtilityProbeResult Capture() =>
            new(percent, "Windows Processor Information / % Processor Utility.");
    }
}
