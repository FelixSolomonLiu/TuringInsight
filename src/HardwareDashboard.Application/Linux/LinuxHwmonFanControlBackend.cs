// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text.RegularExpressions;
using HardwareDashboard.Application.FanControl;

namespace HardwareDashboard.Application.Linux;

/// <summary>
/// Guarded Linux hwmon PWM fan-control backend implementing IFanControlBackend.
/// Discovers all /sys/class/hwmon/hwmon*/pwm* channels read-only; writes occur ONLY
/// inside the explicit user-initiated session (optionally elevated via pkexec) and
/// ALWAYS record the original pwm*_enable mode so firmware auto-control is restored
/// verbatim on exit, error, crash, or high-temperature safeguard.
/// </summary>
public sealed class LinuxHwmonFanControlBackend : IFanControlBackend
{
    private readonly string _sysRoot;
    private readonly Dictionary<string, PwmChannelMeta> _channels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _originalEnableMode = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _ownedDutyPercent = new(StringComparer.Ordinal);
    private string _diagnostic = string.Empty;

    public LinuxHwmonFanControlBackend(string sysRoot = "/sys")
    {
        _sysRoot = string.IsNullOrWhiteSpace(sysRoot) ? "/sys" : sysRoot;
    }

    public string Diagnostic => _diagnostic;

    public FanChannel[] Read()
    {
        _channels.Clear();
        var list = new List<FanChannel>();
        var hwmonBase = Path.Combine(_sysRoot, "class", "hwmon");
        foreach (var dir in LinuxTelemetryFiles.EnumerateDirectoriesSafe(hwmonBase))
        {
            var chip = Path.GetFileName(dir);
            var driver = LinuxTelemetryFiles.ReadTrimmed(Path.Combine(dir, "name")) ?? chip;
            var chipTemp = ReadFirstTemperature(dir);

            foreach (var pwmFile in LinuxTelemetryFiles.EnumerateFilesSafe(dir, "pwm*"))
            {
                var fileName = Path.GetFileName(pwmFile);
                var match = Regex.Match(fileName, @"^pwm(\d+)$", RegexOptions.CultureInvariant);
                if (!match.Success) continue;

                var idx = match.Groups[1].Value;
                var enablePath = Path.Combine(dir, $"pwm{idx}_enable");
                var maxPath = Path.Combine(dir, $"pwm{idx}_max");
                var fanInputPath = Path.Combine(dir, $"fan{idx}_input");
                var fanLabel = LinuxTelemetryFiles.ReadTrimmed(Path.Combine(dir, $"fan{idx}_label")) ?? $"PWM{idx}";
                var id = $"linux-hwmon/{chip}/pwm{idx}";

                var rawPwm = LinuxTelemetryFiles.ReadInt64(pwmFile);
                var rawEnable = LinuxTelemetryFiles.ReadInt64(enablePath);
                var rawMax = LinuxTelemetryFiles.ReadInt64(maxPath);
                var maxPwm = rawMax is >= 100 and <= 65535 ? (double)rawMax.Value : 255d;
                var rpm = LinuxTelemetryFiles.ReadInt64(fanInputPath);
                var hasEnable = File.Exists(enablePath);
                var directWritable = CanWriteFile(pwmFile) && (!hasEnable || CanWriteFile(enablePath));
                var needsPolkit = !directWritable &&
                    LinuxSysfsPermissionHelper.CanElevateViaPolkit(pwmFile) &&
                    (!hasEnable || LinuxSysfsPermissionHelper.CanElevateViaPolkit(enablePath));
                var writable = directWritable || needsPolkit;
                var dutyPct = rawPwm is >= 0 && rawPwm.Value <= maxPwm
                    ? Math.Round(rawPwm.Value / maxPwm * 100d, 1)
                    : (double?)null;

                var mode = rawEnable switch
                {
                    1 => "Manual",
                    0 => "FullSpeed",
                    _ => "Automatic",
                };

                _channels[id] = new PwmChannelMeta(pwmFile, hasEnable ? enablePath : null, fanInputPath, rawEnable, maxPwm);
                list.Add(new FanChannel(
                    Id: id,
                    Name: $"{driver} · {fanLabel}",
                    Device: chip,
                    Backend: "Linux hwmon PWM",
                    Temperature: chipTemp,
                    Rpm: rpm is >= 0 ? rpm.Value : null,
                    Duty: dutyPct,
                    Minimum: 20,
                    Maximum: 100,
                    HasWriteInterface: writable,
                    Verified: false,
                    Reason: directWritable
                        ? $"{pwmFile} (enable={rawEnable?.ToString(CultureInfo.InvariantCulture) ?? "n/a"})"
                        : needsPolkit
                            ? $"{pwmFile}（需 Polkit 授权写入；点击“验证安全控制”将弹出系统授权）"
                            : $"{pwmFile}（硬件或固件只读）",
                    Mode: mode,
                    Owned: _ownedDutyPercent.ContainsKey(id),
                    Tier: writable ? FanControlTier.PwmControl : FanControlTier.ReadOnly,
                    BlockedReasonCode: directWritable ? "UNVERIFIED" : needsPolkit ? "POLKIT_AUTH_REQUIRED" : "READ_ONLY_FIRMWARE",
                    ValidationProfile: "SlowRamp"));
            }
        }

        _diagnostic = list.Count == 0
            ? BuildLinuxModuleHint()
            : $"Detected {list.Count} Linux hwmon PWM channel(s).";
        return list.ToArray();
    }

    private static string BuildLinuxModuleHint()
    {
        var vendor = MachineFingerprintProvider.Read().Manufacturer;
        var hint = vendor switch
        {
            var v when v.Contains("LENOVO", StringComparison.OrdinalIgnoreCase) => "thinkpad_acpi / legion_laptop",
            var v when v.Contains("ASUS", StringComparison.OrdinalIgnoreCase) => "asus_nb_wmi / asus_wmi",
            var v when v.Contains("Dell", StringComparison.OrdinalIgnoreCase) => "dell_smm_hwmon / alienware_wmi",
            var v when v.Contains("HP", StringComparison.OrdinalIgnoreCase) => "hp_wmi",
            _ => "nct6775 / it87",
        };
        return $"No /sys/class/hwmon/*/pwm* channels detected (load {hint} if supported by your hardware).";
    }

    public void SetDuty(string channelId, double duty)
    {
        if (!_channels.TryGetValue(channelId, out var meta))
        {
            throw new IOException($"Unknown Linux PWM channel: {channelId}");
        }

        if (!double.IsFinite(duty))
        {
            throw new ArgumentException($"Invalid duty value: {duty}");
        }

        var clampedDuty = Math.Clamp(duty, 0d, 100d);
        var pwmValue = (int)Math.Round(clampedDuty / 100d * meta.MaxPwm);

        var restoreMode = 2;
        if (meta.EnablePath is not null)
        {
            if (!_originalEnableMode.TryGetValue(channelId, out restoreMode))
            {
                var current = LinuxTelemetryFiles.ReadInt64(meta.EnablePath);
                // Default to 2 (automatic thermal control) if original mode cannot be determined.
                restoreMode = current is >= 0 and <= 5 ? (int)current.Value : 2;
                _originalEnableMode[channelId] = restoreMode;
            }
            File.WriteAllText(meta.EnablePath, "1");
        }

        try
        {
            File.WriteAllText(meta.PwmPath, pwmValue.ToString(CultureInfo.InvariantCulture));
        }
        catch
        {
            if (meta.EnablePath is not null)
            {
                try { File.WriteAllText(meta.EnablePath, restoreMode.ToString(CultureInfo.InvariantCulture)); } catch { }
            }
            throw;
        }
        _ownedDutyPercent[channelId] = clampedDuty;
    }

    public void Restore(string channelId)
    {
        if (!_channels.TryGetValue(channelId, out var meta))
        {
            return;
        }

        var restoreMode = _originalEnableMode.TryGetValue(channelId, out var original) ? original : 2;
        if (meta.EnablePath is not null)
        {
            File.WriteAllText(meta.EnablePath, restoreMode.ToString(CultureInfo.InvariantCulture));
        }

        _originalEnableMode.Remove(channelId);
        _ownedDutyPercent.Remove(channelId);
    }

    public string? GetGuardianRestoreArgument(string channelId)
    {
        if (_originalEnableMode.TryGetValue(channelId, out var original))
        {
            return original.ToString(CultureInfo.InvariantCulture);
        }
        if (_channels.TryGetValue(channelId, out var meta) && meta.LastEnable is >= 0 and <= 5)
        {
            return meta.LastEnable.Value.ToString(CultureInfo.InvariantCulture);
        }
        return "2";
    }

    public void Dispose()
    {
        foreach (var id in _ownedDutyPercent.Keys.ToArray())
        {
            try
            {
                Restore(id);
            }
            catch
            {
                // Best-effort restore during shutdown; watchdog owns fallback recovery.
            }
        }
    }

    private static double? ReadFirstTemperature(string hwmonDir)
    {
        foreach (var file in LinuxTelemetryFiles.EnumerateFilesSafe(hwmonDir, "temp*_input"))
        {
            var raw = LinuxTelemetryFiles.ReadInt64(file);
            if (raw is >= -40_000 and <= 130_000)
            {
                return raw.Value / 1_000d;
            }
        }

        return null;
    }

    private static bool CanWriteFile(string path)
    {
        try
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private sealed record PwmChannelMeta(string PwmPath, string? EnablePath, string FanInputPath, long? LastEnable, double MaxPwm);
}

internal static class LinuxSysfsPermissionHelper
{
    private static readonly bool HasPkexec = OperatingSystem.IsLinux() && File.Exists("/usr/bin/pkexec");

    /// <summary>
    /// Distinguishes root-owned writable sysfs attributes (mode includes owner write bit, e.g. 0644)
    /// from truly firmware-read-only attributes (e.g. 0444) so non-root desktop users can trigger Polkit.
    /// </summary>
    public static bool CanElevateViaPolkit(string path)
    {
        if (!OperatingSystem.IsLinux() || !HasPkexec || !File.Exists(path) || Environment.UserName == "root")
        {
            return false;
        }

        try
        {
            var mode = File.GetUnixFileMode(path);
            return (mode & UnixFileMode.UserWrite) != 0;
        }
        catch
        {
            return false;
        }
    }
}
