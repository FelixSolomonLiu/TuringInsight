// SPDX-License-Identifier: GPL-3.0-or-later

using System.Management;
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
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        IOemThermalAdapter[] all =
        [
            new LenovoLegionWmiAdapter(machine),
            new AsusWmiAdapter(machine),
            new DellHpVendorAdapter(machine),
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
                text.Contains("82", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("83", StringComparison.OrdinalIgnoreCase));
    }

    public FanChannel[] Read()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM LENOVO_GAMEZONE_DATA");
            using var results = searcher.Get();
            using var instance = results.Cast<ManagementObject>().FirstOrDefault();
            if (instance is null)
            {
                Diagnostic = "LENOVO_GAMEZONE_DATA class not present on this Lenovo model.";
                return [];
            }

            var currentMode = ReadSmartFanMode(instance);
            var modeName = MapFromLenovoCode(currentMode);
            using var mgmtClass = new ManagementClass(instance.ClassPath);
            var supportsWrite = mgmtClass.Methods.Cast<MethodData>()
                .Any(m => m.Name.Equals("SetSmartFanMode", StringComparison.OrdinalIgnoreCase));

            Diagnostic = $"LENOVO_GAMEZONE_DATA detected (mode={currentMode?.ToString() ?? "?"}, SetSmartFanMode={supportsWrite}).";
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
        catch (ManagementException ex) when (ex.ErrorCode is ManagementStatus.InvalidClass or ManagementStatus.InvalidNamespace)
        {
            Diagnostic = $"Lenovo GameZone WMI unavailable ({ex.ErrorCode}).";
            return [];
        }
        catch (ManagementException ex) when (ex.ErrorCode == ManagementStatus.AccessDenied)
        {
            return BuildAccessDeniedChannel(machine.Product);
        }
        catch (UnauthorizedAccessException)
        {
            return BuildAccessDeniedChannel(machine.Product);
        }
        catch (Exception ex)
        {
            Diagnostic = $"Lenovo WMI probe error: {ex.GetType().Name}.";
            return [];
        }
    }

    public void SetDuty(string channelId, double duty) =>
        throw new NotSupportedException("联想 GameZone 适配器仅支持安全档位切换，不执行裸 EC 占空比盲写。");

    public void SetThermalMode(string channelId, string mode)
    {
        if (channelId != ChannelId) throw new IOException($"未知联想通道：{channelId}");
        var code = mode switch
        {
            "Quiet" => 1u,
            "Balanced" => 2u,
            "Performance" => 3u,
            _ => throw new ArgumentException($"不支持的联想散热档位：{mode}"),
        };

        using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM LENOVO_GAMEZONE_DATA");
        using var results = searcher.Get();
        using var instance = results.Cast<ManagementObject>().FirstOrDefault()
            ?? throw new IOException("未找到 LENOVO_GAMEZONE_DATA 实例。");

        _originalMode ??= ReadSmartFanMode(instance);
        using var inParams = instance.GetMethodParameters("SetSmartFanMode");
        inParams["Data"] = code;
        using var outParams = instance.InvokeMethod("SetSmartFanMode", inParams, null);
        if (outParams?["ReturnValue"] is { } ret && Convert.ToInt64(ret) != 0)
            throw new IOException($"联想 GameZone 切换档位失败（ReturnValue={ret}）。");
        _owned = _originalMode is not null;
    }

    public void Restore(string channelId)
    {
        if (channelId != ChannelId || _originalMode is not { } original) return;
        using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM LENOVO_GAMEZONE_DATA");
        using var results = searcher.Get();
        using var instance = results.Cast<ManagementObject>().FirstOrDefault();
        if (instance is not null)
        {
            using var inParams = instance.GetMethodParameters("SetSmartFanMode");
            inParams["Data"] = (uint)original;
            using var outParams = instance.InvokeMethod("SetSmartFanMode", inParams, null);
        }
        _originalMode = null;
        _owned = false;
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

    private static int? ReadSmartFanMode(ManagementObject instance)
    {
        try
        {
            using var outParams = instance.InvokeMethod("GetSmartFanMode", null, null);
            return outParams?["Data"] is { } raw ? Convert.ToInt32(raw) : null;
        }
        catch
        {
            return null;
        }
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

    internal static bool WmiClassExists(string scope, string className)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(scope, $"SELECT * FROM meta_class WHERE __CLASS = '{className}'");
            using var results = searcher.Get();
            return results.Count > 0;
        }
        catch
        {
            return false;
        }
    }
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
