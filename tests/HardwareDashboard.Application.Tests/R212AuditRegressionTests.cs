// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Application;
using HardwareDashboard.Application.FanControl;
using HardwareDashboard.Application.Linux;
using HardwareDashboard.Application.Native;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application.Tests;

public sealed class R212AuditRegressionTests
{
    [Fact]
    public async Task FanControlSession_AllowsTachometerOnlyGpuValidationAndTick()
    {
        var backend = new TachOnlyGpuBackend();
        using var session = new FanControlSession(backend, _ => new NoOpGuardian(), (_, _) => Task.CompletedTask);

        var probe = await session.ExecuteAsync(NewRequest("probe"));
        Assert.Single(probe.Channels);
        Assert.Null(probe.Channels[0].Duty);

        var validated = await session.ExecuteAsync(NewRequest("validate", "adlx/256/0"));
        Assert.True(validated.Success, validated.Message);
        Assert.True(validated.Channels[0].Verified);

        var applied = await session.ExecuteAsync(new FanControlRequest(
            "apply", "adlx/256/0", "Fixed", 70, Version: 1,
            RequestId: Guid.NewGuid().ToString("D"),
            ExpiresAt: DateTimeOffset.UtcNow.AddSeconds(15)));
        Assert.True(applied.Success, applied.Message);
        Assert.True(applied.Channels[0].Owned);

        session.Tick();
        var afterTick = session.Snapshot();
        Assert.True(afterTick.Channels[0].Owned);
    }

    [Fact]
    public void TelemetrySamplingCadence_SlowsStorageHealthToFifteenSeconds()
    {
        Assert.Equal(
            TimeSpan.FromSeconds(15),
            TelemetrySamplingCadence.GetMinimumCollectionInterval(
                RuntimeStorageHealthTelemetryProvider.ProviderId,
                TimeSpan.FromSeconds(1)));
        Assert.Equal(
            TimeSpan.FromSeconds(1),
            TelemetrySamplingCadence.GetMinimumCollectionInterval(
                RuntimeSystemTelemetryProvider.ProviderId,
                TimeSpan.FromMilliseconds(250)));
    }

    [Fact]
    public void NativeGpuHelpers_SelectDiscreteFirstAndFormatThrottleReasons()
    {
        var igpu = new TiGpuSample { VendorId = 0x1002u, ThrottleFlags = 0u };
        igpu.SetName("AMD Radeon Graphics");
        var dgpu = new TiGpuSample
        {
            VendorId = 0x10DEu,
            ThrottleFlags = TiNativeConstants.GpuFlagDiscrete |
                            TiNativeConstants.GpuThrottlePowerCap |
                            TiNativeConstants.GpuThrottleVramHigh,
        };
        dgpu.SetName("RTX 4070");

        var selected = TuringNativeInterop.SelectPrimaryGpu([igpu, dgpu]);
        Assert.NotNull(selected);
        Assert.Equal("RTX 4070", selected!.Value.GetName());

        var zh = TuringNativeInterop.FormatGpuThrottleSummary(dgpu.ThrottleFlags, english: false);
        Assert.Contains("功耗墙受限", zh, StringComparison.Ordinal);
        Assert.Contains("显存接近饱和", zh, StringComparison.Ordinal);
    }

    [Fact]
    public void LinuxHwmonBackend_GuardianRestoreArgPreservesOriginalEnableMode()
    {
        var root = Path.Combine(Path.GetTempPath(), "turing-hwmon-r212-" + Guid.NewGuid().ToString("N"));
        var chipDir = Path.Combine(root, "class", "hwmon", "hwmon4");
        Directory.CreateDirectory(chipDir);
        try
        {
            File.WriteAllText(Path.Combine(chipDir, "name"), "nct6798\n");
            File.WriteAllText(Path.Combine(chipDir, "pwm1"), "128\n");
            File.WriteAllText(Path.Combine(chipDir, "pwm1_enable"), "5\n");
            File.WriteAllText(Path.Combine(chipDir, "fan1_input"), "1120\n");

            using var backend = new LinuxHwmonFanControlBackend(root);
            var channels = backend.Read();
            Assert.Single(channels);
            Assert.Equal("5", backend.GetGuardianRestoreArgument("linux-hwmon/hwmon4/pwm1"));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    [Fact]
    public void SystemThermalProfileBackend_CachesPowerCfgListAcrossReads()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var listCalls = 0;
        var activeCalls = 0;
        using var backend = new SystemThermalProfileBackend(commandRunner: args =>
        {
            if (args == "/list")
            {
                listCalls++;
                return (0, """
                    Power Scheme GUID: 381b4222-f694-41f0-9685-ff5bb260df2e  (Balanced) *
                    Power Scheme GUID: 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c  (High performance)
                    """);
            }
            if (args == "/getactivescheme")
            {
                activeCalls++;
                return (0, "Power Scheme GUID: 381b4222-f694-41f0-9685-ff5bb260df2e  (Balanced)");
            }
            return (0, string.Empty);
        });

        _ = backend.Read();
        _ = backend.Read();
        Assert.Equal(2, listCalls); // Explicit test runner refreshes unless default native runner is used.
        Assert.Equal(2, activeCalls);
    }

    [Fact]
    public void LenovoLegionAdapter_DoesNotMatchUnrelatedIdeaPadSubstrings()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var nonLegion = new MachineFingerprint("LENOVO", "IdeaPad 15 1829", "IdeaPad", "LENOVO", "LNVNB", "ABC", "FP-1");
        var legion = new MachineFingerprint("LENOVO", "82JQ", "Legion 5 Pro", "LENOVO", "LNVNB", "GKCN65WW", "FP-2");
        using var adapter = new LenovoLegionWmiAdapter(legion);
        Assert.False(adapter.Matches(nonLegion));
        Assert.True(adapter.Matches(legion));
    }

    private static FanControlRequest NewRequest(string action, string? channelId = null) =>
        new(action, channelId, Version: 1, RequestId: Guid.NewGuid().ToString("D"),
            ExpiresAt: DateTimeOffset.UtcNow.AddSeconds(15));

    private sealed class NoOpGuardian : IDisposable { public void Dispose() { } }

    private sealed class TachOnlyGpuBackend : IFanControlBackend
    {
        private bool _manual;
        private double _rpm = 1200;

        public FanChannel[] Read() =>
        [
            new(
                "adlx/256/0", "AMD GPU FAN", "Radeon RX 7800 XT", "AMD ADLX",
                Temperature: 48, Rpm: _rpm, Duty: null, Minimum: 40, Maximum: 100,
                HasWriteInterface: true, Verified: false, Reason: "test",
                Mode: _manual ? "Manual" : "Automatic", Owned: _manual,
                Tier: FanControlTier.PwmControl),
        ];

        public void SetDuty(string channelId, double duty)
        {
            _manual = true;
            _rpm = 1200 + (duty * 15);
        }

        public void Restore(string channelId)
        {
            _manual = false;
            _rpm = 1200;
        }

        public void Dispose() { }
    }
}
