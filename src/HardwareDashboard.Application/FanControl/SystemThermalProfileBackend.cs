// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Text.RegularExpressions;

namespace HardwareDashboard.Application.FanControl;

/// <summary>
/// Universal Tier-B fallback across ANY PC/laptop whose EC locks direct PWM writes:
/// - Linux: /sys/firmware/acpi/platform_profile (quiet / balanced / performance).
/// - Windows: native powercfg power schemes (Quiet / Balanced / Performance), strictly
///   choosing from already-existing OS schemes without inventing registry hacks.
/// </summary>
public sealed class SystemThermalProfileBackend : IFanControlBackend
{
    public const string WindowsChannelId = "os-power/windows/scheme";
    public const string LinuxChannelId = "os-acpi/linux/platform_profile";

    private readonly string _linuxProfilePath;
    private readonly string _linuxChoicesPath;
    private readonly Func<string, (int ExitCode, string Output)> _runCommand;
    private readonly bool _usesDefaultRunner;
    private string? _originalLinuxProfile;
    private string? _originalWindowsGuid;
    private bool _windowsSchemesCached;
    private bool _owned;
    private readonly Dictionary<string, string> _windowsSchemeGuids = new(StringComparer.OrdinalIgnoreCase);

    public SystemThermalProfileBackend(
        string? linuxSysRoot = null,
        Func<string, (int ExitCode, string Output)>? commandRunner = null)
    {
        var root = string.IsNullOrWhiteSpace(linuxSysRoot) ? "/sys" : linuxSysRoot;
        _linuxProfilePath = Path.Combine(root, "firmware", "acpi", "platform_profile");
        _linuxChoicesPath = Path.Combine(root, "firmware", "acpi", "platform_profile_choices");
        _runCommand = commandRunner ?? RunPowerCfg;
        _usesDefaultRunner = commandRunner is null;
    }

    public string Diagnostic { get; private set; } = string.Empty;

    public FanChannel[] Read()
    {
        if (OperatingSystem.IsLinux() || File.Exists(_linuxProfilePath))
        {
            return ReadLinux();
        }

        if (OperatingSystem.IsWindows())
        {
            return ReadWindows();
        }

        return [];
    }

    private FanChannel[] ReadLinux()
    {
        if (!File.Exists(_linuxProfilePath) || !File.Exists(_linuxChoicesPath))
        {
            Diagnostic = "ACPI platform_profile not exposed by firmware.";
            return [];
        }

        try
        {
            var currentRaw = File.ReadAllText(_linuxProfilePath).Trim();
            var choices = File.ReadAllText(_linuxChoicesPath)
                .Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var modes = MapLinuxChoices(choices);
            var directWritable = CanWriteFile(_linuxProfilePath);
            var needsPolkit = !directWritable && Linux.LinuxSysfsPermissionHelper.CanElevateViaPolkit(_linuxProfilePath);
            var writable = (directWritable || needsPolkit) && modes.Length >= 2;
            Diagnostic = $"ACPI platform_profile current={currentRaw} choices=[{string.Join(",", choices)}]";
            return
            [
                new(
                    Id: LinuxChannelId,
                    Name: "ACPI Thermal Profile",
                    Device: "System Firmware",
                    Backend: "Linux ACPI platform_profile",
                    Temperature: null,
                    Rpm: null,
                    Duty: null,
                    Minimum: 0,
                    Maximum: 100,
                    HasWriteInterface: writable,
                    Verified: writable,
                    Reason: directWritable
                        ? $"当前固件档位：{NormalizeModeName(currentRaw)}（支持 {string.Join(" / ", modes)}）。"
                        : needsPolkit
                            ? $"检测到固件档位 {NormalizeModeName(currentRaw)}（需 Polkit pkexec 授权切换）。"
                            : $"检测到固件档位 {NormalizeModeName(currentRaw)}，硬件或固件保持只读。",
                    Mode: NormalizeModeName(currentRaw),
                    Owned: _owned,
                    Tier: writable ? FanControlTier.ThermalProfile : FanControlTier.ReadOnly,
                    SupportedModes: modes,
                    BlockedReasonCode: directWritable ? "PROFILE_MODE_ONLY" : needsPolkit ? "POLKIT_AUTH_REQUIRED" : "READ_ONLY_FIRMWARE",
                    ValidationProfile: "ThermalProfile"),
            ];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Diagnostic = "Failed to read ACPI platform_profile: " + ex.Message;
            return [];
        }
    }

    private FanChannel[] ReadWindows()
    {
        // Cache `powercfg /list` once per session and read active scheme via native PowerGetActiveScheme
        // (eliminates 120–180 powercfg.exe subprocess spawns/minute during active fan-page polling).
        string? activeGuid = null;
        string activeMode = "Balanced";
        int nativeActiveMode = Native.TiNativeConstants.PowerBalanced;
        var hasNativeActive = _usesDefaultRunner && Native.TuringNativeInterop.TryGetPowerSchemeMode(out nativeActiveMode);
        if (hasNativeActive)
        {
            activeMode = nativeActiveMode switch
            {
                Native.TiNativeConstants.PowerQuiet => "Quiet",
                Native.TiNativeConstants.PowerPerformance => "Performance",
                _ => "Balanced",
            };
        }

        if (!_windowsSchemesCached || _windowsSchemeGuids.Count == 0 || !_usesDefaultRunner)
        {
            _windowsSchemeGuids.Clear();
            var (listCode, listOutput) = _runCommand("/list");
            if (listCode != 0)
            {
                Diagnostic = "powercfg unavailable; OS thermal profile fallback disabled.";
                return [];
            }

            if (!hasNativeActive)
            {
                var (activeCode, activeOutput) = _runCommand("/getactivescheme");
                if (activeCode == 0) activeGuid = ExtractGuid(activeOutput);
            }

            foreach (Match match in Regex.Matches(listOutput, @"([0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12})\s+\(([^)]+)\)"))
            {
                var guid = match.Groups[1].Value;
                var name = match.Groups[2].Value;
                var canonical = ClassifyWindowsScheme(guid, name);
                if (canonical is not null)
                {
                    _windowsSchemeGuids.TryAdd(canonical, guid);
                    if (!hasNativeActive && activeGuid is not null && guid.Equals(activeGuid, StringComparison.OrdinalIgnoreCase))
                    {
                        activeMode = canonical;
                    }
                }
            }
            _windowsSchemesCached = true;
        }
        else if (!hasNativeActive)
        {
            var (activeCode, activeOutput) = _runCommand("/getactivescheme");
            if (activeCode == 0)
            {
                activeGuid = ExtractGuid(activeOutput);
                foreach (var kv in _windowsSchemeGuids)
                {
                    if (activeGuid is not null && kv.Value.Equals(activeGuid, StringComparison.OrdinalIgnoreCase))
                    {
                        activeMode = kv.Key;
                        break;
                    }
                }
            }
        }

        // Standard Windows Modern Standby devices sometimes hide extra plans; keep mode switcher accurate.
        var modes = new[] { "Quiet", "Balanced", "Performance" }
            .Where(_windowsSchemeGuids.ContainsKey)
            .ToArray();
        var canSwitch = modes.Length >= 2;
        Diagnostic = $"Windows power plans detected: [{string.Join(",", modes)}] active={activeMode}";
        return
        [
            new(
                Id: WindowsChannelId,
                Name: "System Power & Thermal Mode",
                Device: "Windows OS",
                Backend: "Windows powercfg",
                Temperature: null,
                Rpm: null,
                Duty: null,
                Minimum: 0,
                Maximum: 100,
                HasWriteInterface: canSwitch,
                Verified: canSwitch,
                Reason: canSwitch
                    ? $"通用系统散热策略降级模式（当前：{activeMode}）。当硬件锁死风扇 PWM 时，可安全切换系统电源/性能档位。"
                    : $"系统仅暴露单一电源计划（{activeMode}）；Modern Standby 机型请在系统设置中调整电源模式。",
                Mode: activeMode,
                Owned: _owned,
                Tier: canSwitch ? FanControlTier.ThermalProfile : FanControlTier.ReadOnly,
                SupportedModes: modes.Length > 0 ? modes : [activeMode],
                BlockedReasonCode: canSwitch ? "PROFILE_MODE_ONLY" : "READ_ONLY_FIRMWARE",
                ValidationProfile: "ThermalProfile"),
        ];
    }

    public void SetDuty(string channelId, double duty) =>
        throw new NotSupportedException("系统散热档位通道不支持百分比 PWM，请使用档位切换。");

    public void SetThermalMode(string channelId, string mode)
    {
        if (channelId == LinuxChannelId)
        {
            if (!File.Exists(_linuxProfilePath) || !File.Exists(_linuxChoicesPath))
                throw new IOException("ACPI platform_profile 不可用。");
            var choices = File.ReadAllText(_linuxChoicesPath)
                .Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var target = FindLinuxToken(choices, mode)
                ?? throw new ArgumentException($"固件不支持档位：{mode}");
            _originalLinuxProfile ??= File.ReadAllText(_linuxProfilePath).Trim();
            File.WriteAllText(_linuxProfilePath, target);
            _owned = true;
            return;
        }

        if (channelId == WindowsChannelId)
        {
            if (!_windowsSchemeGuids.TryGetValue(mode, out var guid))
            {
                _ = ReadWindows();
                if (!_windowsSchemeGuids.TryGetValue(mode, out guid))
                    throw new ArgumentException($"当前系统未提供“{mode}”电源方案。");
            }

            if (_originalWindowsGuid is null)
            {
                var (code, output) = _runCommand("/getactivescheme");
                if (code == 0) _originalWindowsGuid = ExtractGuid(output);
                if (_originalWindowsGuid is null)
                {
                    throw new IOException("无法读取当前原电源方案 GUID，为保证可回滚，已中止切换。");
                }
            }

            var nativeMode = mode switch
            {
                "Quiet" => Native.TiNativeConstants.PowerQuiet,
                "Performance" => Native.TiNativeConstants.PowerPerformance,
                _ => Native.TiNativeConstants.PowerBalanced,
            };
            var isStandardGuid =
                string.Equals(guid, "a1841308-3541-4fab-bc81-f71556f20b4a", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(guid, "381b4222-f694-41f0-9685-ff5bb260df2e", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(guid, "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", StringComparison.OrdinalIgnoreCase);
            if (isStandardGuid && _usesDefaultRunner && Native.TuringNativeInterop.TrySetPowerSchemeMode(nativeMode))
            {
                _owned = true;
                return;
            }

            var (setCode, _) = _runCommand($"/setactive {guid}");
            if (setCode != 0)
            {
                if (!isStandardGuid || !Native.TuringNativeInterop.TrySetPowerSchemeMode(nativeMode))
                    throw new IOException($"切换系统电源方案失败（powercfg 退出码 {setCode}）。");
            }
            _owned = true;
            return;
        }

        throw new IOException($"未知系统散热档位通道：{channelId}");
    }

    public void Restore(string channelId)
    {
        if (channelId == LinuxChannelId && _originalLinuxProfile is not null)
        {
            File.WriteAllText(_linuxProfilePath, _originalLinuxProfile);
            _originalLinuxProfile = null;
            _owned = false;
            return;
        }

        if (channelId == WindowsChannelId && _originalWindowsGuid is not null)
        {
            var (code, _) = _runCommand($"/setactive {_originalWindowsGuid}");
            if (code != 0) throw new IOException($"恢复原电源方案失败（退出码 {code}）。");
            _originalWindowsGuid = null;
            _owned = false;
        }
    }

    public string? GetGuardianRestoreArgument(string channelId)
    {
        if (channelId == LinuxChannelId)
        {
            if (_originalLinuxProfile is not null) return _originalLinuxProfile;
            try
            {
                return File.Exists(_linuxProfilePath) ? File.ReadAllText(_linuxProfilePath).Trim() : null;
            }
            catch
            {
                return null;
            }
        }

        if (channelId == WindowsChannelId)
        {
            if (_originalWindowsGuid is not null) return _originalWindowsGuid;
            var (code, output) = _runCommand("/getactivescheme");
            return code == 0 ? ExtractGuid(output) : null;
        }

        return null;
    }

    public void Dispose()
    {
        try
        {
            if (_owned && _originalLinuxProfile is not null) Restore(LinuxChannelId);
            if (_owned && _originalWindowsGuid is not null) Restore(WindowsChannelId);
        }
        catch
        {
            // Best-effort restore on exit.
        }
    }

    private static string[] MapLinuxChoices(string[] choices)
    {
        var list = new List<string>();
        if (choices.Any(c => c is "quiet" or "low-power")) list.Add("Quiet");
        if (choices.Any(c => c is "balanced" or "balanced-performance")) list.Add("Balanced");
        if (choices.Any(c => c is "performance")) list.Add("Performance");
        return list.ToArray();
    }

    private static string? FindLinuxToken(string[] choices, string mode) => mode switch
    {
        "Quiet" => choices.FirstOrDefault(c => c.Equals("quiet", StringComparison.OrdinalIgnoreCase))
            ?? choices.FirstOrDefault(c => c.Equals("low-power", StringComparison.OrdinalIgnoreCase)),
        "Balanced" => choices.FirstOrDefault(c => c.Equals("balanced", StringComparison.OrdinalIgnoreCase))
            ?? choices.FirstOrDefault(c => c.Equals("balanced-performance", StringComparison.OrdinalIgnoreCase)),
        "Performance" => choices.FirstOrDefault(c => c.Equals("performance", StringComparison.OrdinalIgnoreCase)),
        _ => null,
    };

    private static string NormalizeModeName(string raw) => raw.ToLowerInvariant() switch
    {
        "quiet" or "low-power" => "Quiet",
        "performance" => "Performance",
        _ => "Balanced",
    };

    private static string? ClassifyWindowsScheme(string guid, string name)
    {
        if (guid.Equals("a1841308-3541-4fab-bc81-f71556f20b4a", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Power saver", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("节能", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("安静", StringComparison.OrdinalIgnoreCase))
            return "Quiet";
        if (guid.Equals("381b4222-f694-41f0-9685-ff5bb260df2e", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Balanced", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("平衡", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("均衡", StringComparison.OrdinalIgnoreCase))
            return "Balanced";
        if (guid.Equals("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", StringComparison.OrdinalIgnoreCase) ||
            guid.Equals("e9a42b02-d5df-448d-aa00-03f14749eb61", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("High performance", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Ultimate", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("高性能", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("卓越", StringComparison.OrdinalIgnoreCase))
            return "Performance";
        return null;
    }

    private static string? ExtractGuid(string text)
    {
        var match = Regex.Match(text, @"[0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}");
        return match.Success ? match.Value : null;
    }

    private static (int ExitCode, string Output) RunPowerCfg(string arguments)
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo("powercfg.exe", arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (proc is null) return (-1, string.Empty);
            var stdoutTask = proc.StandardOutput.ReadToEndAsync();
            var stderrTask = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(3_000))
            {
                try { proc.Kill(true); } catch { }
                _ = stdoutTask.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                _ = stderrTask.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                return (-1, string.Empty);
            }
            _ = stderrTask.GetAwaiter().GetResult();
            var stdout = stdoutTask.GetAwaiter().GetResult();
            return (proc.ExitCode, stdout);
        }
        catch
        {
            return (-1, string.Empty);
        }
    }

    private static bool CanWriteFile(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
