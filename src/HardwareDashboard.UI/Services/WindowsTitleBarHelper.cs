// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Media;

namespace HardwareDashboard.UI.Services;

/// <summary>
/// Synchronizes the native Windows DWM caption chrome (light/dark mode, and caption/text
/// colors on Windows 11) with the active ThemePack so light themes never show a black titlebar.
/// </summary>
internal static class WindowsTitleBarHelper
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaUseImmersiveDarkModeLegacy = 19;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;
    private const uint DwmwaColorDefault = 0xFFFFFFFF;

    public static void Apply(Window window)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            var handle = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (handle == IntPtr.Zero)
            {
                return;
            }

            var pack = ThemePackCatalog.Get(ThemeVisualState.CurrentThemeId);
            var useDark = pack.IsLight ? 0 : 1;
            var primaryAttr = Environment.OSVersion.Version.Build >= 18985
                ? DwmwaUseImmersiveDarkMode
                : DwmwaUseImmersiveDarkModeLegacy;
            if (DwmSetWindowAttribute(handle, primaryAttr, ref useDark, sizeof(int)) != 0 &&
                primaryAttr == DwmwaUseImmersiveDarkMode)
            {
                _ = DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkModeLegacy, ref useDark, sizeof(int));
            }

            // Windows 11 (Build >= 22000) lets us tint the caption chrome to blend with the app header.
            if (Environment.OSVersion.Version.Build >= 22000)
            {
                var captionColor = pack.IsLight && pack.SurfaceColors.TryGetValue("HeaderBrush", out var headerHex)
                    ? ToColorRef(Color.Parse(headerHex))
                    : DwmwaColorDefault;
                var textColor = pack.IsLight && pack.SurfaceColors.TryGetValue("TextBrush", out var textHex)
                    ? ToColorRef(Color.Parse(textHex))
                    : DwmwaColorDefault;
                _ = DwmSetWindowAttribute(handle, DwmwaCaptionColor, ref captionColor, sizeof(uint));
                _ = DwmSetWindowAttribute(handle, DwmwaTextColor, ref textColor, sizeof(uint));
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Older/stripped Windows environments can safely keep the default caption chrome.
        }
    }

    private static uint ToColorRef(Color color) =>
        (uint)(color.R | (color.G << 8) | (color.B << 16));

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int valueSize);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref uint value, int valueSize);
}
