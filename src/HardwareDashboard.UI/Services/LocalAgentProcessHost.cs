// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using HardwareDashboard.Application;
using HardwareDashboard.Contracts;

namespace HardwareDashboard.UI.Services;

/// <summary>
/// Starts only the Agent process supplied beside the dashboard executable. Advanced sensor mode
/// requires an explicit UAC decision for a read-only child process; it never installs anything or
/// passes hardware-control arguments.
/// </summary>
public sealed class LocalAgentProcessHost : IDisposable
{
    public const string DefaultPipeName = ProductBrand.AgentPipeName;

    private readonly LocalAgentLog _log;
    private readonly bool _requestElevation;
    private readonly int _intervalMilliseconds;
    private readonly string _pipeName;
    private Process? _process;
    private bool _disposed;

    public LocalAgentProcessHost(
        bool requestElevation = false,
        string? logPath = null,
        int intervalMilliseconds = 1_000,
        string pipeName = DefaultPipeName)
    {
        if (intervalMilliseconds is < 250 or > 10_000)
        {
            throw new ArgumentOutOfRangeException(
                nameof(intervalMilliseconds),
                intervalMilliseconds,
                "Agent sampling interval must be between 250 and 10000 milliseconds.");
        }

        _requestElevation = requestElevation;
        _intervalMilliseconds = intervalMilliseconds;
        if (string.IsNullOrWhiteSpace(pipeName) || pipeName.Length > 128 ||
            pipeName.IndexOfAny(['\\', '/', '\0']) >= 0)
        {
            throw new ArgumentException("The Agent pipe name must be a non-empty local name no longer than 128 characters.", nameof(pipeName));
        }

        _pipeName = pipeName;
        _log = new LocalAgentLog(logPath);
    }

    public string LogPath => _log.Path;

    /// <summary>Writes lifecycle-only audit information without including telemetry values.</summary>
    public void WriteAudit(string message) => _log.Write(message);

    /// <summary>
    /// Raised only for an Agent process that exits while this host is still
    /// active. UI shutdown deliberately suppresses the event, so callers can
    /// distinguish an unexpected Agent loss from normal ownership cleanup.
    /// </summary>
    public event EventHandler<AgentProcessExitedEventArgs>? Exited;

    public AgentProcessStartResult TryStart()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!OperatingSystem.IsWindows())
        {
            return new AgentProcessStartResult(
                false,
                "UNSUPPORTED",
                "Windows named pipes are unavailable on this OS.",
                null,
                LogPath);
        }

        if (_process is { HasExited: false })
        {
            return new AgentProcessStartResult(true, "RUNNING", null, _process.Id, LogPath);
        }

        if (IsPipeServiceLeaseOwned(_pipeName))
        {
            _log.Write("Reusing the existing read-only Agent service.");
            return new AgentProcessStartResult(true, "RUNNING", null, null, LogPath);
        }

        var executablePath = Path.Combine(AppContext.BaseDirectory, $"{ProductBrand.AgentEnglishName}.exe");
        if (!File.Exists(executablePath))
        {
            _log.Write($"Agent executable was not found: {executablePath}");
            return new AgentProcessStartResult(false, "NOT PACKAGED", executablePath, null, LogPath);
        }

        try
        {
            _process?.Dispose();
            var startInfo = new ProcessStartInfo
            {
                FileName = executablePath,
                Arguments = $"--local --pipe {_pipeName} --interval-ms {_intervalMilliseconds} --idle-exit-ms 30000 --parent-pid {Environment.ProcessId}",
                UseShellExecute = _requestElevation,
                Verb = _requestElevation ? "runas" : string.Empty,
                WorkingDirectory = AppContext.BaseDirectory,
            };
            if (_requestElevation)
            {
                // The UAC consent dialog is owned by Windows, but the read-only Agent itself is
                // a background service. Never leave a second console window on the user's desktop.
                startInfo.WindowStyle = ProcessWindowStyle.Hidden;
            }
            else
            {
                startInfo.CreateNoWindow = true;
                startInfo.WindowStyle = ProcessWindowStyle.Hidden;
                startInfo.RedirectStandardOutput = true;
                startInfo.RedirectStandardError = true;
            }

            _process = Process.Start(startInfo);
            if (_process is null)
            {
                _log.Write("Agent Process.Start returned null.");
                return new AgentProcessStartResult(false, "START FAILED", "Process.Start returned null.", null, LogPath);
            }

            _process.EnableRaisingEvents = true;
            _process.OutputDataReceived += OnOutputDataReceived;
            _process.ErrorDataReceived += OnErrorDataReceived;
            _process.Exited += OnExited;
            if (!_requestElevation)
            {
                _process.BeginOutputReadLine();
                _process.BeginErrorReadLine();
            }

            _log.Write($"{(_requestElevation ? "Elevated" : "Current-user")} Agent started with process id {_process.Id}.");
            return new AgentProcessStartResult(true, "STARTING", null, _process.Id, LogPath);
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or System.ComponentModel.Win32Exception
            or InvalidOperationException
            or NotSupportedException)
        {
            var reason = exception is System.ComponentModel.Win32Exception win32
                ? $"Win32Exception (native code {win32.NativeErrorCode})"
                : exception.GetType().Name;
            _log.Write($"Agent start failed: {reason}.");
            return new AgentProcessStartResult(false, "START FAILED", reason, null, LogPath);
        }
    }

    private static bool IsPipeServiceLeaseOwned(string pipeName)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            using var lease = Mutex.OpenExisting($"Local\\{ProductBrand.AgentInstanceId}.{pipeName}");
            try
            {
                if (!lease.WaitOne(0))
                {
                    return true;
                }

                lease.ReleaseMutex();
                return false;
            }
            catch (AbandonedMutexException)
            {
                // Windows granted ownership to this caller; releasing it lets a fresh Agent
                // acquire a new lease instead of treating a dead process as healthy.
                lease.ReleaseMutex();
                return false;
            }
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            // An elevated Agent may have a tighter ACL than its UI. Starting another process is
            // worse than a temporary reconnect attempt, so conservatively reuse the existing one.
            return true;
        }
    }

    private void OnOutputDataReceived(object sender, DataReceivedEventArgs args)
    {
        if (!string.IsNullOrWhiteSpace(args.Data))
        {
            _log.Write($"agent stdout: {args.Data}");
        }
    }

    private void OnErrorDataReceived(object sender, DataReceivedEventArgs args)
    {
        if (!string.IsNullOrWhiteSpace(args.Data))
        {
            _log.Write($"agent stderr: {args.Data}");
        }
    }

    private void OnExited(object? sender, EventArgs args)
    {
        if (sender is not Process process)
        {
            return;
        }

        int? exitCode;
        try
        {
            exitCode = process.ExitCode;
        }
        catch (InvalidOperationException)
        {
            exitCode = null;
        }

        _log.Write($"Agent exited with code {exitCode?.ToString() ?? "unknown"}.");
        if (!_disposed)
        {
            Exited?.Invoke(this, new AgentProcessExitedEventArgs(process.Id, exitCode));
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_process is { HasExited: false } process)
        {
            try
            {
                _log.Write($"Stopping Agent process {process.Id} because the UI is closing.");
                process.Kill(entireProcessTree: false);
            }
            catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // Elevated child processes can deny termination to the non-elevated UI. The Agent
                // watches its parent PID and exits itself in that case.
            }
        }

        _process?.Dispose();
        _process = null;
    }
}

public sealed record AgentProcessStartResult(
    bool Started,
    string State,
    string? Diagnostic,
    int? ProcessId = null,
    string? LogPath = null);

public sealed record AgentProcessExitedEventArgs(int ProcessId, int? ExitCode);
