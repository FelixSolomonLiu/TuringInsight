using HardwareDashboard.Application;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application.Tests;

public sealed class ReadOnlyHardwareControlPolicyTests
{
    private static readonly DateTimeOffset RequestedAt =
        new(2026, 8, 26, 8, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset CompletedAt =
        new(2026, 8, 26, 8, 0, 1, TimeSpan.Zero);

    [Theory]
    [InlineData(HardwareControlCommandKind.ApplyProfile)]
    [InlineData(HardwareControlCommandKind.RestoreFirmwareControl)]
    public async Task RecognizedCommands_AreExplicitlyRejectedAsReadOnly(
        HardwareControlCommandKind command)
    {
        var policy = new ReadOnlyHardwareControlPolicy(new FixedTimeProvider(CompletedAt));
        var request = Request(command);

        var result = await policy.EvaluateAsync(request);

        Assert.Equal(request.RequestId, result.RequestId);
        Assert.Equal(HardwareControlDecision.ReadOnly, result.Decision);
        Assert.Equal(CompletedAt, result.CompletedAt);
        Assert.False(result.HardwareWritePerformed);
        Assert.Contains("not executed", result.Diagnostic, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task UnknownSemanticCommand_IsExplicitlyRejectedAsUnsupported()
    {
        var policy = new ReadOnlyHardwareControlPolicy(new FixedTimeProvider(CompletedAt));

        var result = await policy.EvaluateAsync(Request(HardwareControlCommandKind.Unknown));

        Assert.Equal(HardwareControlDecision.Unsupported, result.Decision);
        Assert.False(result.HardwareWritePerformed);
        Assert.Contains("not supported", result.Diagnostic, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CancelledEvaluation_StopsBeforeReturningADecision()
    {
        var policy = new ReadOnlyHardwareControlPolicy();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await policy.EvaluateAsync(
                Request(HardwareControlCommandKind.RestoreFirmwareControl),
                cancellation.Token));
    }

    private static HardwareControlRequest Request(HardwareControlCommandKind command) => new(
        Guid.NewGuid(),
        command,
        "simulated/cooling/0",
        RequestedAt,
        command == HardwareControlCommandKind.ApplyProfile ? "balanced" : null);

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
