// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Application.Native;
using HardwareDashboard.Domain;

namespace HardwareDashboard.UI.Services;

/// <summary>
/// Headless telemetry core extracted from MainViewModel to isolate native C++20
/// shared-memory ring reads, latest-snapshot inspection, and background persistence
/// dispatching so the tray/UI lifecycle stays decoupled from raw sampling plumbing.
/// </summary>
public sealed class TelemetryCoreService
{
    public long LastNativeSequence { get; private set; }
    public DateTimeOffset? LastNativeTimestamp { get; private set; }
    public int LastNativeRingCount { get; private set; }

    public bool TryReadSystemFastPath(out TiSystemSample sample) =>
        TuringNativeInterop.TryReadSystem(out sample);

    public bool TryReadLatestNativeSnapshot(out TiShmSnapshot snapshot)
    {
        if (TuringNativeInterop.TryReadLatestSnapshot(out snapshot) &&
            snapshot.Magic == TiNativeConstants.ShmMagic &&
            snapshot.Version == TiNativeConstants.AbiVersion)
        {
            LastNativeSequence = unchecked((long)snapshot.Sequence);
            LastNativeTimestamp = snapshot.TimestampUtcMs > 0
                ? DateTimeOffset.FromUnixTimeMilliseconds(snapshot.TimestampUtcMs)
                : null;
            return true;
        }

        snapshot = default;
        return false;
    }

    public TiRingPoint[] ReadNativeRing(int maxPoints = TiNativeConstants.RingCapacity)
    {
        var points = TuringNativeInterop.TryReadRing(maxPoints) ?? [];
        LastNativeRingCount = points.Length;
        return points;
    }

    public Task<TelemetryHistoryWriteResult> PersistSnapshotOffThreadAsync(
        TelemetryHistoryStore store,
        HardwareSnapshot snapshot,
        IReadOnlySet<string>? preferredSensorIds,
        CancellationToken cancellationToken) =>
        Task.Run(
            () => store.AppendSnapshotAsync(snapshot, preferredSensorIds, cancellationToken),
            cancellationToken);
}
