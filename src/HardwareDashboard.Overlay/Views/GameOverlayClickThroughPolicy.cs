// SPDX-License-Identifier: GPL-3.0-or-later

namespace HardwareDashboard.Overlay.Views;

/// <summary>
/// Defines the native hit-test response for the always-on-top game HUD.
/// The HUD is display-only: pointer input must be delivered to the app below it.
/// </summary>
public static class GameOverlayClickThroughPolicy
{
    /// <summary>Windows <c>WM_NCHITTEST</c> message.</summary>
    public const uint WmNcHitTest = 0x0084;

    /// <summary>
    /// Windows <c>HTTRANSPARENT</c> result. It tells the window manager not to
    /// make the HUD the pointer target.
    /// </summary>
    public const int HtTransparent = -1;

    /// <summary>
    /// Handles only the native non-client hit test needed for a display-only HUD.
    /// Other messages remain Avalonia's responsibility.
    /// </summary>
    public static IntPtr HandleWindowMessage(uint message, ref bool handled)
    {
        if (message != WmNcHitTest)
        {
            return IntPtr.Zero;
        }

        handled = true;
        return new IntPtr(HtTransparent);
    }
}
