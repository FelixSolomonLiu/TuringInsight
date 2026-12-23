// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Application.FanControl;
using HardwareDashboard.Domain;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class CrossHardwareFanControlTests
{
    [Fact]
    public async Task MultiChannelSession_ControlsTwoChannelsConcurrentlyAndRestoresAll()
    {
        var backend = new MultiBackend();
        var guards = new List<Guard>();
        using var session = new FanControlSession(backend, id =>
        {
            var g = new Guard(id);
            guards.Add(g);
            return g;
        }, (_, _) => Task.CompletedTask);

        Assert.True((await Exec(session, new("validate", "cpu"))).Success);
        Assert.True((await Exec(session, new("validate", "gpu"))).Success);
        Assert.True((await Exec(session, new("apply", "cpu", Duty: 70))).Success);
        var afterBoth = await Exec(session, new("apply", "gpu", Duty: 65));
        Assert.True(afterBoth.Success, afterBoth.Message);
        Assert.All(afterBoth.Channels, c => Assert.True(c.Owned));

        var restored = await Exec(session, new("restore_all"));
        Assert.True(restored.Success);
        Assert.All(restored.Channels, c =>
        {
            Assert.False(c.Owned);
            Assert.Equal("Automatic", c.Mode);
        });
        Assert.All(guards, g => Assert.True(g.Disposed));
    }

    [Fact]
    public async Task ZeroRpmGpu_AllowsSafeWakeupValidationThenRestores()
    {
        var backend = new MultiBackend
        {
            Channels =
            [
                new("gpu0", "GPU FAN", "RTX ZeroRPM", "NVAPI", 42, 0, 0, 40, 100, true, false, "0 RPM",
                    "Automatic", false, FanControlTier.PwmControl, BlockedReasonCode: "ZERO_RPM_STOP", ValidationProfile: "ZeroRpmGpu"),
            ],
            ZeroRpmWakeRpm = 900,
        };
        using var session = new FanControlSession(backend, id => new Guard(id), (_, _) => Task.CompletedTask);
        var result = await Exec(session, new("validate", "gpu0"));
        Assert.True(result.Success, result.Message);
        Assert.True(result.Channels.Single().Verified);
        Assert.Equal("Automatic", backend.Channels[0].Mode);
    }

    [Fact]
    public async Task SlowRampFan_PassesWithSmallerDelta()
    {
        var backend = new MultiBackend
        {
            Channels =
            [
                new("case1", "Chassis #1", "SuperIO", "LHM", 45, 900, 40, 40, 100, true, false, "Slow",
                    "Automatic", false, FanControlTier.PwmControl, ValidationProfile: "SlowRamp"),
            ],
            RampDeltaRpm = 50,
        };
        using var session = new FanControlSession(backend, id => new Guard(id), (_, _) => Task.CompletedTask);
        var result = await Exec(session, new("validate", "case1"));
        Assert.True(result.Success, result.Message);
        Assert.True(result.Channels.Single().Verified);
    }

    [Fact]
    public async Task ThermalProfileChannel_SwitchesModeAndRestoresCleanly()
    {
        var backend = new MultiBackend
        {
            Channels =
            [
                new("profile0", "System Power Mode", "Windows OS", "Windows powercfg", null, null, null, 0, 100,
                    true, true, "Fallback", "Balanced", false, FanControlTier.ThermalProfile,
                    SupportedModes: ["Quiet", "Balanced", "Performance"], BlockedReasonCode: "PROFILE_MODE_ONLY"),
            ],
        };
        using var session = new FanControlSession(backend, id => new Guard(id), (_, _) => Task.CompletedTask);
        var invalid = await Exec(session, new("set_mode", "profile0", ThermalMode: "Turbo"));
        Assert.False(invalid.Success);
        var set = await Exec(session, new("set_mode", "profile0", ThermalMode: "Performance"));
        Assert.True(set.Success, set.Message);
        Assert.Equal("Performance", backend.Channels[0].Mode);
        Assert.True((await Exec(session, new("restore", "profile0"))).Success);
        Assert.Equal("Balanced", backend.Channels[0].Mode);
    }

    [Fact]
    public void ProfileStore_IsolatesProfilesByMachineFingerprint()
    {
        var temp = Path.Combine(Path.GetTempPath(), "ti-fp-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var ch = new FanChannel("cpu", "CPU FAN", "Board", "LHM", 50, 1200, 50, 40, 100, true, true, "ok");
            var storeA = new FanControlProfileStore(temp, () => "MACHINE_AAAA");
            var storeB = new FanControlProfileStore(temp, () => "MACHINE_BBBB");

            storeA.Save(ch, new FanControlProfile(75, true, [new(35, 40), new(55, 60), new(70, 80), new(80, 100)]));
            Assert.NotNull(storeA.Load(ch));
            Assert.Equal(75, storeA.Load(ch)!.Duty);
            Assert.Null(storeB.Load(ch));
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
        }
    }

    [Fact]
    public void SystemThermalProfileBackend_ParsesLinuxPlatformProfileAndRestores()
    {
        var temp = Path.Combine(Path.GetTempPath(), "ti-acpi-test-" + Guid.NewGuid().ToString("N"));
        var acpi = Path.Combine(temp, "firmware", "acpi");
        Directory.CreateDirectory(acpi);
        try
        {
            File.WriteAllText(Path.Combine(acpi, "platform_profile"), "balanced\n");
            File.WriteAllText(Path.Combine(acpi, "platform_profile_choices"), "low-power balanced performance\n");

            using var backend = new SystemThermalProfileBackend(temp);
            var ch = Assert.Single(backend.Read());
            Assert.Equal(FanControlTier.ThermalProfile, ch.Tier);
            Assert.Equal(["Quiet", "Balanced", "Performance"], ch.SupportedModes!);
            backend.SetThermalMode(ch.Id, "Performance");
            Assert.Equal("performance", File.ReadAllText(Path.Combine(acpi, "platform_profile")).Trim());
            backend.Restore(ch.Id);
            Assert.Equal("balanced", File.ReadAllText(Path.Combine(acpi, "platform_profile")).Trim());
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
        }
    }

    [Fact]
    public void CompatibilityReport_IncludesMachineFingerprintAndChannels()
    {
        var ch = new FanChannel("cpu", "CPU FAN", "Board", "LHM", 50, 1200, 50, 40, 100, true, false, "ok", Tier: FanControlTier.PwmControl);
        var report = FanCompatibilityReportService.Build([ch], ["test-diag"]);
        Assert.False(string.IsNullOrWhiteSpace(report.Machine.Fingerprint));
        Assert.Single(report.Channels);
        Assert.Contains("test-diag", report.BackendDiagnostics);
    }

    private static Task<FanControlSnapshot> Exec(FanControlSession session, FanControlRequest req) =>
        session.ExecuteAsync(req with { RequestId = Guid.NewGuid().ToString(), ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(20) });

    private sealed class Guard(string id) : IDisposable
    {
        public string Id { get; } = id;
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    private sealed class MultiBackend : IFanControlBackend
    {
        public FanChannel[] Channels { get; set; } =
        [
            new("cpu", "CPU FAN", "Board", "LHM", 50, 1000, 40, 40, 100, true, false, "ok", Tier: FanControlTier.PwmControl),
            new("gpu", "GPU FAN", "RTX", "NVAPI", 50, 1100, 40, 40, 100, true, false, "ok", Tier: FanControlTier.PwmControl),
        ];
        public double RampDeltaRpm { get; init; } = 300;
        public double ZeroRpmWakeRpm { get; init; }

        public FanChannel[] Read() => Channels.ToArray();

        public void SetDuty(string channelId, double duty)
        {
            for (var i = 0; i < Channels.Length; i++)
            {
                if (Channels[i].Id != channelId) continue;
                var baseRpm = Channels[i].Rpm ?? 0;
                var nextRpm = ZeroRpmWakeRpm > 0 && baseRpm == 0
                    ? ZeroRpmWakeRpm
                    : duty > 45 ? baseRpm + RampDeltaRpm : Math.Max(800, baseRpm);
                Channels[i] = Channels[i] with { Duty = duty, Mode = "Manual", Rpm = nextRpm };
            }
        }

        public void SetThermalMode(string channelId, string mode)
        {
            for (var i = 0; i < Channels.Length; i++)
            {
                if (Channels[i].Id == channelId)
                    Channels[i] = Channels[i] with { Mode = mode };
            }
        }

        public void Restore(string channelId)
        {
            for (var i = 0; i < Channels.Length; i++)
            {
                if (Channels[i].Id != channelId) continue;
                Channels[i] = Channels[i].EffectiveTier == FanControlTier.ThermalProfile
                    ? Channels[i] with { Mode = "Balanced" }
                    : Channels[i] with { Duty = 40, Mode = "Automatic", Rpm = 1000 };
            }
        }

        public void Dispose() { }
    }
}
