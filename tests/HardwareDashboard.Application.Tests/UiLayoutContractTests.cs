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
    [Fact]
    public void DiagnosticExport_ShowsTheSavedFilePaths()
    {
        var diagnostics = ReadSource("src", "HardwareDashboard.UI", "Views", "Pages", "CapabilitiesPage.axaml");
        Assert.Contains("Text=\"{Binding DiagnosticReportDetailText}\"", diagnostics, StringComparison.Ordinal);
    }

    [Fact]
    public void QuickOverviewMotion_DoesNotResizeTopLevelWindowOnEveryFrame()
    {
        var source = ReadSource("src", "HardwareDashboard.UI", "Views", "QuickOverviewWindow.axaml.cs");
        var frame = Regex.Match(source, @"private void AdvanceMotion\(\)\s*\{[\s\S]*?\n    \}");

        Assert.True(frame.Success);
        Assert.Contains("ApplyMorphFrame(", frame.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("Reposition()", frame.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("Width =", frame.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("Height =", frame.Value, StringComparison.Ordinal);

        Assert.Contains("RequestAnimationFrame(OnAnimationFrame)", source, StringComparison.Ordinal);
        Assert.DoesNotContain("_motionTimer", source, StringComparison.Ordinal);
        Assert.Contains("PanelRoot.IsVisible = false", source, StringComparison.Ordinal);
        Assert.Contains("SeamNormalLength = 22d", source, StringComparison.Ordinal);
        Assert.Contains("SeamCrossLength = 144d", source, StringComparison.Ordinal);
        Assert.Contains("TabNormalLength = 26d", source, StringComparison.Ordinal);
        Assert.Contains("TabCrossLength = 80d", source, StringComparison.Ordinal);
        Assert.Contains("ApplyHandleAppearance(hovered: true)", source, StringComparison.Ordinal);
        Assert.Contains("ApplyHandleAppearance(hovered: false)", source, StringComparison.Ordinal);

        var xaml = ReadSource("src", "HardwareDashboard.UI", "Views", "QuickOverviewWindow.axaml");
        Assert.Contains("Width=\"22\" Height=\"144\" Background=\"Transparent\"", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"EdgeHandle\" Background=\"Transparent\"", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"LightSeamHandle\"", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"ContourTabHandle\"", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"EdgeLine\" Width=\"22\" Height=\"144\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Data=\"M16,8 C15.9,33 14.8,55 14.5,72 C14.8,89 15.9,111 16,136 C16.1,111 17.2,89 17.5,72 C17.2,55 16.1,33 16,8 Z\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("EdgeChevron", xaml, StringComparison.Ordinal);
        Assert.Contains("EdgeLine.Fill = SeamLineBrushes", source, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"PanelContent\"", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"QuickCpuTrendLine\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Points=\"{Binding LiveCpuTrendPoints}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"ContourTabBody\" Width=\"26\" Height=\"80\"", xaml, StringComparison.Ordinal);
        Assert.Contains("DoubleTransition Property=\"Opacity\" Duration=\"0:0:0.16\"", xaml, StringComparison.Ordinal);
        Assert.Contains("TransparencyLevelHint=\"Transparent\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Text[QuickOverviewSystem]", xaml, StringComparison.Ordinal);
        Assert.Contains("QuickOverviewSensorQualityText", xaml, StringComparison.Ordinal);
        Assert.Contains("QuickOverviewAlertStateText", xaml, StringComparison.Ordinal);
        Assert.Contains("QuickOverviewTrendRow", xaml, StringComparison.Ordinal);
        Assert.Contains("QuickOverviewMiddleRow", xaml, StringComparison.Ordinal);
        Assert.Contains("QuickOverviewBottomRow", xaml, StringComparison.Ordinal);
        Assert.Contains("OnQuickTrendPointerMoved", xaml, StringComparison.Ordinal);
        Assert.Contains("OnQuickTrendPointerPressed", xaml, StringComparison.Ordinal);
        Assert.Contains("LiveLoadHoverHorizontalStart", xaml, StringComparison.Ordinal);
        Assert.Contains("LiveLoadHoverVerticalStart", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"QuickRangeSelector\"", xaml, StringComparison.Ordinal);
        Assert.Contains("ItemsSource=\"{Binding LiveLoadRangeOptions}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("SelectedIndex=\"{Binding SelectedLiveLoadRangeIndex, Mode=TwoWay}\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("CommandParameter=\"30\"", xaml, StringComparison.Ordinal);
        Assert.Contains("!QuickRangeSelector.IsDropDownOpen", source, StringComparison.Ordinal);
        Assert.Contains("IsVisible=\"{Binding ShowQuickOverviewCpuFan}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("IsVisible=\"{Binding ShowQuickOverviewGpuFan}\"", xaml, StringComparison.Ordinal);

        var metricMotion = ReadSource("src", "HardwareDashboard.UI", "OverlayShared", "Animation", "MetricMotionController.cs");
        Assert.Contains("1000d / 60d", metricMotion, StringComparison.Ordinal);
        Assert.Contains("DispatcherPriority.Render", metricMotion, StringComparison.Ordinal);

        var settings = ReadSource("src", "HardwareDashboard.UI", "Views", "Pages", "SettingsPage.axaml");
        Assert.Contains("SelectQuickOverviewLayoutCommand", settings, StringComparison.Ordinal);
        Assert.Contains("CommandParameter=\"Compact\"", settings, StringComparison.Ordinal);
        Assert.Contains("CommandParameter=\"TrendFirst\"", settings, StringComparison.Ordinal);
        Assert.Contains("CommandParameter=\"LightSeam\"", settings, StringComparison.Ordinal);
        Assert.Contains("CommandParameter=\"ContourTab\"", settings, StringComparison.Ordinal);
    }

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

        if (page == "SettingsPage.axaml")
            Assert.Contains("SettingsContentScroll", xaml, StringComparison.Ordinal);
        else
            Assert.Contains("MinHeight=\"", xaml, StringComparison.Ordinal);
        var fontSizes = Regex.Matches(xaml, "FontSize=\\\"(?<size>\\d+)\\\"")
            .Select(match => int.Parse(match.Groups["size"].Value, CultureInfo.InvariantCulture));
        Assert.All(fontSizes, size => Assert.InRange(size, 12, 28));
    }

    [Fact]
    public void HeaderMetadata_IsNotEllipsizedAndUsesReadableType()
    {
        var window = ReadSource("src", "HardwareDashboard.UI", "Views", "MainWindow.axaml");
        var metadata = Regex.Match(window, "<StackPanel x:Name=\\\"PageHeaderMetadata\\\"[\\s\\S]*?</StackPanel>");

        Assert.True(metadata.Success);
        Assert.DoesNotContain("MaxWidth=", metadata.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("TextTrimming=", metadata.Value, StringComparison.Ordinal);
        Assert.Equal(3, Regex.Matches(metadata.Value, Regex.Escape("FontSize=\"{StaticResource TypeBodySize}\"")).Count);
    }

    [Theory]
    [InlineData("SettingsPage.axaml")]
    [InlineData("SensorsPage.axaml")]
    [InlineData("CapabilitiesPage.axaml")]
    [InlineData("HardwarePage.axaml")]
    [InlineData("HistoryAlertsPage.axaml")]
    public void DenseSecondaryPages_DoNotUseUnreadablySmallExplicitText(string page)
    {
        var source = ReadSource("src", "HardwareDashboard.UI", "Views", "Pages", page);
        var fontSizes = Regex.Matches(source, "FontSize=\\\"(?<size>\\d+)\\\"")
            .Select(match => int.Parse(match.Groups["size"].Value, CultureInfo.InvariantCulture));

        Assert.Contains("TypeBodySize", source, StringComparison.Ordinal);
        Assert.All(fontSizes, size => Assert.InRange(size, 12, 28));
    }

    [Fact]
    public void OverviewFourMetricCards_UseFourColumnsWhenThereIsRoom()
    {
        Assert.Equal(4, AdaptiveMetricsPanel.GetColumnCount(1600, 4));
        Assert.Equal(4, AdaptiveMetricsPanel.GetColumnCount(1320, 4));
        Assert.Equal(4, AdaptiveMetricsPanel.GetColumnCount(1306, 4));
        Assert.Equal(2, AdaptiveMetricsPanel.GetColumnCount(1279, 4));
        Assert.Equal(2, AdaptiveMetricsPanel.GetColumnCount(1146, 4));
        Assert.Equal(2, AdaptiveMetricsPanel.GetColumnCount(946, 4));
    }

    [Fact]
    public void CapabilitiesPage_UsesNaturalContentHeightInsteadOfStretchingEmptyRows()
    {
        var source = ReadSource("src", "HardwareDashboard.UI", "Views", "Pages", "CapabilitiesPage.axaml");

        Assert.Contains("Grid RowDefinitions=\"Auto,Auto\"", source, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"CapabilityMatrixPanel\"", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Grid RowDefinitions=\"Auto,Auto,*\"", source, StringComparison.Ordinal);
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
        Assert.Contains("SideWidth=\"310\" Threshold=\"1120\"", sensors, StringComparison.Ordinal);
        Assert.Contains("ColumnDefinitions=\"1.45*,204,1*,110,84\"", sensors, StringComparison.Ordinal);
        Assert.Contains("ContextRequested=\"OnSensorRowContextRequested\"", sensors, StringComparison.Ordinal);
        Assert.Contains("PinnedBadgeText", sensors, StringComparison.Ordinal);
        Assert.Contains("<WrapPanel ItemHeight=\"32\"", history, StringComparison.Ordinal);
        Assert.Contains("SelectSettingsTabCommand", settings, StringComparison.Ordinal);
        Assert.Contains("Grid.Row=\"4\"", settings, StringComparison.Ordinal);
        var diagnostics = ReadSource("src", "HardwareDashboard.UI", "Views", "Pages", "CapabilitiesPage.axaml");
        Assert.Contains("ExportComparisonCaptureCommand", diagnostics, StringComparison.Ordinal);
    }

    [Fact]
    public void HardwarePage_UsesTwoIdentityCardsAndOneDetailedInventoryWithoutDuplicateUptime()
    {
        var source = ReadSource("src", "HardwareDashboard.UI", "Views", "Pages", "HardwarePage.axaml");

        Assert.Contains("Text[HardwareModelInfo]", source, StringComparison.Ordinal);
        Assert.Contains("Text[HardwareSystemInfo]", source, StringComparison.Ordinal);
        Assert.Contains("ItemsSource=\"{Binding LocalHardwareGroups}\"", source, StringComparison.Ordinal);
        Assert.Contains("Text[HardwareDetails]", source, StringComparison.Ordinal);
        Assert.Contains("ItemsSource=\"{Binding LocalFixedDrives}\"", source, StringComparison.Ordinal);
        Assert.DoesNotContain("SystemUptimeText", source, StringComparison.Ordinal);
        Assert.DoesNotContain("运行时间", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Overview_DistinguishesKernelUptimeFromCurrentSignIn()
    {
        var source = ReadSource("src", "HardwareDashboard.UI", "Views", "Pages", "OverviewPage.axaml");

        Assert.Contains("Text[KernelUptime]", source, StringComparison.Ordinal);
        Assert.Contains("{Binding SessionUptimeText}", source, StringComparison.Ordinal);
        Assert.Contains("{Binding SystemUptimeExplanationText}", source, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("PerformancePage.axaml")]
    [InlineData("ThermalPage.axaml")]
    public void DeepAnalysisAndThermalPages_UseResponsivePanelsWithoutEllipsizedMetrics(string page)
    {
        var source = ReadSource("src", "HardwareDashboard.UI", "Views", "Pages", page);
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
        Assert.Contains("ItemsSource=\"{Binding SensorDisplayGroups}\"", source, StringComparison.Ordinal);
        Assert.Contains("HorizontalAlignment=\"Stretch\"", source, StringComparison.Ordinal);
        Assert.DoesNotContain("MaxHeight=\"600\"", source, StringComparison.Ordinal);
        Assert.Contains("VerticalScrollBarVisibility=\"Auto\"", source, StringComparison.Ordinal);
        // Rows keep a 40 px comfortable hit area (32 px content + vertical
        // padding) while still remaining viewport-driven rather than capped.
        Assert.Contains("MinHeight=\"32\"", source, StringComparison.Ordinal);
    }

    [Fact]
    public void OverviewSummaryCards_KeepProvenanceAndDiagnosticsOutOfTheDecisionLayer()
    {
        var overview = ReadSource("src", "HardwareDashboard.UI", "Views", "Pages", "OverviewPage.axaml");
        var endOfSummaryCards = overview.IndexOf("<controls:ResponsiveOverviewPanel Grid.Row=\"1\"", StringComparison.Ordinal);
        Assert.True(endOfSummaryCards > 0, "Overview summary-card boundary was not found.");
        var summaryCards = overview[..endOfSummaryCards];

        Assert.Equal(4, Regex.Matches(summaryCards, "Classes=\\\"metric-gauge\\\"").Count);
        Assert.Equal(4, Regex.Matches(summaryCards, "<controls:TemperatureMeter").Count);
        Assert.Equal(16, Regex.Matches(summaryCards, "<controls:MetricScaleMeter").Count);
        Assert.DoesNotContain("<Viewbox", summaryCards, StringComparison.Ordinal);
        Assert.Contains("CpuGaugeNumberText", summaryCards, StringComparison.Ordinal);
        Assert.Contains("GpuGaugeNumberText", summaryCards, StringComparison.Ordinal);
        Assert.Contains("MemoryGaugeNumberText", summaryCards, StringComparison.Ordinal);
        Assert.Contains("StorageGaugeNumberText", summaryCards, StringComparison.Ordinal);
        Assert.DoesNotContain("SystemDriveGaugeNumberText", summaryCards, StringComparison.Ordinal);
        Assert.Equal(4, Regex.Matches(summaryCards, "GaugeUnitText").Count);
        Assert.DoesNotContain("TextTrimming=\"CharacterEllipsis\"", summaryCards, StringComparison.Ordinal);
        Assert.Contains("MemoryCapacityUsageText", summaryCards, StringComparison.Ordinal);
        Assert.Contains("MemoryCommittedText", summaryCards, StringComparison.Ordinal);
        Assert.Contains("MemoryCachedText", summaryCards, StringComparison.Ordinal);
        Assert.Contains("MemoryTemperatureText", summaryCards, StringComparison.Ordinal);
        Assert.Contains("MemoryTemperatureUnavailableText", summaryCards, StringComparison.Ordinal);
        Assert.Contains("IsVisible=\"{Binding IsMemoryTemperatureUnavailable}\"", summaryCards, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(summaryCards, "IsVisible=\"\\{Binding IsMemoryTemperatureAvailable\\}\""));
        Assert.DoesNotContain("MemoryAvailableBytesText", summaryCards, StringComparison.Ordinal);
        Assert.Contains("CpuClockText", summaryCards, StringComparison.Ordinal);
        Assert.Contains("CpuCoreLoadText", summaryCards, StringComparison.Ordinal);
        Assert.DoesNotContain("ReferenceValue=\"{Binding DisplayCpuUsage}\"", summaryCards, StringComparison.Ordinal);
        Assert.Contains("CpuCoolingFanRpmText", summaryCards, StringComparison.Ordinal);
        Assert.Contains("GpuClockText", summaryCards, StringComparison.Ordinal);
        Assert.Contains("GpuFanRpmOnlyText", summaryCards, StringComparison.Ordinal);
        Assert.Contains("MemoryConfiguredDataRateText", summaryCards, StringComparison.Ordinal);
        Assert.DoesNotContain("SystemDriveGaugeUnitText", summaryCards, StringComparison.Ordinal);
        Assert.DoesNotContain("CpuTemperatureAvailabilityText", summaryCards, StringComparison.Ordinal);
    }

    [Fact]
    public void TemperatureVisuals_UseTheShared130DegreeScaleWithoutChangingAlertColors()
    {
        var thermal = ReadSource("src", "HardwareDashboard.UI", "Views", "Pages", "ThermalPage.axaml");

        Assert.Equal(130d, TelemetryVisualScales.TemperatureCelsiusMaximum);
        Assert.Equal(TelemetryVisualScales.TemperatureCelsiusMaximum, TemperatureMeter.MaximumTemperature);
        Assert.Contains(
            "Maximum=\"{x:Static services:TelemetryVisualScales.TemperatureCelsiusMaximum}\"",
            thermal,
            StringComparison.Ordinal);
        Assert.Contains("Text=\"130°C\"", thermal, StringComparison.Ordinal);
        Assert.DoesNotContain("FanCurveSimulationPanel", thermal, StringComparison.Ordinal);
    }

    [Fact]
    public void OverviewCpuFanMeter_BindsConsistentFallbackAwareFanMeter()
    {
        var overview = ReadSource("src", "HardwareDashboard.UI", "Views", "Pages", "OverviewPage.axaml");
        Assert.Contains("Value=\"{Binding OverviewCpuFanMeterValue}\"", overview, StringComparison.Ordinal);
        Assert.Contains("IsValueAvailable=\"{Binding IsOverviewCpuFanMeterAvailable}\"", overview, StringComparison.Ordinal);
        Assert.DoesNotContain("Value=\"{Binding DisplayFrontIntakeFanRpm}\"", overview, StringComparison.Ordinal);
    }

    [Fact]
    public void OverviewSummaryCards_UseAlignedRealDataMetersForEverySecondaryMetric()
    {
        var overview = ReadSource("src", "HardwareDashboard.UI", "Views", "Pages", "OverviewPage.axaml");

        Assert.Equal(16, Regex.Matches(overview, "<controls:MetricScaleMeter").Count);
        Assert.Contains("SharedSizeGroup=\"Reading\"", overview, StringComparison.Ordinal);
        Assert.Contains("Value=\"{Binding DisplayCpuPower}\"", overview, StringComparison.Ordinal);
        Assert.Contains("Value=\"{Binding DisplayCpuUsage}\"", overview, StringComparison.Ordinal);
        Assert.Contains("Value=\"{Binding DisplayGpuPower}\"", overview, StringComparison.Ordinal);
        Assert.Contains("Value=\"{Binding DisplayGpuDedicatedMemoryUsageBytes}\"", overview, StringComparison.Ordinal);
        Assert.Contains("Value=\"{Binding DisplayMemoryUsedBytes}\"", overview, StringComparison.Ordinal);
        Assert.Contains("Value=\"{Binding DisplayMemoryTemperature}\"", overview, StringComparison.Ordinal);
        Assert.DoesNotContain("Value=\"{Binding DisplayMemoryAvailableBytes}\"", overview, StringComparison.Ordinal);
        Assert.Contains("Value=\"{Binding MemoryConfiguredDataRate}\"", overview, StringComparison.Ordinal);
        Assert.Contains("Value=\"{Binding DisplayMemoryCommittedBytes}\"", overview, StringComparison.Ordinal);
        Assert.Contains("Value=\"{Binding DisplayMemoryCachedBytes}\"", overview, StringComparison.Ordinal);
        Assert.Contains("Value=\"{Binding DisplayStorageResponseMilliseconds}\"", overview, StringComparison.Ordinal);
        Assert.Contains("Value=\"{Binding DisplayStorageQueueLength}\"", overview, StringComparison.Ordinal);
        Assert.Equal(2, Regex.Matches(overview, "Value=\"\\{Binding DisplayStorage(Read|Write)BytesPerSecond\\}\"").Count);
        Assert.DoesNotContain("OverviewSystemDriveFree", overview, StringComparison.Ordinal);
        Assert.Contains("Text=\"{Binding SystemUptimeText}\"", overview, StringComparison.Ordinal);
    }

    [Fact]
    public void OverviewHeaderAndLiveRange_UseTheCompactRequestedLayout()
    {
        var window = ReadSource("src", "HardwareDashboard.UI", "Views", "MainWindow.axaml");
        var overview = ReadSource("src", "HardwareDashboard.UI", "Views", "Pages", "OverviewPage.axaml");

        Assert.Contains("x:Name=\"PageDescription\"", window, StringComparison.Ordinal);
        Assert.Contains("IsVisible=\"{Binding HasCurrentPageDescription}\"", window, StringComparison.Ordinal);
        Assert.Contains("Classes=\"time-range-selector\"", overview, StringComparison.Ordinal);
        Assert.Contains("ItemsSource=\"{Binding LiveLoadRangeOptions}\"", overview, StringComparison.Ordinal);
        Assert.Contains("SelectedIndex=\"{Binding SelectedLiveLoadRangeIndex, Mode=TwoWay}\"", overview, StringComparison.Ordinal);
        Assert.DoesNotContain("<ComboBoxItem", overview, StringComparison.Ordinal);
        Assert.DoesNotContain("Classes=\"time-range\"", overview, StringComparison.Ordinal);
    }

    [Fact]
    public void LiveLoadHover_UsesSettledFrozenInspectionInsteadOfChasingNewSamples()
    {
        var view = ReadSource("src", "HardwareDashboard.UI", "Views", "Pages", "OverviewPage.axaml");
        var codeBehind = ReadSource("src", "HardwareDashboard.UI", "Views", "Pages", "OverviewPage.axaml.cs");
        var viewModel = ReadSource("src", "HardwareDashboard.UI", "ViewModels", "MainViewModel.cs");

        Assert.Contains("Focusable=\"True\"", view, StringComparison.Ordinal);
        Assert.Contains("Background=\"Transparent\"", view, StringComparison.Ordinal);
        Assert.Contains("KeyDown=\"OnLiveLoadChartKeyDown\"", view, StringComparison.Ordinal);
        Assert.Contains("HoverDeadZonePixels = 6d", codeBehind, StringComparison.Ordinal);
        Assert.Contains("TimeSpan.FromMilliseconds(120)", codeBehind, StringComparison.Ordinal);
        Assert.Contains("TimeSpan.FromMilliseconds(250)", codeBehind, StringComparison.Ordinal);
        Assert.Contains("if (IsLiveLoadHoverActive)", viewModel, StringComparison.Ordinal);
        Assert.Contains("var historySamples = _liveLoadRenderedSamples;", viewModel, StringComparison.Ordinal);
        Assert.Contains("var timestamps = _liveLoadRenderedTimestamps;", viewModel, StringComparison.Ordinal);
        Assert.Contains("DismissLiveLoadHover", viewModel, StringComparison.Ordinal);
    }

    [Fact]
    public void MetricPalette_UsesStableHighSeparationHardwareIdentities()
    {
        var app = ReadSource("src", "HardwareDashboard.UI", "App.axaml");
        var overview = ReadSource("src", "HardwareDashboard.UI", "Views", "Pages", "OverviewPage.axaml");
        var overlay = ReadSource("src", "HardwareDashboard.UI", "OverlayShared", "Controls", "GameHudView.axaml");

        Assert.Contains("x:Key=\"CpuBrush\" Color=\"#00D9FF\"", app, StringComparison.Ordinal);
        Assert.Contains("x:Key=\"GpuBrush\" Color=\"#B66CFF\"", app, StringComparison.Ordinal);
        Assert.Contains("x:Key=\"MemoryBrush\" Color=\"#5EF29A\"", app, StringComparison.Ordinal);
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
        var overlay = ReadSource("src", "HardwareDashboard.UI", "OverlayShared", "Controls", "GameHudView.axaml");

        Assert.Equal(3, Regex.Matches(
            overlay,
            "Background=\"#080D11\" Opacity=\"\\{Binding HudBackdropOpacity\\}\"").Count);
        Assert.Contains("<Grid HorizontalAlignment=\"{Binding HudContentHorizontalAlignment}\" VerticalAlignment=\"Top\">", overlay, StringComparison.Ordinal);
        Assert.Contains("HudTextShadow", overlay, StringComparison.Ordinal);
        Assert.DoesNotContain("BorderBrush=\"#40535E\"", overlay, StringComparison.Ordinal);
        Assert.DoesNotContain("BorderThickness=\"1\" CornerRadius=\"8\"", overlay, StringComparison.Ordinal);
    }

    [Fact]
    public void GameHud_ColorsTemperatureAndMemoryAsIndependentSemanticRuns()
    {
        var overlay = ReadSource("src", "HardwareDashboard.UI", "OverlayShared", "Controls", "GameHudView.axaml");

        Assert.Contains("HudCpuTemperaturePartText", overlay, StringComparison.Ordinal);
        Assert.Contains("HudGpuTemperaturePartText", overlay, StringComparison.Ordinal);
        Assert.Contains("HudMemoryUtilizationPartText", overlay, StringComparison.Ordinal);
        Assert.Contains("Foreground=\"{Binding HudCpuTemperatureBrush}\"", overlay, StringComparison.Ordinal);
        Assert.Contains("Foreground=\"{Binding HudGpuTemperatureBrush}\"", overlay, StringComparison.Ordinal);
        Assert.Contains("Foreground=\"{Binding HudMemoryUtilizationBrush}\"", overlay, StringComparison.Ordinal);
        Assert.Contains("Foreground=\"{Binding HudMemoryDetailsBrush}\"", overlay, StringComparison.Ordinal);
        Assert.Contains("Foreground=\"{Binding HudMemoryDataRateBrush}\"", overlay, StringComparison.Ordinal);
        Assert.Contains("x:Key=\"HudLine\"", overlay, StringComparison.Ordinal);
    }

    [Fact]
    public void GameHud_HorizontalSegmentsUseContentWidthAndStableGroupSpacing()
    {
        var overlay = ReadSource("src", "HardwareDashboard.UI", "OverlayShared", "Controls", "GameHudView.axaml");

        Assert.Contains("Margin=\"10,0\" Spacing=\"18\"", overlay, StringComparison.Ordinal);
        Assert.Contains("<Setter Property=\"Padding\" Value=\"0\" />", overlay, StringComparison.Ordinal);
        Assert.DoesNotContain("Width=\"68\"", overlay, StringComparison.Ordinal);
        Assert.DoesNotContain("Width=\"76\"", overlay, StringComparison.Ordinal);
        Assert.DoesNotContain("Width=\"94\"", overlay, StringComparison.Ordinal);
        Assert.DoesNotContain("Width=\"96\"", overlay, StringComparison.Ordinal);
    }

    [Fact]
    public void GameHud_ValueSeparatorsKeepTheOriginalCompactSpacing()
    {
        var viewModel = ReadSource("src", "HardwareDashboard.UI", "OverlayShared", "ViewModels", "OverlayViewModel.cs");

        Assert.Contains("hasPrevious ? \"/\" : string.Empty", viewModel, StringComparison.Ordinal);
        Assert.DoesNotContain("hasPrevious ? \"\\u00A0/\" : string.Empty", viewModel, StringComparison.Ordinal);
        Assert.DoesNotContain("hasPrevious ? \"\\u00A0/\\u00A0\" : string.Empty", viewModel, StringComparison.Ordinal);
    }

    private static string ReadSource(params string[] path)
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var source = Path.Combine([root, .. path]);
        Assert.True(File.Exists(source), $"UI source file was not found: {source}");
        return File.ReadAllText(source);
    }
}
