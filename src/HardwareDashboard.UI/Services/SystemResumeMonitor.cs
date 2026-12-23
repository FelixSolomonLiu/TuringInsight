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
        return OperatingSystem.IsLinux()
            ? new LinuxLogin1ResumeMonitor()
            : new NoopSystemResumeMonitor();
#endif
    }

    private sealed class LinuxLogin1ResumeMonitor : ISystemResumeMonitor
    {
        private readonly System.Diagnostics.Process? _process;
        private bool _disposed;

        public event EventHandler? Resumed;

        public LinuxLogin1ResumeMonitor()
        {
            try
            {
                var start = new System.Diagnostics.ProcessStartInfo("gdbus")
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                };
                start.ArgumentList.Add("monitor");
                start.ArgumentList.Add("--system");
                start.ArgumentList.Add("--dest");
                start.ArgumentList.Add("org.freedesktop.login1");
                start.ArgumentList.Add("--object-path");
                start.ArgumentList.Add("/org/freedesktop/login1");
                _process = System.Diagnostics.Process.Start(start);
                if (_process is not null)
                {
                    _process.OutputDataReceived += OnOutputLine;
                    _process.BeginOutputReadLine();
                }
            }
            catch
            {
                // Keep app resilient when gdbus / systemd-logind is unavailable.
            }
        }

        private void OnOutputLine(object sender, System.Diagnostics.DataReceivedEventArgs e)
        {
            if (!_disposed && e.Data is not null &&
                e.Data.Contains("PrepareForSleep", StringComparison.Ordinal) &&
                e.Data.Contains("false", StringComparison.OrdinalIgnoreCase))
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
            if (_process is not null)
            {
                try
                {
                    _process.OutputDataReceived -= OnOutputLine;
                    if (!_process.HasExited)
                    {
                        _process.Kill(true);
                    }
                }
                catch
                {
                    // Best-effort shutdown cleanup.
                }
                finally
                {
                    _process.Dispose();
                }
            }
        }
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
