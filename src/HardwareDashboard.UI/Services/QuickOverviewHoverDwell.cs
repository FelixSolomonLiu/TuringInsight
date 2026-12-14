// SPDX-License-Identifier: GPL-3.0-or-later
namespace HardwareDashboard.UI.Services;

/// <summary>Requires one uninterrupted pointer visit, measured on a monotonic clock.</summary>
internal sealed class QuickOverviewHoverDwell(TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private long? _startedAt;

    public void Start() => _startedAt ??= _timeProvider.GetTimestamp();

    public void Cancel() => _startedAt = null;

    public bool IsReady(int delayMilliseconds) => _startedAt is { } startedAt &&
        _timeProvider.GetElapsedTime(startedAt).TotalMilliseconds >= delayMilliseconds;
}
