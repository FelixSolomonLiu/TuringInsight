using HardwareDashboard.Domain;
using HardwareDashboard.UI.ViewModels;
using Xunit;

namespace HardwareDashboard.Application.Tests;

public class HardwareDetailPresentationTests
{
    [Fact]
    public void SplitsOnlySuppliedSpecificationsWithoutInventingValues()
    {
        var item = new SystemHardwareDetailItemViewModel("CPU", "厂商：AMD · 8 核心 · Rev B2 · Socket: FP6", false);
        Assert.Equal(new[]
        {
            new SystemHardwareFieldViewModel("厂商", "AMD"),
            new SystemHardwareFieldViewModel("物理核心", "8 核心"),
            new SystemHardwareFieldViewModel("规格", "Rev B2"),
            new SystemHardwareFieldViewModel("Socket", "FP6"),
        }, item.Fields);
    }

    [Fact]
    public void UnavailableHardwareHasNoInventedFieldsOrCount()
    {
        var item = new SystemHardwareDetailItemViewModel("硬件未暴露", null, true);
        var group = new SystemHardwareGroupViewModel("内存", [item], HardwareInventoryCategory.Memory);
        Assert.Empty(item.Fields);
        Assert.Equal(0, group.AvailableCount);
        Assert.Equal("硬件未暴露", group.Summary);
    }
}
