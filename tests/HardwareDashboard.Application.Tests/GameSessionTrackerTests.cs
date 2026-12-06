// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Contracts;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class GameSessionTrackerTests
{
    [Fact]
    public void Observe_SeparatesProcessesAndKeepsMissingHardwareMissing()
    {
        var tracker = new GameSessionTracker();
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var first = Snapshot(now, 101, 60);
        Assert.Null(tracker.Observe(first, confirmed: false, foregroundProcessId: 101));
        Assert.Null(tracker.Observe(first, confirmed: true, foregroundProcessId: 101));
        Assert.Null(tracker.Observe(first with { CapturedAt = now.AddMilliseconds(200), Fps = 240 },
            confirmed: true, foregroundProcessId: 101));
        Assert.Null(tracker.Observe(first with { CapturedAt = now.AddSeconds(1), Fps = 90, GpuTemperatureCelsius = 70 },
            confirmed: true, foregroundProcessId: 101));
        var complete = tracker.Observe(Snapshot(now.AddSeconds(2), 102, 120),
            confirmed: true, foregroundProcessId: 102);

        Assert.NotNull(complete);
        Assert.Equal("game-101", complete.ProcessName);
        Assert.Equal(2, complete.SampleCount);
        Assert.Equal(75d, complete.MeanFpsSample);
        Assert.Equal(70d, complete.PeakGpuTemperatureCelsius);
        Assert.Null(complete.PeakCpuTemperatureCelsius);
        Assert.Equal(120d, tracker.Finish()!.MeanFpsSample);
    }

    private static GameOverlaySnapshot Snapshot(DateTimeOffset capturedAt, int processId, double fps) => new(
        GameOverlaySnapshot.CurrentProtocolVersion, capturedAt, true, "CONNECTED", $"game-{processId}", processId,
        0, 0, 640, 300, "Horizontal", "Standard", "TopLeft", .78,
        true, true, false, true, true, true, false, false, true, true, "Balanced",
        true, true, true, true, true,
        fps, null, null, null, null, null, null, null, null, null, null, null, null,
        null, null, null, null);
}
