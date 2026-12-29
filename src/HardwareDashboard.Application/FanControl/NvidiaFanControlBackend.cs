using System.Runtime.InteropServices;
using System.Text;

namespace HardwareDashboard.Application.FanControl;

/// <summary>Only NVAPI cooler/thermal calls. Never constructs LHM NVIDIA hardware or loads NVML.</summary>
public sealed class NvidiaFanControlBackend : IFanControlBackend
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate nint Query(uint id);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Initialize();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Enumerate([Out] nint[] handles, out int count);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadBuffer(nint gpu, nint data);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadThermal(nint gpu, int sensor, nint data);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadName(nint gpu, StringBuilder name);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadBus(nint gpu, out uint bus);
    private readonly nint _library;
    private readonly ReadBuffer _status;
    private readonly ReadBuffer _control;
    private readonly ReadBuffer _set;
    private readonly ReadThermal _thermal;
    private readonly object _sync = new();
    private readonly List<(nint Handle, uint Bus, string Name)> _devices = [];
    private readonly Dictionary<string, (nint Handle, uint Cooler)> _channels = [];
    private readonly HashSet<string> _manual = [];

    public NvidiaFanControlBackend()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("NVAPI 仅支持 Windows。");
        _library = NativeLibrary.Load(Path.Combine(Environment.SystemDirectory, "nvapi64.dll"));
        try
        {
            var query = Marshal.GetDelegateForFunctionPointer<Query>(NativeLibrary.GetExport(_library, "nvapi_QueryInterface"));
            T Bind<T>(uint id) where T : Delegate
            {
                var pointer = query(id);
                if (pointer == 0) throw new NotSupportedException($"NVAPI 接口 {id:X8} 不可用。");
                return Marshal.GetDelegateForFunctionPointer<T>(pointer);
            }
            Check(Bind<Initialize>(0x0150E828)(), "初始化");
            var handles = new nint[64];
            Check(Bind<Enumerate>(0xE5AC921F)(handles, out var count), "枚举显卡");
            var readName = Bind<ReadName>(0xCEEE8E9F);
            var readBus = Bind<ReadBus>(0x1BE0B8E5);
            _status = Bind<ReadBuffer>(0x35AED5E8);
            _control = Bind<ReadBuffer>(0x814B209F);
            _set = Bind<ReadBuffer>(0xA58971A5);
            _thermal = Bind<ReadThermal>(0xE3640A56);
            for (var i = 0; i < Math.Clamp(count, 0, 64); i++)
            {
                var name = new StringBuilder(64);
                Check(readName(handles[i], name), "显卡名称");
                Check(readBus(handles[i], out var bus), "PCI 总线");
                _devices.Add((handles[i], bus, name.ToString()));
            }
        }
        catch { NativeLibrary.Free(_library); throw; }
    }

    public FanChannel[] Read()
    {
        var result = new List<FanChannel>();
        var nextChannels = new Dictionary<string, (nint Handle, uint Cooler)>(StringComparer.Ordinal);
        foreach (var gpu in _devices)
        {
            using var status = new Buffer(1704); // NV_GPU_CLIENT_FAN_COOLERS_STATUS_V1: 40 + 32 * 52
            using var controls = new Buffer(1452); // NV_GPU_CLIENT_FAN_COOLERS_CONTROL_V1: 44 + 32 * 44
            using var thermal = new Buffer(68); // NV_GPU_THERMAL_SETTINGS_V1: 8 + 3 * 20
            var statusCode = _status(gpu.Handle, status.Pointer);
            var controlCode = _control(gpu.Handle, controls.Pointer);
            var thermalCode = _thermal(gpu.Handle, 0, thermal.Pointer);
            double? temperature = thermalCode == 0 && thermal.Get(4) > 0 ? thermal.Get(20) : null;
            if (statusCode != 0)
            {
                result.Add(new($"nvapi/{gpu.Bus}/unavailable", "GPU FAN", gpu.Name, "NVAPI", temperature,
                    null, null, 40, 100, false, false, $"驱动未导出风扇控制状态（NVAPI {statusCode}）。"));
                continue;
            }
            var count = Math.Clamp(status.Get(4), 0, 32);
            for (var i = 0; i < count; i++)
            {
                var offset = 40 + i * 52;
                var cooler = status.Get(offset);
                var id = $"nvapi/{gpu.Bus}/{cooler}";
                var index = controlCode == 0 ? FindControl(controls, cooler) : -1;
                var manual = index >= 0 && controls.Get(44 + index * 44 + 8) == 1;
                var minimum = Math.Max(40, status.Get(offset + 8));
                var maximum = Math.Min(100, status.Get(offset + 12));
                var writable = index >= 0 && minimum < maximum;
                nextChannels[id] = (gpu.Handle, (uint)cooler);
                var rpmVal = status.Get(offset + 4);
                var isZeroRpm = rpmVal == 0 && writable;
                result.Add(new(id, $"GPU FAN {cooler}", gpu.Name, "NVAPI", temperature, rpmVal,
                    status.Get(offset + 16), minimum, maximum, writable, false,
                    isZeroRpm ? "当前处于 0 RPM 停转状态，可点击验证执行安全唤醒测试。" :
                    rpmVal == 0 ? "当前转速反馈为 0 RPM（可能停转或无独立反馈），暂不允许验证或调速。" :
                    writable ? "已检测到控制接口；需进行短时升速与恢复验证。" : "驱动仅提供读数或输出范围不可用。",
                    manual ? "Manual" : "Automatic",
                    false,
                    writable ? FanControlTier.PwmControl : FanControlTier.ReadOnly,
                    BlockedReasonCode: isZeroRpm ? "ZERO_RPM_STOP" : writable ? "UNVERIFIED" : "READ_ONLY_FIRMWARE",
                    ValidationProfile: isZeroRpm ? "ZeroRpmGpu" : "Standard"));
            }
        }
        lock (_sync)
        {
            _channels.Clear();
            foreach (var kv in nextChannels) _channels[kv.Key] = kv.Value;
        }
        return result.ToArray();
    }

    public void SetDuty(string channelId, double duty)
    {
        if (!double.IsFinite(duty) || duty is < 40 or > 100) throw new ArgumentOutOfRangeException(nameof(duty));
        Write(channelId, (int)Math.Round(duty), 1);
        lock (_sync) _manual.Add(channelId);
    }
    public void Restore(string channelId)
    {
        Write(channelId, 0, 0);
        lock (_sync) _manual.Remove(channelId);
    }
    private void Write(string id, int level, int mode)
    {
        (nint Handle, uint Cooler) channel;
        lock (_sync)
        {
            if (!_channels.TryGetValue(id, out channel)) throw new InvalidOperationException("通道已变化，请重新检测。");
        }
        // Fast path via C++20 turing_native.dll NVAPI export when available.
        var parts = id.Split('/');
        if (parts.Length == 3 && uint.TryParse(parts[1], out var bus) && uint.TryParse(parts[2], out var cooler))
        {
            var nativeOk = mode == 0
                ? Native.TuringNativeInterop.TrySetNvidiaFanAuto(bus, cooler)
                : Native.TuringNativeInterop.TrySetNvidiaFanDuty(bus, cooler, (uint)level);
            if (nativeOk) return;
        }
        using var data = new Buffer(1452);
        Check(_control(channel.Handle, data.Pointer), "读取控制模式");
        var index = FindControl(data, (int)channel.Cooler);
        if (index < 0) throw new InvalidOperationException("控制器未返回该通道。");
        data.Set(44 + index * 44 + 4, level);
        data.Set(44 + index * 44 + 8, mode);
        Check(_set(channel.Handle, data.Pointer), mode == 0 ? "恢复固件自动" : "设置占空比");
    }
    private static int FindControl(Buffer data, int cooler)
    {
        for (var i = 0; i < Math.Clamp(data.Get(8), 0, 32); i++)
            if (data.Get(44 + i * 44) == cooler) return i;
        return -1;
    }
    private static void Check(int status, string action)
    {
        if (status != 0) throw new IOException($"NVAPI {action}失败（{status}）。");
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
        if (_library != 0) NativeLibrary.Free(_library);
    }
    private sealed class Buffer : IDisposable
    {
        public nint Pointer { get; }
        public unsafe Buffer(int size)
        {
            Pointer = Marshal.AllocHGlobal(size);
            new Span<byte>((void*)Pointer, size).Clear();
            Set(0, size | (1 << 16));
        }
        public int Get(int offset) => Marshal.ReadInt32(Pointer, offset);
        public void Set(int offset, int value) => Marshal.WriteInt32(Pointer, offset, value);
        public void Dispose() => Marshal.FreeHGlobal(Pointer);
    }
}
