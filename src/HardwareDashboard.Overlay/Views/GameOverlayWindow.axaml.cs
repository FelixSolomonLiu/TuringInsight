// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using HardwareDashboard.Contracts;
using HardwareDashboard.Overlay.Controls;
using HardwareDashboard.Overlay.ViewModels;

namespace HardwareDashboard.Overlay.Views;

public partial class GameOverlayWindow : Window
{
    private const int GwlExStyle = -20;
    private const long WsExTopmost = 0x00000008L;
    private const long WsExTransparent = 0x00000020L;
    private const long WsExLayered = 0x00080000L;
    private const long WsExToolWindow = 0x00000080L;
    private const long WsExNoActivate = 0x08000000L;
    private static readonly IntPtr HwndTopmost = new(-1);
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;

    private bool _clickThroughMessageHookAttached;
    private long _lastTopmostAssertTick;

    public GameOverlayWindow()
    {
        InitializeComponent();
        Opened += OnOpened;
        Closed += OnClosed;
    }

    public void ApplySnapshot(GameOverlaySnapshot snapshot)
    {
        var requestedScale = snapshot.Size switch
        {
            "Small" => 0.84,
            "Large" => 1.18,
            _ => 1.0,
        };
        var baseSize = GameHudLayoutSizing.ResolveDesignSize(snapshot);
        var primaryArea = Screens.Primary?.Bounds ?? new PixelRect(0, 0, 1920, 1080);
        var referencePoint = snapshot.TargetWidth > 0 && snapshot.TargetHeight > 0
            ? new PixelPoint(
                snapshot.TargetLeft + (snapshot.TargetWidth / 2),
                snapshot.TargetTop + (snapshot.TargetHeight / 2))
            : new PixelPoint(
                primaryArea.X + (primaryArea.Width / 2),
                primaryArea.Y + (primaryArea.Height / 2));
        var screen = Screens.ScreenFromPoint(referencePoint) ?? Screens.Primary;
        var screenBounds = screen?.Bounds ?? new PixelRect(0, 0, 1920, 1080);
        var renderScale = screen?.Scaling ?? 1d;
        var scale = requestedScale;
        if (snapshot.AutoAdjust)
        {
            var availableWidth = Math.Max(320d, (screenBounds.Width / renderScale) - 32d);
            scale = Math.Min(scale, availableWidth / baseSize.Width);
        }

        Width = Math.Max(300d, baseSize.Width * scale);
        Height = Math.Max(32d, baseSize.Height * scale);
        var physicalWidth = (int)Math.Ceiling(Width * renderScale);
        var physicalHeight = (int)Math.Ceiling(Height * renderScale);
        var margin = (int)Math.Round(16 * renderScale);
        var x = snapshot.Position switch
        {
            "TopCenter" => screenBounds.X + ((screenBounds.Width - physicalWidth) / 2),
            "TopRight" => screenBounds.Right - physicalWidth - margin,
            _ => screenBounds.X + margin,
        };
        var y = screenBounds.Y + margin;
        var targetX = Math.Clamp(x, screenBounds.X, Math.Max(screenBounds.X, screenBounds.Right - physicalWidth));
        var targetY = Math.Clamp(y, screenBounds.Y, Math.Max(screenBounds.Y, screenBounds.Bottom - physicalHeight));
        Position = new PixelPoint(targetX, targetY);

        if (snapshot.Visible)
        {
            if (!IsVisible)
            {
                Show();
                ApplyClickThroughStyle();
                PlaceTopmost(targetX, targetY, physicalWidth, physicalHeight);
            }
            else
            {
                EnsureTopmost();
            }
        }
        else if (IsVisible)
        {
            Hide();
        }
    }

    private void PlaceTopmost(int x, int y, int width, int height)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        _ = SetWindowPos(handle, HwndTopmost, x, y, width, height, SwpNoActivate);
        _lastTopmostAssertTick = Environment.TickCount64;
    }

    private void EnsureTopmost()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var now = Environment.TickCount64;
        if (_lastTopmostAssertTick != 0 && now - _lastTopmostAssertTick < 2000)
        {
            return;
        }

        var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var style = GetWindowLongPtr(handle, GwlExStyle).ToInt64();
        if ((style & WsExTopmost) == 0 || now - _lastTopmostAssertTick >= 2000)
        {
            _ = SetWindowPos(handle, HwndTopmost, 0, 0, 0, 0, SwpNoSize | SwpNoMove | SwpNoActivate);
            _lastTopmostAssertTick = now;
        }
    }

    private void ApplyClickThroughStyle()
    {
        if (OperatingSystem.IsLinux())
        {
            ApplyX11InputPassthrough();
            return;
        }

        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var style = GetWindowLongPtr(handle, GwlExStyle).ToInt64();
        _ = SetWindowLongPtr(
            handle,
            GwlExStyle,
            new IntPtr(style | WsExTopmost | WsExLayered | WsExTransparent | WsExToolWindow | WsExNoActivate));
        _ = SetWindowPos(
            handle,
            HwndTopmost,
            0,
            0,
            0,
            0,
            SwpNoSize | SwpNoMove | SwpNoActivate | SwpFrameChanged);
        _lastTopmostAssertTick = Environment.TickCount64;
    }

    private void ApplyX11InputPassthrough()
    {
        // Only apply on X11 sessions where XID is valid; Wayland compositors ignore XShape.
        var session = Environment.GetEnvironmentVariable("XDG_SESSION_TYPE");
        if (string.Equals(session, "wayland", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
        {
            return;
        }

        var platformHandle = TryGetPlatformHandle();
        if (platformHandle is null || platformHandle.Handle == IntPtr.Zero ||
            !string.Equals(platformHandle.HandleDescriptor, "XID", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        IntPtr display = IntPtr.Zero;
        try
        {
            display = XOpenDisplay(null);
            if (display == IntPtr.Zero)
            {
                return;
            }

            // ShapeInput = 2, ShapeSet = 0, Unsorted = 0, 0 rectangles => full input click-through.
            XShapeCombineRectangles(display, platformHandle.Handle, 2, 0, 0, IntPtr.Zero, 0, 0, 0);
            _ = XFlush(display);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Minimal Linux setups without libXext safely remain non-crashing.
        }
        finally
        {
            if (display != IntPtr.Zero)
            {
                _ = XCloseDisplay(display);
            }
        }
    }

    [DllImport("libX11.so.6")]
    private static extern IntPtr XOpenDisplay(string? displayName);

    [DllImport("libX11.so.6")]
    private static extern int XFlush(IntPtr display);

    [DllImport("libX11.so.6")]
    private static extern int XCloseDisplay(IntPtr display);

    [DllImport("libXext.so.6")]
    private static extern void XShapeCombineRectangles(
        IntPtr display,
        IntPtr window,
        int destKind,
        int xOff,
        int yOff,
        IntPtr rectangles,
        int nRects,
        int op,
        int ordering);

    private void OnOpened(object? sender, EventArgs eventArgs)
    {
        AttachClickThroughMessageHook();
        ApplyClickThroughStyle();
    }

    private void OnClosed(object? sender, EventArgs eventArgs)
    {
        if (_clickThroughMessageHookAttached)
        {
            Win32Properties.RemoveWndProcHookCallback(this, ProcessNativeWindowMessage);
            _clickThroughMessageHookAttached = false;
        }

        (DataContext as OverlayViewModel)?.Dispose();
    }

    private void AttachClickThroughMessageHook()
    {
        if (!OperatingSystem.IsWindows() || _clickThroughMessageHookAttached)
        {
            return;
        }

        Win32Properties.AddWndProcHookCallback(this, ProcessNativeWindowMessage);
        _clickThroughMessageHookAttached = true;
    }

    private static IntPtr ProcessNativeWindowMessage(
        IntPtr window,
        uint message,
        IntPtr wParam,
        IntPtr lParam,
        ref bool handled) => GameOverlayClickThroughPolicy.HandleWindowMessage(message, ref handled);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr newLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr window,
        IntPtr insertAfter,
        int x,
        int y,
        int width,
        int height,
        uint flags);
}
