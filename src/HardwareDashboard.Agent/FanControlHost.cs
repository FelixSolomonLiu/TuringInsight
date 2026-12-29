using System.Diagnostics;
using System.Text.Json;
using HardwareDashboard.Application.FanControl;

namespace HardwareDashboard.Agent;

internal static class FanControlHost
{
    public static async Task<int> RunAsync(string[] args)
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux()) return 2;
        if (args.Length is 3 or 4 && args[0] == "--fan-watchdog" && int.TryParse(args[1], out var owner))
            return await Task.Run(() => Guard(owner, args[2], args.Length == 4 ? args[3] : null));
        if (args.Length != 1 || args[0] is not ("--fan-control-session" or "--fan-probe")) return 2;
        try
        {
            var backend = new CombinedFanControlBackend();
            using var session = new FanControlSession(backend, id => new Guardian(id, backend.GetGuardianRestoreArgument(id)));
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
                using var delayCts = new CancellationTokenSource();
                var delayTask = Task.Delay(1000, delayCts.Token);
                var completed = await Task.WhenAny(pending, delayTask);
                if (completed == pending)
                {
                    delayCts.Cancel();
                }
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
    private static int Guard(int owner, string channelId, string? restoreArg)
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
            var channel = backend.Read().FirstOrDefault(c => c.Id == channelId);
            if (channel is null) { Console.WriteLine("MISSING"); return 4; }
            var isProfile = channel.EffectiveTier == FanControlTier.ThermalProfile;
            if (!isProfile && HasConflictingFanController())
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
                    if (isProfile && TryRestoreProfileDirect(channelId, restoreArg))
                    {
                        return 0;
                    }
                    backend.Read();
                    backend.Restore(channelId);
                    if (!isProfile && backend.Read().FirstOrDefault(c => c.Id == channelId)?.Mode == "Automatic")
                    {
                        return 0;
                    }
                }
                catch (Exception error) when (error is IOException
                    or UnauthorizedAccessException
                    or InvalidOperationException
                    or ArgumentException
                    or System.ComponentModel.Win32Exception)
                {
                }
                Thread.Sleep(500);
            }
            return 5;
        }
        finally { lease.ReleaseMutex(); }
    }

    private static bool TryRestoreProfileDirect(string channelId, string? restoreArg)
    {
        if (OperatingSystem.IsLinux() &&
            (channelId.StartsWith("os-acpi/linux", StringComparison.Ordinal) ||
             channelId.StartsWith("os-power/linux", StringComparison.Ordinal)))
        {
            var target = !string.IsNullOrWhiteSpace(restoreArg) ? restoreArg.Trim() : "balanced";
            File.WriteAllText("/sys/firmware/acpi/platform_profile", target);
            return true;
        }
        if (OperatingSystem.IsLinux() && channelId.StartsWith("oem/asus", StringComparison.Ordinal))
        {
            var target = restoreArg is "0" or "1" or "2" ? restoreArg : "0";
            File.WriteAllText("/sys/devices/platform/asus-nb-wmi/throttle_thermal_policy", target);
            return true;
        }
        if (OperatingSystem.IsWindows() &&
            channelId.StartsWith("os-power/windows", StringComparison.Ordinal) &&
            Guid.TryParse(restoreArg, out var guid))
        {
            using var proc = Process.Start(new ProcessStartInfo("powercfg.exe", $"/setactive {guid}")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            return proc is not null && proc.WaitForExit(3_000) && proc.ExitCode == 0;
        }
        return false;
    }
    private static bool HasConflictingFanController()
    {
        var processes = Process.GetProcesses();
        try
        {
            foreach (var proc in processes)
            {
                if (proc.ProcessName is "FanControl" or "MSIAfterburner" or "SIV")
                {
                    return true;
                }
            }
            return false;
        }
        finally
        {
            foreach (var proc in processes)
            {
                proc.Dispose();
            }
        }
    }
    private sealed class Guardian : IDisposable
    {
        private readonly Process _process;
        private static bool SupportsNativeGuard(string channelId)
        {
            if (OperatingSystem.IsWindows())
            {
                return channelId.StartsWith("nvapi/", StringComparison.Ordinal) ||
                       channelId.StartsWith("adlx/", StringComparison.Ordinal) ||
                       channelId.StartsWith("adl2/", StringComparison.Ordinal) ||
                       channelId.StartsWith("amd-adl/", StringComparison.Ordinal) ||
                       channelId.StartsWith("igcl/", StringComparison.Ordinal) ||
                       channelId.StartsWith("os-power/windows", StringComparison.Ordinal) ||
                       channelId.StartsWith("oem/lenovo", StringComparison.Ordinal);
            }

            if (OperatingSystem.IsLinux())
            {
                if (channelId.StartsWith("os-acpi/linux", StringComparison.Ordinal) ||
                    channelId.StartsWith("oem/asus", StringComparison.Ordinal))
                {
                    return true;
                }

                var parts = channelId.Split('/');
                return parts.Length == 3 &&
                    parts[0] == "linux-hwmon" &&
                    parts[1].StartsWith("hwmon", StringComparison.Ordinal) &&
                    parts[1].Length > 5 &&
                    parts[1].AsSpan(5).IndexOfAnyExceptInRange('0', '9') < 0 &&
                    parts[2].StartsWith("pwm", StringComparison.Ordinal) &&
                    parts[2].Length > 3 &&
                    parts[2].AsSpan(3).IndexOfAnyExceptInRange('0', '9') < 0;
            }

            return false;
        }

        public Guardian(string id, string? restoreArg = null)
        {
            var channelHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(id)))[..12];
            var lockName = OperatingSystem.IsWindows()
                ? $@"Global\TuringInsight.FanControl.Owner.{channelHash}"
                : $"TuringInsight.FanControl.Owner.{channelHash}";
            var nativeName = OperatingSystem.IsWindows() ? "turing_fan_guard.exe" : "turing_fan_guard";
            var nativePath = Path.Combine(AppContext.BaseDirectory, nativeName);
            ProcessStartInfo start;
            if (SupportsNativeGuard(id) && File.Exists(nativePath))
            {
                start = new ProcessStartInfo(nativePath)
                {
                    UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = false,
                };
                start.ArgumentList.Add("--owner");
                start.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                start.ArgumentList.Add("--channel");
                start.ArgumentList.Add(id);
                start.ArgumentList.Add("--lock-name");
                start.ArgumentList.Add(lockName);
                if (!string.IsNullOrWhiteSpace(restoreArg))
                {
                    start.ArgumentList.Add("--restore-arg");
                    start.ArgumentList.Add(restoreArg);
                }
            }
            else
            {
                start = new ProcessStartInfo(Environment.ProcessPath!)
                {
                    UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = false,
                };
                start.ArgumentList.Add("--fan-watchdog");
                start.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                start.ArgumentList.Add(id);
                if (!string.IsNullOrWhiteSpace(restoreArg))
                {
                    start.ArgumentList.Add(restoreArg);
                }
            }
            _process = Process.Start(start) ?? throw new IOException("无法启动独立风扇监护进程。");
            var ready = false;
            try
            {
                ready = _process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult() == "READY";
            }
            catch
            {
                KillAndDispose(_process);
                throw;
            }
            if (!ready)
            {
                KillAndDispose(_process);
                throw new IOException("另一个控制会话正在运行，或独立监护未就绪。");
            }
        }

        private static void KillAndDispose(Process process)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
            {
            }
            finally
            {
                process.Dispose();
            }
        }

        public void Dispose()
        {
            try
            {
                if (!_process.HasExited)
                {
                    _process.StandardInput.WriteLine("RESTORED");
                    _process.StandardInput.Flush();
                    if (!_process.WaitForExit(3000))
                    {
                        _process.Kill(entireProcessTree: true);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException)
            {
            }
            finally
            {
                _process.Dispose();
            }
        }
    }
}
