using HardwareDashboard.Domain;

namespace HardwareDashboard.Domain.Tests;

public sealed class HardwareControlTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 8, 26, 16, 0, 0, TimeSpan.FromHours(8));

    [Fact]
    public void ApplyProfileRequest_RequiresSemanticProfileAndNormalizesTimestamp()
    {
        var requestId = Guid.NewGuid();

        var request = new HardwareControlRequest(
            requestId,
            HardwareControlCommandKind.ApplyProfile,
            "simulated/cooling/0",
            Now,
            "balanced");

        Assert.Equal(requestId, request.RequestId);
        Assert.Equal(HardwareControlCommandKind.ApplyProfile, request.Command);
        Assert.Equal("simulated/cooling/0", request.TargetDeviceId);
        Assert.Equal("balanced", request.ProfileId);
        Assert.Equal(TimeSpan.Zero, request.RequestedAt.Offset);

        Assert.Throws<ArgumentException>(() => new HardwareControlRequest(
            Guid.NewGuid(),
            HardwareControlCommandKind.ApplyProfile,
            "simulated/cooling/0",
            Now));
    }

    [Fact]
    public void NonProfileCommands_RejectProfilePayload()
    {
        Assert.Throws<ArgumentException>(() => new HardwareControlRequest(
            Guid.NewGuid(),
            HardwareControlCommandKind.RestoreFirmwareControl,
            "simulated/cooling/0",
            Now,
            "balanced"));

        var unknown = new HardwareControlRequest(
            Guid.NewGuid(),
            HardwareControlCommandKind.Unknown,
            "simulated/cooling/0",
            Now);

        Assert.Equal(HardwareControlCommandKind.Unknown, unknown.Command);
    }

    [Fact]
    public void Request_RejectsInvalidCorrelationTargetTimestampAndEnum()
    {
        Assert.Throws<ArgumentException>(() => new HardwareControlRequest(
            Guid.Empty,
            HardwareControlCommandKind.RestoreFirmwareControl,
            "simulated/cooling/0",
            Now));
        Assert.Throws<ArgumentException>(() => new HardwareControlRequest(
            Guid.NewGuid(),
            HardwareControlCommandKind.RestoreFirmwareControl,
            "target with spaces",
            Now));
        Assert.Throws<ArgumentException>(() => new HardwareControlRequest(
            Guid.NewGuid(),
            HardwareControlCommandKind.RestoreFirmwareControl,
            "simulated/cooling/0",
            default));
        Assert.Throws<ArgumentOutOfRangeException>(() => new HardwareControlRequest(
            Guid.NewGuid(),
            (HardwareControlCommandKind)999,
            "simulated/cooling/0",
            Now));
    }

    [Fact]
    public void ReadOnlyResult_CannotRepresentAHardwareWrite()
    {
        var result = new HardwareControlResult(
            Guid.NewGuid(),
            HardwareControlDecision.ReadOnly,
            Now,
            "No hardware command was executed.");

        Assert.False(result.HardwareWritePerformed);
        Assert.Equal(HardwareControlDecision.ReadOnly, result.Decision);
        Assert.Equal(TimeSpan.Zero, result.CompletedAt.Offset);

        Assert.Throws<ArgumentOutOfRangeException>(() => new HardwareControlResult(
            Guid.NewGuid(),
            (HardwareControlDecision)999,
            Now,
            "Invalid"));
    }
}
