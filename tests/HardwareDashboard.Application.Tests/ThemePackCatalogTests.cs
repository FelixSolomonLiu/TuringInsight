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
        Assert.Equal(7, all.Count);
        Assert.Equal(["LabScope", "ArcticPaper", "CloudPaper", "IceGlass", "FrostGlass", "AeroHUD", "MonoTerm"], all.Select(t => t.Id).ToArray());

        // Three distinct light themes exist: legacy ArcticPaper + CloudPaper (Linear) + IceGlass (macOS frost).
        Assert.True(ThemePackCatalog.Get("ArcticPaper").IsLight);
        Assert.True(ThemePackCatalog.Get("CloudPaper").IsLight);
        Assert.True(ThemePackCatalog.Get("IceGlass").IsLight);
        Assert.True(ThemePackCatalog.Get("CloudPaper").UseRoundBarMarker);
        Assert.True(ThemePackCatalog.Get("IceGlass").UseRoundBarMarker);
        Assert.Equal((byte)34, ThemePackCatalog.Get("CloudPaper").AreaFillTopAlpha);
        Assert.Equal((byte)40, ThemePackCatalog.Get("IceGlass").AreaFillTopAlpha);
        Assert.Equal("#0F172A", ThemePackCatalog.Get("CloudPaper").SurfaceColors["LogoTileBgBrush"]);
        Assert.Equal("#0C2447", ThemePackCatalog.Get("IceGlass").SurfaceColors["LogoTileBgBrush"]);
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
    [InlineData("CloudPaper", "CloudPaper")]
    [InlineData("IceGlass", "IceGlass")]
    [InlineData("MonoTerm", "MonoTerm")]
    [InlineData("UnknownTheme", "LabScope")]
    [InlineData(null, "LabScope")]
    public void NormalizeId_MigratesLegacyAndInvalidValues(string? raw, string expected)
    {
        Assert.Equal(expected, ThemePackCatalog.NormalizeId(raw));
    }
}
