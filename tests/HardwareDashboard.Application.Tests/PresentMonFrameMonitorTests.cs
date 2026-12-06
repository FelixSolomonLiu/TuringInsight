// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class PresentMonFrameMonitorTests
{
    [Theory]
    [InlineData(101, 101, 750, true)]
    [InlineData(101, 101, 1700, false)]
    [InlineData(101, 102, 750, false)]
    [InlineData(101, null, 750, false)]
    public void ForegroundLoss_KeepsOnlyTheConfirmedGameDuringGrace(
        int captureProcessId, int? confirmedProcessId, int elapsedMilliseconds, bool expected)
    {
        Assert.Equal(expected, GameOverlayCoordinator.KeepCaptureDuringForegroundLoss(
            captureProcessId, confirmedProcessId, TimeSpan.FromMilliseconds(elapsedMilliseconds)));
    }

    [Theory]
    [InlineData("IDLE", 0, 0, "IDLE")]
    [InlineData("STARTING", 0, 0, "WAITING_FOR_FRAMES")]
    [InlineData("CAPTURING", 50, 0, "FRAME_STREAM_STALE")]
    [InlineData("CAPTURING", 50, 10, "CAPTURING")]
    [InlineData("EXITED", 50, 0, "CAPTURE_STOPPED")]
    [InlineData("PERMISSION_REQUIRED", 0, 0, "PERMISSION_REQUIRED")]
    public void CaptureStatus_DistinguishesNoFrameReasons(string state, int total, int recent, string expected)
    {
        Assert.Equal(expected, PresentMonFrameMonitor.DescribeCaptureState(state, total, recent));
    }

    [Fact]
    public void CaptureSessionName_IsStableAcrossTargetsAndRestarts()
    {
        Assert.Equal("TuringInsight-FrameCapture", PresentMonFrameMonitor.CaptureSessionName);
    }

    [Fact]
    public void CsvParser_PreservesQuotedCommasAndEscapedQuotes()
    {
        var fields = PresentMonFrameMonitor.ParseCsvLine(
            "game.exe,42,\"Composed: Flip, Independent\",\"a \"\"quote\"\"\",16.67");

        Assert.Equal(5, fields.Count);
        Assert.Equal("game.exe", fields[0]);
        Assert.Equal("Composed: Flip, Independent", fields[2]);
        Assert.Equal("a \"quote\"", fields[3]);
        Assert.Equal("16.67", fields[4]);
    }

    [Fact]
    public void CsvParser_HandlesEmptyColumns()
    {
        var fields = PresentMonFrameMonitor.ParseCsvLine("Application,,MsBetweenPresents,");

        Assert.Equal(new[] { "Application", string.Empty, "MsBetweenPresents", string.Empty }, fields);
    }

    [Fact]
    public void FrameTimeReader_PrefersDisplayedFramesAndFallsBackToPresentedFrames()
    {
        var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["MsBetweenDisplayChange"] = 0,
            ["MsBetweenPresents"] = 1,
        };

        Assert.True(PresentMonFrameMonitor.TryReadFrameTime(
            columns,
            ["16.67", "8.33"],
            out var displayed));
        Assert.Equal(16.67, displayed, precision: 2);

        Assert.True(PresentMonFrameMonitor.TryReadFrameTime(
            columns,
            ["0", "8.33"],
            out var presented));
        Assert.Equal(8.33, presented, precision: 2);
    }
}
