// SPDX-License-Identifier: GPL-3.0-or-later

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
    private readonly System.Windows.Forms.NotifyIcon _notifyIcon = new();
    private readonly Dictionary<DesktopTrayState, System.Drawing.Icon> _icons = new();
    private System.Windows.Forms.ContextMenuStrip? _menu;
    private bool _disposed;

    public event EventHandler? OpenRequested;

    public event EventHandler? QuickOverviewRequested;

    public event EventHandler<TaskbarOverviewAnchor>? TaskbarOverviewRequested;

    public event EventHandler? NotificationPauseToggleRequested;

    public event EventHandler? ExitRequested;

    public bool SupportsSystemNotifications => true;

    public void Start(DesktopTrayText text, DesktopTrayState state, bool notificationsPaused)
    {
        ThrowIfDisposed();
        _notifyIcon.MouseClick += OnMouseClick;
        _notifyIcon.BalloonTipClicked += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);
        Update(text, state, notificationsPaused);
        _notifyIcon.Visible = true;
    }

    public void Update(DesktopTrayText text, DesktopTrayState state, bool notificationsPaused)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(text);
        _notifyIcon.Text = Truncate(text.ToolTip, 63);
        _notifyIcon.Icon = GetIcon(state);

        _menu?.Dispose();
        _menu = new System.Windows.Forms.ContextMenuStrip();
        if (!string.IsNullOrWhiteSpace(text.TaskbarOverview))
        {
            _menu.Items.Add(text.TaskbarOverview, null, (_, _) => RequestTaskbarOverview());
        }
        _menu.Items.Add(text.Open, null, (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty));
        if (!string.IsNullOrWhiteSpace(text.QuickOverview))
        {
            _menu.Items.Add(text.QuickOverview, null,
                (_, _) => QuickOverviewRequested?.Invoke(this, EventArgs.Empty));
        }
        _menu.Items.Add(
            notificationsPaused ? text.ResumeNotifications : text.PauseNotifications,
            null,
            (_, _) => NotificationPauseToggleRequested?.Invoke(this, EventArgs.Empty));
        _menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        _menu.Items.Add(text.Exit, null, (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty));
        // Right-click now opens the modern TaskbarOverviewWindow flyout directly instead of
        // the legacy white WinForms ContextMenuStrip.
        _notifyIcon.ContextMenuStrip = null;
    }

    public void UpdateTooltip(string tooltip)
    {
        ThrowIfDisposed();
        _notifyIcon.Text = Truncate(tooltip, 63);
    }

    public void ShowNotification(DesktopAlertNotification notification)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(notification);
        _notifyIcon.BalloonTipTitle = Truncate(notification.Title, 63);
        _notifyIcon.BalloonTipText = Truncate(notification.Message, 255);
        _notifyIcon.BalloonTipIcon = notification.Severity switch
        {
            DesktopAlertNotificationSeverity.Critical => System.Windows.Forms.ToolTipIcon.Error,
            DesktopAlertNotificationSeverity.Warning => System.Windows.Forms.ToolTipIcon.Warning,
            _ => System.Windows.Forms.ToolTipIcon.Info,
        };
        _notifyIcon.ShowBalloonTip(6_000);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _notifyIcon.Visible = false;
        _menu?.Dispose();
        _notifyIcon.Dispose();
        foreach (var icon in _icons.Values)
        {
            icon.Dispose();
        }

        _icons.Clear();
    }

    private void OnMouseClick(object? sender, System.Windows.Forms.MouseEventArgs args)
    {
        if (args.Button == System.Windows.Forms.MouseButtons.Left)
        {
            OpenRequested?.Invoke(this, EventArgs.Empty);
        }
        else if (args.Button == System.Windows.Forms.MouseButtons.Right)
        {
            RequestTaskbarOverview();
        }
    }

    private void RequestTaskbarOverview()
    {
        var point = System.Windows.Forms.Cursor.Position;
        TaskbarOverviewRequested?.Invoke(this, new TaskbarOverviewAnchor(point.X, point.Y));
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private static string Truncate(string value, int maximumLength) =>
        value.Length <= maximumLength ? value : value[..maximumLength];

    private System.Drawing.Icon GetIcon(DesktopTrayState state)
    {
        if (_icons.TryGetValue(state, out var icon))
        {
            return icon;
        }

        icon = TryLoadApplicationIcon(state);
        if (icon is not null)
        {
            _icons[state] = icon;
            return icon;
        }

        return state switch
        {
            DesktopTrayState.Critical => System.Drawing.SystemIcons.Error,
            DesktopTrayState.Warning => System.Drawing.SystemIcons.Warning,
            _ => System.Drawing.SystemIcons.Application,
        };
    }

    private static System.Drawing.Icon? TryLoadApplicationIcon(DesktopTrayState state)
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
            using var icon = new System.Drawing.Icon(resource);
            return (System.Drawing.Icon)icon.Clone();
        }
        catch (Exception)
        {
            // Keep the tray usable on development hosts or damaged packages where
            // the embedded brand resource cannot be resolved.
        }

        if (state != DesktopTrayState.Normal)
        {
            return null;
        }

        var processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath))
        {
            try
            {
                return System.Drawing.Icon.ExtractAssociatedIcon(processPath);
            }
            catch (ArgumentException)
            {
                // Keep the tray available if a host platform does not expose an
                // associated executable icon (for example during development).
            }
        }

        return null;
    }
}
#else
internal sealed class AvaloniaDesktopTrayService : IDesktopTrayService
{
    private Avalonia.Controls.TrayIcon? _trayIcon;
    private Avalonia.Controls.TrayIcons? _trayIcons;
    private readonly Dictionary<DesktopTrayState, Avalonia.Controls.WindowIcon> _icons = new();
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
            System.Diagnostics.Process.Start(start);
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
        _icons.Clear();
    }

    private Avalonia.Controls.WindowIcon GetIcon(DesktopTrayState state)
    {
        if (_icons.TryGetValue(state, out var icon))
        {
            return icon;
        }

        var fileName = state switch
        {
            DesktopTrayState.Critical => "turing-insight-logo-critical.png",
            DesktopTrayState.Warning => "turing-insight-logo-warning.png",
            _ => "turing-insight-logo-tray.png",
        };
        using var stream = Avalonia.Platform.AssetLoader.Open(
            new Uri($"avares://TuringInsight/Assets/{fileName}"));
        icon = new Avalonia.Controls.WindowIcon(new Avalonia.Media.Imaging.Bitmap(stream));
        _icons[state] = icon;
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
