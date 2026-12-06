// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;

namespace HardwareDashboard.UI.Services;

/// <summary>Windows sends the shortcut to a message-only window even while the
/// main dashboard is minimized. A registration conflict leaves tray access intact.</summary>
internal sealed class QuickOverviewHotkey : IDisposable
{
#if WINDOWS
    private readonly HotkeyWindow _window;

    public QuickOverviewHotkey(string shortcut, Action toggle)
    {
        _window = new HotkeyWindow(shortcut, toggle);
        IsRegistered = _window.IsRegistered;
    }

    public bool IsRegistered { get; }

    public void Dispose() => _window.Dispose();

    private sealed class HotkeyWindow : System.Windows.Forms.NativeWindow, IDisposable
    {
        private const int HotkeyId = 0x5411;
        private const int WmHotkey = 0x0312;
        private const uint ModControl = 0x0002;
        private const uint ModShift = 0x0004;
        private const uint ModAlt = 0x0001;
        private const uint ModNoRepeat = 0x4000;
        private const uint VirtualKeySpace = 0x20;
        private readonly Action _toggle;

        public HotkeyWindow(string shortcut, Action toggle)
        {
            _toggle = toggle;
            CreateHandle(new System.Windows.Forms.CreateParams
            {
                Caption = "TuringInsight Quick Overview Hotkey",
            });
            var modifier = shortcut == "CtrlAltSpace" ? ModAlt : ModShift;
            IsRegistered = RegisterHotKey(Handle, HotkeyId,
                ModControl | modifier | ModNoRepeat, VirtualKeySpace);
        }

        public bool IsRegistered { get; }

        protected override void WndProc(ref System.Windows.Forms.Message message)
        {
            if (message.Msg == WmHotkey && message.WParam == (nint)HotkeyId)
            {
                _toggle();
                return;
            }

            base.WndProc(ref message);
        }

        public void Dispose()
        {
            if (IsRegistered)
            {
                UnregisterHotKey(Handle, HotkeyId);
            }

            DestroyHandle();
        }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RegisterHotKey(nint handle, int id, uint modifiers, uint virtualKey);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnregisterHotKey(nint handle, int id);
    }
#else
    public QuickOverviewHotkey(string shortcut, Action toggle) { }

    public bool IsRegistered => false;

    public void Dispose() { }
#endif
}
