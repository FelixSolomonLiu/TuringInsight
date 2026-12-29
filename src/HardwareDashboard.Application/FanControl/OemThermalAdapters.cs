// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.Versioning;

namespace HardwareDashboard.Application.FanControl;

/// <summary>
/// Vendor-whitelisted OEM laptop/desktop thermal adapter interface.
/// Adapters MUST match explicit SMBIOS vendor/family identity before touching any vendor WMI class
/// and MUST NEVER perform raw blind EC port writes.
/// </summary>
public interface IOemThermalAdapter : IFanControlBackend
{
    string VendorName { get; }
    string Diagnostic { get; }
    bool Matches(MachineFingerprint machine);
}

public static class OemThermalAdapterCatalog
{
    public static IOemThermalAdapter[] CreateMatching(MachineFingerprint machine)
    {
        if (OperatingSystem.IsLinux())
        {
            IOemThermalAdapter[] linuxAdapters =
            [
                new AsusLinuxThermalAdapter(machine),
            ];
            return linuxAdapters.Where(a => a.Matches(machine)).ToArray();
        }

        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        IOemThermalAdapter[] all =
        [
            new LenovoLegionWmiAdapter(machine),
            new AsusWmiAdapter(machine),
            new DellHpVendorAdapter(machine),
            new MsiVendorWmiAdapter(machine),
        ];
        return all.Where(a => a.Matches(machine)).ToArray();
    }
}

/// <summary>
/// Lenovo Legion / LOQ / GeekPro WMI thermal-mode adapter (Tier B).
/// Strictly uses documented LENOVO_GAMEZONE_DATA.GetSmartFanMode / SetSmartFanMode (1=Quiet, 2=Balanced, 3=Performance)
/// and records the original mode for clean restoration. Zero raw EC writes.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class LenovoLegionWmiAdapter(MachineFingerprint machine) : IOemThermalAdapter
{
    public const string ChannelId = "oem/lenovo-legion/smart-fan";
    private int? _originalMode;
    private bool _owned;

    public string VendorName => "Lenovo Legion WMI";
    public string Diagnostic { get; private set; } = string.Empty;

    public bool Matches(MachineFingerprint info)
    {
        var text = $"{info.Manufacturer} {info.Product} {info.Family}";
        return info.Manufacturer.Contains("LENOVO", StringComparison.OrdinalIgnoreCase) &&
               (text.Contains("Legion", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("LOQ", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("GeekPro", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("Y7000", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("Y9000", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("R7000", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("R9000", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("Savior", StringComparison.OrdinalIgnoreCase) ||
                System.Text.RegularExpressions.Regex.IsMatch(text, @"\b8[23][A-Z0-9]{2}\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
    }

    public FanChannel[] Read()
    {
        var rc = Native.TuringNativeInterop.LenovoSmartFanMode(-1, out var currentMode, out var supportsWrite);
        if (rc == Native.TiNativeConstants.ErrAccess)
        {
            return BuildAccessDeniedChannel(machine.Product);
        }

        if (rc != Native.TiNativeConstants.Ok)
        {
            Diagnostic = $"Lenovo GameZone WMI unavailable (native status {rc}).";
            return [];
        }

        var modeName = MapFromLenovoCode(currentMode >= 0 ? currentMode : null);
        Diagnostic = $"LENOVO_GAMEZONE_DATA detected (mode={currentMode}, SetSmartFanMode={supportsWrite}).";
        return
        [
            new(
                Id: ChannelId,
                Name: "Lenovo Smart Fan Mode",
                Device: machine.Product,
                Backend: "Lenovo WMI (GameZone)",
                Temperature: null,
                Rpm: null,
                Duty: null,
                Minimum: 0,
                Maximum: 100,
                HasWriteInterface: supportsWrite,
                Verified: supportsWrite,
                Reason: supportsWrite
                    ? $"已匹配联想 GameZone WMI 接口（当前：{modeName}）；支持安静 / 均衡 / 性能档位切换与自动恢复。"
                    : "检测到联想 GameZone WMI，但未导出 SetSmartFanMode 写接口，保持只读。",
                Mode: modeName,
                Owned: _owned,
                Tier: supportsWrite ? FanControlTier.ThermalProfile : FanControlTier.ReadOnly,
                SupportedModes: ["Quiet", "Balanced", "Performance"],
                BlockedReasonCode: supportsWrite ? "PROFILE_MODE_ONLY" : "READ_ONLY_FIRMWARE",
                ValidationProfile: "ThermalProfile"),
        ];
    }

    public void SetDuty(string channelId, double duty) =>
        throw new NotSupportedException("联想 GameZone 适配器仅支持安全档位切换，不执行裸 EC 占空比盲写。");

    public void SetThermalMode(string channelId, string mode)
    {
        if (channelId != ChannelId) throw new IOException($"未知联想通道：{channelId}");
        var code = mode switch
        {
            "Quiet" => 1,
            "Balanced" => 2,
            "Performance" => 3,
            _ => throw new ArgumentException($"不支持的联想散热档位：{mode}"),
        };

        if (_originalMode is null)
        {
            var probeRc = Native.TuringNativeInterop.LenovoSmartFanMode(-1, out var current, out _);
            if (probeRc == Native.TiNativeConstants.Ok && current is >= 1 and <= 3)
            {
                _originalMode = current;
            }
            else if (probeRc == Native.TiNativeConstants.Ok && current == 255)
            {
                throw new InvalidOperationException("当前笔记本处于自定义（Custom 255）散热模式，为避免丢失自定义曲线，暂不自动切换。");
            }
        }

        var rc = Native.TuringNativeInterop.LenovoSmartFanMode(code, out _, out _);
        if (rc != Native.TiNativeConstants.Ok)
        {
            throw new IOException($"联想 GameZone 切换档位失败（native status={rc}）。");
        }
        _owned = _originalMode is not null;
    }

    public void Restore(string channelId)
    {
        if (channelId != ChannelId || _originalMode is not { } original) return;
        var rc = Native.TuringNativeInterop.LenovoSmartFanMode(original, out _, out _);
        if (rc != Native.TiNativeConstants.Ok)
        {
            throw new IOException($"联想 GameZone 恢复原散热档位失败（native status={rc}）。");
        }
        _originalMode = null;
        _owned = false;
    }

    public string? GetGuardianRestoreArgument(string channelId)
    {
        if (channelId != ChannelId) return null;
        if (_originalMode is { } orig) return orig.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var rc = Native.TuringNativeInterop.LenovoSmartFanMode(-1, out var current, out _);
        return rc == Native.TiNativeConstants.Ok && current is >= 1 and <= 3
            ? current.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : "2";
    }

    private FanChannel[] BuildAccessDeniedChannel(string product)
    {
        Diagnostic = "Lenovo GameZone WMI requires elevated Agent.";
        return
        [
            new(
                Id: ChannelId,
                Name: "Lenovo Smart Fan Mode",
                Device: product,
                Backend: "Lenovo WMI (GameZone)",
                Temperature: null,
                Rpm: null,
                Duty: null,
                Minimum: 0,
                Maximum: 100,
                HasWriteInterface: false,
                Verified: false,
                Reason: "访问联想 GameZone WMI 被拒绝，请以管理员身份运行/授权 Agent 后重试。",
                Mode: "Automatic",
                Tier: FanControlTier.ReadOnly,
                BlockedReasonCode: "WMI_ACCESS_DENIED",
                ValidationProfile: "ThermalProfile"),
        ];
    }

    private static string MapFromLenovoCode(int? code) => code switch
    {
        1 => "Quiet",
        2 => "Balanced",
        3 => "Performance",
        255 => "Custom",
        _ => "Automatic",
    };

    public void Dispose()
    {
        try { if (_owned) Restore(ChannelId); } catch { }
    }
}

/// <summary>
/// Read-only discovery adapter for ASUS ROG / TUF / Zephyrus laptops on Windows.
/// Detects AsusAtkWmi_WMNB class presence without sending unverified DEVS writes.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class AsusWmiAdapter(MachineFingerprint machine) : IOemThermalAdapter
{
    public string VendorName => "ASUS WMI Probe";
    public string Diagnostic { get; private set; } = string.Empty;

    public bool Matches(MachineFingerprint info) =>
        info.Manufacturer.Contains("ASUSTeK", StringComparison.OrdinalIgnoreCase) ||
        info.Manufacturer.Contains("ASUS", StringComparison.OrdinalIgnoreCase);

    public FanChannel[] Read()
    {
        var hasAtk = WmiClassExists(@"root\WMI", "AsusAtkWmi_WMNB");
        Diagnostic = hasAtk
            ? "Detected ASUS ATKACPI WMI (AsusAtkWmi_WMNB); safe read-only until model ID verified."
            : "ASUS ATKACPI WMI class not found (desktop boards use SuperIO backend).";
        if (!hasAtk) return [];
        return
        [
            new(
                Id: "oem/asus/atkacpi",
                Name: "ASUS Thermal Firmware (ATKACPI)",
                Device: machine.Product,
                Backend: "ASUS WMI Probe",
                Temperature: null,
                Rpm: null,
                Duty: null,
                Minimum: 0,
                Maximum: 100,
                HasWriteInterface: false,
                Verified: false,
                Reason: "已检测到华硕 ATKACPI WMI 接口；为避免未验证机型误写寄存器，当前保持只读并建议使用下方通用电源模式或导出兼容报告。",
                Mode: "Automatic",
                Tier: FanControlTier.ReadOnly,
                BlockedReasonCode: "READ_ONLY_FIRMWARE",
                ValidationProfile: "ThermalProfile"),
        ];
    }

    public void SetDuty(string channelId, double duty) =>
        throw new NotSupportedException("ASUS WMI 探测适配器仅做只读识别。");

    public void Restore(string channelId) { }
    public void Dispose() { }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> ClassExistsCache =
        new(StringComparer.OrdinalIgnoreCase);

    internal static bool WmiClassExists(string scope, string className) =>
        ClassExistsCache.GetOrAdd($"{scope}|{className}", static key =>
        {
            var sep = key.IndexOf('|');
            return Native.NativeWmiClient.ClassExists(key[..sep], key[(sep + 1)..]);
        });
}

/// <summary>
/// Read-only discovery adapter for Dell / Alienware and HP OMEN / Victus systems.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class DellHpVendorAdapter(MachineFingerprint machine) : IOemThermalAdapter
{
    public string VendorName => "Dell / HP WMI Probe";
    public string Diagnostic { get; private set; } = string.Empty;

    public bool Matches(MachineFingerprint info)
    {
        var m = info.Manufacturer;
        return m.Contains("Dell", StringComparison.OrdinalIgnoreCase) ||
               m.Contains("Alienware", StringComparison.OrdinalIgnoreCase) ||
               m.Contains("HP", StringComparison.OrdinalIgnoreCase) ||
               m.Contains("Hewlett-Packard", StringComparison.OrdinalIgnoreCase);
    }

    public FanChannel[] Read()
    {
        var isDell = machine.Manufacturer.Contains("Dell", StringComparison.OrdinalIgnoreCase) ||
                     machine.Manufacturer.Contains("Alienware", StringComparison.OrdinalIgnoreCase);
        var foundClass = isDell
            ? (AsusWmiAdapter.WmiClassExists(@"root\WMI", "AWCCWmiMethodFunction") ? "AWCCWmiMethodFunction"
                : AsusWmiAdapter.WmiClassExists(@"root\DCIM\SYSMAN", "DCIM_ThermalInformation") ? "DCIM_ThermalInformation"
                : null)
            : (AsusWmiAdapter.WmiClassExists(@"root\WMI", "hpqBIntM") ? "hpqBIntM" : null);

        Diagnostic = foundClass is not null
            ? $"Detected vendor WMI class {foundClass} (read-only)."
            : $"No known {(isDell ? "Dell/AWCC" : "HP")} thermal WMI class detected.";
        if (foundClass is null) return [];
        return
        [
            new(
                Id: isDell ? "oem/dell/wmi" : "oem/hp/wmi",
                Name: isDell ? "Dell / Alienware Thermal WMI" : "HP OMEN Thermal WMI",
                Device: machine.Product,
                Backend: $"{(isDell ? "Dell" : "HP")} WMI Probe",
                Temperature: null,
                Rpm: null,
                Duty: null,
                Minimum: 0,
                Maximum: 100,
                HasWriteInterface: false,
                Verified: false,
                Reason: $"已检测到厂商接口 {foundClass}；未针对本机完成安全写验证前保持只读，请优先使用系统电源档位或导出兼容报告。",
                Mode: "Automatic",
                Tier: FanControlTier.ReadOnly,
                BlockedReasonCode: "READ_ONLY_FIRMWARE",
                ValidationProfile: "ThermalProfile"),
        ];
    }

    public void SetDuty(string channelId, double duty) =>
        throw new NotSupportedException("Dell/HP WMI 探测适配器仅做只读识别。");

    public void Restore(string channelId) { }
    public void Dispose() { }
}

/// <summary>
/// Read-only discovery adapter for MSI Gaming / Creator laptops on Windows.
/// Detects MSI WMI classes without performing unverified embedded-controller port writes.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class MsiVendorWmiAdapter(MachineFingerprint machine) : IOemThermalAdapter
{
    public string VendorName => "MSI WMI Probe";
    public string Diagnostic { get; private set; } = string.Empty;

    public bool Matches(MachineFingerprint info) =>
        info.Manufacturer.Contains("Micro-Star", StringComparison.OrdinalIgnoreCase) ||
        info.Manufacturer.Contains("MSI", StringComparison.OrdinalIgnoreCase);

    public FanChannel[] Read()
    {
        var foundClass = AsusWmiAdapter.WmiClassExists(@"root\WMI", "MSI_System") ? "MSI_System"
            : AsusWmiAdapter.WmiClassExists(@"root\WMI", "MSIAcoustic") ? "MSIAcoustic"
            : null;
        Diagnostic = foundClass is not null
            ? $"Detected MSI WMI class {foundClass} (read-only)."
            : "MSI laptop WMI class not found (desktop boards use SuperIO backend).";
        if (foundClass is null) return [];
        return
        [
            new(
                Id: "oem/msi/wmi",
                Name: "MSI Thermal Firmware",
                Device: machine.Product,
                Backend: "MSI WMI Probe",
                Temperature: null,
                Rpm: null,
                Duty: null,
                Minimum: 0,
                Maximum: 100,
                HasWriteInterface: false,
                Verified: false,
                Reason: $"已检测到微星 {foundClass} 固件接口；为防止裸 EC 偏移误写，当前保持只读并建议切换下方系统散热/电源档位。",
                Mode: "Automatic",
                Tier: FanControlTier.ReadOnly,
                BlockedReasonCode: "READ_ONLY_FIRMWARE",
                ValidationProfile: "ThermalProfile"),
        ];
    }

    public void SetDuty(string channelId, double duty) =>
        throw new NotSupportedException("MSI WMI 探测适配器仅做只读识别。");

    public void Restore(string channelId) { }
    public void Dispose() { }
}

/// <summary>
/// Safe Linux ASUS ROG / TUF / Zephyrus kernel WMI thermal-policy adapter (`asus-nb-wmi` `throttle_thermal_policy`:
/// 0 = Balanced/Normal, 1 = Performance/Turbo, 2 = Quiet/Silent).
/// </summary>
public sealed class AsusLinuxThermalAdapter(MachineFingerprint machine, string? policyFilePath = null) : IOemThermalAdapter
{
    public const string ChannelId = "oem/asus/throttle-policy";
    private readonly string _policyPath = policyFilePath ?? "/sys/devices/platform/asus-nb-wmi/throttle_thermal_policy";
    private string? _originalRaw;
    private bool _owned;

    public string VendorName => "ASUS Linux WMI";
    public string Diagnostic { get; private set; } = string.Empty;

    public bool Matches(MachineFingerprint info) =>
        info.Manufacturer.Contains("ASUSTeK", StringComparison.OrdinalIgnoreCase) ||
        info.Manufacturer.Contains("ASUS", StringComparison.OrdinalIgnoreCase);

    public FanChannel[] Read()
    {
        if (!File.Exists(_policyPath))
        {
            Diagnostic = "asus-nb-wmi throttle_thermal_policy not present.";
            return [];
        }

        try
        {
            var raw = File.ReadAllText(_policyPath).Trim();
            var mode = raw switch
            {
                "1" => "Performance",
                "2" => "Quiet",
                _ => "Balanced",
            };
            var directWritable = CanWrite(_policyPath);
            var needsPolkit = !directWritable && Linux.LinuxSysfsPermissionHelper.CanElevateViaPolkit(_policyPath);
            var writable = directWritable || needsPolkit;
            Diagnostic = $"asus-nb-wmi throttle_thermal_policy={raw} ({mode}) writable={writable} polkit={needsPolkit}";
            return
            [
                new(
                    Id: ChannelId,
                    Name: "ASUS Thermal Policy",
                    Device: machine.Product,
                    Backend: "ASUS asus-nb-wmi",
                    Temperature: null,
                    Rpm: null,
                    Duty: null,
                    Minimum: 0,
                    Maximum: 100,
                    HasWriteInterface: writable,
                    Verified: writable,
                    Reason: directWritable
                        ? $"已匹配华硕 Linux 官方内核散热策略（当前：{mode}）；支持安静 / 均衡 / 性能切换与退出还原。"
                        : needsPolkit
                            ? $"检测到华硕 asus-nb-wmi 散热策略（当前：{mode}），点击切换将通过 Polkit 授权。"
                            : $"检测到华硕 asus-nb-wmi 散热策略（当前：{mode}），硬件或固件保持只读。",
                    Mode: mode,
                    Owned: _owned,
                    Tier: writable ? FanControlTier.ThermalProfile : FanControlTier.ReadOnly,
                    SupportedModes: ["Quiet", "Balanced", "Performance"],
                    BlockedReasonCode: directWritable ? "PROFILE_MODE_ONLY" : needsPolkit ? "POLKIT_AUTH_REQUIRED" : "READ_ONLY_FIRMWARE",
                    ValidationProfile: "ThermalProfile"),
            ];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Diagnostic = "asus-nb-wmi read failed: " + ex.Message;
            return [];
        }
    }

    public void SetDuty(string channelId, double duty) =>
        throw new NotSupportedException("华硕 asus-nb-wmi 通道使用官方散热档位切换，不支持裸占空比。");

    public void SetThermalMode(string channelId, string mode)
    {
        if (channelId != ChannelId) throw new IOException($"未知华硕通道：{channelId}");
        var code = mode switch
        {
            "Balanced" => "0",
            "Performance" => "1",
            "Quiet" => "2",
            _ => throw new ArgumentException($"不支持的华硕档位：{mode}"),
        };
        _originalRaw ??= File.ReadAllText(_policyPath).Trim();
        File.WriteAllText(_policyPath, code);
        _owned = true;
    }

    public void Restore(string channelId)
    {
        if (channelId != ChannelId || _originalRaw is null) return;
        File.WriteAllText(_policyPath, _originalRaw);
        _originalRaw = null;
        _owned = false;
    }

    public string? GetGuardianRestoreArgument(string channelId) =>
        channelId == ChannelId ? (_originalRaw ?? "0") : null;

    public void Dispose()
    {
        try { if (_owned) Restore(ChannelId); } catch { }
    }

    private static bool CanWrite(string path)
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
