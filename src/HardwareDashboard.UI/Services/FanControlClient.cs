using System.Diagnostics;
using System.Text;
using System.Text.Json;
using HardwareDashboard.Application.FanControl;

namespace HardwareDashboard.UI.Services;

/// <summary>The optional write session has private inherited streams, separate from read-only snapshot IPC.</summary>
public sealed class FanControlClient : IDisposable
{
    private Process? _process;
    private readonly SemaphoreSlim _gate = new(1);
    private bool _disposed;
    public async Task<FanControlSnapshot> SendAsync(FanControlRequest request)
    {
        await _gate.WaitAsync();
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_process is null || _process.HasExited)
            {
                _process?.Dispose();
                var path = Path.Combine(AppContext.BaseDirectory, "TuringInsight.Agent.exe");
                if (!File.Exists(path)) throw new FileNotFoundException("运行文件夹缺少 TuringInsight.Agent.exe。");
                _process = Process.Start(new ProcessStartInfo(path)
                {
                    Arguments = "--fan-control-session", UseShellExecute = false,
                    CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                }) ?? throw new IOException("无法启动风扇 Agent。");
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
