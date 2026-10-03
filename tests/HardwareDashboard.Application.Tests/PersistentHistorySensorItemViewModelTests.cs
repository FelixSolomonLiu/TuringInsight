// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Domain;
using HardwareDashboard.UI.Services;
using HardwareDashboard.UI.ViewModels;

namespace HardwareDashboard.Application.Tests;

public sealed class PersistentHistorySensorItemViewModelTests
{
    [Fact]
    public void From_AppliesAliasAndUnitWithoutChangingStableId()
    {
        var source = new TelemetryHistorySensorInfo(
            "provider/cpu/load",
            "Total load",
            "Processor",
            SensorUnit.Percent,
            DateTimeOffset.UtcNow);
        var aliases = new Dictionary<string, string>
        {
            [source.SensorId] = "CPU 总负载",
        };

        var item = PersistentHistorySensorItemViewModel.From(source, aliases);

        Assert.Equal(source.SensorId, item.Id);
        Assert.Equal("CPU 总负载", item.DisplayName);
        Assert.Equal("%", item.UnitText);
        Assert.Contains("Processor / CPU 总负载", item.SelectorText, StringComparison.Ordinal);
    }
}
