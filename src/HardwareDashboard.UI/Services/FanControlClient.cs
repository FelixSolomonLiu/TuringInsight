using System.Diagnostics;
using System.Text;
using System.Text.Json;
using HardwareDashboard.Application.FanControl;

namespace HardwareDashboard.UI.Services;

/// <summary>The optional write session has private inherited streams, separate from read-only snapshot IPC.</summary>
public sealed class FanControlClient : IDisposable
{
    private Process? _process;
    private bool _processElevated;
    private readonly SemaphoreSlim _gate = new(1);
    private bool _disposed;
    public async Task<FanControlSnapshot> SendAsync(FanControlRequest request)
    {
        await _gate.WaitAsync();
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var needsLinuxElevation = OperatingSystem.IsLinux() &&
                request.Action is "validate" or "apply" or "set_mode" &&
                Environment.UserName != "root" &&
                File.Exists("/usr/bin/pkexec");
            if (_process is not null && !_process.HasExited && needsLinuxElevation && !_processElevated)
            {
                _process.StandardInput.Close();
                _process.WaitForExit(1_000);
                _process.Dispose();
                _process = null;
                _processElevated = false;
            }

            if (_process is null || _process.HasExited)
            {
                _process?.Dispose();
                var agentFileName = OperatingSystem.IsWindows() ? "TuringInsight.Agent.exe" : "TuringInsight.Agent";
                var path = Path.Combine(AppContext.BaseDirectory, agentFileName);
                if (!File.Exists(path)) throw new FileNotFoundException($"运行文件夹缺少 {agentFileName}。");
                var startInfo = new ProcessStartInfo(path)
                {
                    Arguments = "--fan-control-session", UseShellExecute = false,
                    CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                };
                // On Linux, probe non-elevated first; if sysfs PWM files require root and pkexec exists,
                // escalate strictly the isolated fan session via Polkit without elevating the UI process.
                if (needsLinuxElevation)
                {
                    startInfo = new ProcessStartInfo("/usr/bin/pkexec")
                    {
                        UseShellExecute = false,
                        RedirectStandardInput = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        StandardOutputEncoding = Encoding.UTF8,
                    };
                    startInfo.ArgumentList.Add(path);
                    startInfo.ArgumentList.Add("--fan-control-session");
                }
                _process = Process.Start(startInfo) ?? throw new IOException("无法启动风扇 Agent。");
                _processElevated = needsLinuxElevation;
                _process.ErrorDataReceived += (_, _) => { };
                _process.BeginErrorReadLine();
            }
            request = request with { RequestId = Guid.NewGuid().ToString(), ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(20) };
            await _process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(request));
            await _process.StandardInput.FlushAsync();
            var reply = await _process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(25));
            if (reply is null || reply.Length > 128 * 1024) throw new IOException("风扇 Agent 已停止或返回了无效数据。");
            var snapshot = JsonSerializer.Deserialize<FanControlSnapshot>(reply) ?? throw new IOException("无效的风扇响应。");
            if (snapshot.Version != 1 || snapshot.RequestId != request.RequestId) throw new IOException("风扇响应版本或关联 ID 不匹配。");
            return snapshot;
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            // EOF requests normal restoration. A stuck/dead session is handled by its independent guardian.
            if (_process is { HasExited: false }) _process.StandardInput.Close();
            if (error is TimeoutException && _process is { HasExited: false })
            {
                // End only this owned child. Its independent guardian retains the recovery lease.
                _process.Kill();
                _process.Dispose();
                _process = null;
            }
            return new([], error.Message, false);
        }
        finally { _gate.Release(); }
    }
    public void Dispose()
    {
        _disposed = true;
        if (_process is { HasExited: false }) _process.StandardInput.Close();
        _process?.Dispose();
    }
}
