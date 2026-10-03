// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.UI.ViewModels;

namespace HardwareDashboard.Application.Tests;

public sealed class UiTextCatalogTests
{
    [Fact]
    public void Catalog_DefaultsToChineseAndCanSwitchToEnglish()
    {
        var catalog = new UiTextCatalog();

        Assert.Equal(UiLanguage.Chinese, catalog.Language);
        Assert.Equal("设置", catalog["NavSettings"]);
        Assert.Equal("仅真实数据", catalog["RealOnly"]);
        Assert.Equal("传感器", catalog["NavSensors"]);
        Assert.Equal("图灵洞见", catalog["AppName"]);
        Assert.Equal("刷新频率", catalog["RefreshRate"]);
        Assert.Equal("数据通道", catalog["DataSources"]);
        Assert.Equal("时间", catalog["Time"]);

        catalog.SetLanguage(UiLanguage.English);

        Assert.Equal(UiLanguage.English, catalog.Language);
        Assert.Equal("Settings", catalog["NavSettings"]);
        Assert.Equal("English", catalog["English"]);
        Assert.Equal("Mixed demo fallback", catalog["MixedDemo"]);
        Assert.Equal("Sensors", catalog["NavSensors"]);
        Assert.Equal("TuringInsight", catalog["AppName"]);
        Assert.Equal("REFRESH RATE", catalog["RefreshRate"]);
        Assert.Equal("DATA SOURCES", catalog["DataSources"]);
        Assert.Equal("TIME", catalog["Time"]);
    }

    [Fact]
    public void LanguageChange_NotifiesIndexerAndLanguageBindings()
    {
        var catalog = new UiTextCatalog();
        var notifications = new List<string?>();
        catalog.PropertyChanged += (_, eventArgs) => notifications.Add(eventArgs.PropertyName);

        catalog.SetLanguage(UiLanguage.English);

        Assert.Contains("Item[]", notifications);
        Assert.Contains(nameof(UiTextCatalog.Language), notifications);
        Assert.Contains(notifications, static propertyName => propertyName is null or "");
    }
}
