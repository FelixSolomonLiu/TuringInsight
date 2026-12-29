// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;

namespace HardwareDashboard.Application.FanControl;

/// <summary>
/// Pure C-ABI AMD Radeon ADL2 backend (atiadlxx.dll).
/// Gracefully skips on non-AMD systems without throwing or allocating native resources.
/// Reads AMD OverdriveN fan RPM/temp/limits and applies guarded manual PWM targets only
/// when the driver exposes writable OverdriveN fan control; restores automatic mode on release.
/// </summary>
public sealed class AmdAdlFanControlBackend : IFanControlBackend
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate nint AdlMalloc(int size);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Adl2Create(AdlMalloc alloc, int enumConnectedOnly, out nint context);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Adl2Destroy(nint context);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Adl2GetCount(nint context, out int count);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Adl2GetAdapters(nint context, nint info, int inputSize);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Adl2GetTemp(nint context, int adapterIndex, int tempType, out int millidegrees);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Adl2GetFan(nint context, int adapterIndex, out AdlOdNFanControl control);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Adl2SetFan(nint context, int adapterIndex, ref AdlOdNFanControl control);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    private struct AdapterInfo
    {
        public int Size;
        public int AdapterIndex;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string UdId;
        public int BusNumber;
        public int DeviceNumber;
        public int FunctionNumber;
        public int VendorId;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string AdapterName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string DisplayName;
        public int Present;
        public int Exist;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string DriverPath;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string DriverPathExt;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string PnpString;
        public int OsDisplayIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AdlOdNFanControl
    {
        public int Mode;
        public int FanControlMode;
        public int CurrentFanSpeedMode;
        public int CurrentFanSpeed;
        public int TargetFanSpeed;
        public int TargetTemperature;
        public int MinPerformanceClock;
        public int MinFanLimit;
    }

    private nint _library;
    private nint _context;
    private readonly AdlMalloc _malloc;
    private readonly Adl2Destroy? _destroy;
    private readonly Adl2GetTemp? _getTemp;
    private readonly Adl2GetFan? _getFan;
    private readonly Adl2SetFan? _setFan;
    private readonly object _sync = new();
    private readonly List<(int Index, int Bus, string Name)> _adapters = [];
    private readonly Dictionary<string, (int AdapterIndex, AdlOdNFanControl Original)> _channels = [];
    private readonly Dictionary<string, uint> _nativeAdlxChannels = [];
    private readonly HashSet<string> _manual = [];
    private readonly bool _hasNativeAdlx;

    public AmdAdlFanControlBackend()
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("AMD ADLX/ADL2 仅支持 Windows。");

        _malloc = static size => Marshal.AllocHGlobal(size);
        var nativeGpus = Native.TuringNativeInterop.TryReadGpus();
        _hasNativeAdlx = nativeGpus is not null &&
            nativeGpus.Any(static g => g.VendorId == 0x1002u &&
                (string.Equals(g.GetBackend(), "AMD ADLX", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(g.GetBackend(), "ADLX", StringComparison.OrdinalIgnoreCase)));

        var systemAdl = Path.Combine(Environment.SystemDirectory, "atiadlxx.dll");
        if (!NativeLibrary.TryLoad(systemAdl, out _library))
        {
            if (_hasNativeAdlx)
            {
                return;
            }
            throw new DllNotFoundException("未检测到 AMD 显卡驱动库 amdvlk/amdadlx64/atiadlxx.dll（非 AMD 显卡可忽略）。");
        }
        try
        {
            var create = Bind<Adl2Create>("ADL2_Main_Control_Create");
            _destroy = Bind<Adl2Destroy>("ADL2_Main_Control_Destroy");
            var getCount = Bind<Adl2GetCount>("ADL2_Adapter_NumberOfAdapters_Get");
            var getAdapters = Bind<Adl2GetAdapters>("ADL2_Adapter_AdapterInfo_Get");
            _getTemp = TryBind<Adl2GetTemp>("ADL2_OverdriveN_Temperature_Get");
            _getFan = TryBind<Adl2GetFan>("ADL2_OverdriveN_FanControl_Get");
            _setFan = TryBind<Adl2SetFan>("ADL2_OverdriveN_FanControl_Set");

            var rc = create(_malloc, 1, out _context);
            if (rc != 0 || _context == 0)
                throw new IOException($"ADL2 初始化失败（{rc}）。");

            if (getCount(_context, out var count) == 0 && count > 0)
            {
                var infoSize = Marshal.SizeOf<AdapterInfo>();
                var totalBytes = infoSize * count;
                var ptr = Marshal.AllocHGlobal(totalBytes);
                try
                {
                    if (getAdapters(_context, ptr, totalBytes) == 0)
                    {
                        var seenBuses = new HashSet<int>();
                        for (var i = 0; i < count; i++)
                        {
                            var item = Marshal.PtrToStructure<AdapterInfo>(ptr + (i * infoSize));
                            if (item.VendorId == 1002 || item.VendorId == 0x1002)
                            {
                                if (seenBuses.Add(item.BusNumber))
                                {
                                    _adapters.Add((item.AdapterIndex, item.BusNumber, string.IsNullOrWhiteSpace(item.AdapterName) ? "AMD Radeon GPU" : item.AdapterName.Trim()));
                                }
                            }
                        }
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(ptr);
                }
            }
        }
        catch
        {
            if (_context != 0 && _destroy is not null) _destroy(_context);
            NativeLibrary.Free(_library);
            throw;
        }
    }

    public FanChannel[] Read()
    {
        var result = new List<FanChannel>();
        var coveredBuses = new HashSet<uint>();

        // 1. Prefer modern official AMD ADLX ManualFanTuning via C++20 turing_native (supports RDNA 2/3/4).
        // When ADLX exposes AMD GPUs, skip ADL2 enumeration because ADLX UniqueId and ADL2 PCI BusNumber
        // occupy distinct ID spaces and would otherwise emit duplicate channels for the same physical GPU.
        var adlxExposedCount = 0;
        if (_hasNativeAdlx)
        {
            var gpus = Native.TuringNativeInterop.TryReadGpus();
            if (gpus is not null)
            {
                foreach (var gpu in gpus)
                {
                    if (gpu.VendorId != 0x1002u) continue;
                    var hasRpm = double.IsFinite(gpu.FanRpm) && gpu.FanRpm >= 0d;
                    var writable = gpu.HasFanControl != 0u;
                    if (!hasRpm && !writable) continue;

                    adlxExposedCount++;
                    coveredBuses.Add(gpu.BusNumber);
                    var id = $"adlx/{gpu.BusNumber}/0";
                    bool isManual;
                    lock (_sync)
                    {
                        _nativeAdlxChannels[id] = gpu.BusNumber;
                        isManual = _manual.Contains(id);
                    }
                    var name = gpu.GetName();
                    if (string.IsNullOrWhiteSpace(name)) name = "AMD Radeon GPU";
                    double? temp = double.IsFinite(gpu.TempC) && gpu.TempC > 0d ? gpu.TempC : null;
                    double? rpm = hasRpm ? gpu.FanRpm : null;
                    double? duty = double.IsFinite(gpu.FanDutyPct) && gpu.FanDutyPct is >= 0d and <= 100d ? gpu.FanDutyPct : null;
                    result.Add(new(
                        Id: id,
                        Name: "AMD GPU FAN",
                        Device: name,
                        Backend: "AMD ADLX",
                        Temperature: temp,
                        Rpm: rpm,
                        Duty: duty,
                        Minimum: 40,
                        Maximum: 100,
                        HasWriteInterface: writable,
                        Verified: false,
                        Reason: rpm == 0
                            ? "当前处于 Zero-RPM 智能停转状态，可点击验证执行安全唤醒测试。"
                            : writable
                                ? "已检测到官方 AMD ADLX 手动风扇调速接口（含 80°C→100% 硬件保护上限）；需短时验证后解锁。"
                                : "检测到 AMD ADLX 风扇读数，当前驱动保持只读自动控制。",
                        Mode: isManual ? "Manual" : "Automatic",
                        Owned: isManual,
                        Tier: writable ? FanControlTier.PwmControl : FanControlTier.ReadOnly,
                        BlockedReasonCode: rpm == 0 ? "ZERO_RPM_STOP" : writable ? "UNVERIFIED" : "READ_ONLY_FIRMWARE",
                        ValidationProfile: rpm == 0 ? "ZeroRpmGpu" : "Standard"));
                }
            }
        }

        // 2. Fallback to ADL2 OverdriveN for older GCN / Polaris / Vega GPUs when ADLX did not cover them.
        if (adlxExposedCount > 0)
        {
            return result.ToArray();
        }
        foreach (var adapter in _adapters)
        {
            if (coveredBuses.Contains((uint)Math.Max(0, adapter.Bus)))
            {
                continue;
            }
            var id = $"amd-adl/{adapter.Bus}/0";
            double? temp = null;
            if (_getTemp is not null && _getTemp(_context, adapter.Index, 1, out var milliC) == 0 && milliC is > 0 and < 130_000)
            {
                temp = milliC / 1000d;
            }

            if (_getFan is not null && _getFan(_context, adapter.Index, out var fan) == 0)
            {
                var isRpm = fan.CurrentFanSpeedMode == 0;
                double? rpm = isRpm && fan.CurrentFanSpeed >= 0 ? fan.CurrentFanSpeed : null;
                double? duty = !isRpm && fan.CurrentFanSpeed is >= 0 and <= 100 ? fan.CurrentFanSpeed : null;
                var writable = _setFan is not null && fan.MinFanLimit >= 0 && fan.MinFanLimit < 100;
                if (!_channels.ContainsKey(id)) _channels[id] = (adapter.Index, fan);
                var validationProfile = rpm == 0 ? "ZeroRpmGpu" : "Standard";
                result.Add(new(
                    Id: id,
                    Name: "AMD GPU FAN",
                    Device: adapter.Name,
                    Backend: "AMD ADL2",
                    Temperature: temp,
                    Rpm: rpm,
                    Duty: duty,
                    Minimum: Math.Max(40, fan.MinFanLimit > 0 && isRpm ? 40 : Math.Max(40, fan.MinFanLimit)),
                    Maximum: 100,
                    HasWriteInterface: writable,
                    Verified: false,
                    Reason: rpm == 0
                        ? "当前处于 0 RPM 停转状态，可点击验证执行安全唤醒测试。"
                        : writable
                            ? "已检测到 AMD ADL2 OverdriveN 风扇控制接口；需短时升速与恢复验证。"
                            : "驱动未导出 OverdriveN 手动风扇接口（部分新型 RDNA 卡需官方驱动内调节）。",
                    Mode: _manual.Contains(id) ? "Manual" : "Automatic",
                    Owned: _manual.Contains(id),
                    Tier: writable ? FanControlTier.PwmControl : FanControlTier.ReadOnly,
                    BlockedReasonCode: rpm == 0 ? "ZERO_RPM_STOP" : writable ? "UNVERIFIED" : "READ_ONLY_FIRMWARE",
                    ValidationProfile: validationProfile));
            }
            else
            {
                result.Add(new(
                    Id: id,
                    Name: "AMD GPU FAN",
                    Device: adapter.Name,
                    Backend: "AMD ADL2",
                    Temperature: temp,
                    Rpm: null,
                    Duty: null,
                    Minimum: 40,
                    Maximum: 100,
                    HasWriteInterface: false,
                    Verified: false,
                    Reason: "当前 AMD 驱动未导出 OverdriveN 风扇控制（可能是核显或仅开放 ADLX 新接口）。",
                    Mode: "Automatic",
                    Tier: FanControlTier.ReadOnly,
                    BlockedReasonCode: "READ_ONLY_FIRMWARE"));
            }
        }

        return result.ToArray();
    }

    public void SetDuty(string channelId, double duty)
    {
        uint adlxUid;
        bool isAdlx;
        (int AdapterIndex, AdlOdNFanControl Original) entry = default;
        lock (_sync)
        {
            isAdlx = _nativeAdlxChannels.TryGetValue(channelId, out adlxUid);
            if (!isAdlx && (!_channels.TryGetValue(channelId, out entry) || _setFan is null))
                throw new IOException("AMD 风扇控制通道不可用。");
        }

        if (isAdlx)
        {
            if (!double.IsFinite(duty) || duty is < 40 or > 100)
                throw new ArgumentOutOfRangeException(nameof(duty));
            if (!Native.TuringNativeInterop.TrySetAmdFanDuty(adlxUid, (uint)Math.Round(duty)))
                throw new IOException("AMD ADLX 设置风扇曲线/占空比失败。");
            lock (_sync) _manual.Add(channelId);
            return;
        }

        if (!double.IsFinite(duty) || duty is < 40 or > 100)
            throw new ArgumentOutOfRangeException(nameof(duty));

        var control = entry.Original;
        control.Mode = 1; // ADL_ODN_CONTROLTYPE_MANUAL
        control.FanControlMode = 0; // Manual RPM/PWM percentage
        control.CurrentFanSpeedMode = 1; // Percentage
        control.TargetFanSpeed = (int)Math.Round(duty);
        var rc = _setFan!(_context, entry.AdapterIndex, ref control);
        if (rc != 0) throw new IOException($"AMD ADL2 设置风扇输出失败（{rc}）。");
        lock (_sync) _manual.Add(channelId);
    }

    public void Restore(string channelId)
    {
        uint adlxUid;
        bool isAdlx;
        (int AdapterIndex, AdlOdNFanControl Original) entry = default;
        lock (_sync)
        {
            isAdlx = _nativeAdlxChannels.TryGetValue(channelId, out adlxUid);
            if (!isAdlx && (!_channels.TryGetValue(channelId, out entry) || _setFan is null)) return;
        }

        if (isAdlx)
        {
            if (!Native.TuringNativeInterop.TrySetAmdFanAuto(adlxUid))
                throw new IOException("AMD ADLX 恢复自动风扇控制失败。");
            lock (_sync) _manual.Remove(channelId);
            return;
        }

        var restore = entry.Original;
        restore.Mode = 0; // ADL_ODN_CONTROLTYPE_AUTO
        var rc = _setFan!(_context, entry.AdapterIndex, ref restore);
        if (rc != 0) throw new IOException($"AMD ADL2 恢复自动控制失败（{rc}）。");
        lock (_sync) _manual.Remove(channelId);
    }

    private int _disposed;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        string[] active;
        lock (_sync) active = _manual.ToArray();
        foreach (var id in active)
        {
            try { Restore(id); } catch { }
        }
        if (_context != 0)
        {
            _destroy?.Invoke(_context);
            _context = 0;
        }
        if (_library != 0)
        {
            NativeLibrary.Free(_library);
            _library = 0;
        }
    }

    private T Bind<T>(string name) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(_library, name));

    private T? TryBind<T>(string name) where T : Delegate =>
        NativeLibrary.TryGetExport(_library, name, out var addr) ? Marshal.GetDelegateForFunctionPointer<T>(addr) : null;
}
