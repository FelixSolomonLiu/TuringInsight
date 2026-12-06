// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class FanControlReadinessProbeTests
{
    [Theory]
    [InlineData("82JQ", "GKCN65WW", false)]
    [InlineData("82JQ", "GKCN65WW", true)]
    [InlineData("82JQ", "GKCN58WW", true)]
    [InlineData("OTHER", "GKCN65WW", true)]
    [InlineData(null, null, false)]
    public void DiscoveryNeverAdvertisesUntestedHardwareWrite(
        string? model, string? bios, bool pawnIoRegistered)
    {
        var readiness = FanControlReadinessProbe.Evaluate(model, bios, pawnIoRegistered);

        Assert.False(readiness.CanWrite);
        Assert.False(readiness.HasVerifiedWriteBackend);
    }

    [Fact]
    public void ModelAndDriverAreDifferentFromWriteCapability()
    {
        var readiness = FanControlReadinessProbe.Evaluate("82jq", "GKCN65WW", true);

        Assert.True(readiness.IsCandidateModel);
        Assert.True(readiness.PawnIoRegistered);
        Assert.False(readiness.CanWrite);
    }
}
