using HardwareDashboard.UI.ViewModels;
using Xunit;

namespace HardwareDashboard.Application.Tests;

public class MemoryPairFormattingTests
{
    [Fact]
    public void MatchingUnitsAreShownOnce()
    {
        Assert.Equal("14.0 / 16.0 GiB", MainViewModel.FormatBytePair(14UL << 30, 16UL << 30));
        Assert.Equal("1.00 / 2.00 TiB", MainViewModel.FormatBytePair(1UL << 40, 2UL << 40));
    }

    [Fact]
    public void DifferentUnitsRemainExplicit()
    {
        Assert.Equal("512.0 GiB / 1.00 TiB", MainViewModel.FormatBytePair(512UL << 30, 1UL << 40));
    }
}
