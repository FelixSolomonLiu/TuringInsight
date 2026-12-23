// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia.Media;
using HardwareDashboard.UI.Services;
using HardwareDashboard.UI.ViewModels;

namespace HardwareDashboard.Application.Tests;

public sealed class ProcessCpuRankingServiceTests
{
    [Fact]
    public void RankDeltas_GroupsByProcessNameAndCapsAt100Percent()
    {
        var deltas = new (int Pid, string Name, double Percent)[]
        {
            (101, "chrome", 12.5),
            (102, "chrome", 7.5),
            (201, "Antigravity", 15.0),
            (301, "explorer", 3.2),
        };

        var grouped = ProcessCpuRankingService.RankDeltas(deltas, topCount: 2, groupByName: true);
        Assert.Equal(2, grouped.Count);
        Assert.Equal("chrome (2)", grouped[0].DisplayName);
        Assert.Equal(20.0, grouped[0].CpuPercent, 1);
        Assert.Equal("Antigravity", grouped[1].DisplayName);
        Assert.Equal(15.0, grouped[1].CpuPercent, 1);
    }

    [Fact]
    public void RankDeltas_UngroupedPreservesIndividualPids()
    {
        var deltas = new (int Pid, string Name, double Percent)[]
        {
            (101, "chrome", 12.5),
            (102, "chrome", 7.5),
            (201, "Antigravity", 15.0),
        };

        var raw = ProcessCpuRankingService.RankDeltas(deltas, topCount: 3, groupByName: false);
        Assert.Equal(3, raw.Count);
        Assert.Equal(201, raw[0].PrimaryProcessId);
        Assert.Equal(101, raw[1].PrimaryProcessId);
        Assert.Equal(102, raw[2].PrimaryProcessId);
    }

    [Fact]
    public void QuickOverviewItem_UpdateFromCpuPopulatesExecutablePathAndPid()
    {
        var vm = new QuickOverviewMemoryProcessItemViewModel();
        var ranked = new RankedCpuProcess(1, "chrome (2)", "chrome", 2, 101, 18.4, "chrome (2)", @"C:\chrome.exe");
        vm.UpdateFromCpu(ranked, 18.4, Brushes.Cyan, null);

        Assert.Equal("chrome (2)", vm.DisplayName);
        Assert.Equal("18.4%", vm.SizeText);
        Assert.Equal("PID 101", vm.PercentText);
        Assert.Equal(@"C:\chrome.exe", vm.ExecutablePath);
        Assert.True(vm.HasExecutablePath);
        Assert.InRange(vm.PercentValue, 91.9, 92.1);
    }

    [Fact]
    public void OpenFolderSelectingFile_SafelyReturnsFalseOnMissingPath()
    {
        Assert.False(ProcessCpuRankingService.OpenFolderSelectingFile(null));
        Assert.False(ProcessCpuRankingService.OpenFolderSelectingFile(@"Z:\does-not-exist-12345\missing.exe"));
    }
}
