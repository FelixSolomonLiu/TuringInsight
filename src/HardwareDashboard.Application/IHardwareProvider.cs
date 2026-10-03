using HardwareDashboard.Domain;

namespace HardwareDashboard.Application;

/// <summary>
/// Read-only boundary implemented by platform-specific hardware providers.
/// Implementations must not perform hardware control as part of capture.
/// Returned snapshots contain exactly one provider status whose ID equals <see cref="Id"/>.
/// </summary>
public interface IHardwareProvider
{
    string Id { get; }

    string DisplayName { get; }

    ValueTask<HardwareSnapshot> CaptureAsync(CancellationToken cancellationToken = default);
}
