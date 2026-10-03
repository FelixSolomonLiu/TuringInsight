using HardwareDashboard.Domain;

namespace HardwareDashboard.Application;

/// <summary>
/// Captures a privacy-minimized, read-only inventory of the local computer.
/// Implementations must not require elevation or invoke external commands.
/// </summary>
public interface ISystemInventoryService
{
    ValueTask<SystemInventorySnapshot> CaptureAsync(CancellationToken cancellationToken = default);
}
