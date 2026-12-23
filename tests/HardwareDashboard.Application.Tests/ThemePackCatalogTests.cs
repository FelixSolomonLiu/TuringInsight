// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.UI.Services;
using Xunit;

namespace HardwareDashboard.Application.Tests;

public sealed class ThemePackCatalogTests
{
    [Fact]
    public void Catalog_ContainsFiveDistinctDesignLanguages()
    {
        var all = ThemePackCatalog.All;
        Assert.Equal(5, all.Count);
        Assert.Equal(["LabScope", "ArcticPaper", "FrostGlass", "AeroHUD", "MonoTerm"], all.Select(t => t.Id).ToArray());

        // True light theme exists with dark ink; OLED theme is pitch black; MonoTerm is 0px square.
        Assert.True(ThemePackCatalog.Get("ArcticPaper").IsLight);
        Assert.Equal("#000000", ThemePackCatalog.Get("AeroHUD").SurfaceColors["AppBackgroundBrush"]);
        Assert.Equal(0d, ThemePackCatalog.Get("MonoTerm").CardCornerRadius);
        Assert.True(ThemePackCatalog.Get("AeroHUD").SegmentedBars);
        Assert.True(ThemePackCatalog.Get("MonoTerm").SegmentedBars);
        Assert.Equal(ThemeGaugeStyle.ClassicRing, ThemePackCatalog.Get("LabScope").GaugeStyle);
        Assert.Equal(ThemeGaugeStyle.DashedHudRing, ThemePackCatalog.Get("AeroHUD").GaugeStyle);
        Assert.Equal(ThemeGaugeStyle.TerminalBlockArc, ThemePackCatalog.Get("MonoTerm").GaugeStyle);
        Assert.Equal(ThemeChartStyle.AreaFill, ThemePackCatalog.Get("FrostGlass").ChartStyle);
        Assert.Equal(ThemeChartStyle.SteppedLine, ThemePackCatalog.Get("AeroHUD").ChartStyle);
    }

    [Theory]
    [InlineData("Cyan", "LabScope")]
    [InlineData("Midnight", "FrostGlass")]
    [InlineData("Violet", "AeroHUD")]
    [InlineData("ArcticPaper", "ArcticPaper")]
    [InlineData("MonoTerm", "MonoTerm")]
    [InlineData("UnknownTheme", "LabScope")]
    [InlineData(null, "LabScope")]
    public void NormalizeId_MigratesLegacyAndInvalidValues(string? raw, string expected)
    {
        Assert.Equal(expected, ThemePackCatalog.NormalizeId(raw));
    }
}
