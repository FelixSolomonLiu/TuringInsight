// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text.RegularExpressions;
using HardwareDashboard.UI.Controls;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

/// <summary>
/// Source structure and information-hierarchy guardrails. These do not prove
/// that rendered controls are free from clipping or overlap. The independent
/// UiLayoutVerifier measures actual controls and exports Skia frames for review.
/// </summary>
public sealed class UiLayoutContractTests
{
    [Theory]
    [InlineData("OverviewPage.axaml")]
    [InlineData("PerformancePage.axaml")]
    [InlineData("ThermalPage.axaml")]
    [InlineData("HardwarePage.axaml")]
    [InlineData("SensorsPage.axaml")]
    [InlineData("CapabilitiesPage.axaml")]
    [InlineData("HistoryAlertsPage.axaml")]
    [InlineData("SettingsPage.axaml")]
    public void EveryProductPage_DefinesAHeightContractAndAvoidsOversizedType(string page)
    {
        var xaml = ReadSource("src", "HardwareDashboard.UI", "Views", "Pages", page);

        Assert.Contains("MinHeight=\"", xaml, StringComparison.Ordinal);
        var fontSizes = Regex.Matches(xaml, "FontSize=\\\"(?<size>\\d+)\\\"")
            .Select(match => int.Parse(match.Groups["size"].Value, CultureInfo.InvariantCulture));
        Assert.All(fontSizes, size => Assert.InRange(size, 8, 26));
    }

    [Fact]
    public void PageStructure_PreservesNavigationAndDeclaredTableRows()
    {
        var window = ReadSource("src", "HardwareDashboard.UI", "Views", "MainWindow.axaml");
        var sensors = ReadSource("src", "HardwareDashboard.UI", "Views", "Pages", "SensorsPage.axaml");
        var history = ReadSource("src", "HardwareDashboard.UI", "Views", "Pages", "HistoryAlertsPage.axaml");
        var settings = ReadSource("src", "HardwareDashboard.UI", "Views", "Pages", "SettingsPage.axaml");

        Assert.Contains("MinWidth=\"1080\"", window, StringComparison.Ordinal);
        Assert.Contains("HorizontalScrollBarVisibility=\"Disabled\"", window, StringComparison.Ordinal);
        Assert.Contains("VerticalContentAlignment=\"Stretch\"", window, StringComparison.Ordinal);
        Assert.Contains("HasPageHeaderMetadata", window, StringComparison.Ordinal);
        Assert.DoesNotContain("图灵洞见 / TuringInsight logo", window, StringComparison.Ordinal);
        Assert.Contains("SideWidth=\"300\" Threshold=\"1320\"", sensors, StringComparison.Ordinal);
        Assert.Contains("ColumnDefinitions=\"34,112,1.16*,1*,140,88\"", sensors, StringComparison.Ordinal);
        Assert.Contains("<WrapPanel ItemHeight=\"32\"", history, StringComparison.Ordinal);
        Assert.Matches(
            "DiagnosticReportKicker[\\s\\S]*?<Grid Grid.Column=\"1\" RowDefinitions=\"Auto,Auto,Auto,Auto,Auto\"",
            settings);
        Assert.Contains("Grid.Row=\"4\"", settings, StringComparison.Ordinal);
        Assert.Contains("ExportComparisonCaptureCommand", settings, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("PerformancePage.axaml")]
    [InlineData("ThermalPage.axaml")]
    public void OtherFiveCardPages_UseTheMeasuredResponsivePanels(string page)
    {
        var source = ReadSource("src", "HardwareDashboard.UI", "Views", "Pages", page);
        Assert.Contains("<controls:AdaptiveMetricsPanel", source, StringComparison.Ordinal);
        Assert.Contains("<controls:ResponsiveOverviewPanel", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ColumnDefinitions=\"*,*,*,*,*\"", source, StringComparison.Ordinal);
        Assert.DoesNotContain("TextTrimming=\"CharacterEllipsis\"", source, StringComparison.Ordinal);
    }

    [Fact]
    public void SettingsRows_DoNotReserveFixedDescriptionAndButtonColumns()
    {
        var source = ReadSource("src", "HardwareDashboard.UI", "Views", "Pages", "SettingsPage.axaml");
        Assert.Contains("<controls:SettingsRowPanel", source, StringComparison.Ordinal);
        Assert.Contains("<WrapPanel", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ColumnDefinitions=\"200,*,Auto\"", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ColumnDefinitions=\"290,*\"", source, StringComparison.Ordinal);
    }

    [Fact]
    public void PerformancePowerLabels_AreCurrentReadingSourcesNotStaticSimulationClaims()
    {
        var source = ReadSource("src", "HardwareDashboard.UI", "Views", "Pages", "PerformancePage.axaml");
        Assert.Contains("CpuPowerSourceValueText", source, StringComparison.Ordinal);
        Assert.Contains("CombinedPowerSourceText", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Text[SimPower]", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Text[CpuSimGpuNvml]", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ThermalWarning_IsNotPaintedWithAFixedHealthyColor()
    {
        var source = ReadSource("src", "HardwareDashboard.UI", "Views", "Pages", "ThermalPage.axaml");
        Assert.Contains("Classes.warning=\"{Binding IsThermalElevated}\"", source, StringComparison.Ordinal);
        Assert.Contains("Classes.healthy=\"{Binding IsThermalNormal}\"", source, StringComparison.Ordinal);
        Assert.DoesNotMatch("ThermalStateText[^>]*Foreground=\"\\{StaticResource SuccessBrush\\}\"", source);
    }

    [Fact]
    public void SensorTable_UsesViewportHeightWithDenseTopAlignedRows()
    {
        var source = ReadSource("src", "HardwareDashboard.UI", "Views", "Pages", "SensorsPage.axaml");
        Assert.Contains("VerticalAlignment=\"Stretch\"", source, StringComparison.Ordinal);
        Assert.DoesNotContain("MaxHeight=\"600\"", source, StringComparison.Ordinal);
        Assert.Contains("<Style Selector=\"ListBoxItem\">", source, StringComparison.Ordinal);
        Assert.Contains("<Setter Property=\"Padding\" Value=\"0\"", source, StringComparison.Ordinal);
        Assert.Contains("MinHeight=\"30\"", source, StringComparison.Ordinal);
    }

    [Fact]
    public void OverviewSummaryCards_KeepProvenanceAndDiagnosticsOutOfTheDecisionLayer()
    {
        var overview = ReadSource("src", "HardwareDashboard.UI", "Views", "Pages", "OverviewPage.axaml");
        var endOfSummaryCards = overview.IndexOf("<controls:ResponsiveOverviewPanel Grid.Row=\"1\"", StringComparison.Ordinal);
        Assert.True(endOfSummaryCards > 0, "Overview summary-card boundary was not found.");
        var summaryCards = overview[..endOfSummaryCards];

        Assert.Equal(5, Regex.Matches(summaryCards, "Classes=\\\"metric-gauge\\\"").Count);
        Assert.Equal(3, Regex.Matches(summaryCards, "<controls:TemperatureMeter").Count);
        Assert.Equal(4, Regex.Matches(summaryCards, "<controls:MetricScaleMeter").Count);
        Assert.DoesNotContain("<Viewbox", summaryCards, StringComparison.Ordinal);
        Assert.Contains("CpuGaugeNumberText", summaryCards, StringComparison.Ordinal);
        Assert.Contains("GpuGaugeNumberText", summaryCards, StringComparison.Ordinal);
        Assert.Contains("MemoryGaugeNumberText", summaryCards, StringComparison.Ordinal);
        Assert.Contains("StorageGaugeNumberText", summaryCards, StringComparison.Ordinal);
        Assert.Contains("SystemDriveGaugeNumberText", summaryCards, StringComparison.Ordinal);
        Assert.Equal(5, Regex.Matches(summaryCards, "GaugeUnitText").Count);
        Assert.DoesNotContain("SourceText", summaryCards, StringComparison.Ordinal);
        Assert.DoesNotContain("TextTrimming=\"CharacterEllipsis\"", summaryCards, StringComparison.Ordinal);
        Assert.Contains("MemoryUsedBytesText", summaryCards, StringComparison.Ordinal);
        Assert.Contains("MemoryAvailableBytesText", summaryCards, StringComparison.Ordinal);
        Assert.Contains("CpuClockText", summaryCards, StringComparison.Ordinal);
        Assert.Contains("CpuCoolingFanRpmText", summaryCards, StringComparison.Ordinal);
        Assert.Contains("GpuClockText", summaryCards, StringComparison.Ordinal);
        Assert.Contains("GpuFanRpmOnlyText", summaryCards, StringComparison.Ordinal);
        Assert.Contains("MemoryConfiguredDataRateText", summaryCards, StringComparison.Ordinal);
        Assert.Contains("SystemDriveGaugeUnitText", summaryCards, StringComparison.Ordinal);
        Assert.DoesNotContain("CpuTemperatureAvailabilityText", summaryCards, StringComparison.Ordinal);
    }

    [Fact]
    public void TemperatureVisuals_UseTheShared130DegreeScaleWithoutChangingAlertColors()
    {
        var thermal = ReadSource("src", "HardwareDashboard.UI", "Views", "Pages", "ThermalPage.axaml");

        Assert.Equal(130d, TelemetryVisualScales.TemperatureCelsiusMaximum);
        Assert.Equal(TelemetryVisualScales.TemperatureCelsiusMaximum, TemperatureMeter.MaximumTemperature);
        Assert.Equal(3, Regex.Matches(
            thermal,
            "Maximum=\\\"\\{x:Static services:TelemetryVisualScales.TemperatureCelsiusMaximum\\}\\\"").Count);
        Assert.Contains("Text=\"130°C\"", thermal, StringComparison.Ordinal);
    }

    [Fact]
    public void MetricPalette_UsesStableHighSeparationHardwareIdentities()
    {
        var window = ReadSource("src", "HardwareDashboard.UI", "Views", "MainWindow.axaml");
        var overview = ReadSource("src", "HardwareDashboard.UI", "Views", "Pages", "OverviewPage.axaml");
        var overlay = ReadSource("src", "HardwareDashboard.Overlay", "Controls", "GameHudView.axaml");

        Assert.Contains("x:Key=\"CpuBrush\" Color=\"#00D9FF\"", window, StringComparison.Ordinal);
        Assert.Contains("x:Key=\"GpuBrush\" Color=\"#B66CFF\"", window, StringComparison.Ordinal);
        Assert.Contains("x:Key=\"MemoryBrush\" Color=\"#7CFF6B\"", window, StringComparison.Ordinal);
        Assert.Contains("x:Key=\"HudCpu\" Color=\"#00D9FF\"", overlay, StringComparison.Ordinal);
        Assert.Contains("x:Key=\"HudGpu\" Color=\"#B66CFF\"", overlay, StringComparison.Ordinal);
        Assert.Contains("x:Key=\"HudMemory\" Color=\"#7CFF6B\"", overlay, StringComparison.Ordinal);
        Assert.Contains("DiskActivityBrush", overview, StringComparison.Ordinal);
        Assert.Contains("DiskReadBrush", overview, StringComparison.Ordinal);
        Assert.Contains("DiskWriteBrush", overview, StringComparison.Ordinal);
        Assert.Contains("NetworkReceiveBrush", overview, StringComparison.Ordinal);
        Assert.Contains("NetworkTransmitBrush", overview, StringComparison.Ordinal);
        Assert.Contains("StrokeDashArray=\"5,3\"", overview, StringComparison.Ordinal);
        Assert.Contains("StrokeDashArray=\"2,3\"", overview, StringComparison.Ordinal);
    }

    [Fact]
    public void GameHud_UsesAFaintBorderlessBackdropInsteadOfAnOpaqueFrame()
    {
        var overlay = ReadSource("src", "HardwareDashboard.Overlay", "Controls", "GameHudView.axaml");

        Assert.Equal(3, Regex.Matches(
            overlay,
            "Background=\"#080D11\" Opacity=\"\\{Binding HudBackdropOpacity\\}\"").Count);
        Assert.Contains("<Grid HorizontalAlignment=\"Left\" VerticalAlignment=\"Top\">", overlay, StringComparison.Ordinal);
        Assert.Contains("HudTextShadow", overlay, StringComparison.Ordinal);
        Assert.DoesNotContain("BorderBrush=\"#40535E\"", overlay, StringComparison.Ordinal);
        Assert.DoesNotContain("BorderThickness=\"1\" CornerRadius=\"8\"", overlay, StringComparison.Ordinal);
    }

    [Fact]
    public void GameHud_ColorsTemperatureAndMemoryAsIndependentSemanticRuns()
    {
        var overlay = ReadSource("src", "HardwareDashboard.Overlay", "Controls", "GameHudView.axaml");

        Assert.Contains("HudCpuTemperaturePartText", overlay, StringComparison.Ordinal);
        Assert.Contains("HudGpuTemperaturePartText", overlay, StringComparison.Ordinal);
        Assert.Contains("HudMemoryUtilizationPartText", overlay, StringComparison.Ordinal);
        Assert.Contains("Foreground=\"{Binding HudCpuTemperatureBrush}\"", overlay, StringComparison.Ordinal);
        Assert.Contains("Foreground=\"{Binding HudGpuTemperatureBrush}\"", overlay, StringComparison.Ordinal);
        Assert.Contains("Foreground=\"{Binding HudMemoryUtilizationBrush}\"", overlay, StringComparison.Ordinal);
    }

    [Fact]
    public void GameHud_HorizontalSegmentsUseContentWidthAndStableGroupSpacing()
    {
        var overlay = ReadSource("src", "HardwareDashboard.Overlay", "Controls", "GameHudView.axaml");

        Assert.Contains("Margin=\"10,0\" Spacing=\"18\"", overlay, StringComparison.Ordinal);
        Assert.Contains("<Setter Property=\"Padding\" Value=\"0\" />", overlay, StringComparison.Ordinal);
        Assert.DoesNotContain("Width=\"68\"", overlay, StringComparison.Ordinal);
        Assert.DoesNotContain("Width=\"76\"", overlay, StringComparison.Ordinal);
        Assert.DoesNotContain("Width=\"94\"", overlay, StringComparison.Ordinal);
        Assert.DoesNotContain("Width=\"96\"", overlay, StringComparison.Ordinal);
    }

    private static string ReadSource(params string[] path)
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var source = Path.Combine([root, .. path]);
        Assert.True(File.Exists(source), $"UI source file was not found: {source}");
        return File.ReadAllText(source);
    }
}
