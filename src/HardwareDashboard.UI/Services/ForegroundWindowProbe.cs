// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Runtime.InteropServices;

namespace HardwareDashboard.UI.Services;

public sealed record ForegroundApplication(
    IntPtr WindowHandle,
    int ProcessId,
    string ProcessName,
    int Left,
    int Top,
    int Width,
    int Height);

public static class ForegroundWindowProbe
{
    private static readonly HashSet<string> ExcludedProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "TuringInsight",
        "TuringInsight.Overlay",
        "explorer",
        "dwm",
        "ShellExperienceHost",
        "StartMenuExperienceHost",
        "SearchHost",
        "SearchApp",
        "ApplicationFrameHost",
        "Taskmgr",
        "SystemSettings",
        "LockApp",
        "TextInputHost",
        "Code",
        "devenv",
        "chrome",
        "msedge",
        "firefox",
        "opera",
        "brave",
    };

    public static bool TryGet(out ForegroundApplication application)
    {
        application = null!;
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        var window = GetForegroundWindow();
        if (window == IntPtr.Zero || !IsWindowVisible(window))
        {
            return false;
        }

        _ = GetWindowThreadProcessId(window, out var processId);
        if (processId == 0 || processId == Environment.ProcessId)
        {
            return false;
        }

        string processName;
        try
        {
            using var process = Process.GetProcessById(unchecked((int)processId));
            processName = process.ProcessName;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            return false;
        }

        if (ExcludedProcesses.Contains(processName) || !GetClientRect(window, out var clientRect))
        {
            return false;
        }

        var origin = new NativePoint();
        if (!ClientToScreen(window, ref origin))
        {
            return false;
        }

        var width = clientRect.Right - clientRect.Left;
        var height = clientRect.Bottom - clientRect.Top;
        if (width < 400 || height < 300)
        {
            return false;
        }

        application = new ForegroundApplication(
            window,
            unchecked((int)processId),
            processName,
            origin.X,
            origin.Y,
            width,
            height);
        return true;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClientRect(IntPtr window, out NativeRect rectangle);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ClientToScreen(IntPtr window, ref NativePoint point);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}
