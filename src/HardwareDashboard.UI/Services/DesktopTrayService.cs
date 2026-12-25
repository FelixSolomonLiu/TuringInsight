// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using System.Windows.Input;

namespace HardwareDashboard.UI.Services;

public enum DesktopTrayState
{
    Normal = 0,
    Warning = 1,
    Critical = 2,
}

public sealed record DesktopTrayText(
    string ToolTip,
    string Open,
    string PauseNotifications,
    string ResumeNotifications,
    string Exit,
    string? QuickOverview = null,
    string? TaskbarOverview = null);

public sealed record TaskbarOverviewAnchor(int X, int Y);

public interface IDesktopTrayService : IDisposable
{
    event EventHandler? OpenRequested;

    event EventHandler? QuickOverviewRequested;

    event EventHandler<TaskbarOverviewAnchor>? TaskbarOverviewRequested;

    event EventHandler? NotificationPauseToggleRequested;

    event EventHandler? ExitRequested;

    bool SupportsSystemNotifications { get; }

    void Start(DesktopTrayText text, DesktopTrayState state, bool notificationsPaused);

    void Update(DesktopTrayText text, DesktopTrayState state, bool notificationsPaused);

    void UpdateTooltip(string tooltip);

    void ShowNotification(DesktopAlertNotification notification);
}

public static class DesktopTrayServiceFactory
{
    public static IDesktopTrayService Create()
    {
#if WINDOWS
        return new WindowsDesktopTrayService();
#else
        return new AvaloniaDesktopTrayService();
#endif
    }
}

#if WINDOWS
internal sealed class WindowsDesktopTrayService : IDesktopTrayService
{
    private const uint WmTrayIcon = 0x8000 + 0x42;
    private const uint WmLButtonUp = 0x0202;
    private const uint WmRButtonUp = 0x0205;
    private const uint NinBalloonUserClick = 0x0405;

    private const uint NimAdd = 0x00000000;
    private const uint NimModify = 0x00000001;
    private const uint NimDelete = 0x00000002;

    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;
    private const uint NifInfo = 0x00000010;

    private const uint NiifInfo = 0x00000001;
    private const uint NiifWarning = 0x00000002;
    private const uint NiifError = 0x00000003;

    private const int SmCxSmIcon = 49;
    private const int SmCySmIcon = 50;
    private const uint IconVersion = 0x00030000;
    private const nint IdiApplication = 32512;
    private const nint IdiError = 32513;
    private const nint IdiWarning = 32515;

    private readonly Win32MessageWindow _window;
    private readonly uint _taskbarCreatedMessage;
    private readonly Dictionary<DesktopTrayState, (nint Handle, bool Owned)> _icons = new();
    private string _tooltip = string.Empty;
    private DesktopTrayState _state = DesktopTrayState.Normal;
    private bool _added;
    private bool _disposed;

    public WindowsDesktopTrayService()
    {
        _taskbarCreatedMessage = RegisterWindowMessageW("TaskbarCreated");
        _window = new Win32MessageWindow("Tray", OnWindowMessage);
    }

    public event EventHandler? OpenRequested;

    public event EventHandler? QuickOverviewRequested
    {
        add { }
        remove { }
    }

    public event EventHandler<TaskbarOverviewAnchor>? TaskbarOverviewRequested;

    public event EventHandler? NotificationPauseToggleRequested
    {
        add { }
        remove { }
    }

    public event EventHandler? ExitRequested
    {
        add { }
        remove { }
    }

    public bool SupportsSystemNotifications => true;

    public void Start(DesktopTrayText text, DesktopTrayState state, bool notificationsPaused)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(text);
        _tooltip = Truncate(text.ToolTip, 127);
        _state = state;
        var nid = CreateData(NifMessage | NifIcon | NifTip);
        _added = Shell_NotifyIconW(NimAdd, ref nid);
    }

    public void Update(DesktopTrayText text, DesktopTrayState state, bool notificationsPaused)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(text);
        _tooltip = Truncate(text.ToolTip, 127);
        _state = state;
        if (!_added)
        {
            return;
        }

        // Right-click opens the modern TaskbarOverviewWindow flyout directly instead of
        // a legacy WinForms ContextMenuStrip.
        var nid = CreateData(NifIcon | NifTip);
        Shell_NotifyIconW(NimModify, ref nid);
    }

    public void UpdateTooltip(string tooltip)
    {
        ThrowIfDisposed();
        _tooltip = Truncate(tooltip, 127);
        if (!_added)
        {
            return;
        }

        var nid = CreateData(NifTip);
        Shell_NotifyIconW(NimModify, ref nid);
    }

    public void ShowNotification(DesktopAlertNotification notification)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(notification);
        if (!_added)
        {
            return;
        }

        var nid = CreateData(NifInfo);
        nid.szInfoTitle = Truncate(notification.Title, 63);
        nid.szInfo = Truncate(notification.Message, 255);
        nid.uTimeoutOrVersion = 6_000;
        nid.dwInfoFlags = notification.Severity switch
        {
            DesktopAlertNotificationSeverity.Critical => NiifError,
            DesktopAlertNotificationSeverity.Warning => NiifWarning,
            _ => NiifInfo,
        };
        Shell_NotifyIconW(NimModify, ref nid);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_added)
        {
            var nid = CreateData(0);
            Shell_NotifyIconW(NimDelete, ref nid);
            _added = false;
        }

        _window.Dispose();
        foreach (var (handle, owned) in _icons.Values)
        {
            if (owned && handle != 0)
            {
                DestroyIcon(handle);
            }
        }

        _icons.Clear();
    }

    private (bool Handled, nint Result) OnWindowMessage(nint hwnd, uint msg, nint wparam, nint lparam)
    {
        if (_taskbarCreatedMessage != 0 && msg == _taskbarCreatedMessage && !_disposed && _added)
        {
            // Re-register tray icon cleanly after explorer.exe restarts.
            var nid = CreateData(NifMessage | NifIcon | NifTip);
            Shell_NotifyIconW(NimAdd, ref nid);
            return (true, 0);
        }

        if (msg != WmTrayIcon)
        {
            return (false, 0);
        }

        var mouseMsg = (uint)(lparam & 0xFFFF);
        if (mouseMsg is WmLButtonUp or NinBalloonUserClick)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() => OpenRequested?.Invoke(this, EventArgs.Empty));
            return (true, 0);
        }

        if (mouseMsg == WmRButtonUp)
        {
            GetCursorPos(out var pt);
            var anchor = new TaskbarOverviewAnchor(pt.X, pt.Y);
            Avalonia.Threading.Dispatcher.UIThread.Post(() => TaskbarOverviewRequested?.Invoke(this, anchor));
            return (true, 0);
        }

        return (false, 0);
    }

    private NotifyIconDataW CreateData(uint flags) => new()
    {
        cbSize = (uint)Marshal.SizeOf<NotifyIconDataW>(),
        hWnd = _window.Handle,
        uID = 1,
        uFlags = flags,
        uCallbackMessage = WmTrayIcon,
        hIcon = GetIconHandle(_state),
        szTip = _tooltip,
        szInfo = string.Empty,
        szInfoTitle = string.Empty,
    };

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private static string Truncate(string value, int maximumLength)
    {
        if (value.Length <= maximumLength) return value;
        var len = maximumLength;
        if (len > 0 && char.IsHighSurrogate(value[len - 1])) len--;
        return value[..len];
    }

    private nint GetIconHandle(DesktopTrayState state)
    {
        if (_icons.TryGetValue(state, out var cached))
        {
            return cached.Handle;
        }

        var loaded = TryCreateIconFromAsset(state);
        if (loaded != 0)
        {
            _icons[state] = (loaded, true);
            return loaded;
        }

        var fallback = LoadIconW(0, state switch
        {
            DesktopTrayState.Critical => IdiError,
            DesktopTrayState.Warning => IdiWarning,
            _ => IdiApplication,
        });
        _icons[state] = (fallback, false);
        return fallback;
    }

    private static nint TryCreateIconFromAsset(DesktopTrayState state)
    {
        try
        {
            var fileName = state switch
            {
                DesktopTrayState.Critical => "turing-insight-logo-critical.ico",
                DesktopTrayState.Warning => "turing-insight-logo-warning.ico",
                _ => "turing-insight-logo.ico",
            };
            using var resource = Avalonia.Platform.AssetLoader.Open(
                new Uri($"avares://TuringInsight/Assets/{fileName}"));
            using var ms = new MemoryStream();
            resource.CopyTo(ms);
            var bytes = ms.ToArray();
            if (bytes.Length < 6)
            {
                return 0;
            }

            var targetW = Math.Max(16, GetSystemMetrics(SmCxSmIcon));
            var targetH = Math.Max(16, GetSystemMetrics(SmCySmIcon));
            var count = BitConverter.ToUInt16(bytes, 4);
            var bestOffset = -1;
            var bestSize = 0;
            var bestScore = int.MaxValue;

            for (var i = 0; i < count; i++)
            {
                var entry = 6 + (i * 16);
                if (entry + 16 > bytes.Length)
                {
                    break;
                }

                var w = bytes[entry] == 0 ? 256 : bytes[entry];
                var h = bytes[entry + 1] == 0 ? 256 : bytes[entry + 1];
                var size = BitConverter.ToInt32(bytes, entry + 8);
                var offset = BitConverter.ToInt32(bytes, entry + 12);
                if (size <= 0 || offset <= 0 || offset + size > bytes.Length)
                {
                    continue;
                }

                var score = Math.Abs(w - targetW) + Math.Abs(h - targetH);
                if (w >= targetW && h >= targetH)
                {
                    score -= 1000;
                }

                if (score < bestScore)
                {
                    bestScore = score;
                    bestOffset = offset;
                    bestSize = size;
                }
            }

            if (bestOffset < 0)
            {
                return 0;
            }

            var iconSlice = new byte[bestSize];
            Buffer.BlockCopy(bytes, bestOffset, iconSlice, 0, bestSize);
            return CreateIconFromResourceEx(iconSlice, (uint)iconSlice.Length, true, IconVersion, targetW, targetH, 0);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private struct NotifyIconDataW
    {
        public uint cbSize;
        public nint hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public nint hIcon;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public nint hBalloonIcon;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NotifyIconDataW lpData);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out Point lpPoint);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint LoadIconW(nint hInstance, nint lpIconName);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint CreateIconFromResourceEx(
        byte[] presbits, uint dwResSize,
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)] bool fIcon,
        uint dwVer, int cxDesired, int cyDesired, uint flags);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string lpString);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint hIcon);
}
#else
internal sealed class AvaloniaDesktopTrayService : IDesktopTrayService
{
    private Avalonia.Controls.TrayIcon? _trayIcon;
    private Avalonia.Controls.TrayIcons? _trayIcons;
    private readonly Dictionary<DesktopTrayState, (Avalonia.Controls.WindowIcon Icon, Avalonia.Media.Imaging.Bitmap Bitmap)> _icons = new();
    private bool _disposed;

    public event EventHandler? OpenRequested;

    public event EventHandler? QuickOverviewRequested;

    public event EventHandler<TaskbarOverviewAnchor>? TaskbarOverviewRequested;

    public event EventHandler? NotificationPauseToggleRequested;

    public event EventHandler? ExitRequested;

    public bool SupportsSystemNotifications => OperatingSystem.IsLinux();

    public void Start(DesktopTrayText text, DesktopTrayState state, bool notificationsPaused)
    {
        ThrowIfDisposed();
        _trayIcon = new Avalonia.Controls.TrayIcon
        {
            Command = new ActionCommand(() =>
                TaskbarOverviewRequested?.Invoke(this, new TaskbarOverviewAnchor(0, 0))),
            IsVisible = true,
        };
        _trayIcons = new Avalonia.Controls.TrayIcons { _trayIcon };
        Avalonia.Controls.TrayIcon.SetIcons(Avalonia.Application.Current!, _trayIcons);
        Update(text, state, notificationsPaused);
    }

    public void Update(DesktopTrayText text, DesktopTrayState state, bool notificationsPaused)
    {
        ThrowIfDisposed();
        if (_trayIcon is null)
        {
            return;
        }

        _trayIcon.ToolTipText = text.ToolTip;
        _trayIcon.Icon = GetIcon(state);
        _trayIcon.Menu = new Avalonia.Controls.NativeMenu
        {
            new Avalonia.Controls.NativeMenuItem(text.TaskbarOverview ?? "Taskbar overview")
            {
                Command = new ActionCommand(() =>
                    TaskbarOverviewRequested?.Invoke(this, new TaskbarOverviewAnchor(0, 0))),
            },
            new Avalonia.Controls.NativeMenuItem(text.Open)
            {
                Command = new ActionCommand(() => OpenRequested?.Invoke(this, EventArgs.Empty)),
            },
            new Avalonia.Controls.NativeMenuItem(text.QuickOverview ?? "Quick overview")
            {
                Command = new ActionCommand(() => QuickOverviewRequested?.Invoke(this, EventArgs.Empty)),
            },
            new Avalonia.Controls.NativeMenuItem(
                notificationsPaused ? text.ResumeNotifications : text.PauseNotifications)
            {
                Command = new ActionCommand(
                    () => NotificationPauseToggleRequested?.Invoke(this, EventArgs.Empty)),
            },
            new Avalonia.Controls.NativeMenuItemSeparator(),
            new Avalonia.Controls.NativeMenuItem(text.Exit)
            {
                Command = new ActionCommand(() => ExitRequested?.Invoke(this, EventArgs.Empty)),
            },
        };
    }

    public void UpdateTooltip(string tooltip)
    {
        ThrowIfDisposed();
        if (_trayIcon is not null)
        {
            _trayIcon.ToolTipText = tooltip;
        }
    }

    public void ShowNotification(DesktopAlertNotification notification)
    {
        if (!OperatingSystem.IsLinux() || notification is null)
        {
            return;
        }

        // Safe ArgumentList invocation via freedesktop libnotify (notify-send); no shell interpolation.
        try
        {
            var urgency = notification.Severity switch
            {
                DesktopAlertNotificationSeverity.Critical => "critical",
                DesktopAlertNotificationSeverity.Warning => "normal",
                _ => "low",
            };
            var start = new System.Diagnostics.ProcessStartInfo("notify-send")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            start.ArgumentList.Add("--app-name=TuringInsight");
            start.ArgumentList.Add($"--urgency={urgency}");
            start.ArgumentList.Add(notification.Title);
            start.ArgumentList.Add(notification.Message);
            using var proc = System.Diagnostics.Process.Start(start);
        }
        catch
        {
            // Keep tray usable when notify-send is not installed on minimal desktops.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_trayIcon is not null)
        {
            _trayIcon.IsVisible = false;
        }

        if (Avalonia.Application.Current is { } application)
        {
            Avalonia.Controls.TrayIcon.SetIcons(application, null);
        }

        _trayIcons = null;
        _trayIcon = null;
        foreach (var (_, bitmap) in _icons.Values)
        {
            bitmap.Dispose();
        }

        _icons.Clear();
    }

    private Avalonia.Controls.WindowIcon GetIcon(DesktopTrayState state)
    {
        if (_icons.TryGetValue(state, out var cached))
        {
            return cached.Icon;
        }

        var fileName = state switch
        {
            DesktopTrayState.Critical => "turing-insight-logo-critical.png",
            DesktopTrayState.Warning => "turing-insight-logo-warning.png",
            _ => "turing-insight-logo-tray.png",
        };
        using var stream = Avalonia.Platform.AssetLoader.Open(
            new Uri($"avares://TuringInsight/Assets/{fileName}"));
        var bitmap = new Avalonia.Media.Imaging.Bitmap(stream);
        var icon = new Avalonia.Controls.WindowIcon(bitmap);
        _icons[state] = (icon, bitmap);
        return icon;
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}
#endif

internal sealed class ActionCommand(Action execute) : ICommand
{
    public event EventHandler? CanExecuteChanged
    {
        add { }
        remove { }
    }

    public bool CanExecute(object? parameter) => true;

    public void Execute(object? parameter) => execute();
}
