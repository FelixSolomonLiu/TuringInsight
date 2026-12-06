// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class SystemUptimeProbeTests
{
    [Fact]
    public void Compose_KeepsKernelAndCurrentSignInDurationsSeparate()
    {
        var now = new DateTimeOffset(2026, 10, 8, 12, 0, 0, TimeSpan.Zero);
        var result = SystemUptimeProbe.Compose(
            TimeSpan.FromDays(3) + TimeSpan.FromHours(4),
            now - TimeSpan.FromHours(2),
            fastStartupEnabled: true,
            now);

        Assert.Equal(3 * 24 * 60 + 4 * 60, result.KernelUptimeMinutes);
        Assert.Equal(120, result.SignInUptimeMinutes);
        Assert.True(result.FastStartupEnabled);
        Assert.Equal("3天 04小时 00分钟", SystemUptimeProbe.FormatDuration(result.KernelUptimeMinutes, english: false));
        Assert.Equal("02h 00m", SystemUptimeProbe.FormatDuration(result.SignInUptimeMinutes!.Value, english: true));
    }

    [Fact]
    public void Compose_DoesNotInventSignInTimeWhenWindowsDidNotReturnOne()
    {
        var now = new DateTimeOffset(2026, 10, 8, 12, 0, 0, TimeSpan.Zero);
        var result = SystemUptimeProbe.Compose(TimeSpan.FromHours(5), null, null, now);

        Assert.Equal(300, result.KernelUptimeMinutes);
        Assert.Null(result.SignInUptimeMinutes);
        Assert.Null(result.FastStartupEnabled);
    }
}
