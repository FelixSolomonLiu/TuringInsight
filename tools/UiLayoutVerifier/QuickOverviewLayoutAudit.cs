using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using HardwareDashboard.UI.Controls;
using HardwareDashboard.UI.Services;
using HardwareDashboard.UI.ViewModels;
using HardwareDashboard.UI.Views;
using SkiaSharp;
using Path = System.IO.Path;

internal static class QuickOverviewLayoutAudit
{
    public static bool Run(string repository, string output)
    {
        var results = new List<object>();
        var failures = new List<string>();
        var source = XDocument.Load(Path.Combine(repository, "src", "HardwareDashboard.UI", "Views", "QuickOverviewWindow.axaml"));
        var sourceTexts = source.Descendants()
            .Where(node => node.Name.LocalName == "TextBlock" && !node.Ancestors().Any(p => p.Name.LocalName == "DataTemplate"))
            .ToArray();
        var sourceButtons = source.Descendants()
            .Where(node => node.Name.LocalName == "Button" && !node.Ancestors().Any(p => p.Name.LocalName == "DataTemplate"))
            .ToArray();
        foreach (var layout in new[] { "Compact", "TrendFirst" })
        foreach (var english in new[] { false, true })
        {
            var name = "quick-overview-" + (layout == "Compact" ? "a" : "b") + "-" + (english ? "en" : "zh");
            var text = new UiTextCatalog();
            text.SetLanguage(english ? UiLanguage.English : UiLanguage.Chinese);
            var fixture = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["CpuGaugeValueText"] = "98%",
                ["CpuGaugeNumberText"] = "98", ["CpuGaugeUnitText"] = "%",
                ["GpuGaugeNumberText"] = "87", ["GpuGaugeUnitText"] = "%",
                ["MemoryGaugeNumberText"] = "95", ["MemoryGaugeUnitText"] = "%",
                ["StorageGaugeNumberText"] = "82", ["StorageGaugeUnitText"] = "%",
                ["GpuGaugeValueText"] = "87%",
                ["MemoryUsageText"] = "95%",
                ["StorageActiveText"] = "82%",
                ["CpuTemperatureText"] = "102°C",
                ["QuickOverviewCpuTemperatureText"] = "102°C",
                ["GpuTemperatureText"] = "98°C",
                ["CpuClockText"] = "5.90 GHz",
                ["GpuClockText"] = "2.49 GHz",
                ["CpuPowerText"] = "125 W",
                ["GpuPowerText"] = "83 W",
                ["QuickOverviewGpuMemoryText"] = "10.5/12G",
                ["MemoryUsedBytesText"] = "30.4 GiB",
                ["MemoryAvailableBytesText"] = "4.8 GiB",
                ["MemoryCommitPercentText"] = "71%",
                ["MemoryCapacityText"] = "32.0 GiB",
                ["StorageQueueLengthText"] = "0.42",
                ["QuickOverviewMemoryCapacityText"] = "30.4/32.0 GiB",
                ["QuickOverviewMemoryCapacityFullText"] = "30.4/32.0 GiB",
                ["MemoryConfiguredDataRateText"] = "3.2 GT/s",
                ["QuickOverviewMemoryTemperatureText"] = english ? "N/A" : "未暴露",
                ["QuickOverviewMemoryThirdLabelText"] = english ? "Available" : "可用内存",
                ["QuickOverviewMemoryThirdValueText"] = "4.8 GiB",
                ["QuickOverviewStorageReadText"] = "948 MB/s",
                ["QuickOverviewStorageWriteText"] = "830 MB/s",
                ["StorageTemperatureText"] = "68°C",
                ["QuickOverviewStorageTemperatureText"] = "68°C",
                ["NetworkReceiveText"] = "985.0 MB/s",
                ["NetworkTransmitText"] = "840.0 MB/s",
                ["CpuCoolingFanRpmText"] = "3800 RPM",
                ["CpuCoreLoadText"] = "98.0% / 92.0%",
                ["GpuFanRpmOnlyText"] = "3700 RPM",
                ["QuickOverviewDiskLegendSeriesText"] = english ? "━ Disk" : "━ 磁盘",
                ["CurrentAlertSummary"] = english ? "One warning requires attention" : "1 项提醒需要处理",
                ["SystemUptimeText"] = english ? "2d 06h 23m" : "2天 06小时 23分钟",
                ["QuickOverviewSensorQualityText"] = english ? "100 good / 10 other" : "100 正常 / 10 其他",
                ["QuickOverviewTrendCoverageText"] = string.Empty,
                ["QuickOverviewAlertStateText"] = english ? "1 WARNING" : "1 项提醒",
                ["QuickOverviewLastSampleText"] = english ? "UPDATED 21:33:09" : "更新 21:33:09",
                ["QuickOverviewShortcutDisplayText"] = "Ctrl + Shift + Space",
                ["QuickOverviewTrendStartText"] = "20:56:31",
                ["QuickOverviewTrendEndText"] = "21:01:31",
                ["QuickOverviewTrendTick0Text"] = "20:56",
                ["QuickOverviewTrendTick1Text"] = "20:57",
                ["QuickOverviewTrendTick2Text"] = "20:58",
                ["QuickOverviewTrendTick3Text"] = "20:59",
                ["QuickOverviewTrendTick4Text"] = "21:00",
                ["QuickOverviewTrendTick5Text"] = "21:01",
                ["LiveLoadHoverTimeText"] = "20:59:56",
                ["LiveLoadHoverModeText"] = "LIVE",
                ["LiveLoadHoverCpuText"] = "8%",
                ["LiveLoadHoverGpuText"] = "3%",
                ["LiveLoadHoverMemoryText"] = "72%",
                ["LiveLoadHoverStorageText"] = "0%",
                ["OverviewActiveNetworkLinkText"] = "2.5 Gbps",
                ["QuickOverviewMemoryTopBadgeText"] = "Top 5",
                ["QuickOverviewMemoryTopBarScaleBadgeText"] = english ? "Of Used" : "占已用",
                ["QuickOverviewMemoryTopSummaryText"] = "11.6 / 15.9 GiB",
                ["QuickOverviewMemoryTopChevronText"] = "▸",
                ["QuickOverviewDetailTitleText"] = english ? "Top Memory Processes" : "内存占用排行",
                ["QuickOverviewDetailSummaryText"] = "11.6 / 15.9 GiB",
                ["QuickOverviewActiveIpv4Text"] = "192.168.1.100",
                ["GpuEngine3DText"] = "12%",
                ["GpuEngineCopyText"] = "1%",
                ["GpuEngineVideoDecodeText"] = "0%",
                ["GpuEngineVideoEncodeText"] = "0%",
                ["GpuMemoryClockText"] = "7000 MHz",
                ["GpuSharedMemoryText"] = "0.2 GiB",
                ["GpuPowerLimitText"] = "125 W",
                ["GpuMemoryCompactText"] = "10.5 / 12.0 GiB",
                ["QuickOverviewTotalPowerText"] = "208 W",
                ["QuickOverviewEnergyText"] = "0.084 Wh",
                ["QuickOverviewBatteryBadgeText"] = "⚡86%",
                ["QuickOverviewTrendChevronText"] = "▾",
                ["QuickOverviewTrendSummaryCpuText"] = "CPU 98%",
                ["QuickOverviewTrendSummaryGpuText"] = "GPU 87%",
                ["QuickOverviewTrendSummaryMemText"] = english ? "RAM 95%" : "内存 95%",
                ["QuickOverviewTrendSummaryDiskText"] = english ? "Disk 82%" : "磁盘 82%",
            };
            var window = new QuickOverviewWindow { Width = 640, Height = 648 };
            window.FindControl<Border>("EdgeHandle")!.IsVisible = false;
            window.FindControl<Border>("PanelRoot")!.IsVisible = true;
            var controls = window.GetLogicalDescendants().OfType<TextBlock>().ToArray();
            if (controls.Length != sourceTexts.Length)
            {
                failures.Add($"{name}: TextBlock source/control mismatch: {sourceTexts.Length}/{controls.Length}.");
                window.Close();
                continue;
            }

            for (var index = 0; index < controls.Length; index++)
            {
                var binding = sourceTexts[index].Attribute("Text")?.Value ?? string.Empty;
                var catalogue = Regex.Match(binding, @"^\{Binding Text\[(.+)\]\}$");
                var property = Regex.Match(binding, @"^\{Binding (\w+)\}$");
                var formatted = Regex.Match(binding, @"^\{Binding (?:Text\[(.+)\]|(\w+)), StringFormat='(.+) \{0\}'\}$");
                controls[index].Text = catalogue.Success ? text.Get(catalogue.Groups[1].Value)
                    : property.Success ? fixture.GetValueOrDefault(property.Groups[1].Value, "--")
                    : formatted.Success
                        ? formatted.Groups[3].Value + " " + (formatted.Groups[1].Success
                            ? text.Get(formatted.Groups[1].Value)
                            : fixture.GetValueOrDefault(formatted.Groups[2].Value, "--"))
                        : binding;
            }
            var ringValues = new[] { 98d, 87d, 95d, 82d };
            var previewRings = window.GetLogicalDescendants().OfType<MetricRingGauge>().ToArray();
            for (var index = 0; index < previewRings.Length; index++)
            {
                previewRings[index].Value = ringValues[index];
            }
            previewRings[2].FillBrush = Brush.Parse("#FF3B5C");

            var buttons = window.GetLogicalDescendants().OfType<Button>().ToArray();
            for (var index = 0; index < Math.Min(buttons.Length, sourceButtons.Length); index++)
            {
                var match = Regex.Match(sourceButtons[index].Attribute("Content")?.Value ?? string.Empty, @"Text\[(.+)\]");
                if (match.Success)
                {
                    buttons[index].Content = text.Get(match.Groups[1].Value);
                }
            }
            var rangeSelector = window.FindControl<ComboBox>("QuickRangeSelector");
            if (rangeSelector is not null)
            {
                rangeSelector.ItemsSource = new[]
                {
                    text.Get("MinuteOne"), text.Get("MinuteFive"), text.Get("MinuteTen"),
                    text.Get("MinuteThirty"), text.Get("RangeOneHour"),
                };
                rangeSelector.SelectedIndex = 1;
            }
            var alertState = controls.FirstOrDefault(control => control.Text == (english ? "1 WARNING" : "1 项提醒"));
            if (alertState is not null)
            {
                alertState.Foreground = Brush.Parse("#FFB020");
            }

            foreach (var meter in window.GetLogicalDescendants().OfType<TemperatureMeter>())
            {
                meter.Value = 102;
                meter.IsValueAvailable = true;
            }
            var series = window.GetLogicalDescendants().OfType<Polyline>().ToArray();
            for (var seriesIndex = 0; seriesIndex < series.Length; seriesIndex++)
            {
                var level = new[] { 0.35, 0.53, 0.68, 0.82 }[seriesIndex];
                series[seriesIndex].Points = Enumerable.Range(0, 48)
                    .Select(index => new Point(index * 1000d / 47d,
                        210d * (level + Math.Sin(index * 0.42 + seriesIndex) * 0.08)))
                    .ToArray();
            }

            var cardGrid = window.FindControl<Grid>("CardGrid")!;
            var cards = cardGrid.Children.OfType<Border>().Where(border => border.Classes.Contains("quickCard")).ToArray();
            if (cards.Length == 7)
            {
                cards[0].Height = cards[1].Height = 90;
                cards[2].Height = cards[3].Height = 90;
                cards[4].Height = cards[5].Height = 86;
                cards[6].Height = 186;
                Grid.SetRow(cards[2], layout == "Compact" ? 1 : 2);
                Grid.SetRow(cards[3], layout == "Compact" ? 1 : 2);
                Grid.SetRow(cards[4], layout == "Compact" ? 2 : 3);
                Grid.SetRow(cards[5], layout == "Compact" ? 2 : 3);
                Grid.SetRow(cards[6], layout == "Compact" ? 3 : 1);
            }
            if (window.FindControl<StackPanel>("TrendCollapsedSummary") is { } collapsedSummary)
            {
                collapsedSummary.IsVisible = false;
            }
            if (window.FindControl<Border>("MemoryTopCard") is { Child: StackPanel memoryTopStack } && memoryTopStack.Children.Count >= 2)
            {
                memoryTopStack.Children[1].IsVisible = false;
            }
            if (window.FindControl<Grid>("MemoryTopHeader") is { } memoryTopHeader)
            {
                var refreshBtn = memoryTopHeader.GetLogicalDescendants().OfType<Button>().FirstOrDefault();
                if (refreshBtn is not null) refreshBtn.IsVisible = false;
            }
            var tick0 = controls.FirstOrDefault(control => control.Text == "20:56");
            var compactAxis = tick0?.Parent as Grid;
            if (compactAxis is not null)
            {
                compactAxis.IsVisible = layout == "Compact";
            }
            var fullAxis = controls.FirstOrDefault(control => control.Text == "20:56:31")?.Parent as Grid;
            if (fullAxis is not null)
            {
                fullAxis.IsVisible = layout == "TrendFirst";
            }

            var chart = window.FindControl<Canvas>("QuickTrendChart")!;
            chart.Children.OfType<Rectangle>().First().Width = 0;
            if (window.FindControl<Border>("QuickTrendStartDivider") is { } startDivider)
            {
                startDivider.IsVisible = false;
            }
            foreach (var meter in window.GetLogicalDescendants().OfType<MetricScaleMeter>())
            {
                meter.Value = meter.Maximum * 0.62;
                meter.IsValueAvailable = true;
            }
            if (window.FindControl<StackPanel>("CpuCoreLoadFallbackRow") is { } coreFallback)
            {
                coreFallback.IsVisible = false;
            }
            window.FindControl<TextBlock>("QuickTrendCoverage")!.IsVisible = false;
            var hoverLines = chart.Children.OfType<Line>().Skip(3).ToArray();
            foreach (var line in hoverLines)
            {
                line.IsVisible = false;
            }
            var hoverMarkers = chart.Children.OfType<Ellipse>().ToArray();
            foreach (var marker in hoverMarkers)
            {
                marker.IsVisible = false;
            }
            var hoverTooltip = window.FindControl<Border>("QuickTrendHoverTooltip");
            if (hoverTooltip is not null)
            {
                hoverTooltip.IsVisible = false;
            }
            if (layout == "TrendFirst" && hoverLines.Length == 2 && hoverMarkers.Length == 4 &&
                hoverTooltip is not null)
            {
                hoverLines[0].StartPoint = new Point(0, 115);
                hoverLines[0].EndPoint = new Point(1000, 115);
                hoverLines[1].StartPoint = new Point(650, 10);
                hoverLines[1].EndPoint = new Point(650, 210);
                foreach (var line in hoverLines)
                {
                    line.IsVisible = true;
                }
                var markerTops = new[] { 73d, 116d, 151d, 186d };
                for (var index = 0; index < hoverMarkers.Length; index++)
                {
                    Canvas.SetLeft(hoverMarkers[index], 646);
                    Canvas.SetTop(hoverMarkers[index], markerTops[index]);
                    hoverMarkers[index].IsVisible = true;
                }
                hoverTooltip.IsVisible = true;
            }

            window.Show();
            Dispatcher.UIThread.RunJobs();
            using (var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No quick overview frame."))
            {
                frame.Save(Path.Combine(output, name + ".png"), new PngBitmapEncoderOptions());
            }

            var errors = new List<string>();
            var scrollViewer = window.GetLogicalDescendants().OfType<ScrollViewer>().Single();
            if (scrollViewer.Extent.Height > scrollViewer.Viewport.Height + 1)
            {
                errors.Add($"Quick overview requires vertical scrolling at its designed size: {scrollViewer.Extent.Height:0.0}/{scrollViewer.Viewport.Height:0.0}.");
            }
            if (cards.Length != 7)
            {
                errors.Add($"Expected seven metric/trend cards, found {cards.Length}.");
            }
            if (rangeSelector is null || rangeSelector.ItemCount != 5 || rangeSelector.SelectedIndex != 1)
            {
                errors.Add("The trend range dropdown must expose and select all five time ranges.");
            }
            if (sourceButtons.Any(button =>
                    button.Attribute("CommandParameter") is not null &&
                    !(button.Attribute("Command")?.Value.Contains("SelectQuickOverviewTrendHeightPresetCommand", StringComparison.Ordinal) ?? false)))
            {
                errors.Add("The trend range still uses separate buttons instead of the dropdown.");
            }
            foreach (var card in cards)
            {
                foreach (var item in card.GetLogicalDescendants().OfType<TextBlock>())
                {
                    if (!item.IsEffectivelyVisible)
                    {
                        continue;
                    }
                    if (item.TextLayout.TextLines.Any(line => line.HasCollapsed) ||
                        item.TextLayout.Width > item.Bounds.Width + 1 ||
                        item.TextLayout.Height > item.Bounds.Height + 1)
                    {
                        errors.Add($"Clipped card text: '{item.Text}'.");
                    }
                }
                foreach (var gauge in card.GetLogicalDescendants().OfType<Grid>()
                    .Where(grid => grid.Children.OfType<MetricRingGauge>().Any()))
                {
                    var ring = gauge.Children.OfType<MetricRingGauge>().Single();
                    var center = ring.TranslatePoint(new Point(ring.Bounds.Width / 2, ring.Bounds.Height / 2), gauge);
                    if (center is null ||
                        Math.Abs(center.Value.X - gauge.Bounds.Width / 2) > 0.5 ||
                        Math.Abs(center.Value.Y - gauge.Bounds.Height / 2) > 0.5)
                    {
                        errors.Add("Gauge track and arc are not concentric.");
                    }
                }
            }
            window.Width = 440;
            window.Height = 728;
            window.PreviewCardColumns(singleColumn: true, trendFirst: layout == "TrendFirst", panelWidth: 440);
            Dispatcher.UIThread.RunJobs();
            using (var narrowFrame = window.CaptureRenderedFrame() ??
                throw new InvalidOperationException("No narrow quick overview frame."))
            {
                narrowFrame.Save(Path.Combine(output, name + "-narrow.png"), new PngBitmapEncoderOptions());
            }
            if (scrollViewer.Extent.Width > scrollViewer.Viewport.Width + 1)
            {
                errors.Add($"Narrow quick overview overflows horizontally: {scrollViewer.Extent.Width:0.0}/{scrollViewer.Viewport.Width:0.0}.");
            }
            if (cards.Any(card => Grid.GetColumn(card) != 0 || Grid.GetColumnSpan(card) != 1) ||
                cards.Select(Grid.GetRow).Distinct().Count() != cards.Length)
            {
                errors.Add("Narrow quick overview did not place all cards in a single column.");
            }
            failures.AddRange(errors.Select(error => name + ": " + error));
            results.Add(new { name, cards = cards.Length, textBlocks = controls.Length, errors });
            window.Close();
        }

        var handlePreviews = RenderEdgeHandlePreviews(output, failures);
        var morphReplay = RunMorphReplay(repository, output, failures);
        var mirroredMotion = RenderMirroredMotionSamples(output, failures);
        var taskbarFlyout = RenderTaskbarFlyout(repository, output, failures);
        File.WriteAllText(Path.Combine(output, "quick-overview-report.json"), JsonSerializer.Serialize(
            new { passed = failures.Count == 0, results, handlePreviews, morphReplay,
                mirroredMotion, taskbarFlyout, failures },
            new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"Rendered quick overview A/B in both languages. Failures: {failures.Count}.");
        foreach (var failure in failures)
        {
            Console.WriteLine(failure);
        }
        return failures.Count == 0;
    }

    private static object RenderTaskbarFlyout(string repository, string output, List<string> failures)
    {
        var rendered = new List<string>();
        var source = XDocument.Load(Path.Combine(repository, "src", "HardwareDashboard.UI",
            "Views", "TaskbarOverviewWindow.axaml"));
        var sourceTexts = source.Descendants()
            .Where(node => node.Name.LocalName == "TextBlock" && !node.Ancestors().Any(p => p.Name.LocalName == "DataTemplate"))
            .ToArray();
        var sourceButtons = source.Descendants()
            .Where(node => node.Name.LocalName == "Button" && !node.Ancestors().Any(p => p.Name.LocalName == "DataTemplate"))
            .ToArray();
        foreach (var english in new[] { false, true })
        {
            var name = "taskbar-overview-" + (english ? "en" : "zh");
            var text = new UiTextCatalog();
            text.SetLanguage(english ? UiLanguage.English : UiLanguage.Chinese);
            var fixture = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["QuickOverviewLastSampleText"] = english ? "UPDATED 21:33:09" : "更新 21:33:09",
                ["CpuGaugeValueText"] = "98%",
                ["CpuGaugeNumberText"] = "98", ["CpuGaugeUnitText"] = "%",
                ["GpuGaugeNumberText"] = "87", ["GpuGaugeUnitText"] = "%",
                ["MemoryGaugeNumberText"] = "95", ["MemoryGaugeUnitText"] = "%",
                ["StorageGaugeNumberText"] = "82", ["StorageGaugeUnitText"] = "%",
                ["GpuGaugeValueText"] = "87%",
                ["QuickOverviewCpuTemperatureText"] = "102°C",
                ["GpuTemperatureText"] = "98°C",
                ["CpuClockText"] = "5.90 GHz",
                ["GpuClockText"] = "2.49 GHz",
                ["GpuPowerText"] = "83 W",
                ["MemoryUsageText"] = "95%",
                ["MemoryCapacityUsageText"] = "30.4 / 32.0 GiB",
                ["QuickOverviewMemoryCapacityFullText"] = "30.4/32.0 GiB",
                ["QuickOverviewMemoryTemperatureText"] = english ? "N/A" : "未暴露",
                ["StorageActiveText"] = "82%",
                ["QuickOverviewStorageReadText"] = "948 MB/s",
                ["QuickOverviewStorageWriteText"] = "830 MB/s",
                ["NetworkReceiveText"] = "985.0 MB/s",
                ["NetworkTransmitText"] = "840.0 MB/s",
                ["TaskbarNetworkCompactText"] = "↓ 985 MB/s · ↑ 840 MB/s",
                ["OverviewThermalHotspotText"] = english ? "GPU 78°C · 12°C headroom" : "GPU 78°C · 余量 12°C",
                ["OverviewSystemDriveSummaryText"] = "14.7 GiB (6%)",
                ["NotificationPauseToggleText"] = english ? "Alert Popups" : "告警通知",
                ["TaskbarAcknowledgeAlertsText"] = english ? "Acknowledge Alerts" : "确认活动告警",
                ["OverviewOsScaleText"] = english ? "214 proc · 3,420 thr" : "214 进程 · 3,420 线程",
                ["QuickOverviewSensorQualityText"] = english ? "100 / 110 GOOD" : "100 / 110 正常",
                ["QuickOverviewAlertStateText"] = english ? "1 WARNING" : "1 项提醒",
                ["SystemUptimeText"] = english ? "3d 13h 33m" : "3天 13小时 33分钟",
            };
            var window = new TaskbarOverviewWindow();
            var controls = window.GetLogicalDescendants().OfType<TextBlock>().ToArray();
            if (controls.Length != sourceTexts.Length)
            {
                failures.Add($"{name}: TextBlock source/control mismatch: {sourceTexts.Length}/{controls.Length}.");
                window.Close();
                continue;
            }
            for (var index = 0; index < controls.Length; index++)
            {
                var binding = sourceTexts[index].Attribute("Text")?.Value ?? string.Empty;
                var catalogue = Regex.Match(binding, @"^\{Binding Text\[(.+)\]\}$");
                var property = Regex.Match(binding, @"^\{Binding (\w+)\}$");
                controls[index].Text = catalogue.Success ? text.Get(catalogue.Groups[1].Value)
                    : property.Success ? fixture.GetValueOrDefault(property.Groups[1].Value, "--")
                    : binding;
            }
            var buttons = window.GetLogicalDescendants().OfType<Button>().ToArray();
            for (var index = 0; index < Math.Min(buttons.Length, sourceButtons.Length); index++)
            {
                var match = Regex.Match(sourceButtons[index].Attribute("Content")?.Value ?? string.Empty,
                    @"Text\[(.+)\]");
                if (match.Success)
                {
                    buttons[index].Content = text.Get(match.Groups[1].Value);
                }
            }
            window.Show();
            Dispatcher.UIThread.RunJobs();
            using (var frame = window.CaptureRenderedFrame() ??
                throw new InvalidOperationException("No taskbar flyout frame."))
            {
                frame.Save(Path.Combine(output, name + ".png"), new PngBitmapEncoderOptions());
            }
            foreach (var control in controls.Where(control => control.IsVisible))
            {
                if (control.TextLayout.TextLines.Any(line => line.HasCollapsed) ||
                    control.TextLayout.Height > control.Bounds.Height + 1)
                {
                    failures.Add($"{name}: clipped text '{control.Text}'.");
                }
                var tile = control.GetLogicalAncestors().OfType<Border>()
                    .FirstOrDefault(border => border.Classes.Contains("tile"));
                var tilePosition = tile is null ? null : control.TranslatePoint(default, tile);
                if (tilePosition is { } position &&
                    (position.X < -0.5 || position.Y < -0.5 ||
                     position.X + control.Bounds.Width > tile!.Bounds.Width + 0.5 ||
                     position.Y + control.Bounds.Height > tile.Bounds.Height + 0.5))
                {
                    failures.Add($"{name}: text escapes tile '{control.Text}'.");
                }
            }
            rendered.Add(name);
            window.Close();
        }
        return rendered;
    }

    private static object RenderEdgeHandlePreviews(string output, List<string> failures)
    {
        var rendered = new List<string>();
        foreach (var style in new[] { "LightSeam", "ContourTab" })
        foreach (var edge in new[] { "Right", "Left", "Top" })
        foreach (var scale in new[] { 1d, 1.25d, 1.5d })
        {
            var tab = style == "ContourTab";
            var top = edge == "Top";
            var name = $"quick-overview-edge-{(tab ? "b" : "a")}-{edge.ToLowerInvariant()}-{(int)(scale * 100d)}";
            var window = new QuickOverviewWindow
            {
                Width = top ? (tab ? 80 : 144) : (tab ? 26 : 22),
                Height = top ? (tab ? 26 : 22) : (tab ? 80 : 144),
            };
            window.FindControl<Border>("PanelRoot")!.IsVisible = false;
            window.FindControl<Border>("MorphSurface")!.IsVisible = false;
            window.PreviewHandleAppearance(edge, style);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var path = Path.Combine(output, name + ".png");
            using (var frame = new RenderTargetBitmap(
                new PixelSize((int)Math.Ceiling(window.Width * scale),
                    (int)Math.Ceiling(window.Height * scale)),
                new Vector(96d * scale, 96d * scale)))
            {
                frame.Render(window);
                frame.Save(path, new PngBitmapEncoderOptions());
            }
            if (!tab)
            {
                ValidateLightSeamPixels(path, edge, scale, failures);
            }
            if (scale == 1d && edge == "Right")
            {
                File.Copy(path, Path.Combine(output,
                    $"quick-overview-edge-{(tab ? "b" : "a")}-right.png"), true);
            }
            rendered.Add(name);
            window.Close();
        }

        return rendered;
    }

    private static void ValidateLightSeamPixels(string path, string edge, double scale, List<string> failures)
    {
        using var bitmap = SKBitmap.Decode(path);
        // Reference A is a cyan, tapered light slit. A white inward chevron is
        // not part of that design, even if the window remains edge-anchored.
        var nonCyanPixels = 0;
        for (var y = 0; y < bitmap.Height; y++)
        for (var x = 0; x < bitmap.Width; x++)
        {
            var pixel = bitmap.GetPixel(x, y);
            if (pixel.Alpha >= 50 && pixel.Red >= 150 && pixel.Green >= 180)
            {
                nonCyanPixels++;
            }
        }
        if (nonCyanPixels > 0)
        {
            failures.Add($"{Path.GetFileName(path)}: A slit contains {nonCyanPixels} pale glyph pixels; reference A has no chevron.");
        }
        var centerX = bitmap.Width / 2;
        var centerY = bitmap.Height / 2;
        var normalLength = edge == "Top" ? bitmap.Height : bitmap.Width;
        var crossLength = edge == "Top" ? bitmap.Width : bitmap.Height;
        SKColor Sample(int normal, int cross) => edge == "Top"
            ? bitmap.GetPixel(cross, normal)
            : bitmap.GetPixel(normal, cross);
        var centerCross = crossLength / 2;
        var centerPeakNormal = Enumerable.Range(0, normalLength)
            .MaxBy(normal => Sample(normal, centerCross).Alpha);
        var centerPeak = Sample(centerPeakNormal, centerCross);
        var outerNormal = edge == "Right" ? normalLength - 1 : 0;
        var outerAlpha = Sample(outerNormal, centerCross).Alpha;
        var denseWidth = Enumerable.Range(0, normalLength)
            .Count(normal => Sample(normal, centerCross).Alpha >= 150);
        var inner = edge switch
        {
            "Left" => bitmap.GetPixel(bitmap.Width - 2, centerY),
            "Top" => bitmap.GetPixel(centerX, bitmap.Height - 2),
            _ => bitmap.GetPixel(1, centerY),
        };
        if (inner.Alpha > 12 || centerPeak.Alpha < 120)
        {
            failures.Add($"{Path.GetFileName(path)}: seam has no readable inset core or transparent inward hit area (inner={inner.Alpha}, peak={centerPeak.Alpha}).");
        }

        // The luminous core must meet the physical edge. A low-alpha pixel at
        // the edge appears as a dark gap even when the transparent hit target
        // itself is correctly flush with the monitor boundary.
        if (denseWidth > Math.Ceiling(6d * scale) ||
            outerAlpha < 100 ||
            Math.Abs(centerPeakNormal - outerNormal) > Math.Ceiling(2d * scale))
        {
            failures.Add($"{Path.GetFileName(path)}: A is detached from the physical edge or too wide (dense={denseWidth}, outer={outerAlpha}, peak={centerPeak.Alpha}, inset={Math.Abs(centerPeakNormal - outerNormal)}).");
        }
        var haloOffset = (int)Math.Round(3d * scale);
        var inwardNormal = edge == "Right"
            ? Math.Max(0, centerPeakNormal - haloOffset)
            : Math.Min(normalLength - 1, centerPeakNormal + haloOffset);
        var inwardBloom = Sample(inwardNormal, centerCross).Alpha;
        if (inwardBloom < 12)
        {
            failures.Add($"{Path.GetFileName(path)}: A is missing the inward bloom (alpha={inwardBloom}).");
        }
        var quarterColor = Sample(centerPeakNormal, crossLength / 4);
        if (quarterColor.Alpha >= 30 && quarterColor.Green >= centerPeak.Green * 0.90d)
        {
            failures.Add($"{Path.GetFileName(path)}: A has no blue-to-cyan color transition (quarter G={quarterColor.Green}, center G={centerPeak.Green}).");
        }

        // The reference has a long, readable bright core and an inward bloom.
        // Test pixels, not only vector bounds: a long path can still fade to
        // invisibility across most of its nominal length.
        var edgeLitLength = Enumerable.Range(0, crossLength).Count(cross =>
            Enumerable.Range(0, normalLength).Any(normal => Sample(normal, cross).Alpha >= 50));
        var glowWidth = edge == "Top"
            ? Enumerable.Range(0, bitmap.Height).Count(y => bitmap.GetPixel(centerX, y).Alpha >= 20)
            : Enumerable.Range(0, bitmap.Width).Count(x => bitmap.GetPixel(x, centerY).Alpha >= 20);
        if (edgeLitLength < Math.Ceiling(100d * scale) || glowWidth < Math.Ceiling(6d * scale))
        {
            failures.Add($"{Path.GetFileName(path)}: A slit is too small (bright length={edgeLitLength}, inward bloom={glowWidth}; minimum={Math.Ceiling(100d * scale)}/{Math.Ceiling(6d * scale)} px).");
        }
    }

    private static object RenderMirroredMotionSamples(string output, List<string> failures)
    {
        var names = new List<string>();
        foreach (var edge in new[] { "Right", "Left" })
        foreach (var scale in new[] { 1d, 1.25d, 1.5d })
        {
            var window = new QuickOverviewWindow { Width = 580, Height = 752 };
            ArrangeCompactCards(window);
            window.FindControl<Border>("QuickTrendHoverTooltip")!.IsVisible = false;
            var hidden = QuickOverviewIslandMotion.Hidden(580d, 752d, -170d, 22d, 144d);
            window.Show();
            var frame = QuickOverviewIslandMotion.Opening(0.45d, hidden);
            window.PreviewMorphFrame(frame, hidden, edge);
            Dispatcher.UIThread.RunJobs();
            var name = $"quick-overview-mirror-{edge.ToLowerInvariant()}-{(int)(scale * 100d)}";
            var path = Path.Combine(output, name + ".png");
            using (var bitmap = new RenderTargetBitmap(
                new PixelSize((int)Math.Ceiling(580d * scale),
                    (int)Math.Ceiling(752d * scale)),
                new Vector(96d * scale, 96d * scale)))
            {
                bitmap.Render(window);
                bitmap.Save(path, new PngBitmapEncoderOptions());
            }
            using (var pixels = SKBitmap.Decode(path))
            {
                var y = (int)Math.Round((376d + frame.CrossShift) * scale);
                var near = pixels.GetPixel(edge == "Left" ? 3 : pixels.Width - 4, y).Alpha;
                var far = pixels.GetPixel(edge == "Left" ? pixels.Width - 4 : 3, y).Alpha;
                if (near < 60 || far > 12)
                {
                    failures.Add($"{name}: the reveal did not remain anchored on {edge} (near={near}, far={far}).");
                }
            }
            names.Add(name);
            window.Close();
        }
        return names;
    }

    private static object RunMorphReplay(string repository, string output, List<string> failures)
    {
        // This stays entirely inside the headless Skia process. It neither
        // activates a desktop window nor sends input to a running game.
        var window = new QuickOverviewWindow { Width = 580, Height = 752 };
        var panel = window.FindControl<Border>("PanelRoot")!;
        panel.IsVisible = false;
        var preview = window.FindControl<Border>("MorphPreview")!;
        var content = window.FindControl<ScrollViewer>("PanelContent")!;
        var source = XDocument.Load(Path.Combine(repository, "src", "HardwareDashboard.UI", "Views",
            "QuickOverviewWindow.axaml"));
        var sourceTexts = source.Descendants().Where(node => node.Name.LocalName == "TextBlock").ToArray();
        var blocks = window.GetLogicalDescendants().OfType<TextBlock>().ToArray();
        var text = new UiTextCatalog();
        text.SetLanguage(UiLanguage.Chinese);
        var sampleValues = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["CpuGaugeValueText"] = "42%",
            ["CpuGaugeNumberText"] = "42", ["CpuGaugeUnitText"] = "%",
            ["GpuGaugeNumberText"] = "36", ["GpuGaugeUnitText"] = "%",
            ["MemoryGaugeNumberText"] = "63", ["MemoryGaugeUnitText"] = "%",
            ["StorageGaugeNumberText"] = "28", ["StorageGaugeUnitText"] = "%",
            ["GpuGaugeValueText"] = "36%",
            ["MemoryUsageText"] = "63%",
            ["StorageActiveText"] = "28%",
            ["QuickOverviewCpuTemperatureText"] = "62°C",
            ["GpuTemperatureText"] = "58°C",
            ["CpuClockText"] = "4.25 GHz",
            ["GpuClockText"] = "2.10 GHz",
            ["CpuPowerText"] = "52 W",
            ["QuickOverviewGpuMemoryText"] = "2.0/6.0 GiB",
            ["QuickOverviewMemoryCapacityText"] = "20.1/32.0G",
            ["MemoryConfiguredDataRateText"] = "3.2 GT/s",
            ["QuickOverviewMemoryTemperatureText"] = "未暴露",
            ["QuickOverviewStorageReadText"] = "428 MB/s",
            ["QuickOverviewStorageWriteText"] = "256 MB/s",
            ["QuickOverviewStorageTemperatureText"] = "50°C",
            ["NetworkReceiveText"] = "98.7 MB/s",
            ["NetworkTransmitText"] = "12.4 MB/s",
            ["SystemUptimeText"] = "2天 06小时",
            ["QuickOverviewSensorQualityText"] = "79 / 79 正常",
            ["QuickOverviewAlertStateText"] = "无告警",
            ["CpuCoreLoadText"] = "48.0% / 42.0%",
            ["QuickOverviewDiskLegendSeriesText"] = "━ 磁盘",
        };
        if (window.FindControl<StackPanel>("CpuCoreLoadFallbackRow") is { } morphCoreFallback)
        {
            morphCoreFallback.IsVisible = false;
        }
        if (window.FindControl<Border>("QuickTrendStartDivider") is { } morphStartDivider)
        {
            morphStartDivider.IsVisible = false;
        }
        window.FindControl<TextBlock>("QuickTrendCoverage")!.IsVisible = false;
        for (var index = 0; index < Math.Min(blocks.Length, sourceTexts.Length); index++)
        {
            var binding = sourceTexts[index].Attribute("Text")?.Value ?? string.Empty;
            var catalogue = Regex.Match(binding, @"^\{Binding Text\[(.+)\]\}$");
            var property = Regex.Match(binding, @"^\{Binding (\w+)\}$");
            var formatted = Regex.Match(binding,
                @"^\{Binding (\w+), StringFormat='(.+) \{0\}'\}$");
            blocks[index].Text = catalogue.Success ? text.Get(catalogue.Groups[1].Value)
                : property.Success ? sampleValues.GetValueOrDefault(property.Groups[1].Value, "--")
                : formatted.Success ? formatted.Groups[2].Value + " " +
                    sampleValues.GetValueOrDefault(formatted.Groups[1].Value, "--")
                : binding;
        }
        window.FindControl<Border>("QuickTrendHoverTooltip")!.IsVisible = false;
        var range = window.FindControl<ComboBox>("QuickRangeSelector")!;
        range.ItemsSource = new[] { "1 分钟", "5 分钟", "10 分钟", "30 分钟", "1 小时" };
        range.SelectedIndex = 1;
        var morphValues = new[] { 42d, 36d, 63d, 28d };
        var morphRings = window.GetLogicalDescendants().OfType<MetricRingGauge>().ToArray();
        for (var index = 0; index < morphRings.Length; index++)
        {
            morphRings[index].Value = morphValues[index];
        }
        ArrangeCompactCards(window);
        foreach (var series in window.GetLogicalDescendants().OfType<Polyline>().Select((line, index) => (line, index)))
        {
            series.line.Points = Enumerable.Range(0, 48)
                .Select(sample => new Point(sample * 1000d / 47d,
                    210d * (0.42d + series.index * 0.10d + Math.Sin(sample * 0.3d) * 0.08d)))
                .ToArray();
        }
        var hidden = QuickOverviewIslandMotion.Hidden(580d, 752d, -170d, 22d, 144d);
        var frameTimes = new List<double>();
        window.Show();
        for (var index = 0; index < 24; index++)
        {
            var opening = index < 12;
            var step = opening ? index : index - 12;
            var frame = opening
                ? QuickOverviewIslandMotion.Opening(step / 11d, hidden)
                : QuickOverviewIslandMotion.Closing(
                    step / 11d, QuickOverviewIslandMotion.Shown, hidden);
            window.PreviewMorphFrame(frame, hidden, "Right");
            if (opening && step <= 8 && panel.IsVisible)
            {
                failures.Add($"Motion {index}: live cards appeared before the shell could show whole cards.");
            }
            if (opening && step == 10 && !panel.IsVisible)
            {
                failures.Add($"Motion {index}: live cards did not fade in before the reveal ended.");
            }
            if (!opening && step >= 3 && panel.IsVisible)
            {
                failures.Add($"Motion {index}: returning cards outlived the shrinking shell.");
            }
            if (opening && step == 5 && (!preview.IsVisible || preview.Opacity < 0.5d))
            {
                failures.Add($"Motion {index}: the compact island has no readable CPU/GPU preview.");
            }
            if (opening && step == 10 && preview.IsVisible)
            {
                failures.Add($"Motion {index}: the compact preview overlaps the full cards.");
            }
            if (Math.Abs(content.Opacity - frame.ContentOpacity) > 0.001d)
            {
                failures.Add($"Motion {index}: card opacity diverged from the reversible motion timeline.");
            }
            Dispatcher.UIThread.RunJobs();
            using var bitmap = new RenderTargetBitmap(new PixelSize(580, 752), new Vector(96, 96));
            var watch = Stopwatch.StartNew();
            bitmap.Render(window);
            watch.Stop();
            frameTimes.Add(watch.Elapsed.TotalMilliseconds);
            if (step is 0 or 5 or 8 or 10 or 11)
            {
                var phase = opening ? "morph" : "return";
                bitmap.Save(Path.Combine(output, $"quick-overview-{phase}-{step:00}.png"),
                    new PngBitmapEncoderOptions());
            }
        }
        window.Close();
        if (!FramesMatch(
            Path.Combine(output, "quick-overview-morph-00.png"),
            Path.Combine(output, "quick-overview-return-11.png")) ||
            !FramesMatch(
                Path.Combine(output, "quick-overview-morph-11.png"),
                Path.Combine(output, "quick-overview-return-00.png")))
        {
            failures.Add("Quick overview opening and closing endpoints differ; the last frame may jump.");
        }
        var ordered = frameTimes.OrderBy(value => value).ToArray();
        return new
        {
            renderer = "headless Skia; not a native gaming frame-time claim",
            frames = frameTimes.Count,
            medianMs = Math.Round(ordered[ordered.Length / 2], 2),
            p95Ms = Math.Round(ordered[(int)Math.Ceiling(ordered.Length * 0.95d) - 1], 2),
        };
    }

    private static bool FramesMatch(string firstPath, string secondPath)
    {
        using var first = SKBitmap.Decode(firstPath);
        using var second = SKBitmap.Decode(secondPath);
        if (first.Width != second.Width || first.Height != second.Height)
        {
            return false;
        }
        for (var y = 0; y < first.Height; y += 2)
        for (var x = 0; x < first.Width; x += 2)
        {
            if (first.GetPixel(x, y) != second.GetPixel(x, y))
            {
                return false;
            }
        }
        return true;
    }

    private static void ArrangeCompactCards(QuickOverviewWindow window)
    {
        var cards = window.FindControl<Grid>("CardGrid")!.Children.OfType<Border>()
            .Where(border => border.Classes.Contains("quickCard")).ToArray();
        if (cards.Length != 7)
        {
            return;
        }
        cards[0].Height = cards[1].Height = 158;
        cards[2].Height = cards[3].Height = 155;
        cards[4].Height = cards[5].Height = 118;
        cards[6].Height = 184;
        Grid.SetRow(cards[2], 1);
        Grid.SetRow(cards[3], 1);
        Grid.SetRow(cards[4], 2);
        Grid.SetRow(cards[5], 2);
        Grid.SetRow(cards[6], 3);
    }
}
