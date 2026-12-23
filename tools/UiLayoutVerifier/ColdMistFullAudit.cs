using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using HardwareDashboard.UI.Services;
using HardwareDashboard.UI.ViewModels;
using HardwareDashboard.UI.Views;
using HardwareDashboard.UI.Views.Pages;
using Path = System.IO.Path;

internal static class ColdMistFullAudit
{
    public static void Run(string repository, string output, string themeId)
    {
        Directory.CreateDirectory(output);
        ThemePackCatalog.Apply(themeId);

        // 1. All secondary pages (Performance, Thermal, ThermalTrends, Hardware, Sensors,
        //    Capabilities, HistoryAlerts, SettingsGeneral, SettingsEnvironment, SettingsAbout)
        PageLayoutAudit.Run(repository, output, [(1440, 900)]);

        // 2. FanControl panel
        FanControlLayoutAudit.Run(repository, output);

        // 3. Overview, Settings (with extra tabs!), QuickOverview, TaskbarOverview via ThemeVisualAudit logic
        var themesBackup = themeId;
        ThemeVisualAudit.RenderOverview(repository, output, themesBackup);
        ThemeVisualAudit.RenderQuickOverview(repository, output, themesBackup);
        ThemeVisualAudit.RenderTaskbarOverview(repository, output, themesBackup);
        RenderOverviewSettingsQuickTaskbar(repository, output, themesBackup);

        // 4. MinimizeToTrayPromptWindow
        ThemePackCatalog.Apply(themeId);
        var prompt = new MinimizeToTrayPromptWindow(new UiTextCatalog());
        prompt.Show();
        Dispatcher.UIThread.RunJobs();
        using (var frame = prompt.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame."))
        {
            frame.Save(Path.Combine(output, "MinimizeToTrayPrompt.png"), new PngBitmapEncoderOptions());
        }
        prompt.Close();

        Console.WriteLine($"Full page audit complete for {themeId} -> {output}");
    }

    private static void RenderOverviewSettingsQuickTaskbar(string repository, string output, string themeId)
    {
        ThemePackCatalog.Apply(themeId);

        // Capture Settings Sampling / QuickOverview / GameHud tabs too
        foreach (var tabName in new[] { "Sampling", "QuickOverview", "GameHud" })
        {
            var window = new MainWindow
            {
                WindowPlacementStore = new WindowPlacementStore(Path.Combine(output, "state", $"settings-{tabName}.json")),
                Width = 1440,
                Height = 900,
            };
            window.ShowPage("Settings");
            var page = window.GetLogicalDescendants().OfType<SettingsPage>().Single();
            page.FindControl<Border>("SettingsGeneralPanel")!.IsVisible = false;
            page.FindControl<Border>("SettingsSamplingPanel")!.IsVisible = tabName == "Sampling";
            page.FindControl<Border>("SettingsQuickOverviewPanel")!.IsVisible = tabName == "QuickOverview";
            page.FindControl<Border>("SettingsGameHudPanel")!.IsVisible = tabName == "GameHud";
            page.FindControl<Border>("SettingsEnvironmentPanel")!.IsVisible = false;
            page.FindControl<Border>("SettingsAboutPanel")!.IsVisible = false;
            ThemePackCatalog.Apply(themeId);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame.");
            frame.Save(Path.Combine(output, $"Settings-{tabName}.png"), new PngBitmapEncoderOptions());
            window.RequestExplicitClose();
        }

        // Capture Performance GPU / Memory / IO tabs
        foreach (var perfTab in new[] { "Gpu", "Memory", "Io" })
        {
            var window = new MainWindow
            {
                WindowPlacementStore = new WindowPlacementStore(Path.Combine(output, "state", $"perf-{perfTab}.json")),
                Width = 1440,
                Height = 900,
            };
            window.ShowPage("Performance");
            var page = window.GetLogicalDescendants().OfType<PerformancePage>().Single();
            page.FindControl<HardwareDashboard.UI.Controls.ResponsiveOverviewPanel>("PerformanceTabCpuPanel")!.IsVisible = false;
            page.FindControl<HardwareDashboard.UI.Controls.ResponsiveOverviewPanel>("PerformanceTabGpuPanel")!.IsVisible = perfTab == "Gpu";
            page.FindControl<HardwareDashboard.UI.Controls.ResponsiveOverviewPanel>("PerformanceTabMemoryPanel")!.IsVisible = perfTab == "Memory";
            page.FindControl<HardwareDashboard.UI.Controls.ResponsiveOverviewPanel>("PerformanceTabIoPanel")!.IsVisible = perfTab == "Io";
            ThemePackCatalog.Apply(themeId);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame.");
            frame.Save(Path.Combine(output, $"Performance-{perfTab}.png"), new PngBitmapEncoderOptions());
            window.RequestExplicitClose();
        }
    }
}
