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
                var fanInputPath = Path.Combine(dir, $"fan{idx}_input");
                var fanLabel = LinuxTelemetryFiles.ReadTrimmed(Path.Combine(dir, $"fan{idx}_label")) ?? $"PWM{idx}";
                var id = $"linux-hwmon/{chip}/pwm{idx}";

                var rawPwm = LinuxTelemetryFiles.ReadInt64(pwmFile);
                var rawEnable = LinuxTelemetryFiles.ReadInt64(enablePath);
                var rpm = LinuxTelemetryFiles.ReadInt64(fanInputPath);
                var hasEnable = File.Exists(enablePath);
                var writable = CanWriteFile(pwmFile) && (!hasEnable || CanWriteFile(enablePath));
                var dutyPct = rawPwm is >= 0 and <= 255 ? Math.Round(rawPwm.Value / 255d * 100d, 1) : (double?)null;

                var mode = rawEnable switch
                {
                    1 => "Manual",
                    0 => "FullSpeed",
                    _ => "Automatic",
                };

                _channels[id] = new PwmChannelMeta(pwmFile, hasEnable ? enablePath : null, fanInputPath, rawEnable);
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
                    Reason: writable
                        ? $"{pwmFile} (enable={rawEnable?.ToString(CultureInfo.InvariantCulture) ?? "n/a"})"
                        : $"{pwmFile} (read-only; authorize via Polkit pkexec)",
                    Mode: mode,
                    Owned: _ownedDutyPercent.ContainsKey(id),
                    Tier: writable ? FanControlTier.PwmControl : FanControlTier.ReadOnly,
                    BlockedReasonCode: writable ? "UNVERIFIED" : "WMI_ACCESS_DENIED",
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
        var pwmValue = (int)Math.Round(clampedDuty / 100d * 255d);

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

    private sealed record PwmChannelMeta(string PwmPath, string? EnablePath, string FanInputPath, long? LastEnable);
}
