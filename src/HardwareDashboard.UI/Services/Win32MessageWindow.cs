// SPDX-License-Identifier: GPL-3.0-or-later

#if WINDOWS
using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace HardwareDashboard.UI.Services;

/// <summary>
/// Minimal zero-dependency Win32 message-only window hosted on a dedicated background
/// message pump. Replaces System.Windows.Forms.NativeWindow and Microsoft.Win32.SystemEvents
/// so HardwareDashboard.UI runs without loading WinForms, GDI+, or SystemEvents.
/// </summary>
internal sealed class Win32MessageWindow : IDisposable
{
    private const uint WmAppAction = 0x8000 + 0x51;
    private const uint WmClose = 0x0010;
    private const uint WmNcDestroy = 0x0082;
    private static readonly object ClassLock = new();
    private static readonly WndProcDelegate SharedWndProc = StaticWndProc;
    private static readonly ConcurrentDictionary<nint, Win32MessageWindow> Windows = new();
    private static ushort _classAtom;
    private static readonly string ClassName = "TuringInsight.Win32MsgWindow";

    private readonly Func<nint, uint, nint, nint, (bool Handled, nint Result)> _handler;
    private readonly ConcurrentQueue<Action> _actions = new();
    private readonly ManualResetEventSlim _ready = new(false);
    private readonly Thread _thread;
    private nint _hwnd;
    private int _disposed;

    public Win32MessageWindow(string title, Func<nint, uint, nint, nint, (bool Handled, nint Result)> handler)
    {
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
        _thread = new Thread(() => RunLoop(title))
        {
            IsBackground = true,
            Name = $"TuringInsight.Msg.{title}",
        };
        _thread.Start();
        _ready.Wait();
    }

    private sealed class SyncWorkItem
    {
        public readonly ManualResetEventSlim Done = new(false);
        public Exception? Error;
        private int _timedOut;

        public void Complete(Exception? error)
        {
            Error = error;
            Done.Set();
            if (Volatile.Read(ref _timedOut) != 0)
            {
                Done.Dispose();
            }
        }

        public bool WaitAndFinish(TimeSpan timeout)
        {
            if (Done.Wait(timeout))
            {
                Done.Dispose();
                return true;
            }
            Interlocked.Exchange(ref _timedOut, 1);
            // If Complete ran concurrently before reading _timedOut, ensure disposal.
            if (Done.IsSet)
            {
                Done.Dispose();
                return true;
            }
            return false;
        }
    }

    public nint Handle => Volatile.Read(ref _hwnd);

    public bool InvokeSync(Action action)
    {
        if (Volatile.Read(ref _disposed) != 0 || Handle == 0)
        {
            return false;
        }

        if (Thread.CurrentThread == _thread)
        {
            action();
            return true;
        }

        var item = new SyncWorkItem();
        _actions.Enqueue(() =>
        {
            Exception? captured = null;
            try
            {
                action();
            }
            catch (Exception ex)
            {
                captured = ex;
            }
            finally
            {
                item.Complete(captured);
            }
        });
        PostMessageW(Handle, WmAppAction, 0, 0);
        var finished = item.WaitAndFinish(TimeSpan.FromSeconds(3));
        if (item.Error is not null)
        {
            throw item.Error;
        }

        return finished;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        var hwnd = Handle;
        if (hwnd != 0)
        {
            PostMessageW(hwnd, WmClose, 0, 0);
            if (Thread.CurrentThread != _thread)
            {
                _thread.Join(TimeSpan.FromSeconds(2));
            }
        }

        _ready.Dispose();
    }

    private void RunLoop(string title)
    {
        var hInstance = GetModuleHandleW(null);
        EnsureClassRegistered(hInstance);

        // Broadcast power messages require a top-level hidden window; message-only windows
        // do not receive WM_POWERBROADCAST on Windows 10/11. A 0x0 WS_POPUP hidden window
        // receives both WM_POWERBROADCAST, WM_HOTKEY, and tray callbacks cleanly.
        var hwnd = CreateWindowExW(
            0,
            ClassName,
            title,
            0x80000000u,
            0, 0, 0, 0,
            0,
            0,
            hInstance,
            0);
        if (hwnd != 0)
        {
            Windows[hwnd] = this;
            Volatile.Write(ref _hwnd, hwnd);
        }

        _ready.Set();
        if (hwnd == 0)
        {
            return;
        }

        while (GetMessageW(out var msg, 0, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
        }

        Windows.TryRemove(hwnd, out _);
        Volatile.Write(ref _hwnd, 0);
    }

    private static void EnsureClassRegistered(nint hInstance)
    {
        if (_classAtom != 0)
        {
            return;
        }

        lock (ClassLock)
        {
            if (_classAtom != 0)
            {
                return;
            }

            var wc = new WndClassExW
            {
                cbSize = (uint)Marshal.SizeOf<WndClassExW>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(SharedWndProc),
                hInstance = hInstance,
                lpszClassName = ClassName,
            };
            _classAtom = RegisterClassExW(ref wc);
        }
    }

    private static nint StaticWndProc(nint hwnd, uint msg, nint wparam, nint lparam)
    {
        if (Windows.TryGetValue(hwnd, out var window))
        {
            if (msg == WmAppAction)
            {
                while (window._actions.TryDequeue(out var action))
                {
                    action();
                }

                return 0;
            }

            if (msg == WmClose)
            {
                while (window._actions.TryDequeue(out var action))
                {
                    action();
                }

                DestroyWindow(hwnd);
                return 0;
            }

            try
            {
                var (handled, result) = window._handler(hwnd, msg, wparam, lparam);
                if (handled)
                {
                    return result;
                }
            }
            catch (Exception ex)
            {
                ApplicationRuntimeLog.Write("Win32MessageWindow", ex);
            }
        }

        if (msg == WmNcDestroy)
        {
            Windows.TryRemove(hwnd, out _);
            PostQuitMessage(0);
            return 0;
        }

        return DefWindowProcW(hwnd, msg, wparam, lparam);
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate nint WndProcDelegate(nint hwnd, uint msg, nint wparam, nint lparam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassExW
    {
        public uint cbSize;
        public uint style;
        public nint lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public nint hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public nint hwnd;
        public uint message;
        public nint wParam;
        public nint lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandleW(string? lpModuleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WndClassExW lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowExW(
        uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height,
        nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern int GetMessageW(out Msg lpMsg, nint hwnd, uint minFilter, uint maxFilter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TranslateMessage(ref Msg lpMsg);

    [DllImport("user32.dll")]
    private static extern nint DispatchMessageW(ref Msg lpMsg);

    [DllImport("user32.dll")]
    private static extern nint DefWindowProcW(nint hwnd, uint msg, nint wparam, nint lparam);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int exitCode);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(nint hwnd, uint msg, nint wparam, nint lparam);
}
#endif
