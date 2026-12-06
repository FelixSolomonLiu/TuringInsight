// SPDX-License-Identifier: GPL-3.0-or-later

namespace HardwareDashboard.UI.Services;

/// <summary>
/// Provides the one platform lifecycle signal needed by telemetry: Windows
/// resume. Non-Windows builds keep a no-op implementation so cross-platform
/// compilation does not gain a hidden Windows dependency.
/// </summary>
public interface ISystemResumeMonitor : IDisposable
{
    event EventHandler? Resumed;
}

public static class SystemResumeMonitor
{
    public static ISystemResumeMonitor Create()
    {
#if WINDOWS
        return new WindowsSystemResumeMonitor();
#else
        return new NoopSystemResumeMonitor();
#endif
    }

    private sealed class NoopSystemResumeMonitor : ISystemResumeMonitor
    {
        public event EventHandler? Resumed
        {
            add { }
            remove { }
        }

        public void Dispose()
        {
        }
    }
}

#if WINDOWS
internal sealed class WindowsSystemResumeMonitor : ISystemResumeMonitor
{
    private bool _disposed;

    public WindowsSystemResumeMonitor()
    {
        Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    public event EventHandler? Resumed;

    private void OnPowerModeChanged(object? sender, Microsoft.Win32.PowerModeChangedEventArgs args)
    {
        if (!_disposed && args.Mode == Microsoft.Win32.PowerModes.Resume)
        {
            Resumed?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerModeChanged;
    }
}
#endif
