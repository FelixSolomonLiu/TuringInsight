// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;

namespace HardwareDashboard.UI.Services;

/// <summary>Windows sends the shortcut to a message-only window even while the
/// main dashboard is minimized. A registration conflict leaves tray access intact.</summary>
internal sealed class QuickOverviewHotkey : IDisposable
{
#if WINDOWS
    private const int HotkeyId = 0x5411;
    private const uint WmHotkey = 0x0312;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModAlt = 0x0001;
    private const uint ModNoRepeat = 0x4000;
    private const uint VirtualKeySpace = 0x20;

    private readonly Win32MessageWindow _window;
    private readonly Action _toggle;

    public QuickOverviewHotkey(string shortcut, Action toggle)
    {
        _toggle = toggle;
        _window = new Win32MessageWindow("Hotkey", OnWindowMessage);
        var modifier = shortcut == "CtrlAltSpace" ? ModAlt : ModShift;
        var registered = false;
        _window.InvokeSync(() =>
        {
            registered = RegisterHotKey(_window.Handle, HotkeyId,
                ModControl | modifier | ModNoRepeat, VirtualKeySpace);
        });
        IsRegistered = registered;
    }

    public bool IsRegistered { get; }

    public void Dispose()
    {
        if (IsRegistered)
        {
            _window.InvokeSync(() => UnregisterHotKey(_window.Handle, HotkeyId));
        }

        _window.Dispose();
    }

    private (bool Handled, nint Result) OnWindowMessage(nint hwnd, uint msg, nint wparam, nint lparam)
    {
        if (msg == WmHotkey && wparam == (nint)HotkeyId)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(_toggle);
            return (true, 0);
        }

        return (false, 0);
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint handle, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint handle, int id);
#else
    public QuickOverviewHotkey(string shortcut, Action toggle) { }

    public bool IsRegistered => false;

    public void Dispose() { }
#endif
}
