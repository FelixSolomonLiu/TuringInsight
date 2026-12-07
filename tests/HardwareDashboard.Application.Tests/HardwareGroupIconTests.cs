using Avalonia;
using HardwareDashboard.Domain;
using HardwareDashboard.UI;
using HardwareDashboard.UI.ViewModels;

namespace HardwareDashboard.Application.Tests;

public sealed class HardwareGroupIconTests
{
    [Fact]
    public void EveryHardwareCategoryHasAnIconIndependentOfItsLocalizedLabel()
    {
        AppBuilder.Configure<App>().UsePlatformDetect().SetupWithoutStarting();
        foreach (var category in Enum.GetValues<HardwareInventoryCategory>())
        {
            var chinese = new SystemHardwareGroupViewModel("中文", [], category);
            var english = new SystemHardwareGroupViewModel("English", [], category);
            Assert.NotNull(chinese.Icon);
            Assert.Same(chinese.Icon, english.Icon);
            Assert.True(chinese.Icon.Bounds.Width > 0);
            Assert.True(chinese.Icon.Bounds.Height > 0);
        }
    }
}
