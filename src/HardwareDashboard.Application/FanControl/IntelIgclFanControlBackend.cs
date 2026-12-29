// SPDX-License-Identifier: GPL-3.0-or-later

namespace HardwareDashboard.Application.FanControl;

/// <summary>
/// Official Intel Graphics Control Library (IGCL / ControlLib.dll) fan control backend
/// routed through the native C++20 engine (`ti_read_gpus`, `ti_set_intel_fan_duty`, `ti_set_intel_fan_auto`).
/// Gracefully skips on non-Intel-Arc systems without allocating driver handles.
/// </summary>
public sealed class IntelIgclFanControlBackend : IFanControlBackend
{
    private readonly object _sync = new();
    private readonly HashSet<string> _manual = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (uint Bus, uint FanIndex)> _buses = new(StringComparer.Ordinal);

    public IntelIgclFanControlBackend()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Intel IGCL 风扇后端仅支持 Windows。");
        }

        var gpus = Native.TuringNativeInterop.TryReadGpus();
        if (gpus is null || !gpus.Any(static g => g.VendorId == 0x8086u))
        {
            throw new DllNotFoundException("未检测到支持 IGCL 的 Intel 独立显卡（非 Intel Arc 显卡可忽略）。");
        }
    }

    public FanChannel[] Read()
    {
        var gpus = Native.TuringNativeInterop.TryReadGpus();
        if (gpus is null)
        {
            return [];
        }

        var list = new List<FanChannel>();
        foreach (var gpu in gpus)
        {
            if (gpu.VendorId != 0x8086u)
            {
                continue;
            }

            var hasRpm = double.IsFinite(gpu.FanRpm) && gpu.FanRpm >= 0d;
            var hasDuty = double.IsFinite(gpu.FanDutyPct) && gpu.FanDutyPct is >= 0d and <= 100d;
            var writable = gpu.HasFanControl != 0u;
            if (!hasRpm && !hasDuty && !writable)
            {
                continue;
            }

            var name = gpu.GetName();
            if (string.IsNullOrWhiteSpace(name))
            {
                name = "Intel Arc Graphics";
            }

            double? temp = double.IsFinite(gpu.TempC) && gpu.TempC > 0d ? gpu.TempC : null;
            double? rpm = hasRpm ? gpu.FanRpm : null;
            double? duty = hasDuty ? gpu.FanDutyPct : null;
            var fanCount = (int)((gpu.ThrottleFlags & Native.TiNativeConstants.GpuFanCountMask) >> Native.TiNativeConstants.GpuFanCountShift);
            fanCount = Math.Clamp(fanCount == 0 ? 1 : fanCount, 1, 8);

            for (uint f = 0; f < (uint)fanCount; f++)
            {
                var id = $"igcl/{gpu.BusNumber}/{f}";
                bool isManual;
                lock (_sync)
                {
                    _buses[id] = (gpu.BusNumber, f);
                    isManual = _manual.Contains(id);
                }

                list.Add(new FanChannel(
                    Id: id,
                    Name: fanCount > 1 ? $"Intel GPU FAN {f + 1}" : "Intel GPU FAN",
                    Device: name,
                    Backend: "Intel IGCL",
                    Temperature: temp,
                    Rpm: rpm,
                    Duty: duty,
                    Minimum: 40,
                    Maximum: 100,
                    HasWriteInterface: writable,
                    Verified: false,
                    Reason: rpm == 0
                        ? "当前处于 0 RPM 智能停转状态，可点击验证执行安全唤醒测试。"
                        : writable
                            ? "已检测到官方 Intel IGCL 风扇调速接口；需通过升速与恢复验证后解锁。"
                            : "检测到 Intel IGCL 显卡风扇读数，当前固件保持只读自动控制。",
                    Mode: isManual ? "Manual" : "Automatic",
                    Owned: isManual,
                    Tier: writable ? FanControlTier.PwmControl : FanControlTier.ReadOnly,
                    BlockedReasonCode: rpm == 0 ? "ZERO_RPM_STOP" : writable ? "UNVERIFIED" : "READ_ONLY_FIRMWARE",
                    ValidationProfile: rpm == 0 ? "ZeroRpmGpu" : "Standard"));
            }
        }

        return list.ToArray();
    }

    public void SetDuty(string channelId, double duty)
    {
        (uint Bus, uint FanIndex) target;
        lock (_sync)
        {
            if (!_buses.TryGetValue(channelId, out target))
            {
                throw new IOException("Intel IGCL 风扇通道不可用。");
            }
        }

        if (!double.IsFinite(duty) || duty is < 40d or > 100d)
        {
            throw new ArgumentOutOfRangeException(nameof(duty));
        }

        if (!Native.TuringNativeInterop.TrySetIntelFanDuty(target.Bus, target.FanIndex, (uint)Math.Round(duty)))
        {
            throw new IOException("Intel IGCL 设置风扇固定占空比失败。");
        }

        lock (_sync) _manual.Add(channelId);
    }

    public void Restore(string channelId)
    {
        (uint Bus, uint FanIndex) target;
        lock (_sync)
        {
            if (!_buses.TryGetValue(channelId, out target))
            {
                return;
            }
        }

        if (!Native.TuringNativeInterop.TrySetIntelFanAuto(target.Bus, target.FanIndex))
        {
            throw new IOException("Intel IGCL 恢复固件自动风扇模式失败。");
        }

        lock (_sync) _manual.Remove(channelId);
    }

    public void Dispose()
    {
        string[] active;
        lock (_sync) active = _manual.ToArray();
        foreach (var id in active)
        {
            try { Restore(id); } catch { }
        }
    }
}
