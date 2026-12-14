// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia;

namespace HardwareDashboard.Overlay;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp()
        .StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        // The HUD uses WS_EX_LAYERED for click-through; avoid a GPU-only composition surface.
        .With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.Software] })
        .WithInterFont()
        .With(TypographyConfiguration.CreateFontOptions())
        .LogToTrace();
}
