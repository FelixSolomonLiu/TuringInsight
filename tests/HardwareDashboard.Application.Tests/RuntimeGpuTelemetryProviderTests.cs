// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Application;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application.Tests;

public sealed class RuntimeGpuTelemetryProviderTests
{
    private static readonly DateTimeOffset FixedNow =
        new(2026, 8, 26, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Capture_ExposesRealGpuShapeAndValuesFromProbe()
    {
        const ulong sixGibibytes = 6UL * 1024 * 1024 * 1024;
        const ulong oneGibibyte = 1024UL * 1024 * 1024;
        using var provider = new RuntimeGpuTelemetryProvider(
            new FixedGpuProbe(new GpuTelemetryProbeResult(
                [new GpuAdapterTelemetry(
                    "luid-00000000-00000001",
                    "Test GPU",
                    "Test Vendor",
                    sixGibibytes,
                    42.5,
                    oneGibibyte)],
                Supplemental: new GpuSupplementalTelemetry(61, 87.25, 1_905, 45, 1_850, Source: "Test NVML"))),
            new FixedTimeProvider(FixedNow));

        var snapshot = await provider.CaptureAsync();

        Assert.Equal(RuntimeGpuTelemetryProvider.ProviderId, provider.Id);
        Assert.Equal(FixedNow, snapshot.CapturedAt);
        var device = Assert.Single(snapshot.Devices);
        Assert.Equal(RuntimeGpuTelemetryProvider.GpuDeviceId, device.Id);
        Assert.Equal("Test GPU", device.Name);
        Assert.Equal("Test Vendor", device.Manufacturer);
        Assert.Equal(HardwareDeviceKind.Gpu, device.Kind);
        Assert.True(device.Capabilities.HasFlag(HardwareCapability.Utilization));
        Assert.True(device.Capabilities.HasFlag(HardwareCapability.Temperature));
        Assert.True(device.Capabilities.HasFlag(HardwareCapability.Power));
        Assert.True(device.Capabilities.HasFlag(HardwareCapability.FanSpeed));
        Assert.True(device.Capabilities.HasFlag(HardwareCapability.Clock));
        Assert.False(device.Capabilities.HasFlag(HardwareCapability.FanControl));

        AssertReading(
            snapshot,
            RuntimeGpuTelemetryProvider.GpuUtilizationSensorId,
            42.5,
            SensorQuality.Good);
        AssertReading(
            snapshot,
            RuntimeGpuTelemetryProvider.DedicatedMemoryUsageSensorId,
            oneGibibyte,
            SensorQuality.Good);
        AssertReading(
            snapshot,
            RuntimeGpuTelemetryProvider.DedicatedMemoryCapacitySensorId,
            sixGibibytes,
            SensorQuality.Good);
        AssertReading(snapshot, RuntimeGpuTelemetryProvider.GpuTemperatureSensorId, 61, SensorQuality.Good);
        AssertReading(snapshot, RuntimeGpuTelemetryProvider.GpuPowerSensorId, 87.25, SensorQuality.Good);
        AssertReading(snapshot, RuntimeGpuTelemetryProvider.GpuClockSensorId, 1_905, SensorQuality.Good);
        AssertReading(snapshot, RuntimeGpuTelemetryProvider.GpuFanPercentSensorId, 45, SensorQuality.Good);
        AssertReading(snapshot, RuntimeGpuTelemetryProvider.GpuFanRpmSensorId, 1_850, SensorQuality.Good);
        Assert.Equal(ProviderHealth.Healthy, Assert.Single(snapshot.Providers).Health);
    }

    [Fact]
    public async Task Capture_AggregatesBusiestAdapterAndTotalDedicatedMemory()
    {
        using var provider = new RuntimeGpuTelemetryProvider(
            new FixedGpuProbe(new GpuTelemetryProbeResult(
                [
                    new GpuAdapterTelemetry("a", "GPU A", "Vendor A", 4_000, 25, 1_000),
                    new GpuAdapterTelemetry("b", "GPU B", "Vendor B", 8_000, 72, 2_000),
                ])),
            new FixedTimeProvider(FixedNow));

        var snapshot = await provider.CaptureAsync();

        AssertReading(
            snapshot,
            RuntimeGpuTelemetryProvider.GpuUtilizationSensorId,
            72,
            SensorQuality.Good);
        AssertReading(
            snapshot,
            RuntimeGpuTelemetryProvider.DedicatedMemoryUsageSensorId,
            3_000,
            SensorQuality.Good);
        AssertReading(
            snapshot,
            RuntimeGpuTelemetryProvider.DedicatedMemoryCapacitySensorId,
            12_000,
            SensorQuality.Good);
        Assert.Equal("Graphics adapters (2)", Assert.Single(snapshot.Devices).Name);
    }

    [Fact]
    public async Task PartialAndMissingMetrics_AreNotInventedAsZero()
    {
        using var partialProvider = new RuntimeGpuTelemetryProvider(
            new FixedGpuProbe(new GpuTelemetryProbeResult(
                [
                    new GpuAdapterTelemetry("a", "GPU A", null, 4_000, 50, 1_000),
                    new GpuAdapterTelemetry(
                        "b",
                        "GPU B",
                        null,
                        0,
                        null,
                        null,
                        "GPU B utilization unavailable.",
                        "GPU B memory unavailable."),
                ])),
            new FixedTimeProvider(FixedNow));
        using var missingProvider = new RuntimeGpuTelemetryProvider(
            new FixedGpuProbe(new GpuTelemetryProbeResult([], "Unsupported test platform.")),
            new FixedTimeProvider(FixedNow));

        var partial = await partialProvider.CaptureAsync();
        var missing = await missingProvider.CaptureAsync();

        AssertReading(
            partial,
            RuntimeGpuTelemetryProvider.GpuUtilizationSensorId,
            50,
            SensorQuality.Estimated);
        AssertReading(
            partial,
            RuntimeGpuTelemetryProvider.DedicatedMemoryUsageSensorId,
            1_000,
            SensorQuality.Estimated);
        Assert.Equal(ProviderHealth.Degraded, Assert.Single(partial.Providers).Health);

        Assert.All(missing.Readings, static reading =>
        {
            Assert.Null(reading.Value);
            Assert.Equal(SensorQuality.Unavailable, reading.Quality);
        });
        Assert.Equal(ProviderHealth.Unavailable, Assert.Single(missing.Providers).Health);
    }

    [Fact]
    public async Task ZeroReportedGpuPower_IsNotPresentedAsMeasuredWatts()
    {
        using var provider = new RuntimeGpuTelemetryProvider(
            new FixedGpuProbe(new GpuTelemetryProbeResult(
                [new GpuAdapterTelemetry("a", "GPU A", null, 4_000, 30, 1_000)],
                Supplemental: new GpuSupplementalTelemetry(55, 0, 1_500, 40, 0, Source: "Test NVML"))),
            new FixedTimeProvider(FixedNow));

        var snapshot = await provider.CaptureAsync();
        var power = Assert.Single(snapshot.Readings, reading => reading.SensorId == RuntimeGpuTelemetryProvider.GpuPowerSensorId);
        Assert.Equal(SensorQuality.Unavailable, power.Quality);
        Assert.Null(power.Value);
        AssertReading(snapshot, RuntimeGpuTelemetryProvider.GpuFanRpmSensorId, 0, SensorQuality.Good);
    }

    [Fact]
    public async Task ThrowingProbe_IsContainedAndCancellationIsObserved()
    {
        using var provider = new RuntimeGpuTelemetryProvider(
            new ThrowingGpuProbe(),
            new FixedTimeProvider(FixedNow));

        var snapshot = await provider.CaptureAsync();

        Assert.Equal(ProviderHealth.Unavailable, Assert.Single(snapshot.Providers).Health);
        Assert.Contains("InvalidOperationException", snapshot.Providers[0].Diagnostic, StringComparison.Ordinal);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await provider.CaptureAsync(cancellation.Token));
    }

    [Fact]
    public void WindowsCounterParser_SumsProcessesPerEngineAndSelectsBusiestEngine()
    {
        const string adapterA = "luid_0x00000000_0x0000000a";
        const string adapterB = "luid_0x00000000_0x0000000b";
        var utilization = WindowsGpuCounterParser.AggregateUtilization(
            [
                new GpuCounterValue($"pid_1_{adapterA}_phys_0_eng_0_engtype_3D", 30),
                new GpuCounterValue($"pid_2_{adapterA}_phys_0_eng_0_engtype_3D", 25),
                new GpuCounterValue($"pid_2_{adapterA}_phys_0_eng_1_engtype_Copy", 70),
                new GpuCounterValue($"pid_3_{adapterB}_phys_0_eng_0_engtype_3D", 150),
                new GpuCounterValue("malformed", 99),
                new GpuCounterValue($"pid_4_{adapterB}_phys_0_eng_1_engtype_Copy", double.NaN),
            ]);
        var memory = WindowsGpuCounterParser.AggregateDedicatedMemory(
            [
                new GpuCounterValue($"{adapterA}_phys_0", 1024.4),
                new GpuCounterValue($"{adapterA}_phys_0", 2048),
                new GpuCounterValue($"{adapterB}_phys_0", -1),
            ]);

        Assert.Equal(70, utilization[adapterA]);
        Assert.Equal(100, utilization[adapterB]);
        Assert.Equal(2048UL, memory[adapterA]);
        Assert.False(memory.ContainsKey(adapterB));
        Assert.Equal(adapterA, WindowsGpuCounterParser.AdapterKey(0, 10));
    }

    [Fact]
    public void CounterParser_Separates3DCopyVideoDecodeAndVideoEncodeEngines()
    {
        var adapter = "luid_0x00000000_0x0000000a";
        var breakdown = WindowsGpuCounterParser.AggregateUtilizationByEngineType(
        [
            new GpuCounterValue($"pid_100_{adapter}_phys_0_eng_0_engtype_3D", 45.5),
            new GpuCounterValue($"pid_200_{adapter}_phys_0_eng_0_engtype_3D", 14.5),
            new GpuCounterValue($"pid_100_{adapter}_phys_0_eng_1_engtype_Copy", 12.0),
            new GpuCounterValue($"pid_100_{adapter}_phys_0_eng_2_engtype_VideoDecode", 28.0),
            new GpuCounterValue($"pid_100_{adapter}_phys_0_eng_3_engtype_VideoEncode", 8.5),
        ]);

        var entry = breakdown[adapter];
        Assert.Equal(60.0, entry.Engine3DPercent);
        Assert.Equal(12.0, entry.EngineCopyPercent);
        Assert.Equal(28.0, entry.EngineVideoDecodePercent);
        Assert.Equal(8.5, entry.EngineVideoEncodePercent);
    }

    [Fact]
    public void DeduplicateVirtualCloneAdapters_RemovesCounterlessIddCloneAndPreservesRealMultiGpu()
    {
        const ulong sixGib = 6UL * 1024 * 1024 * 1024;
        var physical = new GpuAdapterTelemetry(
            "luid-00000000-0000fb22",
            "NVIDIA GeForce GTX 1660 SUPER",
            "NVIDIA",
            sixGib,
            18.5,
            1_200_000_000UL);
        var iddClone = new GpuAdapterTelemetry(
            "luid-00000000-00010533",
            "NVIDIA GeForce GTX 1660 SUPER",
            "NVIDIA",
            sixGib,
            null,
            null,
            "No counter.",
            "No counter.");
        var distinctSecondGpu = new GpuAdapterTelemetry(
            "luid-00000000-00020001",
            "Intel UHD Graphics 630",
            "Intel",
            0,
            null,
            null,
            "No counter.",
            "No counter.");

        var deduped = WindowsGpuTelemetryProbe.DeduplicateVirtualCloneAdapters([physical, iddClone]);
        Assert.Single(deduped);
        Assert.Equal(physical.StableId, deduped[0].StableId);

        var multiGpu = WindowsGpuTelemetryProbe.DeduplicateVirtualCloneAdapters([physical, iddClone, distinctSecondGpu]);
        Assert.Equal(2, multiGpu.Count());
    }

    [Fact]
    public async Task Capture_UsesExactNvmlVramExposesExtendedSensorsAndMarksEstimatedPower()
    {
        const ulong dxgiTruncated = 6_291_456_000UL;
        const ulong exactSixGib = 6UL * 1024 * 1024 * 1024;
        using var provider = new RuntimeGpuTelemetryProvider(
            new FixedGpuProbe(new GpuTelemetryProbeResult(
                [new GpuAdapterTelemetry("luid-1", "NVIDIA GeForce GTX 1660 SUPER", "NVIDIA", dxgiTruncated, 12.0, 900_000_000UL)],
                Supplemental: new GpuSupplementalTelemetry(
                    TemperatureCelsius: 51,
                    PowerWatts: 7.3,
                    GraphicsClockMegahertz: 300,
                    FanPercent: 41,
                    FanRpm: 1_291,
                    MemoryClockMegahertz: 405,
                    PowerLimitWatts: 125,
                    Source: "NVIDIA NVML + NvAPI read-only",
                    HotSpotTemperatureCelsius: 63.2,
                    CoreVoltageVolts: 0.769,
                    MemoryControllerLoadPercent: 4,
                    BusInterfaceLoadPercent: 1,
                    NvmlTotalMemoryBytes: exactSixGib,
                    IsPowerEstimated: true))),
            new FixedTimeProvider(FixedNow));

        var snapshot = await provider.CaptureAsync();

        AssertReading(snapshot, RuntimeGpuTelemetryProvider.DedicatedMemoryCapacitySensorId, exactSixGib, SensorQuality.Good);
        AssertReading(snapshot, RuntimeGpuTelemetryProvider.GpuFanRpmSensorId, 1_291, SensorQuality.Good);
        AssertReading(snapshot, RuntimeGpuTelemetryProvider.GpuHotSpotTemperatureSensorId, 63.2, SensorQuality.Good);
        AssertReading(snapshot, RuntimeGpuTelemetryProvider.GpuCoreVoltageSensorId, 0.769, SensorQuality.Good);
        AssertReading(snapshot, RuntimeGpuTelemetryProvider.GpuMemoryControllerLoadSensorId, 4, SensorQuality.Good);
        AssertReading(snapshot, RuntimeGpuTelemetryProvider.GpuBusLoadSensorId, 1, SensorQuality.Good);
        AssertReading(snapshot, RuntimeGpuTelemetryProvider.GpuPowerSensorId, 7.3, SensorQuality.Estimated);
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

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FixedGpuProbe(GpuTelemetryProbeResult result) : IGpuTelemetryProbe
    {
        public GpuTelemetryProbeResult Capture() => result;
    }

    private sealed class ThrowingGpuProbe : IGpuTelemetryProbe
    {
        public GpuTelemetryProbeResult Capture() =>
            throw new InvalidOperationException("GPU probe failed.");
    }
}
