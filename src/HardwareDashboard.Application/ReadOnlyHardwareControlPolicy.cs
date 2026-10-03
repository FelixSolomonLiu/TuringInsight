using HardwareDashboard.Domain;

namespace HardwareDashboard.Application;

/// <summary>
/// M1 safety policy. It has no provider or actuator dependency and therefore cannot write to
/// hardware. Recognized semantic commands are rejected as read-only; unknown commands are
/// rejected as unsupported.
/// </summary>
public sealed class ReadOnlyHardwareControlPolicy : IHardwareControlPolicy
{
    private readonly TimeProvider _timeProvider;

    public ReadOnlyHardwareControlPolicy(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public ValueTask<HardwareControlResult> EvaluateAsync(
        HardwareControlRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        var (decision, diagnostic) = request.Command switch
        {
            HardwareControlCommandKind.ApplyProfile => (
                HardwareControlDecision.ReadOnly,
                "ApplyProfile was not executed because this build is read-only."),
            HardwareControlCommandKind.RestoreFirmwareControl => (
                HardwareControlDecision.ReadOnly,
                "RestoreFirmwareControl was not executed because this build is read-only."),
            _ => (
                HardwareControlDecision.Unsupported,
                "The requested semantic control command is not supported by this build."),
        };

        return ValueTask.FromResult(new HardwareControlResult(
            request.RequestId,
            decision,
            _timeProvider.GetUtcNow(),
            diagnostic));
    }
}
