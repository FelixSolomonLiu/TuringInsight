using System;
using Avalonia;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.UI;

sealed class Program
{
    internal static DesktopSingleInstanceCoordinator? SingleInstanceCoordinator { get; private set; }

    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        var toggleQuickOverview = Array.Exists(args, static a =>
            string.Equals(a, "--toggle-quick-overview", StringComparison.OrdinalIgnoreCase));
        using var coordinator = DesktopSingleInstanceCoordinator.AcquireOrActivateExisting(
            toggleQuickOverview: toggleQuickOverview);
        if (!coordinator.IsPrimaryInstance)
        {
            return;
        }

        SingleInstanceCoordinator = coordinator;
        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            SingleInstanceCoordinator = null;
        }
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.Software] })
            .With(HardwareDashboard.Overlay.TypographyConfiguration.CreateFontOptions())
            .LogToTrace();
}
