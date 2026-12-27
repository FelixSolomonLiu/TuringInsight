// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using HardwareDashboard.Application.FanControl;
using HardwareDashboard.Application.Native;
using HardwareDashboard.Contracts;
using HardwareDashboard.Domain;
using HardwareDashboard.UI.Services;
using HardwareDashboard.UI.ViewModels;

namespace HardwareDashboard.Application.Tests;

public sealed class R211EvolutionSuiteTests
{
    [Fact]
    public async Task LiquidctlExternalProvider_ParsesAioJson_AndCachesWithinCadence()
    {
        const string fixtureJson = """
            [
              {
                "bus": "hid",
                "address": "/dev/hidraw3",
                "description": "NZXT Kraken X (X53, X63 or X73)",
                "status": [
                  { "key": "Liquid temperature", "value": 33.4, "unit": "°C" },
                  { "key": "Pump speed", "value": 2160, "unit": "rpm" },
                  { "key": "Pump duty", "value": 75, "unit": "%" }
                ]
              },
              {
                "description": "Corsair Commander Pro",
                "status": [
                  { "key": "Fan 1 speed", "value": 1140, "unit": "rpm" },
                  { "key": "+12V rail", "value": 12.08, "unit": "V" }
                ]
              }
            ]
            """;

        var invokeCount = 0;
        var provider = new LiquidctlExternalProvider(_ =>
        {
            Interlocked.Increment(ref invokeCount);
            return Task.FromResult<(bool, string?, string?)>((true, fixtureJson, null));
        });

        var snap1 = await provider.CaptureAsync();
        var snap2 = await provider.CaptureAsync();

        Assert.Equal(1, invokeCount); // Second call within 5s served from cache
        Assert.Equal(2, snap1.Devices.Count);
        Assert.Equal(5, snap1.Readings.Count);
        Assert.Equal(ProviderHealth.Healthy, snap1.Providers.Single().Health);
        Assert.Contains(snap1.Readings, static r => r.Quality == SensorQuality.Good && r.Value == 33.4);
        Assert.Contains(snap1.Readings, static r => r.Quality == SensorQuality.Good && r.Value == 2160);
        Assert.True(snap2.Sequence > snap1.Sequence);
    }

    [Fact]
    public async Task LiquidctlExternalProvider_MissingBinary_ReportsCleanUnavailable()
    {
        var provider = new LiquidctlExternalProvider(_ =>
            Task.FromResult<(bool, string?, string?)>((false, null, "liquidctl not installed.")));

        var snap = await provider.CaptureAsync();
        Assert.Empty(snap.Devices);
        Assert.Empty(snap.Readings);
        Assert.Equal(ProviderHealth.Unavailable, snap.Providers.Single().Health);
    }

    [Fact]
    public void AsusLinuxThermalAdapter_SwitchesAndRestoresThermalPolicyCleanly()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "turing-asus-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var policyFile = Path.Combine(tempDir, "throttle_thermal_policy");
        try
        {
            File.WriteAllText(policyFile, "0\n");
            var machine = new MachineFingerprint("ASUSTeK COMPUTER INC.", "ROG Zephyrus G14", "ROG", "ASUSTeK", "GA402", "318", "FP-ASUS-GA402-318");
            using var adapter = new AsusLinuxThermalAdapter(machine, policyFile);

            Assert.True(adapter.Matches(machine));
            var channels = adapter.Read();
            Assert.Single(channels);
            Assert.Equal("Balanced", channels[0].Mode);
            Assert.True(channels[0].HasWriteInterface);
            Assert.Equal(FanControlTier.ThermalProfile, channels[0].Tier);

            adapter.SetThermalMode(AsusLinuxThermalAdapter.ChannelId, "Quiet");
            Assert.Equal("2", File.ReadAllText(policyFile).Trim());
            Assert.Equal("0", adapter.GetGuardianRestoreArgument(AsusLinuxThermalAdapter.ChannelId));

            adapter.Restore(AsusLinuxThermalAdapter.ChannelId);
            Assert.Equal("0", File.ReadAllText(policyFile).Trim());
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void GameHudModuleOrder_AndRtssFormatter_RespectCustomOrdering()
    {
        Assert.Equal("Gpu,Cpu,Frame,Memory", GameOverlayPreferences.NormalizeModuleOrder("gpu, cpu, fps"));
        Assert.Equal("Frame,Cpu,Gpu,Memory", GameOverlayPreferences.NormalizeModuleOrder("invalid,,"));

        var snap = new GameOverlaySnapshot(
            GameOverlaySnapshot.CurrentProtocolVersion,
            DateTimeOffset.UtcNow,
            Visible: true,
            RuntimeState: "CONNECTED",
            ProcessName: "BlackMythWukong",
            ProcessId: 4242,
            TargetLeft: 0, TargetTop: 0, TargetWidth: 1920, TargetHeight: 1080,
            Layout: "Horizontal",
            Size: "Standard",
            Position: "TopLeft",
            Opacity: 0.78,
            ShowFps: true,
            ShowOnePercentLow: true,
            ShowFrameTime: true,
            ShowCpu: true,
            ShowGpu: true,
            ShowMemory: true,
            ShowPower: true,
            ShowFans: false,
            ShowClock: false,
            AutoAdjust: true,
            MotionProfile: "Balanced",
            ShowUtilization: true,
            ShowTemperature: true,
            ShowFrequency: false,
            ShowMemoryDetails: false,
            ShowMemoryDataRate: false,
            Fps: 118,
            OnePercentLowFps: 94,
            FrameTimeMilliseconds: 8.5,
            CpuUtilizationPercent: 42,
            CpuTemperatureCelsius: 64,
            CpuClockMegahertz: 4850,
            CpuPowerWatts: 68,
            CpuFanRpm: 1420,
            GpuUtilizationPercent: 98,
            GpuTemperatureCelsius: 71,
            GpuClockMegahertz: 2520,
            GpuPowerWatts: 215,
            GpuFanRpm: 1850,
            MemoryUtilizationPercent: 56,
            MemoryUsedBytes: 18_000_000_000,
            MemoryTotalBytes: 32_000_000_000,
            MemoryConfiguredDataRateMegaTransfersPerSecond: 6000,
            ModuleOrder: "Gpu,Cpu,Frame,Memory");

        var osd = RtssSharedMemoryBridge.FormatOsdText(snap);
        var gpuPos = osd.IndexOf("GPU ", StringComparison.Ordinal);
        var cpuPos = osd.IndexOf("CPU ", StringComparison.Ordinal);
        var fpsPos = osd.IndexOf("FPS ", StringComparison.Ordinal);
        var ramPos = osd.IndexOf("RAM ", StringComparison.Ordinal);
        Assert.True(gpuPos >= 0 && gpuPos < cpuPos && cpuPos < fpsPos && fpsPos < ramPos, $"Unexpected OSD order: {osd}");
    }

    [Fact]
    public void ProcessDiskIoRanking_GroupsByNameAndFormatsCompactRates()
    {
        var deltas = new (int Pid, string Name, double ReadBps, double WriteBps)[]
        {
            (101, "steam", 12 * 1024 * 1024, 48 * 1024 * 1024),
            (102, "steam", 4 * 1024 * 1024, 2 * 1024 * 1024),
            (205, "sqlservr", 512 * 1024, 1536 * 1024),
        };

        var grouped = ProcessDiskIoRankingService.RankDeltas(deltas, topCount: 5, groupByName: true);
        Assert.Equal(2, grouped.Count);
        Assert.Equal("steam (2)", grouped[0].DisplayName);
        Assert.Equal(66 * 1024 * 1024, grouped[0].TotalBytesPerSecond, 1);
        Assert.Equal("66.0 MB/s", ProcessDiskIoRankingService.FormatCompactRate(grouped[0].TotalBytesPerSecond));
    }

    [Fact]
    public void ThermalBenchmarkSession_ComputesBeforeAfterDeltas_AndExportsReports()
    {
        var service = new ThermalBenchmarkSessionService(TimeSpan.FromSeconds(10));
        var t0 = DateTimeOffset.Parse("2026-12-27T06:00:00Z");

        service.StartBaseline();
        Assert.False(service.Observe(new ThermalBenchmarkPoint(t0, 78.0, 74.0, 85.0, 195.0, 1600)));
        Assert.True(service.Observe(new ThermalBenchmarkPoint(t0.AddSeconds(10), 82.0, 76.0, 87.0, 205.0, 1640)));
        Assert.Equal(ThermalBenchmarkPhase.BaselineReady, service.Phase);

        Assert.True(service.StartAfter());
        Assert.False(service.Observe(new ThermalBenchmarkPoint(t0.AddSeconds(30), 73.0, 70.0, 84.0, 194.0, 1900)));
        Assert.True(service.Observe(new ThermalBenchmarkPoint(t0.AddSeconds(40), 75.0, 72.0, 86.0, 200.0, 1940)));
        Assert.Equal(ThermalBenchmarkPhase.Completed, service.Phase);

        var comp = service.Comparison!;
        Assert.NotNull(comp);
        Assert.Equal(-6.0, comp.DeltaAvgCpuTempC!.Value, 1);
        Assert.Equal(-4.0, comp.DeltaAvgGpuTempC!.Value, 1);
        Assert.Equal(300.0, comp.DeltaAvgFanRpm!.Value, 1);
        Assert.Contains("-6.0°C", comp.FormatHeadline(english: false), StringComparison.Ordinal);

        var tempDir = Path.Combine(Path.GetTempPath(), "turing-bench-export-" + Guid.NewGuid().ToString("N"));
        try
        {
            var (mdPath, jsonPath) = service.Export(tempDir, "Test Workstation", t0.AddSeconds(45));
            Assert.True(File.Exists(mdPath));
            Assert.True(File.Exists(jsonPath));
            Assert.Contains("CPU 平均温度", File.ReadAllText(mdPath), StringComparison.Ordinal);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void ThermalRootCauseSuffix_IncludesLoadTopProcessAndFanRpm()
    {
        var zh = MainViewModel.BuildThermalRootCauseSuffix(
            english: false,
            cpuUsage: 94.2,
            gpuUsage: 18.0,
            cpuPowerW: 88.4,
            gpuPowerW: 25.0,
            fanRpm: 1980,
            topProcessName: "blender",
            topProcessCpuPct: 76.5);
        Assert.Contains("归因：", zh, StringComparison.Ordinal);
        Assert.Contains("CPU 94%/88W", zh, StringComparison.Ordinal);
        Assert.Contains("blender (76.5%)", zh, StringComparison.Ordinal);
        Assert.Contains("1980 RPM", zh, StringComparison.Ordinal);
    }
}

[CollectionDefinition("IsolatedNativeSoak", DisableParallelization = true)]
public sealed class IsolatedNativeSoakCollection;

[Collection("IsolatedNativeSoak")]
public sealed class NativeHandleStabilitySoakTests
{
    [Fact]
    public void NativeSoakGate_250Iterations_ZeroHandleLeak()
    {
        if (!OperatingSystem.IsWindows() || !NativeAbiContractTests.EnsureNativeDllForTests())
        {
            return;
        }

        // Warm up caches once before measuring OS handle stability.
        _ = TuringNativeInterop.TryReadSystem(out var warmSys);
        _ = TuringNativeInterop.TryReadTopProcesses(256);
        _ = TuringNativeInterop.TryReadBattery(out _);
        var warmSnap = new TiShmSnapshot { Sequence = 1, Sys = warmSys, HudOpacityPct = 78 };
        _ = TuringNativeInterop.TryPublishSnapshot(ref warmSnap);
        _ = TuringNativeInterop.TryReadLatestSnapshot(out _);

        using var self = Process.GetCurrentProcess();
        self.Refresh();
        var handlesBefore = self.HandleCount;

        for (var i = 0; i < 250; i++)
        {
            Assert.True(TuringNativeInterop.TryReadSystem(out var sys));
            var procs = TuringNativeInterop.TryReadTopProcesses(256);
            Assert.NotNull(procs);
            Assert.True(TuringNativeInterop.TryReadBattery(out var bat));
            var snap = new TiShmSnapshot
            {
                Sequence = (ulong)(1000 + i),
                TimestampUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                Sys = sys,
                Battery = bat,
                HudOpacityPct = 78,
            };
            Assert.True(TuringNativeInterop.TryPublishSnapshot(ref snap));
            Assert.True(TuringNativeInterop.TryReadLatestSnapshot(out _));
        }

        self.Refresh();
        var handleDelta = self.HandleCount - handlesBefore;
        Assert.True(handleDelta <= 24, $"Expected zero per-iteration handle leak over 250 native cycles, but observed delta +{handleDelta} (before={handlesBefore}, after={self.HandleCount}, warmMem={warmSys.MemTotalBytes}).");
    }
}
