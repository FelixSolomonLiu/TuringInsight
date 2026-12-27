using System.Security.Cryptography;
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
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using HardwareDashboard.Domain;
using HardwareDashboard.UI.Services;
using HardwareDashboard.UI.ViewModels;
using HardwareDashboard.UI.Views;
using HardwareDashboard.UI.Views.Pages;
using Path = System.IO.Path;

/// <summary>Exercises the real remaining pages without starting telemetry or changing user preferences.</summary>
internal static class PageLayoutAudit
{
    public static bool Run(string repository, string output, (int, int)[] sizes)
    {
        var results = new List<object>();
        var failures = new List<string>();
        var names = new[] { "PerformancePage", "ThermalPage", "ThermalTrends", "HardwarePage", "SensorsPage", "CapabilitiesPage", "HistoryAlertsPage", "SettingsPage", "SettingsEnvironment", "SettingsAbout" };
        foreach (var name in names)
        {
            foreach (var english in new[] { false, true })
            {
                foreach (var (width, height) in sizes)
                {
                    var caseName = $"{name}-{width}x{height}-{(english ? "en" : "zh")}";
                    var window = new MainWindow { WindowPlacementStore = new WindowPlacementStore(Path.Combine(output, "state", caseName + ".json")) };
                    var pageType = name == "ThermalTrends" ? "ThermalPage" : name is "SettingsEnvironment" or "SettingsAbout" ? "SettingsPage" : name;
                    window.ShowPage(pageType == "HistoryAlertsPage" ? "History" : pageType.Replace("Page", ""));
                    var pages = window.GetLogicalDescendants().OfType<UserControl>().Where(control => control.GetType().Namespace == typeof(OverviewPage).Namespace).ToArray();
                    var page = pages.Single(control => control.GetType().Name == pageType);
                    foreach (var candidate in pages)
                    {
                        candidate.IsVisible = candidate == page;
                    }

                    var source = XDocument.Load(Path.Combine(repository, "src", "HardwareDashboard.UI", "Views", "Pages", pageType + ".axaml"));
                    ApplyFixture(window, page, source, repository, english);
                    if (page is ThermalPage)
                    {
                        page.FindControl<HardwareDashboard.UI.Views.FanControlPanel>("FanControlSurface")!.IsVisible = false;
                        page.FindControl<Border>("ThermalZonesSurface")!.IsVisible = name == "ThermalPage";
                        page.FindControl<Grid>("ThermalTrendsSurface")!.IsVisible = name == "ThermalTrends";
                        page.FindControl<Button>("ThermalZonesTab")!.Classes.Set("active", name == "ThermalPage");
                        page.FindControl<Button>("ThermalTrendsTab")!.Classes.Set("active", name == "ThermalTrends");
                        page.FindControl<Button>("ThermalControlTab")!.Classes.Set("active", false);
                    }
                    else if (page is SettingsPage)
                    {
                        var isEnv = name == "SettingsEnvironment";
                        var isAbout = name == "SettingsAbout";
                        page.FindControl<Border>("SettingsGeneralPanel")!.IsVisible = !isEnv && !isAbout;
                        page.FindControl<Border>("SettingsEnvironmentPanel")!.IsVisible = isEnv;
                        page.FindControl<Border>("SettingsAboutPanel")!.IsVisible = isAbout;
                    }
                    window.Show();
                    window.Width = width;
                    window.Height = height;
                    Dispatcher.UIThread.RunJobs();
                    PopulateRows(page, source, english);
                    if (page is HardwarePage)
                    {
                        var header = page.FindControl<Grid>("HardwareDetailHeader")!;
                        var group = HardwareGroupFixtures(english)[0];
                        header.DataContext = group;
                        var headerTexts = header.GetLogicalDescendants().OfType<TextBlock>().ToArray();
                        headerTexts[0].Text = group.Label;
                        headerTexts[1].Text = group.Summary;
                    }
                    if (page is CapabilitiesPage)
                    {
                        page.FindControl<Border>("DiagnosticReportPreviewPanel")!.IsVisible = true;
                        page.FindControl<HardwareDashboard.UI.Controls.SettingsRowPanel>("SimulationScenarioRow")!.IsVisible = false;
                    }
                    Dispatcher.UIThread.RunJobs();
                    var errors = Inspect(page).ToList();
                    if (page is PerformancePage)
                    {
                        var summary = page.FindControl<HardwareDashboard.UI.Controls.AdaptiveMetricsPanel>("PerformanceSummary")!;
                        foreach (var cardRow in summary.Children.GroupBy(card => Math.Round(card.Bounds.Y, 1)))
                        {
                            var meters = cardRow.SelectMany(card => card.GetLogicalDescendants().OfType<ProgressBar>())
                                .Where(meter => meter.IsVisible).ToArray();
                            var meterTops = meters.Select(meter => meter.TranslatePoint(default, summary)!.Value.Y).ToArray();
                            if (meterTops.Length > 1 && meterTops.Max() - meterTops.Min() > 1)
                                errors.Add("Summary card meters are not aligned.");
                        }
                    }
                    var texts = VisibleTexts(page);
                    if (name is "SettingsPage" or "SettingsEnvironment" or "SensorsPage" or "CapabilitiesPage" or "HardwarePage" or "HistoryAlertsPage" &&
                        texts.Any(text => text.FontSize < 10))
                    {
                        errors.Add("Dense page contains visible text smaller than 10 px.");
                    }

                    if (page is CapabilitiesPage && width >= 1280 &&
                        page.FindControl<Border>("CapabilityMatrixPanel")!.Bounds.Height > 500)
                    {
                        errors.Add("Capabilities matrix is stretched beyond its content height.");
                    }

                    if (page is SensorsPage)
                    {
                        var groups = page.GetVisualDescendants().OfType<Expander>().ToArray();
                        if (groups.Length == 0 || groups.Any(group => !group.IsExpanded))
                        {
                            errors.Add("Sensor groups are not visible and expanded.");
                        }

                    }
                    errors.AddRange(InspectTexts(window, VisibleTexts(window).Where(text => !text.GetVisualAncestors().OfType<UserControl>().Any(control => control.GetType().Namespace == typeof(OverviewPage).Namespace)).ToArray()));
                    var templateRows = page.GetVisualDescendants().OfType<ItemsControl>().Sum(control => control.ItemCount);
                    var title = window.FindControl<TextBlock>("PageTitle")!;
                    var description = window.FindControl<TextBlock>("PageDescription")!;
                    if (description.IsVisible && Math.Abs(title.TranslatePoint(default, window)!.Value.X - description.TranslatePoint(default, window)!.Value.X) > 0.5)
                    {
                        errors.Add("Page title and description are not aligned.");
                    }

                    var scroll = page is SettingsPage
                        ? page.FindControl<ScrollViewer>("SettingsContentScroll")!
                        : page.GetVisualAncestors().OfType<ScrollViewer>().First();
                    var fillsViewport = page.Bounds.Height + 1 >= scroll.Viewport.Height;
                    if (!fillsViewport)
                    {
                        errors.Add("The page root does not fill the available viewport height.");
                    }

                    SaveWindow(window, output, caseName);
                    if (scroll.Extent.Height > scroll.Viewport.Height + 1)
                    {
                        scroll.Offset = new Vector(0, scroll.Extent.Height);
                        Dispatcher.UIThread.RunJobs();
                        SaveWindow(window, output, caseName + "-bottom");
                        scroll.Offset = default;
                    }

                    // Same-window resize: templates must not retain old constrained widths.
                    window.Width = width == 1440 ? 1080 : 1440;
                    Dispatcher.UIThread.RunJobs();
                    window.Width = width;
                    Dispatcher.UIThread.RunJobs();
                    var resizeRoundTripPassed = !Inspect(page).Any();
                    if (!resizeRoundTripPassed)
                    {
                        errors.Add("Resize round-trip failed.");
                    }

                    // Negative control: a deliberately constrained glyph must be detected.
                    var probe = texts.First(text => text.Text!.Length > 5 && text.TextTrimming == TextTrimming.None);
                    var oldWidth = probe.Width;
                    probe.Width = 1;
                    Dispatcher.UIThread.RunJobs();
                    var detectsClipping = Inspect(page).Any(error => error.Contains("clipped", StringComparison.Ordinal));
                    probe.Width = oldWidth;
                    Dispatcher.UIThread.RunJobs();
                    if (!detectsClipping)
                    {
                        errors.Add("Clipping negative control was not detected.");
                    }

                    var capabilityMatrixHeight = page is CapabilitiesPage
                        ? page.FindControl<Border>("CapabilityMatrixPanel")?.Bounds.Height
                        : null;
                    results.Add(new { name = caseName, width, height, textBlocksChecked = texts.Length, templateRows, fillsViewport, detectsClipping, resizeRoundTripPassed, capabilityMatrixHeight, errors });
                    failures.AddRange(errors.Select(error => caseName + ": " + error));
                    window.RequestExplicitClose();
                }
            }
        }

        var files = Directory.GetFiles(Path.Combine(repository, "src", "HardwareDashboard.UI", "Views", "Pages"), "*.axaml")
            .Concat(new[] { "src/HardwareDashboard.UI/Views/MainWindow.axaml", "src/HardwareDashboard.UI/Controls/SettingsRowPanel.cs", "src/HardwareDashboard.UI/Controls/ResponsiveOverviewPanel.cs", "src/HardwareDashboard.UI/Controls/AdaptiveMetricsPanel.cs", "src/HardwareDashboard.UI/Controls/MetricScaleMeter.cs", "src/HardwareDashboard.UI/ViewModels/MainViewModel.cs", "src/HardwareDashboard.UI/ViewModels/SensorReadingItemViewModel.cs", "src/HardwareDashboard.UI/ViewModels/UiTextCatalog.cs", "tools/UiLayoutVerifier/PageLayoutAudit.cs", "tools/UiLayoutVerifier/Program.cs" }.Select(file => Path.Combine(repository, file)))
            .ToDictionary(file => Path.GetRelativePath(repository, file).Replace('\\', '/'), file => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))));
        File.WriteAllText(Path.Combine(output, "pages-report.json"), JsonSerializer.Serialize(new
        {
            passed = failures.Count == 0,
            fixture = "Explicit layout fixtures, including populated real data templates. Not live hardware telemetry.",
            scope = "Seven remaining actual Avalonia pages, Chinese/English, five client sizes. Not native DPI, hardware or command execution verification.",
            sourceFiles = files,
            results,
            failures,
        }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"Additional pages: {results.Count} cases, {failures.Count} failures.");
        foreach (var failure in failures)
        {
            Console.WriteLine(failure);
        }

        return failures.Count == 0;
    }

    private static void SaveWindow(MainWindow window, string output, string name)
    {
        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No page frame.");
        frame.Save(Path.Combine(output, name + ".png"), new PngBitmapEncoderOptions());
    }

    private static XElement[] StaticElements(XDocument source, string tag) => source.Descendants()
        .Where(element => element.Name.LocalName == tag && !element.Ancestors().Any(parent => parent.Name.LocalName is "DataTemplate" or "Flyout")).ToArray();

    private static void ApplyFixture(MainWindow window, UserControl page, XDocument source, string repository, bool english)
    {
        var catalogue = new UiTextCatalog();
        catalogue.SetLanguage(english ? UiLanguage.English : UiLanguage.Chinese);
        var values = new Dictionary<string, string>
        {
            ["CpuUsageText"] = "100.0%",
            ["CpuGaugeValueText"] = "100%",
            ["CpuGaugeNumberText"] = "100",
            ["CpuGaugeUnitText"] = "%",
            ["GpuUsageText"] = "100.0%",
            ["GpuGaugeValueText"] = "100%",
            ["GpuGaugeNumberText"] = "100",
            ["GpuGaugeUnitText"] = "%",
            ["MemoryUsageText"] = "100%",
            ["MemoryGaugeNumberText"] = "100",
            ["MemoryGaugeUnitText"] = "%",
            ["StorageActiveText"] = "100%",
            ["StorageGaugeNumberText"] = "100",
            ["StorageGaugeUnitText"] = "%",
            ["SystemDriveGaugeNumberText"] = "100",
            ["SystemDriveGaugeUnitText"] = "%",
            ["CpuTemperatureText"] = "119°C",
            ["GpuTemperatureText"] = "118°C",
            ["CpuPowerText"] = "999 W",
            ["CpuClockText"] = "9.99 GHz",
            ["CpuCoolingFanRpmText"] = "9999 RPM",
            ["CombinedPowerText"] = "1998 W",
            ["CpuPowerSourceValueText"] = "LHM / 999 W",
            ["CombinedPowerSourceText"] = "CPU LHM · GPU NVML",
            ["GpuMemoryUsageText"] = "24.0 GiB / 48.0 GiB",
            ["GpuMemoryCompactText"] = "24.0 / 48.0 GiB",
            ["GpuClockText"] = "9.99 GHz",
            ["GpuFanRpmOnlyText"] = "9999 RPM",
            ["MemoryConfiguredDataRateText"] = "9.9 GT/s",
            ["StorageReadText"] = "999.9 MiB/s",
            ["StorageWriteText"] = "999.9 MiB/s",
            ["NetworkReceiveText"] = "999.9 MiB/s",
            ["NetworkTransmitText"] = "999.9 MiB/s",
            ["SamplingIntervalRuntimeText"] = "0.25 s",
            ["FrontIntakeFanText"] = "9999 RPM",
            ["GpuFanText"] = "9999 RPM",
            ["StorageSummaryText"] = "99°C / 100% ACTIVE",
            ["ThermalStateText"] = "ELEVATED",
            ["CpuThermalMarginText"] = english ? "VISUAL SCALE · 130°C MAX" : "可视刻度 · 最高 130°C",
            ["GpuThermalMarginText"] = english ? "VISUAL SCALE · 130°C MAX" : "可视刻度 · 最高 130°C",
            ["GpuFanSourceText"] = "NVML / READ ONLY",
            ["GpuFanDutyText"] = "DRIVER DUTY / 100%",
            ["ChassisFanDutyText"] = "RPM ONLY / DUTY --",
            ["ProviderHealthText"] = "DEGRADED",
            ["ProviderDisplayName"] = "LibreHardwareMonitor + Windows counters",
            ["LocalOperatingSystemText"] = "Microsoft Windows 11 Professional 64-bit 10.0.22631",
            ["OperatingSystemText"] = "Microsoft Windows 11 Professional 64-bit 10.0.22631",
            ["LocalProcessorText"] = "Intel Core i9-14900K 24-Core Processor",
            ["LocalMemoryText"] = "128.0 GiB",
            ["LocalArchitectureText"] = english ? "64-bit OS · BIOS F3" : "64 位系统 · BIOS F3",
            ["LocalMachineText"] = "LENOVO / Workstation 82JQ",
            ["LocalInventoryCapturedText"] = "2026-09-26 12:34:56",
            ["FrameworkText"] = ".NET 10.0 / Avalonia 12.1.1",
            ["ArchitectureText"] = "X64",
            ["DeviceCountText"] = "99 DEVICES",
            ["SensorCountText"] = "999 SENSORS",
            ["GoodSensorCountText"] = "999 / 999 GOOD",
            ["TelemetryModeShortText"] = "REAL SOURCES ONLY / READ ONLY",
            ["SensorAliasTargetText"] = "CPU Package / long sensor alias target layout fixture",
            ["VisibleSensorCountText"] = "6 / 999",
            ["FavoriteSensorCountText"] = "3",
            ["HistoryStartLabelText"] = "-05:00",
            ["PersistentHistoryMinimumText"] = "0.0",
            ["PersistentHistoryMaximumText"] = "999.9",
            ["PersistentHistoryPointCountText"] = "86400 POINTS",
            ["PersistentHistoryStartText"] = "2026-09-25 12:34",
            ["PersistentHistoryEndText"] = "2026-09-26 12:34",
            ["PersistentHistorySelectedSensorText"] = "CPU Package Temperature / °C",
            ["PersistentHistorySeriesStatus"] = "GOOD",
            ["PersistentHistoryAverageText"] = "AVG 52.4 °C",
            ["PersistentHistoryYAxisMaxText"] = "100.0",
            ["PersistentHistoryYAxisMidText"] = "50.0",
            ["PersistentHistoryYAxisMinText"] = "0.0",
            ["HeaderRuntimePillText"] = english ? "LIVE · 1.0 s" : "实时 · 1.0 s",
            ["HeaderProbeSummaryText"] = english ? "6 OK · 2 DEG · 1 N/A" : "6 正常 · 2 降级 · 1 未就绪",
            ["DiagnosticsPipelineSummaryText"] = english ? "6 OK · 2 DEG · 1 N/A  |  58/79 good sensors  |  1.0 s" : "6 正常 · 2 降级 · 1 未就绪  |  58/79 有效传感器  |  周期 1.0 s",
            ["OverviewTelemetryAgentBadgeText"] = "CPU 64°C · GPU 58°C",
            ["OverviewActiveNetworkLinkText"] = "1.0 Gbps",
            ["PerformanceTabCpuKpiText"] = "3.71 GHz",
            ["PerformanceTabCpuSubText"] = english ? "127.8% × 2904 MHz base" : "睿频 127.8% · 基准 2904 MHz",
            ["PerformanceTabGpuKpiText"] = "3D 96.4%",
            ["PerformanceTabGpuSubText"] = "7000 MHz · 92 MiB",
            ["PerformanceTabMemoryKpiText"] = "71%",
            ["PerformanceTabMemorySubText"] = english ? "Paged 770 MiB · 1.0 GiB" : "分页池 770 MiB · 1.0 GiB",
            ["PerformanceTabIoKpiText"] = "1.4 ms",
            ["PerformanceTabIoSubText"] = "82 KB/s ↓ · 158 KB/s ↑",
            ["CpuCoreLoadSummaryText"] = english ? "12 threads · peak 84.0%" : "12 线程在线 · 峰值 84.0%",
            ["CpuBoostRatioText"] = english ? "127.8% × 2904 MHz base" : "睿频 127.8% · 基准 2904 MHz",
            ["OsProcessCountText"] = "328",
            ["OsThreadCountText"] = "6,278",
            ["OsHandleCountText"] = "185,346",
            ["MemoryAvailableCompactText"] = "4.8 GiB",
            ["MemoryCommitPercentText"] = "71.2%",
            ["ThermalUnavailableZonesText"] = english ? "Unavailable zones: CPU Package, Memory DIMM" : "未暴露温区：CPU 封装、内存 DIMM（当前固件或未安装可选驱动未暴露）",
            ["InspectedSensorFavoriteButtonText"] = english ? "Pin Favorite" : "收藏置顶",
            ["UnifiedHistoryExportStatusText"] = english ? "Ready · SQLite local bounded history" : "就绪 · 本机 SQLite 有界历史",
            ["PerformanceMemoryDetailText"] = "120.0 / 128.0 GiB",
            ["PerformanceStorageDetailText"] = "1.4 ms · Q 0.40",
            ["OverviewMeasuredPowerBreakdownText"] = "CPU 250 W · GPU 450 W",
            ["OverviewThermalHotspotText"] = english ? "GPU 78°C · 12°C headroom" : "GPU 78°C · 余量 12°C",
            ["OverviewOsScaleText"] = english ? "214 proc · 3,420 thr · 98K hdl" : "214 进程 · 3,420 线程 · 98K 句柄",
            ["GpuEngine3DText"] = "96.4%",
            ["GpuEngineCopyText"] = "12.0%",
            ["GpuEngineVideoDecodeText"] = "18.5%",
            ["GpuEngineVideoEncodeText"] = "0.0%",
            ["GpuSharedMemoryText"] = "1.2 GiB",
            ["GpuMemoryClockText"] = "9501 MHz",
            ["GpuPowerLimitText"] = "220 W / 350 W",
            ["MemoryCapacityUsageText"] = "120.0 / 128.0 GiB",
            ["MemoryCommittedText"] = "144.0 / 192.0 GiB",
            ["MemoryCachedText"] = "24.0 GiB",
            ["MemoryKernelPagedText"] = "1.2 GiB",
            ["MemoryKernelNonpagedText"] = "512.0 MiB",
            ["StorageResponseTimeText"] = "1.4 ms",
            ["StorageQueueLengthText"] = "0.40",
            ["StorageWearText"] = "4%",
            ["ThermalBalanceDetailText"] = english ? "GPU 78°C · 420 W · 3 fan(s)" : "GPU 78°C · 合功耗 420 W · 3 个风扇",
            ["MemoryTemperatureText"] = "48°C",
            ["MemoryTemperatureUnavailableText"] = english ? "NOT EXPOSED" : "硬件未暴露",
            ["MemoryTemperatureSourceText"] = english ? "DIMM / SPD read-only" : "DIMM / SPD 只读",
            ["GameSessionRecapHeadlineText"] = english ? "Cyberpunk2077 · 42 min" : "Cyberpunk2077 · 42 分钟",
            ["GameSessionRecapMetricsText"] = "FPS 128.4 · 1%L 92.1 · CPU 64%/76°C · GPU 98%/72°C",
            ["GameHudLiveExamplesText"] = "CPU 38% 64°C 4.85 GHz  |  GPU 72% 68°C 6.4 / 16.0 GiB  |  RAM 58% 18.4 / 32.0 GiB",
            ["InspectedSensorTitleText"] = "CPU Package Temperature",
            ["InspectedSensorSubtitleText"] = "Intel Core i9-14900K · LHM-RUNTIME",
            ["InspectedSensorValueText"] = "74.0 °C",
            ["InspectedSensorMinText"] = "42.0 °C",
            ["InspectedSensorAvgText"] = "61.5 °C",
            ["InspectedSensorMaxText"] = "84.0 °C",
            ["InspectedSensorDiagnosticText"] = "LOCAL LHM / READ ONLY",
            ["CpuCoresPowerText"] = "38.4 W",
            ["GpuHotSpotTemperatureText"] = "63°C",
            ["GpuCoreVoltageText"] = "0.769 V",
            ["GpuMemCtrlLoadText"] = "8.0%",
            ["GpuBusLoadText"] = "2.0%",
            ["MemoryCommitLimitText"] = "22.5 GiB",
            ["MemoryModuleSummaryText"] = "Jiahe Jinwei · 2 × 8 GiB DDR4-2666 (1.20 V)",
            ["FanControlDeviceText"] = "H470M K / BIOS F3",
            ["FanControlReadinessText"] = english ? "No verified fan-control provider for this model" : "此机型暂无已验证的风扇控制后端",
            ["FanControlDriverText"] = english ? "PawnIO not detected · firmware remains in control" : "未检测到 PawnIO · 风扇仍由固件控制",
            ["AlertRuleStatusSummaryText"] = english ? "EXISTING RULE  ·  NOT MUTED  ·  1 RULES" : "已加载现有规则  ·  未静音  ·  1 RULES",
            ["EnvironmentSummaryCountsText"] = english ? "11 Ready  ·  2 Missing / Action Needed  ·  1 Optional" : "11 项已就绪  ·  2 项缺失/受限  ·  1 项可选未开启",
            ["EnvironmentCausalHeadlineText"] = english ? "Missing/restricted: PawnIO Signed Driver" : "待处理：PawnIO 签名硬件底层访问驱动",
            ["EnvironmentLastCheckedText"] = english ? "Checked 12:00:00" : "最近检测 12:00:00",
            ["PerformanceWindowSampleCountText"] = english ? "240 frames" : "样本 240 帧",
            ["PersistentHistorySpanSummaryText"] = english ? "Span 24 h" : "跨度 24 小时",
            ["CustomAlertRulesSettingSummaryText"] = english ? "1 rule(s) active" : "当前生效 1 条规则",
            ["TelemetryModeShortDisplayText"] = english ? "REAL SOURCES ONLY / READ ONLY" : "仅真实数据源 · 严格只读",
            ["ProviderHealthDisplayText"] = english ? "DEGRADED" : "部分降级",
            ["LocalInventoryStatusDisplayText"] = english ? "READY · 99 DEVICES" : "已采集 · 99 项硬件",
            ["PerformancePercentChartScaleText"] = "0% – 100%",
            ["StorageTrendScaleText"] = english ? "PEAK 64.0 MiB/s" : "峰值 64.0 MiB/s",
            ["NetworkTrendScaleText"] = english ? "PEAK 12.0 MiB/s" : "峰值 12.0 MiB/s",
            ["CpuPeakThreadClockText"] = "5.80 GHz",
            ["CpuCoreLoadText"] = "84%",
            ["MemoryCommittedWithPercentText"] = "144.0 / 192.0 GiB (75.0%)",
            ["MemoryKernelPoolCombinedText"] = english ? "1.7 GiB (Paged 1.2 GiB · Non-paged 512 MiB)" : "1.7 GiB（分页 1.2 GiB · 非分页 512 MiB）",
            ["ThermalLegendCpuText"] = "— CPU 64°C",
            ["ThermalLegendGpuText"] = "— GPU 49°C",
            ["ThermalLegendStorageText"] = english ? "— Storage 41°C" : "— 存储 41°C",
            ["InspectedSensorValueWithUnitText"] = "74.0 °C",
            ["AlertWarningThresholdLabelText"] = english ? "Warning (°C)" : "警告阈值 (°C)",
            ["AlertCriticalThresholdLabelText"] = english ? "Critical (°C)" : "严重阈值 (°C)",
            ["AlertHysteresisLabelText"] = english ? "Hysteresis (°C)" : "恢复回差 (°C)",
            ["AboutVersionSummaryText"] = english ? "TuringInsight 1.3.3+r171 · Local data 14.2 MB (%LOCALAPPDATA%\\TuringInsight)" : "图灵洞见 1.3.3+r171 · 本地历史与配置 14.2 MB（%LOCALAPPDATA%\\TuringInsight）",
            ["SelectedGameHudLayoutDescriptionText"] = english ? "Single-row top telemetry bar with dynamic width for ultrawide and 16:9 displays." : "顶部单行紧凑遥测条，自动按勾选项动态适配宽度。",
            ["GameHudModuleOrderDisplayText"] = english ? "FPS → CPU → GPU → RAM" : "帧率 → CPU → GPU → 内存",
            ["StartBaselineBenchmarkButtonText"] = catalogue.Get("ThermalBenchStartBaseline"),
            ["StartAfterBenchmarkButtonText"] = catalogue.Get("ThermalBenchStartAfter"),
            ["ThermalBenchmarkStatusText"] = catalogue.Get("ThermalBenchIdleHint"),
            ["ThermalBenchmarkSummaryText"] = english ? "Result: CPU avg -4.2°C · GPU avg -2.8°C · Fan +180 RPM" : "实测结论：CPU 均温 -4.2°C · GPU 均温 -2.8°C · 风扇 +180 RPM",
        };
        string Resolve(string? binding)
        {
            binding ??= string.Empty;
            var key = Regex.Match(binding, @"^\{Binding Text\[(.+)\]\}$");
            if (key.Success)
            {
                return catalogue.Get(key.Groups[1].Value);
            }

            var property = Regex.Match(binding, @"^\{Binding (\w+)(?:,.*)?\}$");
            if (!property.Success)
            {
                return binding;
            }

            var name = property.Groups[1].Value;
            return values.GetValueOrDefault(name, name.Contains("Source", StringComparison.Ordinal) ? "LOCAL LHM / READ ONLY"
                : name.Contains("Status", StringComparison.Ordinal) ? english ? "READY / READ ONLY" : "就绪 / 只读"
                : name.Contains("Description", StringComparison.Ordinal) ? english ? "Local operation; read-only telemetry; settings saved on this device." : "本地操作；只读遥测；设置保存在本机。"
                : name.Contains("Toggle", StringComparison.Ordinal) ? english ? "Enabled" : "已启用"
                : name.Contains("Capability", StringComparison.Ordinal) ? english ? "Available / read-only" : "可用 / 只读" : "--");
        }

        var sourceTexts = StaticElements(source, "TextBlock");
        // Composite controls such as the shared game HUD render their own visual
        // tree from another XAML resource. They are audited by their own source
        // contract and must not shift the page-level static fixture mapping.
        var texts = page.GetLogicalDescendants()
            .OfType<TextBlock>()
            .Where(static text => !text.GetLogicalAncestors().Any(
                static ancestor => ancestor.GetType().Name is "GameHudView" or "FanControlPanel"))
            .ToArray();
        if (sourceTexts.Length != texts.Length)
        {
            throw new InvalidOperationException($"{page.GetType().Name}: static fixture mapping mismatch ({sourceTexts.Length}/{texts.Length}).");
        }

        for (var index = 0; index < texts.Length; index++)
        {
            texts[index].Text = Resolve(sourceTexts[index].Attribute("Text")?.Value);
            if (sourceTexts[index].Attribute("Text")?.Value == "{Binding ThermalStateText}")
            {
                texts[index].Classes.Set("healthy", false);
                texts[index].Classes.Set("warning", true);
            }
            if (page is SettingsPage)
            {
                var visibleBinding = sourceTexts[index].Attribute("IsVisible")?.Value;
                if (visibleBinding is "{Binding IsChineseLanguage}" or "{Binding IsEnglishLanguage}")
                    texts[index].IsVisible = visibleBinding == (english ? "{Binding IsEnglishLanguage}" : "{Binding IsChineseLanguage}");
                else if (visibleBinding is "{Binding IsCyanTheme}" or "{Binding IsMidnightTheme}" or "{Binding IsVioletTheme}")
                    texts[index].IsVisible = visibleBinding == "{Binding IsCyanTheme}";
                else if (visibleBinding is "{Binding IsMetricPresentationReadable}" or "{Binding IsMetricPresentationBalanced}" or "{Binding IsMetricPresentationRealtime}")
                    texts[index].IsVisible = visibleBinding == "{Binding IsMetricPresentationBalanced}";
            }

            var tooltip = sourceTexts[index].Attributes().FirstOrDefault(attribute => attribute.Name.LocalName == "ToolTip.Tip");
            if (tooltip != null)
            {
                ToolTip.SetTip(texts[index], Resolve(tooltip.Value));
            }

            if (sourceTexts[index].Attribute("IsVisible")?.Value == "{Binding HasNoVisibleSensors}" ||
                sourceTexts[index].Attribute("IsVisible")?.Value == "{Binding IsMemoryTemperatureUnavailable}" ||
                sourceTexts[index].Attribute("IsVisible")?.Value == "{Binding HasNoInspectedSensor}" ||
                sourceTexts[index].Attribute("IsVisible")?.Value == "{Binding HasHardwareSpecCopyStatus}" ||
                sourceTexts[index].Attribute("IsVisible")?.Value == "{Binding HasNoCpuCoreLoads}" ||
                sourceTexts[index].Attribute("IsVisible")?.Value == "{Binding HasNoStorageDriveTelemetry}" ||
                sourceTexts[index].Attribute("IsVisible")?.Value == "{Binding HasNoLiveThermalZones}" ||
                sourceTexts[index].Attribute("IsVisible")?.Value == "{Binding HasNoSavedAlertRules}" ||
                sourceTexts[index].Attribute("IsVisible")?.Value == "{Binding HasHistoryRangeError}" ||
                sourceTexts[index].Attribute("IsVisible")?.Value == "{Binding HasNoFilteredEnvironmentItems}" ||
                sourceTexts[index].Attribute("IsVisible")?.Value == "{Binding HasEnvironmentOperationBanner}" ||
                sourceTexts[index].Attribute("IsVisible")?.Value == "{Binding HasInspectedSensorIssue}" ||
                sourceTexts[index].Attribute("IsVisible")?.Value == "{Binding HasSensorAliasFeedback}" ||
                sourceTexts[index].Attribute("IsVisible")?.Value == "{Binding HasDiagnosticReportStatus}" ||
                sourceTexts[index].Attribute("IsVisible")?.Value == "{Binding HasDiagnosticReportDetail}" ||
                sourceTexts[index].Attribute("IsVisible")?.Value == "{Binding HasComparisonCaptureStatus}" ||
                sourceTexts[index].Attribute("IsVisible")?.Value == "{Binding HasHistoryMaintenanceStatus}" ||
                sourceTexts[index].Attribute("IsVisible")?.Value == "{Binding HasThermalBenchmarkSummary}" ||
                sourceTexts[index].Attribute("IsVisible")?.Value == "{Binding HasAlertRuleStatusSummary}")
            {
                texts[index].IsVisible = false;
            }
        }

        var sourceButtons = StaticElements(source, "Button");
        // CheckBox derives from Button: do not shift every later command caption.
        var buttons = page.GetLogicalDescendants().OfType<Button>().Where(button => button.GetType() == typeof(Button) &&
            !button.GetLogicalAncestors().Any(a => a is HardwareDashboard.UI.Views.FanControlPanel)).ToArray();
        if (sourceButtons.Length != buttons.Length)
        {
            throw new InvalidOperationException("Static button fixture mapping mismatch.");
        }
        for (var index = 0; index < sourceButtons.Length; index++)
        {
            if (sourceButtons[index].Attribute("Content") is { } contentAttr)
            {
                buttons[index].Content = Resolve(contentAttr.Value);
            }

            buttons[index].Command = new RelayCommand(static () => { });
        }

        var sourceChecks = StaticElements(source, "CheckBox");
        var checks = page.GetLogicalDescendants().OfType<CheckBox>().Where(check =>
            !check.GetLogicalAncestors().Any(a => a is HardwareDashboard.UI.Views.FanControlPanel)).ToArray();
        if (sourceChecks.Length != checks.Length)
        {
            throw new InvalidOperationException("Checkbox fixture mapping mismatch.");
        }

        for (var index = 0; index < checks.Length; index++)
        {
            checks[index].Content = Resolve(sourceChecks[index].Attribute("Content")?.Value);
        }

        foreach (var canvas in page.GetLogicalDescendants().OfType<Canvas>())
        {
            var series = canvas.Children.OfType<Polyline>().ToArray();
            for (var index = 0; index < series.Length; index++)
            {
                series[index].Points = Enumerable.Range(0, 180).Select(point => new Point(point * 1000d / 179, canvas.Height * (0.35 + index * 0.15) + Math.Sin(point * 0.2) * 12)).ToArray();
            }
        }

        var titleKey = page.GetType().Name switch
        {
            "PerformancePage" => "Performance",
            "ThermalPage" => "NavThermal",
            "HardwarePage" => "NavHardware",
            "SensorsPage" => "NavSensors",
            "CapabilitiesPage" => "NavCapabilities",
            "HistoryAlertsPage" => "NavHistory",
            "SettingsPage" => "NavSettings",
            _ => throw new InvalidOperationException("Unknown page title fixture."),
        };
        var mainSourceTexts = StaticElements(XDocument.Load(Path.Combine(repository, "src", "HardwareDashboard.UI", "Views", "MainWindow.axaml")), "TextBlock");
        var mainTexts = window.GetLogicalDescendants().OfType<TextBlock>().Where(text => !text.GetLogicalAncestors().OfType<UserControl>().Any(control => control.GetType().Namespace == typeof(OverviewPage).Namespace)).ToArray();
        if (mainTexts.Length != mainSourceTexts.Length)
        {
            throw new InvalidOperationException("Main window static text fixture mapping mismatch.");
        }

        for (var index = 0; index < mainTexts.Length; index++)
        {
            mainTexts[index].Text = Resolve(mainSourceTexts[index].Attribute("Text")?.Value);
            var tooltip = mainSourceTexts[index].Attribute("ToolTip.Tip");
            if (tooltip != null)
            {
                ToolTip.SetTip(mainTexts[index], Resolve(tooltip.Value));
            }
        }

        // Keep only the active tab visible on tabbed pages and hide empty-state fallbacks
        // during static layout fixture inspection.
        if (page is PerformancePage)
        {
            page.FindControl<HardwareDashboard.UI.Controls.ResponsiveOverviewPanel>("PerformanceTabCpuPanel")!.IsVisible = true;
            page.FindControl<HardwareDashboard.UI.Controls.ResponsiveOverviewPanel>("PerformanceTabGpuPanel")!.IsVisible = false;
            page.FindControl<HardwareDashboard.UI.Controls.ResponsiveOverviewPanel>("PerformanceTabMemoryPanel")!.IsVisible = false;
            page.FindControl<HardwareDashboard.UI.Controls.ResponsiveOverviewPanel>("PerformanceTabIoPanel")!.IsVisible = false;
        }
        else if (page is ThermalPage)
        {
            page.FindControl<Border>("ThermalNoFansFallback")!.IsVisible = false;
            page.FindControl<TextBlock>("ThermalNoZonesFallback")!.IsVisible = false;
        }
        else if (page is SettingsPage)
        {
            page.FindControl<Border>("SettingsGeneralPanel")!.IsVisible = true;
            page.FindControl<Border>("SettingsSamplingPanel")!.IsVisible = false;
            page.FindControl<Border>("SettingsQuickOverviewPanel")!.IsVisible = false;
            page.FindControl<Border>("SettingsGameHudPanel")!.IsVisible = false;
            page.FindControl<Border>("SettingsEnvironmentPanel")!.IsVisible = false;
            page.FindControl<Border>("SettingsAboutPanel")!.IsVisible = false;
        }

        window.FindControl<TextBlock>("PageTitle")!.Text = catalogue.Get(titleKey);
        var pageDescription = window.FindControl<TextBlock>("PageDescription")!;
        pageDescription.Text = string.Empty;
        pageDescription.IsVisible = false;
        window.FindControl<StackPanel>("PageHeaderMetadata")!.IsVisible = true;
        var metadata = window.FindControl<StackPanel>("PageHeaderMetadata")!.Children.OfType<TextBlock>().ToArray();
        metadata[0].Text = values["OverviewTelemetryAgentBadgeText"];
        metadata[1].Text = values["HeaderProbeSummaryText"];
        metadata[2].Text = values["HeaderRuntimePillText"];
    }

    private static void PopulateRows(UserControl page, XDocument source, bool english)
    {
        var fixtures = SensorFixtures(english);
        var elements = source.Descendants().Where(element => element.Attribute("ItemsSource") != null && !element.Ancestors().Any(parent => parent.Name.LocalName == "DataTemplate")).ToArray();
        // Logical descendants include controls hosted in collapsed expanders, while
        // visual descendants do not. Source mapping must remain stable regardless of
        // a review page's default disclosure state.
        var controls = page.GetLogicalDescendants().OfType<ItemsControl>().Where(control =>
            !control.GetLogicalAncestors().Any(a => a is HardwareDashboard.UI.Views.FanControlPanel)).ToArray();
        if (elements.Length != controls.Length)
        {
            throw new InvalidOperationException("Items fixture mapping mismatch.");
        }

        for (var index = 0; index < controls.Length; index++)
        {
            controls[index].ItemsSource = elements[index].Attribute("ItemsSource")!.Value switch
            {
                "{Binding LiveLoadRangeOptions}" => english ? new[] { "1 min", "5 min", "10 min", "30 min", "1 hour" } : new[] { "1 分钟", "5 分钟", "10 分钟", "30 分钟", "1 小时" },
                "{Binding PerformanceWindowStats}" => new[]
                {
                    new WindowStatItemViewModel("CPU", "42.0%", "12.0%", "31.5%", "94.2%", "88.0%", "cpu"),
                    new WindowStatItemViewModel("GPU", "68.0%", "4.0%", "52.0%", "99.0%", "95.5%", "gpu"),
                    new WindowStatItemViewModel(english ? "Memory" : "内存", "58%", "52%", "56%", "64%", "62%", "memory"),
                    new WindowStatItemViewModel(english ? "Disk activity" : "磁盘活动", "14%", "0%", "9%", "88%", "61%", "storage"),
                },
                "{Binding CpuCoreLoads}" => Enumerable.Range(1, 12).Select(i =>
                    new CpuThreadLoadItemViewModel($"C{(i + 1) / 2}·T{(i % 2 == 1 ? 1 : 2)}", $"CPU Core #{(i + 1) / 2} Thread #{(i % 2 == 1 ? 1 : 2)}", i * 7.0, $"{i * 7.0:0.0}%", i >= 10, "3.98 GHz")).ToArray(),
                "{Binding StorageDriveTelemetryItems}" => new[]
                {
                    new DriveTelemetryItemViewModel("Samsung SSD 990 PRO", "14.2%", 14.2, english ? "R 4.2% · W 10.0%" : "读 4.2% · 写 10.0%", "41°C", english ? "Limit 82°C (41°C left)" : "告警 82°C · 余量 41°C", "↓ 12.4 MiB/s · ↑ 48.0 MiB/s", english ? "Life 98% · TBW 85.8 TB · 18,940 h" : "寿命 98% · TBW 85.8 TB · 通电 18,940 小时"),
                },
                "{Binding LiveThermalZones}" => new[]
                {
                    new ThermalZoneItemViewModel("gpu/temp", english ? "GPU CORE" : "GPU 核心", "NVIDIA NVML · 125 W", 49d, "49°C", english ? "34°C headroom" : "余量 34°C", english ? "Ref 83°C" : "参考线 83°C", false, false, "gpu"),
                    new ThermalZoneItemViewModel("nvme/0", "NVMe SSD #1", "Composite Temperature", 41d, "41°C", english ? "41°C headroom" : "余量 41°C", english ? "HW Warn 82°C / Crit 84°C" : "硬件告警 82°C · 临界 84°C", false, false, "storage"),
                    new ThermalZoneItemViewModel("ssd/1", "SATA SSD #2", "Temperature", 36d, "36°C", english ? "34°C headroom" : "余量 34°C", english ? "Ref 70°C" : "参考线 70°C", false, false, "storage"),
                },
                "{Binding ThermalFanChannels}" => new[]
                {
                    new FanChannelItemViewModel("runtime-gpu/aggregate/fan/percent", "GPU Fan Duty", "NVIDIA GeForce", "35%", english ? "Peak 52%" : "峰值 52%", english ? "DRIVER DUTY % (RPM N/A)" : "驱动占空比（RPM 未导出）"),
                    new FanChannelItemViewModel("lhm-runtime/cpu/fan/0", "CPU_FAN", "Motherboard SuperIO", "1450 RPM", english ? "Peak 1820 RPM" : "峰值 1820 RPM", english ? "RPM ONLY" : "仅转速"),
                },
                "{Binding SelectedHardwareLiveHealthItems}" => new[]
                {
                    new LiveHardwareHealthItemViewModel(english ? "Total load" : "总利用率", "42.0%", "4.85 GHz"),
                    new LiveHardwareHealthItemViewModel(english ? "Temperature" : "温度", "64°C", "LOCAL DIRECT READ"),
                    new LiveHardwareHealthItemViewModel(english ? "Power" : "功耗", "65 W", "1450 RPM"),
                },
                "{Binding ProviderHealthRows}" => new[]
                {
                    new ProviderHealthItemViewModel("runtime-system", english ? "OS Performance Counters" : "系统性能计数器", english ? "HEALTHY" : "正常", true, false, false, "16 / 16", english ? "CPU, memory, disk & network live metrics" : "CPU、内存、磁盘、网络实时负载"),
                    new ProviderHealthItemViewModel("runtime-gpu", english ? "GPU Driver Telemetry" : "显卡驱动遥测", english ? "HEALTHY" : "正常", true, false, false, "14 / 15", english ? "GPU core, VRAM, engines & temperature" : "显卡核心、显存、引擎与温度"),
                    new ProviderHealthItemViewModel("runtime-lhm", english ? "Built-in Hardware Sensors" : "内置硬件传感器", english ? "DEGRADED" : "降级", false, true, false, "32 / 48", english ? "PawnIO driver missing; motherboard SuperIO skipped." : "缺少 PawnIO 驱动，主板温度与风扇转速未读取。"),
                },
                "{Binding SensorDeviceOptions}" => new[] { "All", "CPU", "GPU", "Memory", "Storage", "Network", "Motherboard", "Cooling" },
                "{Binding SensorQualityOptions}" => new[] { "All", "Good", "Estimated", "Stale", "Unavailable", "Error" },
                "{Binding SensorProviderOptions}" => new[] { "LHM-RUNTIME", "RUNTIME-SYSTEM" },
                "{Binding SensorProviderFilterOptions}" => new[] { english ? "All Sources" : "全部来源", "LHM-RUNTIME", "RUNTIME-SYSTEM" },
                "{Binding HardwareStorageDriveOptions}" => new[]
                {
                    new HardwarePhysicalDriveOptionViewModel(0, english ? "Disk 1 · Samsung SSD 990 PRO" : "盘 1 · Samsung SSD 990 PRO", true, new RelayCommand(static () => { })),
                    new HardwarePhysicalDriveOptionViewModel(1, english ? "Disk 2 · TOSHIBA DT01ACA100" : "盘 2 · TOSHIBA DT01ACA100", false, new RelayCommand(static () => { })),
                },
                "{Binding VisibleSensorReadings}" => fixtures,
                "{Binding SensorDisplayGroups}" => fixtures.GroupBy(sensor => sensor.DeviceKind).Select(group => new SensorDisplayGroup(group.Key, group.ToArray())).ToArray(),
                "{Binding FavoriteSensorReadings}" => fixtures.Take(3).ToArray(),
                "{Binding LocalFixedDrives}" => new[] { new SystemDriveItemViewModel("C:\\", "235.4 GiB", "14.7 GiB FREE", 93.7, "220.7 / 235.4 GiB (93.7%)", true, true), new SystemDriveItemViewModel("D:\\", "1.8 TiB", "820.0 GiB FREE", 55.2, "1.0 / 1.8 TiB (55.2%)", false, false) },
                "{Binding LocalNetworkAdapters}" => new[] { new SystemNetworkItemViewModel("Intel Ethernet Connection I219-V / long adapter name fixture", "UP / ETHERNET", "10.0 Gbps") },
                "{Binding LocalHardwareGroups}" => HardwareGroupFixtures(english),
                "{Binding OtherHardwareGroups}" => HardwareGroupFixtures(english).Skip(1).ToArray(),
                "{Binding SelectedHardwareGroup.Items}" => HardwareGroupFixtures(english)[0].Items,
                "{Binding HardwareDevices}" => new[] { new HardwareDeviceItemViewModel("CPU", "Intel Core i9-14900K 24-Core Processor", "Intel / 14900K", "INVENTORY · TELEMETRY · TEMPERATURE · UTILIZATION · CLOCK · POWER", "/intelcpu/0/layout-fixture"), new HardwareDeviceItemViewModel("STORAGE", "Samsung SSD 990 PRO 4TB / long hardware name fixture", "Samsung / SSD 990 PRO", "INVENTORY · TEMPERATURE · UTILIZATION", "/storage/0/layout-fixture") },
                "{Binding RecentAlertEventsView}" or "{Binding FilteredRecentAlertEvents}" => new[] { new AlertEventItemViewModel("12:34:56", "CRITICAL", "Layout fixture: temperature is above the critical threshold; missing fan telemetry must not be represented as zero RPM."), new AlertEventItemViewModel("12:34:57", "WARNING", "Layout fixture: stale provider reading; recovery requires fresh samples.") },
                "{Binding GameHudProfileNames}" => new[] { "ExampleGame-Win64-Shipping", "AnotherGame" },
                "{Binding PersistentHistorySensors}" => new[] { new PersistentHistorySensorItemViewModel("fixture/temp", "CPU Package Temperature", "CPU Package Temperature", "CPU", SensorUnit.Celsius, "°C", DateTimeOffset.UtcNow) },
                "{Binding SavedAlertRuleItems}" => new[] { new SavedAlertRuleItemViewModel("fixture/temp", "CPU Package Temperature", english ? "> Warn 80 °C / Crit 90 °C" : "高于 警告 80 °C · 严重 90 °C", english ? "ACTIVE" : "监控中") },
                "{Binding FanCurvePreview.Points}" => new FanCurvePreviewModel().Points,
                "{Binding AboutThirdPartyItems}" => new[]
                {
                    new AboutDependencyItem(".NET", "10.0", english ? "Runtime & SDK" : "运行时与 SDK", "MIT"),
                    new AboutDependencyItem("Avalonia", "12.1.3", english ? "Cross-platform desktop UI" : "跨平台桌面 UI 框架", "MIT"),
                    new AboutDependencyItem("LibreHardwareMonitorLib", "0.9.6", english ? "Read-only sensor telemetry" : "只读传感器遥测采集", "MPL-2.0"),
                    new AboutDependencyItem("Microsoft.Data.Sqlite", "10.0.12", english ? "30-day local history DB" : "30 天本地历史数据库", "MIT"),
                    new AboutDependencyItem("PresentMon Console", "2.6.0", english ? "Zero-injection game frame ETW" : "零注入游戏帧率 ETW 采集", "MIT"),
                    new AboutDependencyItem("Noto Sans CJK SC", "VF", english ? "Simplified Chinese UI font" : "简体中文界面字体", "SIL OFL-1.1"),
                },
                "{Binding ThemePackCards}" => ThemePackCatalog.All.Select((pack, idx) => new ThemePackCardViewModel(
                    pack.Id,
                    english ? pack.NameEn : pack.NameZh,
                    english ? pack.TagEn : pack.TagZh,
                    english ? pack.SummaryEn : pack.SummaryZh,
                    Avalonia.Media.Brush.Parse(pack.SurfaceColors["AppBackgroundBrush"]),
                    Avalonia.Media.Brush.Parse(pack.SurfaceColors["PanelBrush"]),
                    Avalonia.Media.Brush.Parse(pack.SurfaceColors["HairlineBrush"]),
                    Avalonia.Media.Brush.Parse(pack.SurfaceColors["AccentBrush"]),
                    Avalonia.Media.Brush.Parse(pack.SemanticColors["SharedCpuBrush"]),
                    Avalonia.Media.Brush.Parse(pack.SemanticColors["SharedGpuBrush"]),
                    Avalonia.Media.Brush.Parse(pack.SemanticColors["SharedMemoryBrush"]),
                    new CornerRadius(Math.Clamp(pack.CardCornerRadius, 0, 10)),
                    idx == 0)).ToArray(),
                "{Binding EnvironmentCompanionItems}" => EnvironmentFixtures(english, EnvironmentCheckCategory.Companion),
                "{Binding EnvironmentDriverItems}" => EnvironmentFixtures(english, EnvironmentCheckCategory.Drivers),
                "{Binding EnvironmentPermissionItems}" => EnvironmentFixtures(english, EnvironmentCheckCategory.Permissions),
                "{Binding EnvironmentOptionalItems}" => EnvironmentFixtures(english, EnvironmentCheckCategory.Optional),
                _ => throw new InvalidOperationException("Unknown fixture collection: " + elements[index].Attribute("ItemsSource")!.Value),
            };
            controls[index].IsVisible = true;
            if (controls[index] is ComboBox combo)
            {
                combo.SelectedIndex = 0;
            }
            else if (controls[index] is ListBox list && page is HardwarePage)
            {
                list.SelectedIndex = 0;
            }
        }
    }

    private static SystemHardwareGroupViewModel[] HardwareGroupFixtures(bool english) =>
    [
        new(english ? "Processor" : "处理器", [new("AMD Ryzen 9 9950X 16-Core Processor", "16 cores · 32 threads · 5700 MHz max", false)], HardwareInventoryCategory.Processor),
        new(english ? "Motherboard" : "主板", [new("Example Vendor X870E Professional WiFi", "BIOS 9999", false)], HardwareInventoryCategory.Motherboard),
        new(english ? "Memory" : "内存", [new("Kingston Fury DDR5 module", "32 GiB · DDR5 · 6000 MT/s", false), new("Kingston Fury DDR5 module", "32 GiB · DDR5 · 6000 MT/s", false)], HardwareInventoryCategory.Memory),
        new(english ? "Graphics" : "显卡", [new("NVIDIA GeForce RTX 5090 / long graphics adapter fixture", "Driver 999.99", false)], HardwareInventoryCategory.Graphics),
        new(english ? "Display" : "显示器", [new("Example 4K HDR Display", "EXM", false)], HardwareInventoryCategory.Display),
        new(english ? "Storage" : "磁盘", [new("Samsung SSD 990 PRO 4TB", "3726 GiB · NVMe", false), new(english ? "Volume C:\\" : "卷 C:\\", "999.9 GiB · 500.0 GiB available", false)], HardwareInventoryCategory.Storage),
        new(english ? "Audio" : "声卡", [new("Realtek High Definition Audio", "Realtek · OK", false)], HardwareInventoryCategory.Audio),
        new(english ? "Network" : "网卡", [new("Intel Wi-Fi 7 BE200 320MHz", "Wireless · 2.4 Gbps · active", false)], HardwareInventoryCategory.Network),
        new(english ? "Battery" : "电池", [new("Battery fixture", "Status: OK", false)], HardwareInventoryCategory.Battery),
        new(english ? "Keyboard" : "键盘", [new("Keyboard fixture", "Status: OK", false)], HardwareInventoryCategory.Keyboard),
        new(english ? "Mouse / Touchpad" : "鼠标与触控板", [new("Pointing device fixture", "Status: OK", false)], HardwareInventoryCategory.PointingDevice),
        new(english ? "Bluetooth" : "蓝牙", [new("Bluetooth fixture", "Status: OK", false)], HardwareInventoryCategory.Bluetooth),
        new(english ? "USB controllers" : "USB 控制器", [new("USB controller fixture", "Status: OK", false)], HardwareInventoryCategory.UsbController),
    ];

    private static EnvironmentCheckItemViewModel[] EnvironmentFixtures(bool english, EnvironmentCheckCategory category)
    {
        var catalogue = new UiTextCatalog();
        catalogue.SetLanguage(english ? UiLanguage.English : UiLanguage.Chinese);
        var entries = category switch
        {
            EnvironmentCheckCategory.Companion => new[]
            {
                new EnvironmentCheckEntry("companion-presentmon", category, EnvironmentItemHealth.Ready, "Intel PresentMon 2.6.0 逐帧采集器", "Intel PresentMon 2.6.0 ETW Frame Monitor", "已就绪 · SHA-256 官方校验通过", "Ready · Official SHA-256 verified", "DX11/DX12/Vulkan 游戏真实 FPS 与 1% Low", "Real DX11/12/Vulkan game FPS and 1% Low", EnvironmentActionKind.None, "presentmon-2.6.0"),
            },
            EnvironmentCheckCategory.Drivers => new[]
            {
                new EnvironmentCheckEntry("driver-pawnio", category, EnvironmentItemHealth.ActionRequired, "PawnIO 签名硬件底层访问驱动", "PawnIO Signed Hardware-Access Driver", "未安装 · 未检测到 PawnIO 服务", "Not detected · PawnIO service is absent", "CPU 封装温度、主板 SuperIO 温度/风扇与主板调速", "CPU package temp, motherboard SuperIO temps/fans, and fan control", EnvironmentActionKind.DirectDownload, "pawnio-setup", "https://pawnio.eu/"),
            },
            EnvironmentCheckCategory.Permissions => new[]
            {
                new EnvironmentCheckEntry("perm-presentmon-etw", category, EnvironmentItemHealth.ActionRequired, "Performance Log Users 帧率采集权限组", "Performance Log Users ETW Frame-Capture Group", "当前账户尚未加入权限组", "Current account is not in Performance Log Users", "非管理员模式下无注入采集游戏真实 FPS", "Non-admin injection-free game FPS capture", EnvironmentActionKind.GrantPresentMonAccess),
            },
            _ => new[]
            {
                new EnvironmentCheckEntry("optional-lhm-loopback", category, EnvironmentItemHealth.OptionalInactive, "外部 LibreHardwareMonitor 回环源", "External LibreHardwareMonitor Loopback", "未运行（可选后备）", "Inactive (optional fallback)", "免装驱动同步最多 1,024 个只读传感器", "Optional loopback fallback for up to 1,024 sensors", EnvironmentActionKind.DirectDownload, "lhm-0.9.6"),
            },
        };
        return entries.Select(entry => new EnvironmentCheckItemViewModel(
            entry,
            catalogue,
            static _ => Task.CompletedTask,
            static _ => { },
            static _ => { },
            static _ => { },
            static _ => { },
            static _ => { })).ToArray();
    }

    private static SensorReadingItemViewModel[] SensorFixtures(bool english)
    {
        var device = new HardwareDevice("fixture/cpu", "librehardwaremonitor", "Intel Core i9-14900K / long device name layout fixture", HardwareDeviceKind.Cpu, HardwareCapability.Telemetry);
        var types = new[] { SensorUnit.Celsius, SensorUnit.Byte, SensorUnit.BytePerSecond, SensorUnit.RevolutionsPerMinute, SensorUnit.Watt, SensorUnit.Percent };
        return types.Select((unit, index) =>
        {
            var quality = index == 4 ? SensorQuality.Unavailable : index == 5 ? SensorQuality.Stale : index == 3 ? SensorQuality.Estimated : SensorQuality.Good;
            var kind = unit switch { SensorUnit.Byte => SensorKind.DataSize, SensorUnit.BytePerSecond => SensorKind.DataRate, SensorUnit.RevolutionsPerMinute => SensorKind.FanSpeed, SensorUnit.Watt => SensorKind.Power, SensorUnit.Percent => SensorKind.Utilization, _ => SensorKind.Temperature };
            var descriptor = new SensorDescriptor($"fixture/cpu/sensor/{index}/long-source-identifier", device.Id, "CPU Package / long original sensor name", kind, unit);
            var reading = new SensorReading(descriptor.Id, quality == SensorQuality.Unavailable ? null : index is 1 or 2 ? 999_999_999_999 : 999.9, quality, DateTimeOffset.UtcNow);
            var item = SensorReadingItemViewModel.From(descriptor, reading, device, index < 3, "排版样本 / Long sensor alias fixture");
            item.SetLanguage(english);
            return item;
        }).ToArray();
    }

    private static TextBlock[] VisibleTexts(Visual page) => page.GetVisualDescendants().OfType<TextBlock>()
        .Where(text => !string.IsNullOrEmpty(text.Text) &&
            text.IsVisible &&
            text.GetVisualAncestors().All(parent => parent.IsVisible) &&
            // GameHudView is rendered through a Viewbox in Settings. Its glyph
            // coordinates are transformed as a composite and cannot be compared
            // safely with the unscaled page text rectangles. The HUD has its own
            // source and sizing contracts; this audit covers the containing page.
            !text.GetVisualAncestors().Any(static ancestor => ancestor.GetType().Name == "GameHudView"))
        .ToArray();

    private static IEnumerable<string> Inspect(UserControl page) => InspectTexts(page, VisibleTexts(page));

    private static IEnumerable<string> InspectTexts(Visual page, TextBlock[] texts)
    {
        for (var index = 0; index < texts.Length; index++)
        {
            var text = texts[index];
            if (text.TextLayout.Width > text.Bounds.Width + 0.5 || text.TextLayout.Height > text.Bounds.Height + 0.5)
            {
                yield return $"Text clipped: '{text.Text}' ({text.Bounds.Size} / glyph {text.TextLayout.Width:0.0}x{text.TextLayout.Height:0.0}).";
            }

            if (text.TextLayout.TextLines.Any(line => line.HasCollapsed) && ToolTip.GetTip(text) == null)
            {
                yield return $"Text collapsed without full tooltip: '{text.Text}'.";
            }

            var first = GlyphRect(text, page);
            if (first.Left < -0.5 || first.Right > page.Bounds.Width + 0.5)
            {
                yield return $"Text escapes page width: '{text.Text}'.";
            }

            for (var second = index + 1; second < texts.Length; second++)
            {
                var intersection = first.Intersect(GlyphRect(texts[second], page));
                if (intersection.Width > 0.5 && intersection.Height > 0.5)
                {
                    yield return $"Text overlaps: '{text.Text}' / '{texts[second].Text}'.";
                }
            }
        }
    }

    private static Rect GlyphRect(TextBlock text, Visual relativeTo)
    {
        var width = text.TextLayout.Width;
        var offset = text.TextAlignment switch { TextAlignment.Center => (text.Bounds.Width - width) / 2, TextAlignment.Right => text.Bounds.Width - width, _ => 0 };
        var start = text.TranslatePoint(new Point(offset, 0), relativeTo)!.Value;
        var end = text.TranslatePoint(new Point(offset + width, text.TextLayout.Height), relativeTo)!.Value;
        return new Rect(start, end);
    }
}
