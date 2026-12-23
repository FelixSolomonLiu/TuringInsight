using System.Diagnostics;
using System.Text.Json;
using HardwareDashboard.Application.FanControl;

namespace HardwareDashboard.Agent;

internal static class FanControlHost
{
    public static async Task<int> RunAsync(string[] args)
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux()) return 2;
        if (args.Length == 3 && args[0] == "--fan-watchdog" && int.TryParse(args[1], out var owner))
            return await Task.Run(() => Guard(owner, args[2]));
        if (args.Length != 1 || args[0] is not ("--fan-control-session" or "--fan-probe")) return 2;
        try
        {
            var backend = new CombinedFanControlBackend();
            using var session = new FanControlSession(backend, id => new Guardian(id));
            FanControlSnapshot IncludeMotherboard(FanControlSnapshot snapshot) => OperatingSystem.IsLinux()
                ? snapshot with
                {
                    Message = snapshot.Message + (snapshot.Channels.Any(c => c.EffectiveTier == FanControlTier.PwmControl) ? "" :
                        " 未检测到可写 /sys/class/hwmon/*/pwm* 风扇通道；部分机型已自动提供 ACPI 档位降级。") +
                        (string.IsNullOrWhiteSpace(backend.Diagnostic) ? "" : " " + backend.Diagnostic),
                }
                : snapshot with
                {
                    Message = snapshot.Message + (snapshot.Channels.Any(c => c.EffectiveTier == FanControlTier.PwmControl) ? "" :
                        " 未检测到可直接调速的 PWM 通道；已按本机硬件自动提供档位模式或只读诊断。"),
                };
            if (args[0] == "--fan-probe")
            {
                Console.WriteLine(JsonSerializer.Serialize(IncludeMotherboard(session.Snapshot())));
                return 0;
            }
            var pending = Console.In.ReadLineAsync();
            while (true)
            {
                var completed = await Task.WhenAny(pending, Task.Delay(1000));
                session.Tick();
                if (completed != pending) continue;
                var line = await pending;
                if (line is null) break;
                if (line.Length > 8192) break;
                FanControlSnapshot reply;
                try
                {
                    var request = JsonSerializer.Deserialize<FanControlRequest>(line) ?? throw new JsonException();
                    reply = IncludeMotherboard(await session.ExecuteAsync(request)) with { RequestId = request.RequestId };
                    if (request.Action != "probe") Audit(request, reply);
                }
                catch (Exception error) when (error is JsonException or ArgumentException or IOException)
                { reply = new([], error.Message, false); }
                Console.WriteLine(JsonSerializer.Serialize(reply));
                pending = Console.In.ReadLineAsync();
            }
            return 0;
        }
        catch (Exception error)
        {
            Console.WriteLine(JsonSerializer.Serialize(new FanControlSnapshot([], $"风扇接口不可用：{error.Message}", false)));
            return 1;
        }
    }
    private static void Audit(FanControlRequest request, FanControlSnapshot reply)
    {
        try
        {
            var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TuringInsight");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "fan-control-audit.log");
            if (File.Exists(path) && new FileInfo(path).Length > 2 * 1024 * 1024) File.Move(path, path + ".previous", true);
            File.AppendAllText(path, JsonSerializer.Serialize(new { Utc = DateTimeOffset.UtcNow, request.RequestId,
                request.Action, request.ChannelId, request.Mode, request.Duty, reply.Success, reply.Message }) + Environment.NewLine);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { Console.Error.WriteLine("Fan audit log unavailable: " + error.Message); }
    }
    private static int Guard(int owner, string channelId)
    {
        var channelHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(channelId)))[..12];
        var mutexName = OperatingSystem.IsWindows()
            ? $@"Global\TuringInsight.FanControl.Owner.{channelHash}"
            : $"TuringInsight.FanControl.Owner.{channelHash}";
        using var lease = new Mutex(true, mutexName, out var acquired);
        if (!acquired) { Console.WriteLine("BUSY"); return 3; }
        try
        {
            using var backend = new CombinedFanControlBackend();
            var channel = backend.Read().Single(c => c.Id == channelId);
            var isProfile = channel.EffectiveTier == FanControlTier.ThermalProfile;
            if (!isProfile && Process.GetProcesses().Any(p => p.ProcessName is "FanControl" or "MSIAfterburner" or "SIV"))
            { Console.WriteLine("BUSY"); return 3; }
            if (!channel.HasWriteInterface || (!isProfile && channel.Mode != "Automatic")) return 4;
            using var parent = Process.GetProcessById(owner);
            Console.WriteLine("READY");
            var release = Console.In.ReadLineAsync();
            var exited = parent.WaitForExitAsync();
            if (Task.WhenAny(release, exited).GetAwaiter().GetResult() == release && release.GetAwaiter().GetResult() == "RESTORED") return 0;
            for (var attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    backend.Read();
                    backend.Restore(channelId);
                    if (isProfile || backend.Read().Single(c => c.Id == channelId).Mode == "Automatic") return 0;
                }
                catch (IOException) { }
                Thread.Sleep(500);
            }
            return 5;
        }
        finally { lease.ReleaseMutex(); }
    }
    private sealed class Guardian : IDisposable
    {
        private readonly Process _process;
        public Guardian(string id)
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            };
            start.ArgumentList.Add("--fan-watchdog");
            start.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            start.ArgumentList.Add(id);
            _process = Process.Start(start) ?? throw new IOException("无法启动独立风扇监护进程。");
            if (_process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult() != "READY")
                throw new IOException("另一个控制会话正在运行，或独立监护未就绪。");
        }
        public void Dispose()
        {
            _process.StandardInput.WriteLine("RESTORED");
            _process.StandardInput.Flush();
            _process.WaitForExit(3000);
            _process.Dispose();
        }
    }
}
