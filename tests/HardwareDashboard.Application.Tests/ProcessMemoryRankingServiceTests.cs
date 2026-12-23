// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class ProcessMemoryRankingServiceTests
{
    [Fact]
    public void RankSnapshots_GroupsByNameAndSortsDescendingByWorkingSet()
    {
        var samples = new[]
        {
            new RawProcessMemorySample(101, "chrome", 400UL * 1024 * 1024, 300UL * 1024 * 1024),
            new RawProcessMemorySample(102, "Chrome", 600UL * 1024 * 1024, 500UL * 1024 * 1024),
            new RawProcessMemorySample(201, "Code", 700UL * 1024 * 1024, 650UL * 1024 * 1024),
            new RawProcessMemorySample(301, "empty", 0UL, 0UL),
        };

        var total = 16UL * 1024 * 1024 * 1024;
        var ranked = ProcessMemoryRankingService.RankSnapshots(samples, total, topCount: 5, groupByName: true, usePrivateBytes: false);

        Assert.Equal(2, ranked.Count);
        Assert.Equal(1, ranked[0].Rank);
        Assert.Equal("chrome (2)", ranked[0].DisplayName, ignoreCase: true);
        Assert.Equal(2, ranked[0].ProcessCount);
        Assert.Equal(102, ranked[0].PrimaryProcessId);
        Assert.Equal(1000UL * 1024 * 1024, ranked[0].Bytes);
        Assert.Contains("2 procs", ranked[0].DetailSummary, StringComparison.Ordinal);

        Assert.Equal(2, ranked[1].Rank);
        Assert.Equal("Code", ranked[1].DisplayName);
        Assert.Equal(700UL * 1024 * 1024, ranked[1].Bytes);
    }

    [Fact]
    public void RankSnapshots_RespectsTopCountAndPrivateBytesMode()
    {
        var samples = new[]
        {
            new RawProcessMemorySample(1, "Alpha", 900UL * 1024 * 1024, 100UL * 1024 * 1024),
            new RawProcessMemorySample(2, "Beta", 200UL * 1024 * 1024, 800UL * 1024 * 1024),
            new RawProcessMemorySample(3, "Gamma", 300UL * 1024 * 1024, 500UL * 1024 * 1024),
            new RawProcessMemorySample(4, "Delta", 400UL * 1024 * 1024, 400UL * 1024 * 1024),
        };

        var ranked = ProcessMemoryRankingService.RankSnapshots(samples, 8UL * 1024 * 1024 * 1024, topCount: 2, groupByName: false, usePrivateBytes: true);

        Assert.Equal(2, ranked.Count);
        Assert.Equal("Beta", ranked[0].DisplayName);
        Assert.Equal("Gamma", ranked[1].DisplayName);
        Assert.Equal(1, ranked[0].ProcessCount);
    }

    [Fact]
    public void RankSnapshots_HandlesZeroTotalMemoryAndEmptySamplesSafely()
    {
        var empty = ProcessMemoryRankingService.RankSnapshots([], 0, 5, true, false);
        Assert.Empty(empty);

        var samples = new[] { new RawProcessMemorySample(10, "App", 512UL * 1024 * 1024, 256UL * 1024 * 1024) };
        var ranked = ProcessMemoryRankingService.RankSnapshots(samples, totalPhysicalBytes: 0, topCount: 5, groupByName: true, usePrivateBytes: false);
        Assert.Single(ranked);
        Assert.Equal(0d, ranked[0].PercentOfTotal);
    }

    [Fact]
    public void QuickOverviewPreferences_NormalizesMemoryTopProcessSettings()
    {
        var prefs = new QuickOverviewPreferences(
            MemoryTopProcessCount: 7,
            MemoryTopProcessMetric: "Bogus").Normalize();

        Assert.Equal(5, prefs.MemoryTopProcessCount);
        Assert.Equal("WorkingSet", prefs.MemoryTopProcessMetric);

        var valid = new QuickOverviewPreferences(
            ShowMemoryTopProcesses: true,
            MemoryTopProcessesExpanded: true,
            MemoryTopProcessCount: 10,
            GroupMemoryTopProcessesByName: false,
            MemoryTopProcessMetric: "PrivateBytes").Normalize();

        Assert.True(valid.MemoryTopProcessesExpanded);
        Assert.Equal(10, valid.MemoryTopProcessCount);
        Assert.False(valid.GroupMemoryTopProcessesByName);
        Assert.Equal("PrivateBytes", valid.MemoryTopProcessMetric);
    }

    [Fact]
    public void ProcessIconCacheService_HandlesMissingAndNullPathsSafely()
    {
        Assert.Null(ProcessIconCacheService.GetIcon(null));
        Assert.Null(ProcessIconCacheService.GetIcon(string.Empty));
        Assert.Null(ProcessIconCacheService.GetIcon(@"C:\DefinitelyMissing\NoSuchApp.exe"));
    }

    [Fact]
    public void FanControlReadinessProbe_AllowsNonLegacyDesktopBoardsAsCandidatesWithoutGrantingWrites()
    {
        var readiness = FanControlReadinessProbe.Evaluate("H470M K", "F3", pawnIoRegistered: false);
        Assert.True(readiness.IsCandidateModel);
        Assert.False(readiness.HasVerifiedWriteBackend);
        Assert.False(readiness.CanWrite);

        var unknown = FanControlReadinessProbe.Evaluate(null, null, pawnIoRegistered: false);
        Assert.False(unknown.IsCandidateModel);
        Assert.False(unknown.CanWrite);
    }
}
