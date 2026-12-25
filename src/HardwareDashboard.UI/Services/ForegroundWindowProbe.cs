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
        // Self & system shells
        "TuringInsight",
        "TuringInsight.Overlay",
        "explorer",
        "dwm",
        "ShellHost",
        "ShellExperienceHost",
        "StartMenuExperienceHost",
        "SearchHost",
        "SearchApp",
        "ApplicationFrameHost",
        "Taskmgr",
        "perfmon",
        "mmc",
        "regedit",
        "control",
        "msiexec",
        "SystemSettings",
        "LockApp",
        "TextInputHost",
        "WidgetService",
        "Widgets",
        "PhoneExperienceHost",
        "GameBar",
        "GameBarPresenceWriter",
        "XboxPcApp",
        "WinStore.App",
        "SecHealthUI",
        "PickerHost",
        "OpenWith",
        "SnippingTool",
        "ScreenClippingHost",
        "CalculatorApp",
        "Photos",
        "notepad",
        "Notepad++",
        "mspaint",
        // Browsers & webview shells
        "chrome",
        "msedge",
        "msedgewebview2",
        "firefox",
        "opera",
        "brave",
        "Vivaldi",
        "Arc",
        "360se",
        "360chrome",
        "SogouExplorer",
        "QQBrowser",
        "electron",
        // IDEs, editors & terminals
        "Code",
        "devenv",
        "Cursor",
        "Windsurf",
        "Antigravity",
        "rider64",
        "idea64",
        "pycharm64",
        "clion64",
        "WindowsTerminal",
        "OpenConsole",
        "cmd",
        "powershell",
        "pwsh",
        "conhost",
        // IM, collaboration & office apps
        "WeChat",
        "Weixin",
        "WeChatAppEx",
        "WXWork",
        "QQ",
        "QQNT",
        "TIM",
        "DingTalk",
        "Feishu",
        "Lark",
        "Slack",
        "Teams",
        "ms-teams",
        "Discord",
        "Telegram",
        "Zoom",
        "WINWORD",
        "EXCEL",
        "POWERPNT",
        "wps",
        "et",
        "wpp",
        "Acrobat",
        "AcroRd32",
        // Game launchers / stores (not the games themselves)
        "steam",
        "steamwebhelper",
        "EpicGamesLauncher",
        "Battle.net",
        "Origin",
        "EADesktop",
        "UbisoftConnect",
        "WeGame",
        "rail",
        "GOG Galaxy",
        // Media, wallpaper & capture utilities
        "Spotify",
        "vlc",
        "PotPlayerMini64",
        "PotPlayerMini",
        "PotPlayer64",
        "mpv",
        "CloudMusic",
        "QQMusic",
        "wallpaper32",
        "wallpaper64",
        "TranslucentTB",
        "obs64",
        "obs32",
        "ShareX",
        "Bandicam",
        // Hardware & overlay utilities
        "NVIDIA Overlay",
        "NVIDIA Share",
        "NVDisplay.Container",
        "RadeonSoftware",
        "AMDRSSrcExt",
        "PresentMon",
        "HWiNFO64",
        "HWiNFO32",
        "Everything",
        "PowerToys.Settings",
        "PowerToys.FancyZones",
        "PowerToys.ColorPickerUI",
        "PowerToys.PowerLauncher",
    };

    public static bool IsExcludedProcess(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
        {
            return true;
        }

        var normalized = Path.GetFileName(processName.Trim());
        if (normalized.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized[..^4];
        }

        return normalized.Length == 0 || ExcludedProcesses.Contains(normalized);
    }

    public static bool TryGet(out ForegroundApplication application)
    {
        application = null!;
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        var window = GetForegroundWindow();
        if (window == IntPtr.Zero || !IsWindowVisible(window) || IsIconic(window))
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
        catch (Exception exception) when (exception is ArgumentException
            or InvalidOperationException
            or System.ComponentModel.Win32Exception)
        {
            return false;
        }

        if (IsExcludedProcess(processName) || !GetClientRect(window, out var clientRect))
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
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr window);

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
