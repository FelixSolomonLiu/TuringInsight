// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class PresentMonFrameMonitorTests
{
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
}
