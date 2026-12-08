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
        var names = new[] { "PerformancePage", "ThermalPage", "HardwarePage", "SensorsPage", "CapabilitiesPage", "HistoryAlertsPage", "SettingsPage" };
        foreach (var name in names)
        {
            foreach (var english in new[] { false, true })
            {
                foreach (var (width, height) in sizes)
                {
                    var caseName = $"{name}-{width}x{height}-{(english ? "en" : "zh")}";
                    var window = new MainWindow { WindowPlacementStore = new WindowPlacementStore(Path.Combine(output, "state", caseName + ".json")) };
                    var pages = window.GetLogicalDescendants().OfType<UserControl>().Where(control => control.GetType().Namespace == typeof(OverviewPage).Namespace).ToArray();
                    var page = pages.Single(control => control.GetType().Name == name);
                    foreach (var candidate in pages)
                    {
                        candidate.IsVisible = candidate == page;
                    }

                    var source = XDocument.Load(Path.Combine(repository, "src", "HardwareDashboard.UI", "Views", "Pages", name + ".axaml"));
                    ApplyFixture(window, page, source, repository, english);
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
                    if (page is ThermalPage)
                    {
                        page.FindControl<Expander>("FanCurveSimulationPanel")!.IsExpanded = true;
                    }
                    else if (page is SettingsPage)
                    {
                        page.FindControl<Border>("DiagnosticReportPreviewPanel")!.IsVisible = true;
                    }
                    Dispatcher.UIThread.RunJobs();
                    var errors = Inspect(page).ToList();
                    if (page is PerformancePage or ThermalPage)
                    {
                        var summary = page.FindControl<HardwareDashboard.UI.Controls.AdaptiveMetricsPanel>(
                            page is PerformancePage ? "PerformanceSummary" : "ThermalSummary")!;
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
                    if (name is "SettingsPage" or "SensorsPage" or "CapabilitiesPage" or "HardwarePage" or "HistoryAlertsPage" &&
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
                    if (Math.Abs(title.TranslatePoint(default, window)!.Value.X - description.TranslatePoint(default, window)!.Value.X) > 0.5)
                    {
                        errors.Add("Page title and description are not aligned.");
                    }

                    var scroll = page.GetVisualAncestors().OfType<ScrollViewer>().First();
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
        .Where(element => element.Name.LocalName == tag && !element.Ancestors().Any(parent => parent.Name.LocalName == "DataTemplate")).ToArray();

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
            ["LocalArchitectureText"] = "X64 / 64-BIT",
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
                static ancestor => ancestor.GetType().Name == "GameHudView"))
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
            var tooltip = sourceTexts[index].Attributes().FirstOrDefault(attribute => attribute.Name.LocalName == "ToolTip.Tip");
            if (tooltip != null)
            {
                ToolTip.SetTip(texts[index], Resolve(tooltip.Value));
            }

            if (sourceTexts[index].Attribute("IsVisible")?.Value == "{Binding HasNoVisibleSensors}")
            {
                texts[index].IsVisible = false;
            }
        }

        var sourceButtons = StaticElements(source, "Button");
        // CheckBox derives from Button: do not shift every later command caption.
        var buttons = page.GetLogicalDescendants().OfType<Button>().Where(button => button.GetType() == typeof(Button)).ToArray();
        if (sourceButtons.Length != buttons.Length)
        {
            throw new InvalidOperationException("Static button fixture mapping mismatch.");
        }
        for (var index = 0; index < sourceButtons.Length; index++)
        {
            buttons[index].Content = Resolve(sourceButtons[index].Attribute("Content")?.Value);
            buttons[index].Command = new RelayCommand(static () => { });
        }

        var sourceChecks = StaticElements(source, "CheckBox");
        var checks = page.GetLogicalDescendants().OfType<CheckBox>().ToArray();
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

        window.FindControl<TextBlock>("PageTitle")!.Text = catalogue.Get(titleKey);
        window.FindControl<TextBlock>("PageDescription")!.Text = english ? "LAYOUT TEST FIXTURE · Not live hardware data." : "排版测试样本 · 以下不是实时硬件数据。";
        window.FindControl<StackPanel>("PageHeaderMetadata")!.IsVisible = true;
        var metadata = window.FindControl<StackPanel>("PageHeaderMetadata")!.Children.OfType<TextBlock>().ToArray();
        metadata[0].Text = values["LocalMachineText"];
        metadata[1].Text = values["LocalOperatingSystemText"];
        metadata[2].Text = values["LocalInventoryCapturedText"];
    }

    private static void PopulateRows(UserControl page, XDocument source, bool english)
    {
        var fixtures = SensorFixtures();
        var elements = source.Descendants().Where(element => element.Attribute("ItemsSource") != null && !element.Ancestors().Any(parent => parent.Name.LocalName == "DataTemplate")).ToArray();
        // Logical descendants include controls hosted in collapsed expanders, while
        // visual descendants do not. Source mapping must remain stable regardless of
        // a review page's default disclosure state.
        var controls = page.GetLogicalDescendants().OfType<ItemsControl>().ToArray();
        if (elements.Length != controls.Length)
        {
            throw new InvalidOperationException("Items fixture mapping mismatch.");
        }

        for (var index = 0; index < controls.Length; index++)
        {
            controls[index].ItemsSource = elements[index].Attribute("ItemsSource")!.Value switch
            {
                "{Binding SensorDeviceOptions}" => new[] { "All", "CPU", "GPU", "Storage", "Cooling" },
                "{Binding SensorQualityOptions}" => new[] { "All", "Good", "Estimated", "Stale", "Unavailable", "Error" },
                "{Binding SensorProviderOptions}" => new[] { "LHM-RUNTIME", "RUNTIME-SYSTEM" },
                "{Binding VisibleSensorReadings}" => fixtures,
                "{Binding SensorDisplayGroups}" => fixtures.GroupBy(sensor => sensor.DeviceKind).Select(group => new SensorDisplayGroup(group.Key, group.ToArray())).ToArray(),
                "{Binding FavoriteSensorReadings}" => fixtures.Take(3).ToArray(),
                "{Binding LocalFixedDrives}" => new[] { new SystemDriveItemViewModel("C:\\ Windows / Local layout fixture", "999.9 GiB", "500.0 GiB available"), new SystemDriveItemViewModel("D:\\ Local layout fixture", "4.0 TiB", "2.0 TiB available") },
                "{Binding LocalNetworkAdapters}" => new[] { new SystemNetworkItemViewModel("Intel Ethernet Connection I219-V / long adapter name fixture", "UP / ETHERNET", "10.0 Gbps") },
                "{Binding LocalHardwareGroups}" => HardwareGroupFixtures(english),
                "{Binding OtherHardwareGroups}" => HardwareGroupFixtures(english).Skip(1).ToArray(),
                "{Binding SelectedHardwareGroup.Items}" => HardwareGroupFixtures(english)[0].Items,
                "{Binding HardwareDevices}" => new[] { new HardwareDeviceItemViewModel("CPU", "Intel Core i9-14900K 24-Core Processor", "Intel / 14900K", "INVENTORY · TELEMETRY · TEMPERATURE · UTILIZATION · CLOCK · POWER", "/intelcpu/0/layout-fixture"), new HardwareDeviceItemViewModel("STORAGE", "Samsung SSD 990 PRO 4TB / long hardware name fixture", "Samsung / SSD 990 PRO", "INVENTORY · TEMPERATURE · UTILIZATION", "/storage/0/layout-fixture") },
                "{Binding RecentAlertEventsView}" => new[] { new AlertEventItemViewModel("12:34:56", "CRITICAL", "Layout fixture: temperature is above the critical threshold; missing fan telemetry must not be represented as zero RPM."), new AlertEventItemViewModel("12:34:57", "WARNING", "Layout fixture: stale provider reading; recovery requires fresh samples.") },
                "{Binding GameHudProfileNames}" => new[] { "ExampleGame-Win64-Shipping", "AnotherGame" },
                "{Binding PersistentHistorySensors}" => new[] { new PersistentHistorySensorItemViewModel("fixture/temp", "CPU Package Temperature", "CPU Package Temperature", "CPU", SensorUnit.Celsius, "°C", DateTimeOffset.UtcNow) },
                "{Binding FanCurvePreview.Points}" => new FanCurvePreviewModel().Points,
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

    private static SensorReadingItemViewModel[] SensorFixtures()
    {
        var device = new HardwareDevice("fixture/cpu", "librehardwaremonitor", "Intel Core i9-14900K / long device name layout fixture", HardwareDeviceKind.Cpu, HardwareCapability.Telemetry);
        var types = new[] { SensorUnit.Celsius, SensorUnit.Byte, SensorUnit.BytePerSecond, SensorUnit.RevolutionsPerMinute, SensorUnit.Watt, SensorUnit.Percent };
        return types.Select((unit, index) =>
        {
            var quality = index == 4 ? SensorQuality.Unavailable : index == 5 ? SensorQuality.Stale : index == 3 ? SensorQuality.Estimated : SensorQuality.Good;
            var kind = unit switch { SensorUnit.Byte => SensorKind.DataSize, SensorUnit.BytePerSecond => SensorKind.DataRate, SensorUnit.RevolutionsPerMinute => SensorKind.FanSpeed, SensorUnit.Watt => SensorKind.Power, SensorUnit.Percent => SensorKind.Utilization, _ => SensorKind.Temperature };
            var descriptor = new SensorDescriptor($"fixture/cpu/sensor/{index}/long-source-identifier", device.Id, "CPU Package / long original sensor name", kind, unit);
            var reading = new SensorReading(descriptor.Id, quality == SensorQuality.Unavailable ? null : index is 1 or 2 ? 999_999_999_999 : 999.9, quality, DateTimeOffset.UtcNow);
            return SensorReadingItemViewModel.From(descriptor, reading, device, index < 3, "排版样本 / Long sensor alias fixture");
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
