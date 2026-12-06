// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Application;
using HardwareDashboard.Contracts;
using HardwareDashboard.Domain;
using System.Text;
using System.Text.Json;

namespace HardwareDashboard.Application.Tests;

public sealed class SnapshotReplayTests
{
    [Fact]
    public async Task Replay_PreservesTimestampsAndQuality()
    {
        var coordinator = new SamplingCoordinator([new SimulatedHardwareProvider()]);
        var original = (await coordinator.CaptureOnceAsync()).ToDto();
        var later = original with { Sequence = 4, CapturedAtUtc = original.CapturedAtUtc.AddMinutes(1) };
        var serialized = string.Join('\n',
            HardwareJsonCodec.SerializeSnapshot(original), "", HardwareJsonCodec.SerializeSnapshot(later));
        using var reader = new StringReader(serialized);
        var replayed = new List<HardwareSnapshot>();
        await foreach (var snapshot in SnapshotReplay.ReadAsync(reader))
        {
            replayed.Add(snapshot);
        }

        Assert.Equal([original.CapturedAtUtc, later.CapturedAtUtc], replayed.Select(s => s.CapturedAt));
        Assert.Equal([original.Sequence, later.Sequence], replayed.Select(s => s.Sequence));
        Assert.Equal(original.Readings.Select(r => r.Quality), replayed[0].ToDto().Readings.Select(r => r.Quality));
    }

    [Fact]
    public async Task Recording_ReadsTheDashboardExportArrayWithOriginalValues()
    {
        var coordinator = new SamplingCoordinator([new SimulatedHardwareProvider()]);
        var first = (await coordinator.CaptureOnceAsync()).ToDto();
        var second = first with { Sequence = first.Sequence + 1, CapturedAtUtc = first.CapturedAtUtc.AddSeconds(1) };
        var json = JsonSerializer.Serialize(new[] { first, second },
            new JsonSerializerOptions(HardwareJsonCodec.Options) { WriteIndented = true });
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(json));
        var frames = new List<HardwareSnapshot>();
        await foreach (var frame in SnapshotReplay.ReadRecordingAsync(input))
        {
            frames.Add(frame);
        }
        Assert.Equal([first.Sequence, second.Sequence], frames.Select(static frame => frame.Sequence));
        Assert.Equal(second.CapturedAtUtc, frames[1].CapturedAt);
        Assert.Equal(first.Readings.Select(static reading => reading.Value),
            frames[0].Readings.Select(static reading => reading.Value));
    }

    [Fact]
    public async Task Replay_ReportsMalformedLineNumber()
    {
        using var reader = new StringReader("\ninvalid json");
        await using var replay = SnapshotReplay.ReadAsync(reader).GetAsyncEnumerator();
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => replay.MoveNextAsync().AsTask());
        Assert.Contains("line 2", error.Message, StringComparison.Ordinal);
    }
}
