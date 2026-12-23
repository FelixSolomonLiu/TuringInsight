using System.Text.RegularExpressions;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using HardwareDashboard.UI.Controls;
using HardwareDashboard.UI.Services;
using HardwareDashboard.UI.ViewModels;
using HardwareDashboard.UI.Views;
using HardwareDashboard.UI.Views.Pages;
using SkiaSharp;
using Path = System.IO.Path;

internal static class ThemeVisualAudit
{
    public static void Run(string repository, string output)
    {
        Directory.CreateDirectory(output);
        var themes = ThemePackCatalog.All.Select(t => t.Id).ToArray();
        var overviewPaths = new List<(string Id, string File)>();
        var settingsPaths = new List<(string Id, string File)>();
        var quickPaths = new List<(string Id, string File)>();
        var taskbarPaths = new List<(string Id, string File)>();

        foreach (var themeId in themes)
        {
            var ov = RenderOverview(repository, output, themeId);
            overviewPaths.Add((themeId, ov));

            var st = RenderSettings(repository, output, themeId);
            settingsPaths.Add((themeId, st));

            var qk = RenderQuickOverview(repository, output, themeId);
            quickPaths.Add((themeId, qk));

            var tb = RenderTaskbarOverview(repository, output, themeId);
            taskbarPaths.Add((themeId, tb));
        }

        BuildSheet(overviewPaths, Path.Combine(output, "sheet-overview.png"), 640, 400, 4);
        BuildSheet(settingsPaths, Path.Combine(output, "sheet-settings.png"), 640, 400, 4);
        BuildSheet(quickPaths, Path.Combine(output, "sheet-quick.png"), 360, 365, 4);
        BuildSheet(taskbarPaths, Path.Combine(output, "sheet-taskbar.png"), 280, 346, 4);
        Console.WriteLine($"Theme visual audit complete: {themes.Length} themes rendered to {output}");
    }

    internal static string RenderOverview(string repository, string output, string themeId)
    {
        var window = new MainWindow
        {
            WindowPlacementStore = new WindowPlacementStore(Path.Combine(output, "state", $"ov-{themeId}.json")),
            Width = 1440,
            Height = 900,
        };
        var pages = window.GetLogicalDescendants().OfType<UserControl>()
            .Where(c => c.GetType().Namespace == typeof(OverviewPage).Namespace).ToArray();
        var page = pages.OfType<OverviewPage>().Single();
        foreach (var p in pages) p.IsVisible = p == page;

        ApplyOverviewFixture(window, page, repository);
        ThemePackCatalog.Apply(themeId);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        // Force custom controls to repaint with latest ThemeVisualState
        foreach (var ctrl in window.GetLogicalDescendants().OfType<Control>()) ctrl.InvalidateVisual();
        Dispatcher.UIThread.RunJobs();

        var path = Path.Combine(output, $"overview-{themeId}.png");
        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame.");
        frame.Save(path, new PngBitmapEncoderOptions());
        window.RequestExplicitClose();
        return path;
    }

    private static string RenderSettings(string repository, string output, string themeId)
    {
        var window = new MainWindow
        {
            WindowPlacementStore = new WindowPlacementStore(Path.Combine(output, "state", $"st-{themeId}.json")),
            Width = 1440,
            Height = 900,
        };
        window.ShowPage("Settings");
        var pages = window.GetLogicalDescendants().OfType<UserControl>()
            .Where(c => c.GetType().Namespace == typeof(OverviewPage).Namespace).ToArray();
        var page = pages.OfType<SettingsPage>().Single();
        foreach (var p in pages) p.IsVisible = p == page;

        var text = new UiTextCatalog();
        text.SetLanguage(UiLanguage.Chinese);
        var source = XDocument.Load(Path.Combine(repository, "src", "HardwareDashboard.UI", "Views", "Pages", "SettingsPage.axaml"));
        var sourceTexts = source.Descendants()
            .Where(e => e.Name.LocalName == "TextBlock" && !e.Ancestors().Any(a => a.Name.LocalName == "DataTemplate"))
            .ToArray();
        var controls = page.GetLogicalDescendants().OfType<TextBlock>()
            .Where(c => !c.AncestorsIncludeDataTemplate()).ToArray();
        for (var i = 0; i < Math.Min(sourceTexts.Length, controls.Length); i++)
        {
            var binding = sourceTexts[i].Attribute("Text")?.Value ?? string.Empty;
            var cat = Regex.Match(binding, @"^\{Binding Text\[(.+)\]\}$");
            controls[i].Text = cat.Success ? text.Get(cat.Groups[1].Value) : (binding.StartsWith('{') ? "示例值" : binding);
        }

        // Populate real ThemePackCards matching MainViewModel
        var items = page.GetLogicalDescendants().OfType<ItemsControl>()
            .FirstOrDefault(ic => ic.ItemsPanel is not null && ic.DataTemplates.Count == 0 || ic.ItemTemplate is not null);
        var cards = ThemePackCatalog.All.Select(pack => new ThemePackCardViewModel(
            pack.Id,
            pack.NameZh,
            pack.TagZh,
            pack.SummaryZh,
            new SolidColorBrush(Color.Parse(pack.SurfaceColors["AppBackgroundBrush"])),
            new SolidColorBrush(Color.Parse(pack.SurfaceColors["PanelBrush"])),
            new SolidColorBrush(Color.Parse(pack.SurfaceColors["HairlineBrush"])),
            new SolidColorBrush(Color.Parse(pack.SurfaceColors["AccentBrush"])),
            new SolidColorBrush(Color.Parse(pack.SemanticColors["SharedCpuBrush"])),
            new SolidColorBrush(Color.Parse(pack.SemanticColors["SharedGpuBrush"])),
            new SolidColorBrush(Color.Parse(pack.SemanticColors["SharedMemoryBrush"])),
            new CornerRadius(Math.Clamp(pack.CardCornerRadius, 0, 8)),
            string.Equals(pack.Id, themeId, StringComparison.Ordinal))).ToArray();
        foreach (var ic in page.GetLogicalDescendants().OfType<ItemsControl>())
        {
            if (ic.ItemsPanel?.Build() is Avalonia.Controls.Primitives.UniformGrid)
            {
                ic.ItemsSource = cards;
            }
        }
        // Fallback: find the ItemsControl with 5-column UniformGrid from XAML binding
        foreach (var b in page.GetLogicalDescendants().OfType<Border>())
        {
            if (b.Name == "SettingsGeneralPanel") b.IsVisible = true;
            if (b.Name == "SettingsEnvironmentPanel") b.IsVisible = false;
        }
        var themeIc = page.GetLogicalDescendants().OfType<ItemsControl>()
            .FirstOrDefault(c => c.ItemTemplate is not null && c.ItemsSource is null);
        if (themeIc is not null && cards.Length > 0) themeIc.ItemsSource = cards;

        ThemePackCatalog.Apply(themeId);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        foreach (var ctrl in window.GetLogicalDescendants().OfType<Control>()) ctrl.InvalidateVisual();
        Dispatcher.UIThread.RunJobs();

        var path = Path.Combine(output, $"settings-{themeId}.png");
        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame.");
        frame.Save(path, new PngBitmapEncoderOptions());
        window.RequestExplicitClose();
        return path;
    }

    internal static string RenderQuickOverview(string repository, string output, string themeId)
    {
        ThemePackCatalog.Apply(themeId);
        var window = new QuickOverviewWindow { Width = 640, Height = 648 };
        window.FindControl<Border>("EdgeHandle")!.IsVisible = false;
        window.FindControl<Border>("PanelRoot")!.IsVisible = true;
        window.PreviewCardColumns(singleColumn: false, trendFirst: false, panelWidth: 640);
        var text = new UiTextCatalog();
        text.SetLanguage(UiLanguage.Chinese);
        var source = XDocument.Load(Path.Combine(repository, "src", "HardwareDashboard.UI", "Views", "QuickOverviewWindow.axaml"));
        var sourceTexts = source.Descendants()
            .Where(n => n.Name.LocalName == "TextBlock" && !n.Ancestors().Any(p => p.Name.LocalName == "DataTemplate"))
            .ToArray();
        var controls = window.GetLogicalDescendants().OfType<TextBlock>().ToArray();
        var fixture = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["CpuGaugeNumberText"] = "38", ["CpuGaugeUnitText"] = "%",
            ["GpuGaugeNumberText"] = "62", ["GpuGaugeUnitText"] = "%",
            ["MemoryGaugeNumberText"] = "74", ["MemoryGaugeUnitText"] = "%",
            ["StorageGaugeNumberText"] = "21", ["StorageGaugeUnitText"] = "%",
            ["CpuTemperatureText"] = "61°C", ["QuickOverviewCpuTemperatureText"] = "61°C",
            ["GpuTemperatureText"] = "56°C", ["CpuClockText"] = "4.45 GHz",
            ["CpuPowerText"] = "42 W", ["GpuPowerText"] = "98 W",
            ["QuickOverviewGpuMemoryText"] = "4.2/12G", ["GpuFanRpmOnlyText"] = "1820 RPM",
            ["MemoryUsedBytesText"] = "11.8 GiB", ["MemoryAvailableBytesText"] = "4.1 GiB",
            ["MemoryConfiguredDataRateText"] = "3.2 GT/s", ["MemoryCommitPercentText"] = "68%",
            ["QuickOverviewStorageReadText"] = "285 MB/s", ["QuickOverviewStorageWriteText"] = "94 MB/s",
            ["StorageTemperatureText"] = "44°C", ["StorageQueueLengthText"] = "0.24",
            ["NetworkReceiveText"] = "18.4 MB/s", ["NetworkTransmitText"] = "2.1 MB/s",
            ["OverviewActiveNetworkLinkText"] = "2.5 Gbps",
            ["SystemUptimeText"] = "03小时 42分钟",
            ["QuickOverviewSensorQualityText"] = "62 正常 / 8 其他",
            ["QuickOverviewAlertStateText"] = "正常",
            ["QuickOverviewTotalPowerText"] = "140 W",
            ["QuickOverviewEnergyText"] = "0.41 Wh",
            ["QuickOverviewLastSampleText"] = "更新 11:30:05",
            ["QuickOverviewShortcutDisplayText"] = "Ctrl + Shift + Space",
            ["QuickOverviewTrendTick0Text"] = "11:25", ["QuickOverviewTrendTick1Text"] = "11:26",
            ["QuickOverviewTrendTick2Text"] = "11:27", ["QuickOverviewTrendTick3Text"] = "11:28",
            ["QuickOverviewTrendTick4Text"] = "11:29", ["QuickOverviewTrendTick5Text"] = "11:30",
            ["QuickOverviewMemoryTopBadgeText"] = "Top 5",
            ["QuickOverviewMemoryTopBarScaleBadgeText"] = "占已用",
            ["QuickOverviewMemoryTopSummaryText"] = "11.8 / 15.9 GiB",
            ["QuickOverviewDetailTitleText"] = "内存占用排行",
            ["QuickOverviewDetailSummaryText"] = "11.8 / 15.9 GiB",
        };
        for (var i = 0; i < Math.Min(sourceTexts.Length, controls.Length); i++)
        {
            var binding = sourceTexts[i].Attribute("Text")?.Value ?? string.Empty;
            var cat = Regex.Match(binding, @"^\{Binding Text\[(.+)\]\}$");
            var prop = Regex.Match(binding, @"^\{Binding (\w+)\}$");
            controls[i].Text = cat.Success ? text.Get(cat.Groups[1].Value)
                : prop.Success ? fixture.GetValueOrDefault(prop.Groups[1].Value, "--")
                : binding;
        }
        var rings = window.GetLogicalDescendants().OfType<MetricRingGauge>().ToArray();
        var vals = new[] { 38d, 62d, 74d, 21d };
        for (var i = 0; i < Math.Min(rings.Length, vals.Length); i++) rings[i].Value = vals[i];
        foreach (var meter in window.GetLogicalDescendants().OfType<TemperatureMeter>())
        {
            meter.Value = 61;
            meter.IsValueAvailable = true;
        }
        foreach (var meter in window.GetLogicalDescendants().OfType<MetricScaleMeter>())
        {
            meter.Value = meter.Maximum * 0.58;
            meter.IsValueAvailable = true;
        }
        foreach (var canvas in window.GetLogicalDescendants().OfType<Canvas>())
        {
            var series = canvas.Children.OfType<GapAwarePolyline>().ToArray();
            for (var s = 0; s < series.Length; s++)
            {
                series[s].Points = Enumerable.Range(0, 60)
                    .Select(i => new Point(i * 600d / 59, 100 - (s * 18) - Math.Sin(i * 0.25 + s) * 18))
                    .ToArray();
            }
        }
        // Highlight CPU card to inspect active card look in every theme!
        var cpuCard = window.GetLogicalDescendants().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("quickCard"));
        cpuCard?.Classes.Add("activeCpu");

        window.Show();
        Dispatcher.UIThread.RunJobs();
        foreach (var ctrl in window.GetLogicalDescendants().OfType<Control>()) ctrl.InvalidateVisual();
        Dispatcher.UIThread.RunJobs();

        var path = Path.Combine(output, $"quick-{themeId}.png");
        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame.");
        frame.Save(path, new PngBitmapEncoderOptions());
        window.Close();
        return path;
    }

    internal static string RenderTaskbarOverview(string repository, string output, string themeId)
    {
        ThemePackCatalog.Apply(themeId);
        var window = new TaskbarOverviewWindow { Width = 374, Height = 462 };
        var text = new UiTextCatalog();
        text.SetLanguage(UiLanguage.Chinese);
        var source = XDocument.Load(Path.Combine(repository, "src", "HardwareDashboard.UI", "Views", "TaskbarOverviewWindow.axaml"));
        var sourceTexts = source.Descendants()
            .Where(n => n.Name.LocalName == "TextBlock" && !n.Ancestors().Any(p => p.Name.LocalName == "DataTemplate"))
            .ToArray();
        var controls = window.GetLogicalDescendants().OfType<TextBlock>().ToArray();
        var fixture = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["QuickOverviewLastSampleText"] = "更新 11:30:05",
            ["CpuGaugeValueText"] = "28%", ["QuickOverviewCpuTemperatureText"] = "56°C", ["CpuClockText"] = "3.92 GHz",
            ["GpuGaugeValueText"] = "45%", ["GpuTemperatureText"] = "51°C", ["GpuPowerText"] = "62 W",
            ["MemoryUsageText"] = "64%", ["MemoryCapacityUsageText"] = "10.2 / 15.9 GiB",
            ["StorageActiveText"] = "12%", ["TaskbarStorageCompactText"] = "↓ 185 MB/s · ↑ 24 MB/s",
            ["TaskbarNetworkLabelText"] = "网络", ["TaskbarNetworkCompactText"] = "↓ 4.2 MB/s · ↑ 320 KB/s",
            ["OverviewThermalHotspotText"] = "CPU 封装 56°C · 余量 34°C",
            ["QuickOverviewAlertStateText"] = "正常",
            ["NotificationPauseToggleText"] = "暂停通知",
            ["TaskbarAcknowledgeAlertsText"] = "当前无活动告警",
            ["OverviewOsScaleText"] = "346 进程 · 5,843 线程 · 163K 句柄",
            ["SystemUptimeText"] = "03小时 42分钟",
        };
        for (var i = 0; i < Math.Min(sourceTexts.Length, controls.Length); i++)
        {
            var binding = sourceTexts[i].Attribute("Text")?.Value ?? string.Empty;
            var cat = Regex.Match(binding, @"^\{Binding Text\[(.+)\]\}$");
            var prop = Regex.Match(binding, @"^\{Binding (\w+)\}$");
            controls[i].Text = cat.Success ? text.Get(cat.Groups[1].Value)
                : prop.Success ? fixture.GetValueOrDefault(prop.Groups[1].Value, "--")
                : binding;
        }
        var sourceButtons = source.Descendants()
            .Where(n => n.Name.LocalName == "Button" && !n.Ancestors().Any(p => p.Name.LocalName == "DataTemplate"))
            .ToArray();
        var buttons = window.GetLogicalDescendants().OfType<Button>().ToArray();
        for (var i = 0; i < Math.Min(sourceButtons.Length, buttons.Length); i++)
        {
            var contentAttr = sourceButtons[i].Attribute("Content")?.Value ?? string.Empty;
            var cat = Regex.Match(contentAttr, @"^\{Binding Text\[(.+)\]\}$");
            if (cat.Success) buttons[i].Content = text.Get(cat.Groups[1].Value);
        }
        window.Show();
        Dispatcher.UIThread.RunJobs();
        foreach (var ctrl in window.GetLogicalDescendants().OfType<Control>()) ctrl.InvalidateVisual();
        Dispatcher.UIThread.RunJobs();

        var path = Path.Combine(output, $"taskbar-{themeId}.png");
        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame.");
        frame.Save(path, new PngBitmapEncoderOptions());
        window.Close();
        return path;
    }

    private static void ApplyOverviewFixture(MainWindow window, OverviewPage page, string repository)
    {
        var text = new UiTextCatalog();
        text.SetLanguage(UiLanguage.Chinese);
        var fixture = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["CpuUsageText"] = "38.2%", ["CpuGaugeNumberText"] = "38", ["CpuGaugeUnitText"] = "%",
            ["GpuUsageText"] = "62.4%", ["GpuGaugeNumberText"] = "62", ["GpuGaugeUnitText"] = "%",
            ["MemoryUsageText"] = "74%", ["MemoryGaugeNumberText"] = "74", ["MemoryGaugeUnitText"] = "%",
            ["StorageActiveText"] = "21%", ["StorageGaugeNumberText"] = "21", ["StorageGaugeUnitText"] = "%",
            ["CpuTemperatureText"] = "61°C", ["CpuPowerText"] = "42 W", ["CpuClockText"] = "4.45 GHz",
            ["CpuCoreLoadText"] = "38%", ["CpuCoolingFanRpmText"] = "1820 RPM",
            ["GpuTemperatureText"] = "56°C", ["GpuPowerText"] = "98 W", ["GpuClockText"] = "2.18 GHz",
            ["GpuFanRpmOnlyText"] = "1940 RPM", ["GpuMemoryCompactText"] = "4.2 / 12.0 GiB",
            ["MemoryUsedBytesText"] = "11.8 GiB", ["MemoryCapacityUsageText"] = "11.8 / 15.9 GiB",
            ["MemoryCommittedText"] = "15.2 / 31.4 GiB", ["MemoryCachedText"] = "3.4 GiB",
            ["MemoryTemperatureText"] = "43°C", ["MemoryConfiguredDataRateText"] = "3.2 GT/s",
            ["StorageReadText"] = "285.4 MB/s", ["StorageWriteText"] = "94.2 MB/s",
            ["StorageResponseTimeText"] = "1.8 ms", ["StorageQueueLengthText"] = "0.24",
            ["StorageScopeText"] = "2 块物理盘", ["StorageTemperatureText"] = "44°C",
            ["NetworkReceiveText"] = "18.4 MB/s", ["NetworkTransmitText"] = "2.1 MB/s",
            ["OverviewMeasuredPowerBreakdownText"] = "CPU 42 W · GPU 98 W",
            ["OverviewDiskChartHeaderDetailText"] = "↓ 285.4 MB/s · ↑ 94.2 MB/s · 1.8 ms · Q 0.24",
            ["OverviewFocusSensorsHeadingText"] = "自动焦点传感器",
            ["HeaderProbeSummaryText"] = "6 正常 · 1 受限",
            ["OverviewThermalHotspotText"] = "CPU 封装 61°C · 余量 29°C",
            ["OverviewSystemDriveSummaryText"] = "23.0% · 可用 54.7 GiB",
            ["QuickOverviewAlertStateText"] = "正常",
            ["OverviewOsScaleText"] = "346 进程 · 5,843 线程 · 163K 句柄",
            ["OverviewActiveNetworkLinkText"] = "以太网 · 2.5 Gbps",
            ["OverviewTelemetryAgentBadgeText"] = "CPU 61°C · GPU 56°C",
            ["StorageTrendScaleText"] = "峰值 320 MB/s", ["NetworkTrendScaleText"] = "峰值 24 MB/s",
            ["OverviewSamplingFooterText"] = "采样正常 · 周期 0.5 s · 缓存 120 帧",
            ["OverviewPersistenceBadgeText"] = "自动保留 30 天",
            ["SystemUptimeText"] = "03小时 42分钟", ["SessionUptimeText"] = "本次 01小时 15分钟",
            ["HistoryStartLabelText"] = "-01:00",
        };
        var source = XDocument.Load(Path.Combine(repository, "src", "HardwareDashboard.UI", "Views", "Pages", "OverviewPage.axaml"));
        var sourceTexts = source.Descendants()
            .Where(e => e.Name.LocalName == "TextBlock" && !e.Ancestors().Any(p => p.Name.LocalName == "DataTemplate"))
            .ToArray();
        var controls = page.GetLogicalDescendants().OfType<TextBlock>().ToArray();
        for (var i = 0; i < Math.Min(sourceTexts.Length, controls.Length); i++)
        {
            var binding = sourceTexts[i].Attribute("Text")?.Value ?? string.Empty;
            var cat = Regex.Match(binding, @"^\{Binding Text\[(.+)\]\}$");
            var prop = Regex.Match(binding, @"^\{Binding (\w+)\}$");
            controls[i].Text = cat.Success ? text.Get(cat.Groups[1].Value)
                : prop.Success ? fixture.GetValueOrDefault(prop.Groups[1].Value, "--") : binding;
        }
        var items = page.GetLogicalDescendants().OfType<ItemsControl>().Where(c => c is not ComboBox).ToArray();
        if (items.Length >= 1)
        {
            items[0].ItemsSource = new[]
            {
                new OverviewFocusItemViewModel("系统盘可用空间", "23.0% · 可用 54.7 GiB", "空间充足", false, false),
                new OverviewFocusItemViewModel("当前最高热源", "CPU 封装 61°C · 余量 29°C", "参考预警 90°C · 临界 100°C", false, false),
                new OverviewFocusItemViewModel("整机已测功耗", "CPU 42 W · GPU 98 W", "GPU 风扇 1940 RPM", false, false),
            };
        }
        if (items.Length >= 2) items[1].IsVisible = false;
        var gauges = page.GetLogicalDescendants().OfType<Grid>().Where(g => g.Classes.Contains("metric-gauge")).ToArray();
        var vals = new[] { 38d, 62d, 74d, 21d };
        for (var i = 0; i < Math.Min(gauges.Length, vals.Length); i++)
            gauges[i].Children.OfType<MetricRingGauge>().Single().Value = vals[i];
        foreach (var m in page.GetLogicalDescendants().OfType<TemperatureMeter>()) { m.Value = 61; m.IsValueAvailable = true; }
        foreach (var m in page.GetLogicalDescendants().OfType<MetricScaleMeter>()) { m.Value = m.Maximum * 0.58; m.IsValueAvailable = true; }
        var combo = page.GetLogicalDescendants().OfType<ComboBox>().FirstOrDefault();
        if (combo is not null) { combo.ItemsSource = new[] { "1 分钟", "5 分钟", "10 分钟" }; combo.SelectedIndex = 0; }
        foreach (var b in page.GetLogicalDescendants().OfType<Button>()) b.Command = new RelayCommand(static () => { });
        foreach (var canvas in page.GetLogicalDescendants().OfType<Canvas>())
        {
            foreach (var child in canvas.Children.Where(c => c is not GapAwarePolyline)) child.IsVisible = false;
            var series = canvas.Children.OfType<GapAwarePolyline>().ToArray();
            for (var s = 0; s < series.Length; s++)
            {
                series[s].Points = Enumerable.Range(0, 60)
                    .Select(i => new Point(i * 1000d / 59, canvas.Height * (0.28 + s * 0.16) + Math.Sin(i * 0.28 + s) * canvas.Height * 0.12))
                    .ToArray();
            }
        }
        window.FindControl<TextBlock>("PageTitle")!.Text = "系统总览";
        window.FindControl<TextBlock>("PageDescription")!.IsVisible = false;
        window.FindControl<StackPanel>("PageHeaderMetadata")!.IsVisible = false;
    }

    private static void BuildSheet(List<(string Id, string File)> items, string outPath, int cellW, int cellH, int cols)
    {
        var pad = 16;
        var labelH = 28;
        var rows = (int)Math.Ceiling(items.Count / (double)cols);
        var width = pad + cols * (cellW + pad);
        var height = pad + rows * (cellH + labelH + pad);
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        var canvas = surface.Canvas;
        canvas.Clear(new SKColor(18, 22, 28));
        using var textPaint = new SKPaint { Color = SKColors.White, IsAntialias = true };
        using var font = new SKFont(SKTypeface.Default, 16);
        using var borderPaint = new SKPaint { Color = new SKColor(65, 80, 98), Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f };

        for (var i = 0; i < items.Count; i++)
        {
            var col = i % cols;
            var row = i / cols;
            var x = pad + col * (cellW + pad);
            var y = pad + row * (cellH + labelH + pad);
            var pack = ThemePackCatalog.Get(items[i].Id);
            canvas.DrawText($"{pack.Id}  ({pack.NameEn} / {pack.TagEn})", x + 4, y + 19, font, textPaint);
            using var img = SKImage.FromEncodedData(items[i].File);
            if (img is not null)
            {
                var dest = new SKRect(x, y + labelH, x + cellW, y + labelH + cellH);
                canvas.DrawImage(img, dest);
                canvas.DrawRect(dest, borderPaint);
            }
        }
        using var snap = surface.Snapshot();
        using var data = snap.Encode(SKEncodedImageFormat.Png, 95);
        using var fs = File.OpenWrite(outPath);
        data.SaveTo(fs);
    }
}

file static class LogicalExtensions
{
    public static bool AncestorsIncludeDataTemplate(this Control control)
    {
        var cur = control.Parent;
        while (cur is not null)
        {
            if (cur is ItemsControl ic && ic.ItemTemplate is not null && !ReferenceEquals(cur, control))
            {
                if (cur is not ComboBox) return true;
            }
            cur = cur.Parent;
        }
        return false;
    }
}
