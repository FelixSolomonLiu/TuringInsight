using System.Globalization;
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
using HardwareDashboard.UI;
using HardwareDashboard.UI.Controls;
using HardwareDashboard.UI.Services;
using HardwareDashboard.UI.ViewModels;
using HardwareDashboard.UI.Views;
using HardwareDashboard.UI.Views.Pages;
using Path = System.IO.Path;

// Render the actual product controls, using explicitly labelled layout fixtures.
// No production MainViewModel constructor, providers, Agent, user settings, or tray are started.
if (args.Length > 0 && args[0] == "--audit-theme")
{
    AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().WithInterFont()
        .With(HardwareDashboard.Overlay.TypographyConfiguration.CreateFontOptions())
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .SetupWithoutStarting();
    var themeId = args.Length > 3 ? args[3] : "ArcticPaper";
    ColdMistFullAudit.Run(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]), themeId);
    return 0;
}
if (args.Length > 0 && args[0] == "--arctic-compare")
{
    ArcticPaperComparison.Run(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
    return 0;
}
if (args.Length > 0 && args[0] == "--icon-compare")
{
    IconStyleComparison.Run(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
    return 0;
}
if (args.Length > 0 && args[0] == "--theme-audit")
{
    AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().WithInterFont()
        .With(HardwareDashboard.Overlay.TypographyConfiguration.CreateFontOptions())
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .SetupWithoutStarting();
    ThemeVisualAudit.Run(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
    return 0;
}
if (args.Length > 0 && args[0] == "--com-wrapper-memory-check")
{
    Directory.CreateDirectory(args[1]);
    ComWrapperMemoryAudit.Verify(args[1]);
    return 0;
}
if (args.Length > 0 && args[0] == "--sensor-refresh-check")
{
    AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().WithInterFont()
        .With(HardwareDashboard.Overlay.TypographyConfiguration.CreateFontOptions())
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .SetupWithoutStarting();
    Directory.CreateDirectory(args[1]);
    SensorRefreshMemoryAudit.Verify(args[1], args.Contains("--force-rebuild"));
    return 0;
}
if (args.Length > 0 && args[0] == "--font-memory-check")
{
    AppBuilder.Configure<ResourceProbeApp>().UseSkia().UseHarfBuzz().WithInterFont()
        .With(HardwareDashboard.Overlay.TypographyConfiguration.CreateFontOptions())
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .SetupWithoutStarting();
    ResourceMemoryAudit.VerifyFonts(args[1]);
    return 0;
}
var repository = Path.GetFullPath(args.Length > 0 ? args[0] : ".");
var output = Path.GetFullPath(args.Length > 1 ? args[1] : Path.Combine(repository, "outputs", "ui-layout-review"));
Directory.CreateDirectory(output);
ResourceMemoryAudit.VerifyInFreshProcess(output, "--font-memory-check");
ResourceMemoryAudit.VerifyInFreshProcess(output, "--com-wrapper-memory-check");
AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().WithInterFont()
    .With(HardwareDashboard.Overlay.TypographyConfiguration.CreateFontOptions())
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .SetupWithoutStarting();

// Verify the embedded font faces, including CJK fallback from the UI font chain.
var fontChecks = new List<object>();
foreach (var weight in new[] { FontWeight.Normal, FontWeight.Medium, FontWeight.SemiBold })
{
    var family = new FontFamily("avares://TuringInsight.Overlay/Assets/Fonts/CJK#TuringInsight CJK");
    var glyphs = new Typeface(family, FontStyle.Normal, weight, FontStretch.Normal).GlyphTypeface;
    var uiFamily = (FontFamily)Application.Current!.Resources["UiFontFamily"]!;
    var matched = FontManager.Current.TryMatchCharacter('设', FontStyle.Normal, weight,
        FontStretch.Normal, uiFamily, CultureInfo.GetCultureInfo("zh-CN"), out var fallback);
    var passed = glyphs.FamilyName == "TuringInsight CJK" && glyphs.Weight == weight &&
        glyphs.CharacterToGlyphMap.GetGlyph('设') != 0 && matched && fallback.GlyphTypeface.FamilyName == "TuringInsight CJK" &&
        fallback.GlyphTypeface.Weight == weight;
    fontChecks.Add(new { weight, family = glyphs.FamilyName, actualWeight = glyphs.Weight, passed });
    Console.WriteLine($"Font {weight}: direct={glyphs.FamilyName}/{glyphs.Weight}, glyph={glyphs.CharacterToGlyphMap.GetGlyph('设')}, matched={matched}, fallback={fallback.GlyphTypeface.FamilyName}/{fallback.GlyphTypeface.Weight}");
    if (!passed) throw new InvalidOperationException($"Embedded Chinese font/fallback did not resolve at {weight}.");
}
File.WriteAllText(Path.Combine(output, "font-report.json"), JsonSerializer.Serialize(fontChecks));

var results = new List<object>();
ResourceMemoryAudit.VerifyPageLifetimes(output);
SensorRefreshMemoryAudit.Verify(output);
var failures = new List<string>();
var sizes = new[] { (1080, 680), (1280, 720), (1440, 900), (1920, 1080), (2560, 1380) };
foreach (var english in new[] { false, true })
{
    foreach (var (width, height) in sizes)
    {
        var name = $"overview-{width}x{height}-{(english ? "en" : "zh")}";
        var window = new MainWindow
        {
            WindowPlacementStore = new WindowPlacementStore(Path.Combine(output, "state", name + ".json")),
        };
        var pages = window.GetLogicalDescendants().OfType<UserControl>()
            .Where(control => control.GetType().Namespace == typeof(OverviewPage).Namespace).ToArray();
        foreach (var candidate in pages)
        {
            candidate.IsVisible = candidate is OverviewPage;
        }

        var page = pages.OfType<OverviewPage>().Single();
        ApplyLayoutFixture(window, page, repository, english);
        window.Show();
        window.Width = width;
        window.Height = height;
        Dispatcher.UIThread.RunJobs();
        using (var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame."))
        {
            frame.Save(Path.Combine(output, name + ".png"), new PngBitmapEncoderOptions());
        }

        var panel = page.FindControl<AdaptiveMetricsPanel>("SummaryMetrics")!;
        var body = page.FindControl<ResponsiveOverviewPanel>("OverviewBody")!;
        var errors = InspectSummary(panel);
        errors.AddRange(InspectPageText(page));
        var title = window.FindControl<TextBlock>("PageTitle")!;
        var description = window.FindControl<TextBlock>("PageDescription")!;
        if (description.IsVisible &&
            Math.Abs(title.TranslatePoint(default, window)!.Value.X - description.TranslatePoint(default, window)!.Value.X) > 0.5)
        {
            errors.Add("Page description is not aligned with the title.");
        }
        var cards = panel.Children;
        var actualRows = cards.Select(card => Math.Round(card.Bounds.Y, 1)).Distinct().Count();
        var actualColumns = cards.Count(card => Math.Abs(card.Bounds.Y) < 0.1);
        var expectedColumns = AdaptiveMetricsPanel.GetColumnCount(panel.Bounds.Width, cards.Count);
        if (actualColumns != expectedColumns || cards.Count != 4)
        {
            errors.Add("Metric card count or actual row arrangement is incorrect.");
        }

        var trend = page.FindControl<Grid>("TrendRegion")!;
        var status = page.FindControl<Border>("KeyStatusPanel")!;
        var liveLoad = page.FindControl<Border>("LiveLoadPanel")!;
        var horizontal = body.Bounds.Width >= ResponsiveOverviewPanel.HorizontalThreshold;
        if (horizontal ? status.Bounds.X <= trend.Bounds.Right : status.Bounds.Y <= trend.Bounds.Bottom)
        {
            errors.Add("The status region overlaps the trend region.");
        }

        var scroll = page.GetVisualAncestors().OfType<ScrollViewer>().First();
        if (page.Bounds.Height + 1 < scroll.Viewport.Height)
        {
            errors.Add("The overview page does not fill the available viewport height.");
        }
        if (height >= 1080 && horizontal && liveLoad.Bounds.Height <= 320)
        {
            errors.Add("The live-load chart did not grow with the enlarged window.");
        }

        // A deliberately offset ring must fail the same inspection. This guards
        // against a verifier that always passes even when the original bug returns.
        var firstGauge = panel.GetLogicalDescendants().OfType<Grid>().First(grid => grid.Classes.Contains("metric-gauge"));
        var firstRing = firstGauge.Children.OfType<MetricRingGauge>().Single();
        var originalTransform = firstRing.RenderTransform;
        firstRing.RenderTransform = new TranslateTransform(5, 0);
        Dispatcher.UIThread.RunJobs();
        var detectsOffsetRing = InspectSummary(panel).Any(error => error.Contains("concentric", StringComparison.Ordinal));
        firstRing.RenderTransform = originalTransform;
        Dispatcher.UIThread.RunJobs();
        if (!detectsOffsetRing)
        {
            errors.Add("Negative control failed: the inspector did not detect an offset ring.");
        }

        window.Width = width == 1440 ? 1080 : 1440;
        Dispatcher.UIThread.RunJobs();
        window.Width = width;
        Dispatcher.UIThread.RunJobs();
        var resizeRoundTripPassed = panel.Children.Count(card => Math.Abs(card.Bounds.Y) < 0.1) == expectedColumns &&
            InspectSummary(panel).Count == 0 && !InspectPageText(page).Any();
        if (!resizeRoundTripPassed)
        {
            errors.Add("Resizing the same window did not restore the expected layout.");
        }

        // Extra render scales exercise glyph rasterization; they are not records
        // of native Windows DPI changes or physical monitor tests.
        if (width == 1440)
        {
            foreach (var scale in new[] { 1.25, 1.5, 2.0 })
            {
                using var image = new RenderTargetBitmap(
                    new PixelSize((int)(width * scale), (int)(height * scale)), new Vector(96 * scale, 96 * scale));
                image.Render(window);
                image.Save(Path.Combine(output, name + $"-scale-{scale.ToString("0.##", CultureInfo.InvariantCulture)}.png"), new PngBitmapEncoderOptions());
            }
        }

        failures.AddRange(errors.Select(error => name + ": " + error));
        results.Add(new
        {
            name,
            width = window.ClientSize.Width,
            height = window.ClientSize.Height,
            summaryWidth = panel.Bounds.Width,
            rows = actualRows,
            columns = actualColumns,
            horizontalStatus = horizontal,
            textBlocksChecked = panel.GetLogicalDescendants().OfType<TextBlock>().Count(),
            overviewTextBlocksChecked = page.GetLogicalDescendants().OfType<TextBlock>()
                .Count(text => text.IsVisible && text.GetVisualAncestors().All(parent => parent.IsVisible)),
            detectsOffsetRing,
            resizeRoundTripPassed,
            errors,
        });
        window.RequestExplicitClose();
    }
}

var sourceFiles = new[]
{
    "src/HardwareDashboard.UI/Views/Pages/OverviewPage.axaml",
    "src/HardwareDashboard.UI/Views/MainWindow.axaml",
    "src/HardwareDashboard.UI/ViewModels/MainViewModel.cs",
    "src/HardwareDashboard.UI/ViewModels/UiTextCatalog.cs",
    "src/HardwareDashboard.UI/Controls/AdaptiveMetricsPanel.cs",
    "src/HardwareDashboard.UI/Controls/ResponsiveOverviewPanel.cs",
    "src/HardwareDashboard.UI/Controls/TemperatureMeter.cs",
    "src/HardwareDashboard.UI/Controls/MetricScaleMeter.cs",
    "src/HardwareDashboard.UI/Services/MetricGaugeGeometry.cs",
    "tools/UiLayoutVerifier/Program.cs",
}.ToDictionary(path => path, path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(repository, path)))));
File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(new
{
    sourceFiles,
    renderer = $"Avalonia {typeof(AvaloniaObject).Assembly.GetName().Version?.ToString(3) ?? "unknown"} / Skia",
    fixture = "Explicit layout stress values; not hardware telemetry",
    scope = "Actual OverviewPage and MainWindow controls; no native desktop or hardware comparison",
    passed = failures.Count == 0,
    results,
    failures,
}, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"Rendered {results.Count} layout cases. Failures: {failures.Count}. Output: {output}");
foreach (var failure in failures)
{
    Console.WriteLine(failure);
}

var additionalPagesPassed = PageLayoutAudit.Run(repository, output, sizes);
var quickOverviewPassed = QuickOverviewLayoutAudit.Run(repository, output);
var fanControlPassed = FanControlLayoutAudit.Run(repository, output);
return failures.Count == 0 && additionalPagesPassed && quickOverviewPassed && fanControlPassed ? 0 : 1;

static void ApplyLayoutFixture(MainWindow window, OverviewPage page, string repository, bool english)
{
    var text = new UiTextCatalog();
    text.SetLanguage(english ? UiLanguage.English : UiLanguage.Chinese);
    var fixture = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["CpuUsageText"] = "100.0%",
        ["CpuGaugeValueText"] = "100%",
        ["CpuGaugeNumberText"] = "25",
        ["CpuGaugeUnitText"] = "%",
        ["GpuUsageText"] = "100.0%",
        ["GpuGaugeValueText"] = "100%",
        ["GpuGaugeNumberText"] = "12",
        ["GpuGaugeUnitText"] = "%",
        ["MemoryUsageText"] = "100%",
        ["MemoryGaugeNumberText"] = "92",
        ["MemoryGaugeUnitText"] = "%",
        ["StorageActiveText"] = "100%",
        ["StorageGaugeNumberText"] = "1",
        ["StorageGaugeUnitText"] = "%",
        ["SystemDriveFreeSpaceValueText"] = "100%",
        ["SystemDriveGaugeNumberText"] = "100",
        ["SystemDriveGaugeUnitText"] = "%",
        ["CpuTemperatureText"] = "119°C",
        ["CpuPowerText"] = "999 W",
        ["CpuClockText"] = "9.99 GHz",
        ["CpuCoreLoadText"] = "100%",
        ["CpuCoolingFanRpmText"] = "9999 RPM",
        ["SamplingIntervalRuntimeText"] = "0.25 s",
        ["GpuTemperatureText"] = "118°C",
        ["GpuPowerText"] = "999 W",
        ["GpuClockText"] = "9.99 GHz",
        ["GpuFanRpmOnlyText"] = "9999 RPM",
        ["GpuMemoryCompactText"] = "24.0 / 48.0 GiB",
        ["MemoryUsedBytesText"] = "120.0 GiB",
        ["MemoryCapacityUsageText"] = "120.0 / 128.0 GiB",
        ["MemoryCommittedText"] = "144.0 / 192.0 GiB",
        ["MemoryCachedText"] = "120.0 GiB",
        ["MemoryTemperatureText"] = "88°C",
        ["MemoryTemperatureUnavailableText"] = english ? "NOT EXPOSED" : "硬件未暴露",
        ["MemoryAvailableBytesText"] = "8.0 GiB",
        ["MemoryCapacityText"] = "128.0 GiB",
        ["MemoryConfiguredDataRateText"] = "9.9 GT/s",
        ["StorageReadText"] = "999.9 MiB/s",
        ["StorageWriteText"] = "999.9 MiB/s",
        ["StorageResponseTimeText"] = "999.9 ms",
        ["StorageQueueLengthText"] = "99.99",
        ["StorageScopeText"] = english ? "2 physical drives" : "2 块物理盘",
        ["StorageTemperatureText"] = "99°C",
        ["NetworkReceiveText"] = "999.9 MiB/s",
        ["NetworkTransmitText"] = "999.9 MiB/s",
        ["LiveLoadRangeText"] = english ? "30 minutes" : "30 分钟",
        ["HistoryStartLabelText"] = english ? "-05:00 MAX" : "-05:00 最大",
        ["SystemDriveFreeSpaceText"] = "100% FREE",
        ["FrontIntakeFanText"] = "9999 RPM",
        ["ProviderHealthText"] = "DEGRADED",
        ["GoodSensorCountText"] = "999 / 999 GOOD",
        ["QuickOverviewSensorQualityText"] = english ? "999 good / 0 other" : "999 正常 / 0 其他",
        ["DeviceCountText"] = "99 DEVICES",
        ["CombinedPowerText"] = "999 W",
        ["OverviewMeasuredPowerBreakdownText"] = "CPU 250 W · GPU 450 W",
        ["OverviewDiskChartHeaderDetailText"] = "↓ 999.9 MiB/s · ↑ 999.9 MiB/s · 999.9 ms · Q 99.99",
        ["OverviewFocusSensorsHeadingText"] = english ? "Pinned Favorites" : "置顶收藏传感器",
        ["HeaderProbeSummaryText"] = english ? "6 OK · 2 DEG · 1 N/A" : "6 正常 · 2 降级 · 1 未就绪",
        ["OverviewThermalHotspotText"] = english ? "GPU 78°C · 12°C headroom" : "GPU 78°C · 余量 12°C",
        ["OverviewSystemDriveSummaryText"] = "62% · 500.0 GiB",
        ["QuickOverviewAlertStateText"] = english ? "NORMAL" : "正常",
        ["OverviewOsScaleText"] = english ? "214 proc · 3,420 thr · 98K hdl" : "214 进程 · 3,420 线程 · 98K 句柄",
        ["OverviewActiveNetworkLinkText"] = "2.5 Gbps",
        ["OverviewTelemetryAgentBadgeText"] = "CPU 64°C · GPU 58°C",
        ["StorageTrendScaleText"] = english ? "PEAK 1.0 GiB/s" : "峰值 1.0 GiB/s",
        ["NetworkTrendScaleText"] = english ? "PEAK 1.0 GiB/s" : "峰值 1.0 GiB/s",
        ["OverviewSamplingFooterText"] = english ? "OK · 1.0 s · 240 frames" : "采样正常 · 周期 1.0 s · 缓存 240 帧",
        ["OverviewPersistenceBadgeText"] = english ? "30-day retention" : "自动保留 30 天",
        ["SystemUptimeText"] = english ? "999d 23h 59m" : "999天 23小时 59分钟",
        ["SessionUptimeText"] = english ? "Session 02h 15m" : "本次 02小时 15分钟",
    };
    var source = XDocument.Load(Path.Combine(repository, "src", "HardwareDashboard.UI", "Views", "Pages", "OverviewPage.axaml"));
    var sourceTexts = source.Descendants()
        .Where(element => element.Name.LocalName == "TextBlock" && !element.Ancestors().Any(parent => parent.Name.LocalName == "DataTemplate"))
        .ToArray();
    var controls = page.GetLogicalDescendants().OfType<TextBlock>().ToArray();
    if (sourceTexts.Length != controls.Length)
    {
        throw new InvalidOperationException($"Fixture mapping mismatch: source {sourceTexts.Length}, controls {controls.Length}.");
    }

    for (var index = 0; index < controls.Length; index++)
    {
        var binding = sourceTexts[index].Attribute("Text")?.Value ?? string.Empty;
        var catalogue = Regex.Match(binding, @"^\{Binding Text\[(.+)\]\}$");
        var property = Regex.Match(binding, @"^\{Binding (\w+)\}$");
        controls[index].Text = catalogue.Success ? text.Get(catalogue.Groups[1].Value)
            : property.Success ? fixture.GetValueOrDefault(property.Groups[1].Value, "--") : binding;
        if (string.Equals(binding, "{Binding MemoryTemperatureText}", StringComparison.Ordinal))
        {
            // This fixture mirrors the current review machine, where no DIMM/SPD
            // temperature exists. The mutually exclusive unavailable label is the
            // visible value; do not force both branches visible and report a false overlap.
            controls[index].Text = string.Empty;
            controls[index].IsVisible = false;
        }
    }

    var itemsControls = page.GetLogicalDescendants().OfType<ItemsControl>()
        .Where(control => control is not ComboBox)
        .ToArray();
    if (itemsControls.Length >= 1)
    {
        itemsControls[0].ItemsSource = new[]
        {
            new OverviewFocusItemViewModel(
                english ? "System Drive Free" : "系统盘可用空间",
                "6.2% · 14.7 GiB",
                english ? "Critically low space" : "空间告急，建议清理",
                false,
                true),
            new OverviewFocusItemViewModel(
                english ? "Thermal Hotspot" : "当前最高热源",
                english ? "GPU 78°C · 12°C headroom" : "GPU 78°C · 余量 12°C",
                english ? "Ref 83°C" : "参考线 83°C",
                false,
                false),
            new OverviewFocusItemViewModel(
                english ? "Measured Power" : "整机已测功耗",
                "CPU 250 W · GPU 450 W",
                "GPU Fan 35%",
                false,
                false),
        };
    }

    if (itemsControls.Length >= 2)
    {
        itemsControls[1].IsVisible = false;
    }

    var sourceButtons = source.Descendants().Where(element => element.Name.LocalName == "Button").ToArray();
    var buttons = page.GetLogicalDescendants().OfType<Button>().ToArray();
    for (var index = 0; index < buttons.Length; index++)
    {
        var match = Regex.Match(sourceButtons[index].Attribute("Content")!.Value, @"Text\[(.+)\]");
        buttons[index].Content = text.Get(match.Groups[1].Value);
        buttons[index].Command = new RelayCommand(static () => { });
        buttons[index].Classes.Set("active", index == 3);
    }

    var liveRangeSelector = page.GetLogicalDescendants().OfType<ComboBox>().Single();
    liveRangeSelector.ItemsSource = english
        ? new[] { "1 min", "5 min", "10 min", "30 min", "1 hour" }
        : new[] { "1 分钟", "5 分钟", "10 分钟", "30 分钟", "1 小时" };
    liveRangeSelector.SelectedIndex = 3;

    var gaugeValues = new[] { 25d, 12d, 92d, 1d };
    var gauges = page.GetLogicalDescendants().OfType<Grid>().Where(grid => grid.Classes.Contains("metric-gauge")).ToArray();
    for (var index = 0; index < gauges.Length; index++)
    {
        gauges[index].Children.OfType<MetricRingGauge>().Single().Value = gaugeValues[index];
    }

    var temperatureMeters = page.GetLogicalDescendants().OfType<TemperatureMeter>().ToArray();
    foreach (var meter in temperatureMeters)
    {
        meter.Value = 119;
        meter.IsValueAvailable = true;
    }
    if (temperatureMeters.Length >= 3)
    {
        temperatureMeters[2].IsValueAvailable = false;
    }

    foreach (var meter in page.GetLogicalDescendants().OfType<MetricScaleMeter>())
    {
        meter.Value = meter.Maximum * 0.72;
        meter.IsValueAvailable = true;
    }

    foreach (var canvas in page.GetLogicalDescendants().OfType<Canvas>())
    {
        foreach (var child in canvas.Children.Where(child => child is not Polyline))
        {
            child.IsVisible = false;
        }

        var series = canvas.Children.OfType<Polyline>().ToArray();
        for (var seriesIndex = 0; seriesIndex < series.Length; seriesIndex++)
        {
            series[seriesIndex].Points = Enumerable.Range(0, 180)
                .Select(index => new Point(index * 1000d / 179, canvas.Height * (0.35 + seriesIndex * 0.15) + Math.Sin(index * 0.2 + seriesIndex) * canvas.Height * 0.06))
                .ToArray();
        }
    }

    window.FindControl<TextBlock>("PageTitle")!.Text = english ? "System overview" : "系统总览";
    var pageDescription = window.FindControl<TextBlock>("PageDescription")!;
    pageDescription.Text = english
        ? "LAYOUT TEST FIXTURE · Stress values for typography and layout; not live hardware data."
        : "排版测试样本 · 用于检查字形、完整数值和布局；以下不是实时硬件数据。";
    pageDescription.IsVisible = false;
    window.FindControl<StackPanel>("PageHeaderMetadata")!.IsVisible = false;
}

static List<string> InspectSummary(AdaptiveMetricsPanel panel)
{
    var failures = new List<string>();
    foreach (var card in panel.Children)
    {
        foreach (var text in card.GetLogicalDescendants().OfType<TextBlock>()
                     .Where(text => !string.IsNullOrEmpty(text.Text)
                         && text.IsVisible
                         && text.GetVisualAncestors().All(parent => parent.IsVisible)))
        {
            var origin = text.TranslatePoint(default, card) ?? throw new InvalidOperationException("Detached text.");
            var layout = text.TextLayout;
            if (layout.TextLines.Any(line => line.HasCollapsed) || layout.Width > text.Bounds.Width + 0.5 || layout.Height > text.Bounds.Height + 0.5)
            {
                failures.Add($"Text is clipped or collapsed: '{text.Text}' ({text.Bounds.Size}, glyph {layout.Width:0.0}x{layout.Height:0.0}).");
            }

            if (origin.X < -0.5 || origin.Y < -0.5 || origin.X + text.Bounds.Width > card.Bounds.Width + 0.5 || origin.Y + text.Bounds.Height > card.Bounds.Height + 0.5)
            {
                failures.Add($"Text escapes its card: '{text.Text}'.");
            }
        }

        foreach (var row in card.GetLogicalDescendants().OfType<Grid>().Where(grid => grid.Children.OfType<TextBlock>().Count() == 2))
        {
            var pair = row.Children.OfType<TextBlock>().ToArray();
            if (pair[0].Bounds.Right > pair[1].Bounds.Left + 0.5)
            {
                failures.Add($"Label overlaps its reading: '{pair[0].Text}' / '{pair[1].Text}'.");
            }
        }

        foreach (var row in card.GetLogicalDescendants().OfType<Grid>().Where(grid => grid.Children.Any(child => child is MetricScaleMeter or TemperatureMeter)))
        {
            var meter = row.Children.First(child => child is MetricScaleMeter or TemperatureMeter);
            var reading = row.Children.OfType<TextBlock>().FirstOrDefault(text => Grid.GetColumn(text) == 2 && text.IsVisible);
            if (reading is not null && meter.Bounds.Right + 3 > GlyphRect(reading, row).Left)
                failures.Add($"Meter overlaps reading: '{reading.Text}'.");
        }

        var gauge = card.GetLogicalDescendants().OfType<Grid>().Single(grid => grid.Classes.Contains("metric-gauge"));
        var ring = gauge.Children.OfType<MetricRingGauge>().Single();
        var center = ring.TranslatePoint(new Point(ring.Bounds.Width / 2, ring.Bounds.Height / 2), gauge)!.Value;
        var expected = new Point(gauge.Bounds.Width / 2, gauge.Bounds.Height / 2);
        if (Math.Abs(center.X - expected.X) > 0.1 || Math.Abs(center.Y - expected.Y) > 0.1)
        {
            failures.Add("Track and arc are not concentric.");
        }

        var value = gauge.GetLogicalDescendants().OfType<TextBlock>().Single(text => text.Classes.Contains("gauge-value"));
        var valueRect = GlyphRect(value, gauge);
        var innerRadius = (MetricGaugeGeometry.TrackSize - 5) / 2;
        foreach (var corner in new[] { valueRect.TopLeft, valueRect.TopRight, valueRect.BottomLeft, valueRect.BottomRight })
        {
            var distance = Math.Sqrt(Math.Pow(corner.X - center.X, 2) + Math.Pow(corner.Y - center.Y, 2));
            if (distance > innerRadius + 0.5)
            {
                failures.Add("Percentage text touches the ring.");
                break;
            }
        }
    }

    return failures;
}

static Rect GlyphRect(TextBlock text, Visual relativeTo)
{
    var width = text.TextLayout.Width;
    var offset = text.TextAlignment switch
    {
        TextAlignment.Center => (text.Bounds.Width - width) / 2,
        TextAlignment.Right => text.Bounds.Width - width,
        _ => 0,
    };
    var start = text.TranslatePoint(new Point(offset, 0), relativeTo)!.Value;
    var end = text.TranslatePoint(new Point(offset + width, text.TextLayout.Height), relativeTo)!.Value;
    return new Rect(start, end);
}

static IEnumerable<string> InspectPageText(OverviewPage page)
{
    var texts = page.GetLogicalDescendants().OfType<TextBlock>()
        .Where(text => !string.IsNullOrEmpty(text.Text) && text.IsVisible && text.GetVisualAncestors().All(parent => parent.IsVisible)).ToArray();
    for (var index = 0; index < texts.Length; index++)
    {
        var text = texts[index];
        if (text.TextLayout.TextLines.Any(line => line.HasCollapsed) || text.TextLayout.Width > text.Bounds.Width + 0.5 || text.TextLayout.Height > text.Bounds.Height + 0.5)
        {
            yield return $"Overview text is clipped or collapsed: '{text.Text}'.";
        }

        var first = GlyphRect(text, page);
        for (var secondIndex = index + 1; secondIndex < texts.Length; secondIndex++)
        {
            var intersection = first.Intersect(GlyphRect(texts[secondIndex], page));
            if (intersection.Width > 0.5 && intersection.Height > 0.5)
            {
                yield return $"Overview text overlaps: '{text.Text}' / '{texts[secondIndex].Text}'.";
            }
        }
    }
}
