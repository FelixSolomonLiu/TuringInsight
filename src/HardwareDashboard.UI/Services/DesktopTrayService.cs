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
    string Exit);

public interface IDesktopTrayService : IDisposable
{
    event EventHandler? OpenRequested;

    event EventHandler? NotificationPauseToggleRequested;

    event EventHandler? ExitRequested;

    bool SupportsSystemNotifications { get; }

    void Start(DesktopTrayText text, DesktopTrayState state, bool notificationsPaused);

    void Update(DesktopTrayText text, DesktopTrayState state, bool notificationsPaused);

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
    private System.Drawing.Icon? _applicationIcon;
    private System.Windows.Forms.ContextMenuStrip? _menu;
    private bool _disposed;

    public event EventHandler? OpenRequested;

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
        _notifyIcon.Icon = state switch
        {
            DesktopTrayState.Critical => System.Drawing.SystemIcons.Error,
            DesktopTrayState.Warning => System.Drawing.SystemIcons.Warning,
            _ => _applicationIcon ??= TryLoadApplicationIcon() ?? System.Drawing.SystemIcons.Application,
        };

        _menu?.Dispose();
        _menu = new System.Windows.Forms.ContextMenuStrip();
        _menu.Items.Add(text.Open, null, (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty));
        _menu.Items.Add(
            notificationsPaused ? text.ResumeNotifications : text.PauseNotifications,
            null,
            (_, _) => NotificationPauseToggleRequested?.Invoke(this, EventArgs.Empty));
        _menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        _menu.Items.Add(text.Exit, null, (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty));
        _notifyIcon.ContextMenuStrip = _menu;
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
        _applicationIcon?.Dispose();
        _applicationIcon = null;
    }

    private void OnMouseClick(object? sender, System.Windows.Forms.MouseEventArgs args)
    {
        if (args.Button == System.Windows.Forms.MouseButtons.Left)
        {
            OpenRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private static string Truncate(string value, int maximumLength) =>
        value.Length <= maximumLength ? value : value[..maximumLength];

    private static System.Drawing.Icon? TryLoadApplicationIcon()
    {
        var processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath))
        {
            try
            {
                return System.Drawing.Icon.ExtractAssociatedIcon(processPath)
                    ;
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
    private static readonly Uri ApplicationLogoUri =
        new("avares://HardwareDashboard.UI/Assets/turing-insight-logo.png");
    private const string NormalIcon = "iVBORw0KGgoAAAANSUhEUgAAACAAAAAgCAYAAABzenr0AAAAAXNSR0IArs4c6QAAAARnQU1BAACxjwv8YQUAAAAJcEhZcwAADsMAAA7DAcdvqGQAAALtSURBVFhH7Vc7iFNBFE1pJYuILIIYhPXDKuKK+EOJKMsq6kuUBdFCt1ELEUGLgCAiglqtjdosBLRYbdxGFARREBstIjYp9j1fI2xhIYLkvVTjnMncyZ33STIhFqIXDiQz954znzt35hX+219pZ0OxzFuMSkmgXbv8GfP86Fw5aC2U/SgqB7HIhuq/qEOGY5idJK+nxbrAjxqVxWhKUwxunh9f4cTHGz/F7rkFseH8NbHWO20wNnNZ7Hz4TBz59M0eSNCa1VTuJglqnAwCK8YnxPLiWFdsqd5VA2Wxr5zzoxw0q0SAWRWnZzLF8jC6b1IcePGRD2JeU/c27B0FTn34mpo1yLffmxOl5+8Ndtx/oraC+wHoM4PoNzmls0m4JGnG8lpIbtOqXaWOvx8veaEY0TLZhlESGWZFRCPrN9uz6QKs2sqJPSZ206Xrpq/it+5oqWyTTm/hePTLdyVKJFtvzFoivYCTQrGAyQd5PLVU2rA80kEVGSwlBa8+eKzrsudh3ZkLhoNP4EQYb9SStumCo5xwrikYW0HtLuCrgMFQOyqqlrSt4jdPkRNmTcGHXn82wS6YfNcwHMiJTl+zqiVt4wnIkwhJ1Ql2A88jqpJeEN3Ukra1L5t2IM46BWIm1O4CCBIHjia15w+A5QCvfHsfvzTBLkAccaCeUHtuDnhhVCSnbbcfmGCeQC5A0SKO8au3TDsmqiXTJh1UFeQJBOx/+sYi7wXE8/3HiVB9shpqqWzD/hAJrlwiQFKiOFFfL6w5fNLE4jfrq2mpbGsXo3gJzhDkpyHjhksBM+fiWAWTxLLI5RYhbvwRgqUnMgJqO+4FWhFUSfzHnvNlB5BLxOX0OFFvOx3Y7SGSFOTttnhcd3qUwBlBRODyKMEWWLXDj0OcME3dv6l80LcjAdmMI5V8J0AUW5Nxb9QHEueGO5xuySSsmSZQCeJHQ/tWmA5/jUrSmlzOH0khC+3++b6yfVBDJUO9SGIo3wH/mBUKvwG1oKl1UHww7gAAAABJRU5ErkJggg==";
    private const string WarningIcon = "iVBORw0KGgoAAAANSUhEUgAAACAAAAAgCAYAAABzenr0AAAAAXNSR0IArs4c6QAAAARnQU1BAACxjwv8YQUAAAAJcEhZcwAADsMAAA7DAcdvqGQAAALnSURBVFhH7Vc7aFRBFN3S0koUJX4woixClCAsolGUsKBB/BCCkRlTCMFCBREURCRNEAS1iYWIFoGgTRAl7221lZ1gYSFW2qWSwO6GlM85zznjnbfv7e6ssRC9cNjdmbnnzJ25c2e29N/+SkvqekMz0seyQLsd8GesFenLrZpabEZqrRXrJBemvxHpaeuyPpZGGKuPuYJFiNRn81m1FP1bM9Y3JPH3t5eS1zOjybXxA8n5E/scps8NJfP3TibfXk34E6mpR5Yq3FZj9UKSQaA8uDUZ2LapI2auVNKJ0s9sWRScH40lfZsEiOpitZwrVoSR4V3J+7kzbhKtWC1Y6u5mHKp0/DI/3hY1yOdujiT1J6cdnt85nm6FHAegj1w9J6dMuCxpdnmzyG5TZWi7G294l1fqeqOVyTfMkmSIikSDO7d40XQCVu1gecD53pocdn2rNTVrpfLN7FUdA5cXJ1NRkjy4etgT6QacFPoCLh/M8bRS7YblYZHBUtJ5tLK747IXYWpsv+OQATRivddK+oaCw0E413TGVrA9BHIVMBnXZyqqlfStuaQnOAhR0/nDs7O/nAPw6eUFx4GcYDuOuJX0TSagTCIkFdtDIfOIVdKs9H0r6Vt62VhHnHU6IhK2hwCC5MDRZHvhBGQOyMr3ZrbqnEMAP3Kgnri+ohxYi/QODnp8/Yhz9hIoACha5Lg7dci1I1Ar2W6sgjKBgPjhKY+8G+Av9x8nAu2ohlYq37A/JMGVSwIkJYoT+7ph7Oge54vvbMcNa6XyLS1GZpYYDEF5GtpvuHYgcimOVWASo8gVFiFp8hGCpScZgdqOe4ErgiqJ39hzuewAcolcQY8TvO3o2OkhkhWU7VIcuRX0KElfvuJaDnmUYAv82qG+4oRZ6t4N+cDbkUA240hl3wkQxdZk7w0E0Ze4NNzhRU9xP9Is1NN1+6/Qeqc3/3ykqpV8MQL9aqGnbO/XUMlQL7IwE/j9/wH/mJVKPwDGV34gaIe21QAAAABJRU5ErkJggg==";
    private const string CriticalIcon = "iVBORw0KGgoAAAANSUhEUgAAACAAAAAgCAYAAABzenr0AAAAAXNSR0IArs4c6QAAAARnQU1BAACxjwv8YQUAAAAJcEhZcwAADsMAAA7DAcdvqGQAAALqSURBVFhH7Vc9aFRBEL7S0kLQgD8h+BOUAyWKYhSOiJIQlIhogmI8CMbkvYOIf+/FJlrFLp1Wco2QwiJgI1ba2WklNoKFhWAjVlq9db53O3uze/vubi+xEB34IHm7832zs7Oze6X/9leaura0ScVJpQX0XU/5M6aipJrF6VoWJz9VnCof8vH5dE67bIxhdUT83idYhCxKPmZROqopejcSvimJf83dVS/OTqrbR06oyf2HDGpDx9Xz8Yvq28yCE8jiiqYKNxKvSzIIlPt2ql1b+tri0ckzeaAmiDh5GVwftN8pE2BV0+Uhr1gRRgYG1bupmWYQUbqqqTsb9o4dv1RrLasG+dPT59TbS1WDZ6Pn862Q8wCMmSC6LU5ZcC6pm14X7jYN9+8284n3q1pY2qxl/IYomQyrYqK9W7dbq2kHZO3wjgHje/9YxYxREMtaym+U/teY+GP2Vi7KJCuVMUukE3BS2BfgesDx1FKthvRwk0Eq2Xlsz4G2aS/C9YNHDYe1gNrioJa0rdFSG5NwrtkZW2GcAyCzgGDMGHVULWlbFt+b4klYNTt/uDLbdA7Ap+l5w4GaMGN0xLWkbbIAZRGhqIxzIGQdNbtk8kBL2obUsCPOOjtiJfw9BBBkDhzN5lhRAKIGZOd7NXFZOHcP+DEH+okZK6oBdSPp50mPT40bZ6uAAoCmxRwPh0fEWFLRkq3GXVAWEPDmwlVB0Bnwl/uPE4Hv6IZaym/YHybBlcsEKEo0Jx7rhIl9ZeOLv/k7BVDXUn5rNCPq2TQZgvI0uDecD1i5FEcWuIjzJlfUhKRRAOYRgtQzGQO9HfcCZwRdEv9jz2XaAdQScwU9TiiINXZs9xBxBeV3Sxy1FfIoweTcSROEPEqwBbJ3EM9nnDBN3b3l9aBvRwaqGUfKfSdAFFvj3hv5InoRl0Yky0VPcblSF1ktebJhvxVUdGcbBVKnjHz3iTEwTljtqtp7tUbLRr+wQcLr/x3wj1mp9Btw6To+9PJDZQAAAABJRU5ErkJggg==";

    private Avalonia.Controls.TrayIcon? _trayIcon;
    private Avalonia.Controls.TrayIcons? _trayIcons;
    private readonly Dictionary<DesktopTrayState, Avalonia.Controls.WindowIcon> _icons = new();
    private bool _disposed;

    public event EventHandler? OpenRequested;

    public event EventHandler? NotificationPauseToggleRequested;

    public event EventHandler? ExitRequested;

    public bool SupportsSystemNotifications => false;

    public void Start(DesktopTrayText text, DesktopTrayState state, bool notificationsPaused)
    {
        ThrowIfDisposed();
        _trayIcon = new Avalonia.Controls.TrayIcon
        {
            Command = new ActionCommand(() => OpenRequested?.Invoke(this, EventArgs.Empty)),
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
            new Avalonia.Controls.NativeMenuItem(text.Open)
            {
                Command = new ActionCommand(() => OpenRequested?.Invoke(this, EventArgs.Empty)),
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

    public void ShowNotification(DesktopAlertNotification notification)
    {
        // Avalonia's cross-platform tray API has no portable notification surface.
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

        var encoded = state switch
        {
            DesktopTrayState.Critical => CriticalIcon,
            DesktopTrayState.Warning => WarningIcon,
            _ => null,
        };
        using var stream = encoded is null
            ? Avalonia.Platform.AssetLoader.Open(ApplicationLogoUri)
            : new MemoryStream(Convert.FromBase64String(encoded));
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
