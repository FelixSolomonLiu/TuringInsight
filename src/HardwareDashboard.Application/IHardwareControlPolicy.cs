using HardwareDashboard.Domain;

namespace HardwareDashboard.Application;

/// <summary>
/// Evaluates a semantic control request. Implementations must return an explicit decision;
/// callers must never infer success from the absence of an exception.
/// </summary>
public interface IHardwareControlPolicy
{
    ValueTask<HardwareControlResult> EvaluateAsync(
        HardwareControlRequest request,
        CancellationToken cancellationToken = default);
}
