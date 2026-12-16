using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using HardwareDashboard.Domain;
using HardwareDashboard.TestSupport;
using HardwareDashboard.UI.Services;
using HardwareDashboard.UI.Views;
using HardwareDashboard.UI.Views.Pages;
using HardwareDashboard.Contracts;

internal static class SensorRefreshMemoryAudit
{
    public static void Verify(string output, bool forceRebuild = false)
    {
        var vm = PresentationViewModelFixture.Create();
        var page = new SensorsPage();
        var window = new Window { Content = page, DataContext = vm, Width = 1440, Height = 900 };
        var device = new HardwareDevice("audit/cpu", "audit", "Stress CPU", HardwareDeviceKind.Cpu, HardwareCapability.Telemetry);
        var descriptors = Enumerable.Range(0, 173).Select(i => new SensorDescriptor(
            $"audit/sensor/{i}", device.Id, $"Core #{i}", SensorKind.Utilization, SensorUnit.Percent)).ToArray();
        window.Show();
        void Refresh(int iteration)
        {
            var at = DateTimeOffset.UnixEpoch.AddDays(1).AddSeconds(iteration);
            var snapshot = new HardwareSnapshot(iteration, at, [device], descriptors,
                descriptors.Select(s => new SensorReading(s.Id, iteration % 100, SensorQuality.Good, at)),
                [new ProviderStatus("audit", "Audit fixture", ProviderHealth.Healthy)]);
            PresentationViewModelFixture.Invoke(vm, "UpdateSensorReadings", snapshot);
            if (forceRebuild)
            {
                vm.AllSensorReadings = descriptors.Select((sensor, i) => HardwareDashboard.UI.ViewModels.SensorReadingItemViewModel.From(
                    sensor, snapshot.Readings[i], device)).ToArray();
                PresentationViewModelFixture.Invoke(vm, "UpdateSensorFilter");
            }
            Dispatcher.UIThread.RunJobs();
            using var frame = window.CaptureRenderedFrame();
        }
        Refresh(0);
        var row = page.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "Core #0");
        var rows = vm.AllSensorReadings;
        var groups = vm.SensorDisplayGroups;
        var groupItems = groups[0].Items;
        var before = RetainedBytes();
        for (var iteration = 1; iteration <= 120; iteration++)
        {
            Refresh(iteration);
            if (!ReferenceEquals(rows, vm.AllSensorReadings) || !ReferenceEquals(groups, vm.SensorDisplayGroups) ||
                !ReferenceEquals(groupItems, groups[0].Items) ||
                !ReferenceEquals(row, page.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "Core #0")))
                throw new InvalidOperationException("A reading-only refresh rebuilt the sensor row, group, or visual.");
        }
        var growth = RetainedBytes() - before;
        window.Close();
        var passed = growth < 16L * 1024 * 1024;
        File.WriteAllText(Path.Combine(output, "sensor-refresh-memory-report.json"), JsonSerializer.Serialize(new
        {
            passed, sensors = descriptors.Length, iterations = 120, stableRowsAndVisuals = true,
            managedGrowthBytes = growth, budgetBytes = 16L * 1024 * 1024,
        }));
        if (!passed) throw new InvalidOperationException($"Steady sensor refresh retained {growth} bytes.");

        var main = new MainWindow { WindowPlacementStore = new WindowPlacementStore(Path.Combine(output, "state", "restore-regression.json")) };
        main.WindowState = WindowState.Maximized;
        main.WindowState = WindowState.Minimized;
        main.ShowFromTray();
        if (main.WindowState != WindowState.Maximized) throw new InvalidOperationException("Restoring from the tray lost the maximized state.");
        main.WindowState = WindowState.Normal;
        main.WindowState = WindowState.Minimized;
        main.ShowFromTray();
        if (main.WindowState != WindowState.Normal) throw new InvalidOperationException("Restoring from the tray changed the normal state.");
        main.RequestExplicitClose();
        foreach (var action in new[] { MinimizeToTrayPromptAction.Cancel, MinimizeToTrayPromptAction.MinimizeToTaskbar, MinimizeToTrayPromptAction.MinimizeToTray })
        {
            var prompted = new MainWindow { WindowPlacementStore = new WindowPlacementStore(Path.Combine(output, "state", $"prompt-{action}.json")) };
            var calls = 0;
            prompted.HasRememberedMinimizeDecision = () => false;
            prompted.ShouldMinimizeToTray = () => action == MinimizeToTrayPromptAction.MinimizeToTray;
            prompted.RequestMinimizePrompt = () =>
            {
                calls++;
                return Task.FromResult(new MinimizeToTrayPromptResult(action, false));
            };
            prompted.WindowState = WindowState.Maximized;
            prompted.WindowState = WindowState.Minimized;
            Dispatcher.UIThread.RunJobs();
            if (calls != 1) throw new InvalidOperationException("A single minimization requested repeated prompts.");
            if (action == MinimizeToTrayPromptAction.Cancel && prompted.WindowState != WindowState.Maximized)
                throw new InvalidOperationException("Canceling minimization lost the original window state.");
            prompted.ShowFromTray();
            if (prompted.WindowState != WindowState.Maximized)
                throw new InvalidOperationException($"Restoration after {action} lost the original window state.");
            prompted.RequestExplicitClose();
        }
        Console.WriteLine($"Sensor refresh: 173 rows x 120 updates, stable controls, {growth / 1048576d:F2} MiB retained growth; window restoration passed.");
    }

    private static long RetainedBytes()
    {
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        return GC.GetTotalMemory(false);
    }
}
