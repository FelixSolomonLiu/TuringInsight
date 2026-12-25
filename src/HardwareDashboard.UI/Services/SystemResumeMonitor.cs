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
                    _process.ErrorDataReceived += OnErrorLine;
                    _process.BeginOutputReadLine();
                    _process.BeginErrorReadLine();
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

        private static void OnErrorLine(object sender, System.Diagnostics.DataReceivedEventArgs e)
        {
            // Drain stderr asynchronously so gdbus warnings can never fill the pipe buffer.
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
                    _process.ErrorDataReceived -= OnErrorLine;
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
    private const uint WmPowerBroadcast = 0x0218;
    private const nint PbtApmResumeSuspend = 0x0007;
    private const nint PbtApmResumeAutomatic = 0x0012;

    private readonly Win32MessageWindow _window;
    private long _lastResumeTicks;
    private bool _disposed;

    public WindowsSystemResumeMonitor()
    {
        _window = new Win32MessageWindow("Power", OnWindowMessage);
    }

    public event EventHandler? Resumed;

    private (bool Handled, nint Result) OnWindowMessage(nint hwnd, uint msg, nint wparam, nint lparam)
    {
        if (!_disposed && msg == WmPowerBroadcast &&
            (wparam == PbtApmResumeSuspend || wparam == PbtApmResumeAutomatic))
        {
            var now = Environment.TickCount64;
            var prev = Interlocked.Exchange(ref _lastResumeTicks, now);
            if (prev == 0 || now - prev >= 2_000)
            {
                Resumed?.Invoke(this, EventArgs.Empty);
            }
        }

        return (false, 0);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _window.Dispose();
    }
}
#endif
