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
using HardwareDashboard.Application.FanControl;
using HardwareDashboard.UI.Services;
using HardwareDashboard.UI.ViewModels;
using HardwareDashboard.UI.Views;
using HardwareDashboard.UI.Views.Pages;
using Path = System.IO.Path;

internal static class FanControlLayoutAudit
{
    public static bool Run(string repository, string output)
    {
        var failures = new List<string>();
        var results = new List<object>();
        foreach (var english in new[] { false, true })
        foreach (var width in new[] { 1080, 1440 })
        {
            var name = $"fan-control-{width}-{(english ? "en" : "zh")}";
            var window = new MainWindow { Width = width, Height = 900,
                WindowPlacementStore = new WindowPlacementStore(Path.Combine(output, "state", name + ".json")) };
            window.ShowPage("Thermal");
            var pages = window.GetLogicalDescendants().OfType<UserControl>().Where(c => c.GetType().Namespace == typeof(ThermalPage).Namespace).ToArray();
            foreach (var page in pages) page.IsVisible = page is ThermalPage;
            var thermal = pages.OfType<ThermalPage>().Single();
            thermal.FindControl<Border>("ThermalZonesSurface")!.IsVisible = false;
            thermal.FindControl<Grid>("ThermalTrendsSurface")!.IsVisible = false;
            var panel = thermal.FindControl<FanControlPanel>("FanControlSurface")!;
            panel.IsVisible = true;
            var catalogue = new UiTextCatalog(); catalogue.SetLanguage(english ? UiLanguage.English : UiLanguage.Chinese);
            var source = XDocument.Load(Path.Combine(repository, "src/HardwareDashboard.UI/Views/FanControlPanel.axaml"));
            var sourceTexts = source.Descendants().Where(e => e.Name.LocalName == "TextBlock" && !e.Ancestors().Any(a => a.Name.LocalName == "DataTemplate")).ToArray();
            var texts = panel.GetLogicalDescendants().OfType<TextBlock>().ToArray();
            string Resolve(string value)
            {
                var match = Regex.Match(value, @"^\{Binding Text\[(.+)\]\}$");
                return match.Success ? catalogue.Get(match.Groups[1].Value) : value;
            }
            for (var i = 0; i < sourceTexts.Length; i++) texts[i].Text = Resolve(sourceTexts[i].Attribute("Text")?.Value ?? "");
            var sourceButtons = source.Descendants().Where(e => e.Name.LocalName == "Button").ToArray();
            var buttons = panel.GetLogicalDescendants().OfType<Button>().ToArray();
            for (var i = 0; i < Math.Min(sourceButtons.Length, buttons.Length); i++) buttons[i].Content = Resolve(sourceButtons[i].Attribute("Content")?.Value ?? "");
            var checkBox = panel.GetLogicalDescendants().OfType<CheckBox>().FirstOrDefault();
            var sourceCheck = source.Descendants().FirstOrDefault(e => e.Name.LocalName == "CheckBox");
            if (checkBox is not null && sourceCheck is not null) checkBox.Content = Resolve(sourceCheck.Attribute("Content")?.Value ?? "");
            panel.FindControl<TextBlock>("FanControlStatus")!.Text = english ? "LAYOUT TEST FIXTURE — Not live readings or a control command." : "排版测试样本：以下并非实测读数或控制命令。";
            panel.FindControl<TextBlock>("FanControlStepGuide")!.Text = english ? "Step 2/3 — Select a writable channel and click Validate." : "步骤 2/3 — 已检测到可控风扇通道，选中后点击“验证安全控制”。";
            panel.FindControl<TextBlock>("FanControlDeviceInfo")!.Text = "Fixture Machine / BIOS 1.00 · FP A1B2C3D4E5F6";
            panel.FindControl<TextBlock>("FanSelectedDetail")!.Text = "NVAPI / Automatic / 40–100%\nLayout fixture · validation required";
            panel.FindControl<ListBox>("FanChannelList")!.ItemsSource = new[] {
                new FanControlChannelItem(new FanChannel("fixture/gpu", "GPU FAN 1", "NVIDIA GeForce / Long adapter name layout fixture", "NVAPI", 50, 1280, 40, 40, 100, true, false, "Fixture", Tier: FanControlTier.PwmControl)),
                new FanControlChannelItem(new FanChannel("fixture/board", "Fan #1", "ITE / fixture", "LHM", 50, 1800, null, 40, 100, false, false, "Fixture", Tier: FanControlTier.ReadOnly)),
                new FanControlChannelItem(new FanChannel("fixture/profile", "System Power & Thermal Mode", "Windows OS", "Windows powercfg", null, null, null, 0, 100, true, true, "Fixture", Mode: "Balanced", Tier: FanControlTier.ThermalProfile, SupportedModes: ["Quiet", "Balanced", "Performance"])),
            };
            panel.FindControl<Border>("ThermalProfilePanel")!.IsVisible = true;
            var preview = new FanCurvePreviewModel();
            panel.FindControl<StackPanel>("FanCurveEditor")!.IsVisible = true;
            panel.FindControl<ItemsControl>("FanCurvePoints")!.ItemsSource = preview.Points;
            panel.FindControl<HardwareDashboard.UI.Controls.GapAwarePolyline>("FanCurvePlot")!.Points = preview.Plot;
            window.FindControl<TextBlock>("PageTitle")!.Text = catalogue.Get("FanControlTitle");
            window.FindControl<TextBlock>("PageDescription")!.Text = "LAYOUT FIXTURE / NOT LIVE";
            window.FindControl<StackPanel>("PageHeaderMetadata")!.IsVisible = false;
            window.Show(); Dispatcher.UIThread.RunJobs();
            var errors = new List<string>();
            foreach (var text in panel.GetVisualDescendants().OfType<TextBlock>().Where(t => !string.IsNullOrWhiteSpace(t.Text) && t.GetVisualAncestors().All(a => a.IsVisible)))
            {
                if (text.TextTrimming == TextTrimming.None && (text.Bounds.Width + 1 < text.TextLayout.Width || text.Bounds.Height + 1 < text.TextLayout.Height))
                    errors.Add($"Clipped: {text.Text}");
            }
            using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No fan layout frame.");
            frame.Save(Path.Combine(output, name + ".png"), new PngBitmapEncoderOptions());
            results.Add(new { name, errors }); failures.AddRange(errors.Select(e => name + ": " + e));
            window.Close();
        }
        File.WriteAllText(Path.Combine(output, "fan-control-report.json"), JsonSerializer.Serialize(new { passed = failures.Count == 0, results, failures }));
        foreach (var error in failures) Console.WriteLine(error);
        Console.WriteLine($"Fan control: {results.Count} cases, {failures.Count} failures.");
        return failures.Count == 0;
    }
}
