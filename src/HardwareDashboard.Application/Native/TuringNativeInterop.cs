// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using System.Text;

namespace HardwareDashboard.Application.Native;

public static class TiNativeConstants
{
    public const uint AbiVersion = 3u;
    public const uint ShmMagic = 0x54495247u;
    public const int RingCapacity = 3600;

    public const int Ok = 0;
    public const int ErrInvalidArg = -1;
    public const int ErrUnavailable = -2;
    public const int ErrAccess = -3;
    public const int ErrBufferSmall = -4;
    public const int ErrInternal = -5;
    public const int ErrUnsupported = -6;

    public const int PowerQuiet = 0;
    public const int PowerBalanced = 1;
    public const int PowerPerformance = 2;

    public const uint HudLayoutHorizontal = 0u;
    public const uint HudLayoutVertical = 1u;
    public const uint HudLayoutDiagnostic = 2u;

    public const uint HudSizeSmall = 0u;
    public const uint HudSizeStandard = 1u;
    public const uint HudSizeLarge = 2u;

    public const uint HudAnchorTopLeft = 0u;
    public const uint HudAnchorTopCenter = 1u;
    public const uint HudAnchorTopRight = 2u;

    public const uint HudFlagFps = 1u << 0;
    public const uint HudFlagOnePctLow = 1u << 1;
    public const uint HudFlagFrameTime = 1u << 2;
    public const uint HudFlagClock = 1u << 3;
    public const uint HudFlagCpu = 1u << 4;
    public const uint HudFlagGpu = 1u << 5;
    public const uint HudFlagMem = 1u << 6;
    public const uint HudFlagPower = 1u << 7;
    public const uint HudFlagFans = 1u << 8;
    public const uint HudFlagVram = 1u << 9;
    public const uint HudFlagUtil = 1u << 10;
    public const uint HudFlagTemp = 1u << 11;
    public const uint HudFlagFreq = 1u << 12;
    public const uint HudFlagMemDetails = 1u << 13;
    public const uint HudFlagMemRate = 1u << 14;
    public const uint HudFlagAutoAdjust = 1u << 15;
    public const uint HudFlagFrameTimeGraph = 1u << 16;
    public const uint HudFlagExcludeCapture = 1u << 17;
    public const uint HudFlagPresentMode = 1u << 18;

    public const byte HudModFrame = 0;
    public const byte HudModCpu = 1;
    public const byte HudModGpu = 2;
    public const byte HudModMem = 3;

    public const int ProcSortWorkingSet = 0;
    public const int ProcSortPrivateBytes = 1;
    public const int ProcSortCpuTime = 2;
    public const int ProcSortIoBytes = 3;

    public const uint GpuThrottleIdle = 1u << 0;
    public const uint GpuThrottlePowerCap = 1u << 1;
    public const uint GpuThrottleThermal = 1u << 2;
    public const uint GpuThrottleSwThermal = 1u << 3;
    public const uint GpuThrottleHwSlowdown = 1u << 4;
    public const uint GpuThrottleVramHigh = 1u << 5;
    public const uint GpuThrottleSyncBoost = 1u << 6;
    public const uint GpuFlagDiscrete = 1u << 31;
    public const int GpuFanCountShift = 24;
    public const uint GpuFanCountMask = 0x0Fu << GpuFanCountShift;
}

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct TiSystemSample
{
    public double CpuUsagePct;
    public double NetRxBytesPerSec;
    public double NetTxBytesPerSec;
    public double DiskReadBytesPerSec;
    public double DiskWriteBytesPerSec;
    public ulong MemTotalBytes;
    public ulong MemAvailableBytes;
    public ulong MemUsedBytes;
    public ulong CommitTotalBytes;
    public ulong CommitLimitBytes;
    public ulong UptimeSeconds;
    public uint ProcessCount;
    public uint ThreadCount;
    public uint HandleCount;
    public uint Reserved0;
}

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public unsafe struct TiProcessEntry
{
    public uint Pid;
    public uint ParentPid;
    public uint ThreadCount;
    public uint HandleCount;
    public ulong WorkingSetBytes;
    public ulong PrivateBytes;
    public ulong CpuTime100Ns;
    public ulong IoReadBytes;
    public ulong IoWriteBytes;
    public fixed byte Name[64];

    public string GetName()
    {
        fixed (byte* p = Name)
        {
            return TiUtf8.ReadFixed(p, 64);
        }
    }
}

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct TiBatteryInfo
{
    public uint Present;
    public uint Charging;
    public double ChargePct;
    public double RateWatts;
    public double HealthPct;
    public int RemainingMinutes;
    public uint Reserved0;
}

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public unsafe struct TiSmbiosInfo
{
    public fixed byte Manufacturer[64];
    public fixed byte Product[64];
    public fixed byte Family[64];
    public fixed byte BoardManufacturer[64];
    public fixed byte BoardProduct[64];
    public fixed byte BiosVendor[64];
    public fixed byte BiosVersion[64];
    public uint DimmCount;
    public uint Reserved0;

    public string GetManufacturer() { fixed (byte* p = Manufacturer) return TiUtf8.ReadFixed(p, 64); }
    public string GetProduct() { fixed (byte* p = Product) return TiUtf8.ReadFixed(p, 64); }
    public string GetFamily() { fixed (byte* p = Family) return TiUtf8.ReadFixed(p, 64); }
    public string GetBoardManufacturer() { fixed (byte* p = BoardManufacturer) return TiUtf8.ReadFixed(p, 64); }
    public string GetBoardProduct() { fixed (byte* p = BoardProduct) return TiUtf8.ReadFixed(p, 64); }
    public string GetBiosVendor() { fixed (byte* p = BiosVendor) return TiUtf8.ReadFixed(p, 64); }
    public string GetBiosVersion() { fixed (byte* p = BiosVersion) return TiUtf8.ReadFixed(p, 64); }
}

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public unsafe struct TiDimmInfo
{
    public uint CapacityMib;
    public uint SpeedMts;
    public uint ConfiguredSpeedMts;
    public uint VoltageMv;
    public fixed byte Manufacturer[48];
    public fixed byte PartNumber[48];
    public fixed byte Locator[32];

    public string GetManufacturer() { fixed (byte* p = Manufacturer) return TiUtf8.ReadFixed(p, 48); }
    public string GetPartNumber() { fixed (byte* p = PartNumber) return TiUtf8.ReadFixed(p, 48); }
    public string GetLocator() { fixed (byte* p = Locator) return TiUtf8.ReadFixed(p, 32); }
}

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public unsafe struct TiDiskSmart
{
    public uint DiskIndex;
    public int TempCelsius;
    public int HealthPct;
    public uint IsNvme;
    public ulong PowerOnHours;
    public ulong PowerCycles;
    public ulong TbwGb;
    public fixed byte Model[64];

    public string GetModel() { fixed (byte* p = Model) return TiUtf8.ReadFixed(p, 64); }
}

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public unsafe struct TiGpuSample
{
    public uint VendorId;
    public uint BusNumber;
    public double UtilPct;
    public double TempC;
    public double HotspotC;
    public double PowerW;
    public double PowerLimitW;
    public double VramUsedMib;
    public double VramTotalMib;
    public double CoreMhz;
    public double MemMhz;
    public double FanRpm;
    public double FanDutyPct;
    public double VoltageV;
    public uint HasFanControl;
    public uint ThrottleFlags;
    public fixed byte Name[64];
    public fixed byte Backend[24];

    public string GetName() { fixed (byte* p = Name) return TiUtf8.ReadFixed(p, 64); }
    public string GetBackend() { fixed (byte* p = Backend) return TiUtf8.ReadFixed(p, 24); }
    public void SetName(string? value) { fixed (byte* p = Name) TiUtf8.WriteFixed(p, 64, value); }
    public void SetBackend(string? value) { fixed (byte* p = Backend) TiUtf8.WriteFixed(p, 24, value); }
}

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct TiRingPoint
{
    public long TimestampUtcMs;
    public float CpuPct;
    public float GpuPct;
    public float MemPct;
    public float DiskPct;
    public float CpuTempC;
    public float GpuTempC;
}

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public unsafe struct TiShmSnapshot
{
    public uint Magic;
    public uint Version;
    public ulong Sequence;
    public long TimestampUtcMs;
    public float Fps;
    public float OnePctLow;
    public float FrameTimeMs;
    public uint HudVisible;
    public uint HudLayout;
    public uint HudOpacityPct;
    public int HudPosX;
    public int HudPosY;
    public uint HudSize;
    public uint HudAnchor;
    public uint HudFlags;
    public float P99FrameTimeMs;
    public float PointOnePctLow;
    public float CpuTempC;
    public float CpuClockMhz;
    public float CpuPowerW;
    public float CpuFanRpm;
    public float GpuClockMhz;
    public float GpuFanRpm;
    public float MemDataRateMts;
    public float DiskPct;
    public int TargetLeft;
    public int TargetTop;
    public int TargetWidth;
    public int TargetHeight;
    public uint Reserved0;
    public TiSystemSample Sys;
    public TiGpuSample Gpu;
    public TiDiskSmart TopDisk;
    public fixed byte CpuTempLabel[32];
    public fixed byte HudGameName[64];
    public fixed byte HudState[24];
    public fixed float FrameTimeRing[60];
    public float GpuBusyMs;
    public uint FrameTimeCount;
    public fixed byte HudOrder[8];
    public fixed byte PresentMode[32];
    public TiBatteryInfo Battery;

    public void SetCpuTempLabel(string? value)
    {
        fixed (byte* p = CpuTempLabel)
        {
            TiUtf8.WriteFixed(p, 32, value);
        }
    }

    public void SetGameName(string? value)
    {
        fixed (byte* p = HudGameName)
        {
            TiUtf8.WriteFixed(p, 64, value);
        }
    }

    public void SetHudState(string? value)
    {
        fixed (byte* p = HudState)
        {
            TiUtf8.WriteFixed(p, 24, value);
        }
    }

    public void SetPresentMode(string? value)
    {
        fixed (byte* p = PresentMode)
        {
            TiUtf8.WriteFixed(p, 32, value);
        }
    }

    public void SetHudOrder(ReadOnlySpan<byte> order)
    {
        fixed (byte* p = HudOrder)
        {
            for (var i = 0; i < 8; i++)
            {
                p[i] = i < order.Length ? order[i] : (byte)0;
            }
        }
    }

    public void SetFrameTimes(ReadOnlySpan<float> samples)
    {
        var count = Math.Min(60, samples.Length);
        FrameTimeCount = (uint)count;
        fixed (float* p = FrameTimeRing)
        {
            for (var i = 0; i < count; i++)
            {
                p[i] = samples[i];
            }
            for (var i = count; i < 60; i++)
            {
                p[i] = 0f;
            }
        }
    }
}

internal static unsafe class TiUtf8
{
    public static string ReadFixed(byte* ptr, int capacity)
    {
        int len = 0;
        while (len < capacity && ptr[len] != 0) len++;
        return len == 0 ? string.Empty : Encoding.UTF8.GetString(ptr, len);
    }

    public static void WriteFixed(byte* ptr, int capacity, string? value)
    {
        for (int i = 0; i < capacity; i++) ptr[i] = 0;
        if (string.IsNullOrEmpty(value) || capacity <= 1) return;
        var bytes = Encoding.UTF8.GetBytes(value);
        int n = Math.Min(bytes.Length, capacity - 1);
        // Never slice a multi-byte UTF-8 sequence across the boundary.
        while (n > 0 && n < bytes.Length && (bytes[n] & 0xC0) == 0x80)
        {
            n--;
        }
        Marshal.Copy(bytes, 0, (nint)ptr, n);
    }
}

/// <summary>
/// Safe managed bridge to native C++20 turing_native (.dll / .so) over a strict extern "C" ABI.
/// Validates ABI version on first load and falls back cleanly when the native library is absent.
/// </summary>
public static unsafe class TuringNativeInterop
{
    private delegate uint GetAbiVersionFn();
    private delegate int ReadSystemFn(TiSystemSample* outSample);
    private delegate int ReadTopProcessesFn(TiProcessEntry* outList, int capacity, int* outCount);
    private delegate int ReadTopProcessesExFn(TiProcessEntry* outList, int capacity, int sortMode, int* outCount);
    private delegate int ReadBatteryFn(TiBatteryInfo* outBattery);
    private delegate int ReadSmbiosFn(TiSmbiosInfo* outInfo, TiDimmInfo* outDimms, int dimmCap, int* outDimmCount);
    private delegate int ReadDisksSmartFn(TiDiskSmart* outDisks, int capacity, int* outCount);
    private delegate int ReadGpusFn(TiGpuSample* outGpus, int capacity, int* outCount);
    private delegate int SetNvidiaFanDutyFn(uint bus, uint cooler, uint duty);
    private delegate int SetNvidiaFanAutoFn(uint bus, uint cooler);
    private delegate int SetAmdFanDutyFn(uint uniqueId, uint duty);
    private delegate int SetAmdFanAutoFn(uint uniqueId);
    private delegate int SetAmdFanAutoAdl2Fn(uint busNumber);
    private delegate int SetIntelFanDutyFn(uint bus, uint fanIndex, uint duty);
    private delegate int SetIntelFanAutoFn(uint bus, uint fanIndex);
    private delegate int GetPowerModeFn(int* outMode);
    private delegate int SetPowerModeFn(int mode);
    private delegate int ShmPublishFn(TiShmSnapshot* snapshot);
    private delegate int ShmReadLatestFn(TiShmSnapshot* outSnapshot);
    private delegate int ShmReadRingFn(TiRingPoint* outPoints, int capacity, int* outCount);
    private delegate int WmiQueryJsonFn(byte* nsUtf8, byte* wqlUtf8, byte* outJson, int capacity, int* outLen);
    private delegate int WmiClassExistsFn(byte* nsUtf8, byte* clsUtf8, int* outExists);
    private delegate int LenovoReadSensorsFn(double* outCpuTemp, double* outGpuTemp, double* outCpuFan, double* outGpuFan, int* outAccessDenied);
    private delegate int LenovoSmartFanModeFn(int setMode, int* outCurrentMode, int* outSupportsWrite);

    private static readonly object InitLock = new();
    private static bool _initialized;
    private static bool _available;
    private static nint _lib;
    private static ReadSystemFn? _readSystem;
    private static ReadTopProcessesFn? _readTopProcesses;
    private static ReadTopProcessesExFn? _readTopProcessesEx;
    private static ReadBatteryFn? _readBattery;
    private static ReadSmbiosFn? _readSmbios;
    private static ReadDisksSmartFn? _readDisksSmart;
    private static ReadGpusFn? _readGpus;
    private static SetNvidiaFanDutyFn? _setNvidiaFanDuty;
    private static SetNvidiaFanAutoFn? _setNvidiaFanAuto;
    private static SetAmdFanDutyFn? _setAmdFanDuty;
    private static SetAmdFanAutoFn? _setAmdFanAuto;
    private static SetAmdFanAutoAdl2Fn? _setAmdFanAutoAdl2;
    private static SetIntelFanDutyFn? _setIntelFanDuty;
    private static SetIntelFanAutoFn? _setIntelFanAuto;
    private static GetPowerModeFn? _getPowerMode;
    private static SetPowerModeFn? _setPowerMode;
    private static ShmPublishFn? _shmPublish;
    private static ShmReadLatestFn? _shmReadLatest;
    private static ShmReadRingFn? _shmReadRing;
    private static WmiQueryJsonFn? _wmiQueryJson;
    private static WmiClassExistsFn? _wmiClassExists;
    private static LenovoReadSensorsFn? _lenovoReadSensors;
    private static LenovoSmartFanModeFn? _lenovoSmartFanMode;

    public static bool IsAvailable
    {
        get
        {
            EnsureLoaded();
            return Volatile.Read(ref _available);
        }
    }

    public static string? LoadedLibraryPath { get; private set; }

    public static void EnsureLoaded()
    {
        if (Volatile.Read(ref _initialized)) return;
        lock (InitLock)
        {
            if (_initialized) return;

            try
            {
                var fileName = OperatingSystem.IsWindows() ? "turing_native.dll" : "libturing_native.so";
                foreach (var candidate in GetCandidatePaths(fileName))
                {
                    if (!File.Exists(candidate)) continue;
                    if (!NativeLibrary.TryLoad(candidate, out var handle)) continue;
                    if (!NativeLibrary.TryGetExport(handle, "ti_get_abi_version", out var abiPtr))
                    {
                        NativeLibrary.Free(handle);
                        continue;
                    }

                    var abiFn = Marshal.GetDelegateForFunctionPointer<GetAbiVersionFn>(abiPtr);
                    if (abiFn() != TiNativeConstants.AbiVersion)
                    {
                        NativeLibrary.Free(handle);
                        continue;
                    }

                    _lib = handle;
                    LoadedLibraryPath = candidate;
                    _readSystem = Bind<ReadSystemFn>(handle, "ti_read_system");
                    _readTopProcesses = Bind<ReadTopProcessesFn>(handle, "ti_read_top_processes");
                    _readTopProcessesEx = Bind<ReadTopProcessesExFn>(handle, "ti_read_top_processes_ex");
                    _readBattery = Bind<ReadBatteryFn>(handle, "ti_read_battery");
                    _readSmbios = Bind<ReadSmbiosFn>(handle, "ti_read_smbios");
                    _readDisksSmart = Bind<ReadDisksSmartFn>(handle, "ti_read_disks_smart");
                    _readGpus = Bind<ReadGpusFn>(handle, "ti_read_gpus");
                    _setNvidiaFanDuty = Bind<SetNvidiaFanDutyFn>(handle, "ti_set_nvidia_fan_duty");
                    _setNvidiaFanAuto = Bind<SetNvidiaFanAutoFn>(handle, "ti_set_nvidia_fan_auto");
                    _setAmdFanDuty = Bind<SetAmdFanDutyFn>(handle, "ti_set_amd_fan_duty");
                    _setAmdFanAuto = Bind<SetAmdFanAutoFn>(handle, "ti_set_amd_fan_auto");
                    _setAmdFanAutoAdl2 = Bind<SetAmdFanAutoAdl2Fn>(handle, "ti_set_amd_fan_auto_adl2");
                    _setIntelFanDuty = Bind<SetIntelFanDutyFn>(handle, "ti_set_intel_fan_duty");
                    _setIntelFanAuto = Bind<SetIntelFanAutoFn>(handle, "ti_set_intel_fan_auto");
                    _getPowerMode = Bind<GetPowerModeFn>(handle, "ti_get_power_scheme_mode");
                    _setPowerMode = Bind<SetPowerModeFn>(handle, "ti_set_power_scheme_mode");
                    _shmPublish = Bind<ShmPublishFn>(handle, "ti_shm_publish");
                    _shmReadLatest = Bind<ShmReadLatestFn>(handle, "ti_shm_read_latest");
                    _shmReadRing = Bind<ShmReadRingFn>(handle, "ti_shm_read_ring");
                    _wmiQueryJson = Bind<WmiQueryJsonFn>(handle, "ti_wmi_query_json");
                    _wmiClassExists = Bind<WmiClassExistsFn>(handle, "ti_wmi_class_exists");
                    _lenovoReadSensors = Bind<LenovoReadSensorsFn>(handle, "ti_lenovo_read_sensors");
                    _lenovoSmartFanMode = Bind<LenovoSmartFanModeFn>(handle, "ti_lenovo_smart_fan_mode");
                    Volatile.Write(ref _available, _readSystem is not null);
                    break;
                }
            }
            finally
            {
                // Publish _initialized ONLY after all delegates and _available are assigned,
                // eliminating the cold-start race where concurrent probes observed _available=false.
                Volatile.Write(ref _initialized, true);
            }
        }
    }

    private static string? _testLibraryPathOverride;

    internal static void SetTestLibraryPath(string? path)
    {
        lock (InitLock)
        {
            _testLibraryPathOverride = path;
            if (!_available)
            {
                _initialized = false;
            }
        }
    }

    private static IEnumerable<string> GetCandidatePaths(string fileName)
    {
        yield return Path.Combine(AppContext.BaseDirectory, fileName);
        if (!string.IsNullOrWhiteSpace(_testLibraryPathOverride))
        {
            yield return _testLibraryPathOverride;
        }
        if (!Environment.IsPrivilegedProcess)
        {
            var envOverride = Environment.GetEnvironmentVariable("TURING_NATIVE_PATH");
            if (!string.IsNullOrWhiteSpace(envOverride))
            {
                yield return envOverride;
            }
        }
    }

    private static T? Bind<T>(nint handle, string name) where T : Delegate =>
        NativeLibrary.TryGetExport(handle, name, out var ptr)
            ? Marshal.GetDelegateForFunctionPointer<T>(ptr)
            : null;

    public static bool TryReadSystem(out TiSystemSample sample)
    {
        sample = default;
        if (!IsAvailable || _readSystem is null) return false;
        fixed (TiSystemSample* p = &sample)
            return _readSystem(p) == TiNativeConstants.Ok;
    }

    public static TiProcessEntry[]? TryReadTopProcesses(int maxCount = 10) =>
        TryReadTopProcesses(maxCount, TiNativeConstants.ProcSortWorkingSet);

    public static TiProcessEntry[]? TryReadTopProcesses(int maxCount, int sortMode)
    {
        if (!IsAvailable || maxCount <= 0) return null;
        var buf = new TiProcessEntry[Math.Clamp(maxCount, 1, 1024)];
        int count = 0;
        fixed (TiProcessEntry* p = buf)
        {
            var rc = _readTopProcessesEx is not null
                ? _readTopProcessesEx(p, buf.Length, sortMode, &count)
                : (_readTopProcesses is not null ? _readTopProcesses(p, buf.Length, &count) : TiNativeConstants.ErrUnavailable);
            if (rc != TiNativeConstants.Ok || count < 0)
                return null;
        }
        return buf.Length == count ? buf : buf[..count];
    }

    public static bool TrySetAmdFanAutoAdl2(uint busNumber) =>
        IsAvailable && _setAmdFanAutoAdl2 is not null && _setAmdFanAutoAdl2(busNumber) == TiNativeConstants.Ok;

    public static string FormatGpuThrottleSummary(uint throttleFlags, bool english)
    {
        var tags = new List<string>(3);
        if ((throttleFlags & TiNativeConstants.GpuThrottleThermal) != 0u)
            tags.Add(english ? "Thermal Throttle" : "温度节流");
        else if ((throttleFlags & TiNativeConstants.GpuThrottleSwThermal) != 0u)
            tags.Add(english ? "SW Thermal Limit" : "软件温控限频");
        if ((throttleFlags & TiNativeConstants.GpuThrottlePowerCap) != 0u)
            tags.Add(english ? "Power Limit" : "功耗墙受限");
        if ((throttleFlags & TiNativeConstants.GpuThrottleHwSlowdown) != 0u)
            tags.Add(english ? "HW Slowdown" : "硬件降频保护");
        if ((throttleFlags & TiNativeConstants.GpuThrottleVramHigh) != 0u)
            tags.Add(english ? "VRAM Near Full" : "显存接近饱和");
        return tags.Count == 0 ? string.Empty : string.Join(" · ", tags);
    }

    public static TiGpuSample? SelectPrimaryGpu(TiGpuSample[]? gpus)
    {
        if (gpus is not { Length: > 0 }) return null;
        foreach (var g in gpus)
        {
            if ((g.ThrottleFlags & TiNativeConstants.GpuFlagDiscrete) != 0u) return g;
        }
        return gpus[0];
    }

    public static bool TryReadBattery(out TiBatteryInfo battery)
    {
        battery = default;
        if (!IsAvailable || _readBattery is null) return false;
        fixed (TiBatteryInfo* p = &battery)
            return _readBattery(p) == TiNativeConstants.Ok;
    }

    public static bool TryReadSmbios(out TiSmbiosInfo info, out TiDimmInfo[] dimms)
    {
        info = default;
        dimms = [];
        if (!IsAvailable || _readSmbios is null) return false;
        var buf = new TiDimmInfo[16];
        int count = 0;
        fixed (TiSmbiosInfo* pi = &info)
        fixed (TiDimmInfo* pd = buf)
        {
            if (_readSmbios(pi, pd, buf.Length, &count) != TiNativeConstants.Ok)
                return false;
        }
        count = Math.Clamp(count, 0, buf.Length);
        dimms = count == 0 ? [] : buf[..count];
        return true;
    }

    public static TiDiskSmart[]? TryReadDisksSmart(int maxCount = 16)
    {
        if (!IsAvailable || _readDisksSmart is null || maxCount <= 0) return null;
        var buf = new TiDiskSmart[Math.Clamp(maxCount, 1, 16)];
        int count = 0;
        fixed (TiDiskSmart* p = buf)
        {
            if (_readDisksSmart(p, buf.Length, &count) != TiNativeConstants.Ok || count <= 0)
                return null;
        }
        return buf[..count];
    }

    public static TiGpuSample[]? TryReadGpus(int maxCount = 8)
    {
        if (!IsAvailable || _readGpus is null || maxCount <= 0) return null;
        var buf = new TiGpuSample[Math.Clamp(maxCount, 1, 8)];
        int count = 0;
        fixed (TiGpuSample* p = buf)
        {
            if (_readGpus(p, buf.Length, &count) != TiNativeConstants.Ok || count <= 0)
                return null;
        }
        return buf[..count];
    }

    public static bool TrySetNvidiaFanDuty(uint bus, uint cooler, uint dutyPct) =>
        IsAvailable && _setNvidiaFanDuty is not null && _setNvidiaFanDuty(bus, cooler, dutyPct) == TiNativeConstants.Ok;

    public static bool TrySetNvidiaFanAuto(uint bus, uint cooler) =>
        IsAvailable && _setNvidiaFanAuto is not null && _setNvidiaFanAuto(bus, cooler) == TiNativeConstants.Ok;

    public static bool TrySetAmdFanDuty(uint uniqueId, uint dutyPct) =>
        IsAvailable && _setAmdFanDuty is not null && _setAmdFanDuty(uniqueId, dutyPct) == TiNativeConstants.Ok;

    public static bool TrySetAmdFanAuto(uint uniqueId) =>
        IsAvailable && _setAmdFanAuto is not null && _setAmdFanAuto(uniqueId) == TiNativeConstants.Ok;

    public static bool TrySetIntelFanDuty(uint bus, uint fanIndex, uint dutyPct) =>
        IsAvailable && _setIntelFanDuty is not null && _setIntelFanDuty(bus, fanIndex, dutyPct) == TiNativeConstants.Ok;

    public static bool TrySetIntelFanAuto(uint bus, uint fanIndex) =>
        IsAvailable && _setIntelFanAuto is not null && _setIntelFanAuto(bus, fanIndex) == TiNativeConstants.Ok;

    public static bool TryGetPowerSchemeMode(out int mode)
    {
        mode = TiNativeConstants.PowerBalanced;
        if (!IsAvailable || _getPowerMode is null) return false;
        fixed (int* p = &mode)
            return _getPowerMode(p) == TiNativeConstants.Ok;
    }

    public static bool TrySetPowerSchemeMode(int mode) =>
        IsAvailable && _setPowerMode is not null && _setPowerMode(mode) == TiNativeConstants.Ok;

    public static bool TryPublishSnapshot(ref TiShmSnapshot snapshot)
    {
        if (!IsAvailable || _shmPublish is null) return false;
        snapshot.Magic = TiNativeConstants.ShmMagic;
        snapshot.Version = TiNativeConstants.AbiVersion;
        fixed (TiShmSnapshot* p = &snapshot)
            return _shmPublish(p) == TiNativeConstants.Ok;
    }

    public static bool TryReadLatestSnapshot(out TiShmSnapshot snapshot)
    {
        snapshot = default;
        if (!IsAvailable || _shmReadLatest is null) return false;
        fixed (TiShmSnapshot* p = &snapshot)
            return _shmReadLatest(p) == TiNativeConstants.Ok;
    }

    public static TiRingPoint[]? TryReadRing(int maxPoints = TiNativeConstants.RingCapacity)
    {
        if (!IsAvailable || _shmReadRing is null || maxPoints <= 0) return null;
        var buf = new TiRingPoint[Math.Clamp(maxPoints, 1, TiNativeConstants.RingCapacity)];
        int count = 0;
        fixed (TiRingPoint* p = buf)
        {
            if (_shmReadRing(p, buf.Length, &count) != TiNativeConstants.Ok || count < 0)
                return null;
        }
        return buf[..count];
    }

    public static int QueryWmiJson(string namespacePath, string wqlQuery, out string? json)
    {
        json = null;
        if (!IsAvailable || _wmiQueryJson is null ||
            string.IsNullOrWhiteSpace(namespacePath) || string.IsNullOrWhiteSpace(wqlQuery))
        {
            return TiNativeConstants.ErrUnavailable;
        }

        var nsBytes = Encoding.UTF8.GetBytes(namespacePath + '\0');
        var wqlBytes = Encoding.UTF8.GetBytes(wqlQuery + '\0');
        var capacity = 65_536;
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var buf = new byte[capacity];
            int outLen = 0;
            int rc;
            fixed (byte* pNs = nsBytes)
            fixed (byte* pWql = wqlBytes)
            fixed (byte* pOut = buf)
            {
                rc = _wmiQueryJson(pNs, pWql, pOut, buf.Length, &outLen);
            }

            if (rc == TiNativeConstants.Ok && outLen >= 0)
            {
                json = Encoding.UTF8.GetString(buf, 0, Math.Min(outLen, buf.Length));
                return TiNativeConstants.Ok;
            }

            if (rc == TiNativeConstants.ErrBufferSmall && outLen >= capacity && outLen <= 16 * 1024 * 1024)
            {
                capacity = outLen + 1024;
                continue;
            }

            return rc;
        }

        return TiNativeConstants.ErrBufferSmall;
    }

    public static int WmiClassExists(string namespacePath, string className, out bool exists)
    {
        exists = false;
        if (!IsAvailable || _wmiClassExists is null ||
            string.IsNullOrWhiteSpace(namespacePath) || string.IsNullOrWhiteSpace(className))
        {
            return TiNativeConstants.ErrUnavailable;
        }

        var nsBytes = Encoding.UTF8.GetBytes(namespacePath + '\0');
        var clsBytes = Encoding.UTF8.GetBytes(className + '\0');
        int raw = 0;
        int rc;
        fixed (byte* pNs = nsBytes)
        fixed (byte* pCls = clsBytes)
        {
            rc = _wmiClassExists(pNs, pCls, &raw);
        }

        exists = rc == TiNativeConstants.Ok && raw != 0;
        return rc;
    }

    public static int LenovoReadSensors(
        out double? cpuTemp,
        out double? gpuTemp,
        out double? cpuFan,
        out double? gpuFan,
        out bool accessDenied)
    {
        cpuTemp = null;
        gpuTemp = null;
        cpuFan = null;
        gpuFan = null;
        accessDenied = false;
        if (!IsAvailable || _lenovoReadSensors is null)
        {
            return TiNativeConstants.ErrUnavailable;
        }

        double ct = double.NaN, gt = double.NaN, cf = double.NaN, gf = double.NaN;
        int denied = 0;
        var rc = _lenovoReadSensors(&ct, &gt, &cf, &gf, &denied);
        accessDenied = denied != 0 || rc == TiNativeConstants.ErrAccess;
        if (double.IsFinite(ct)) cpuTemp = ct;
        if (double.IsFinite(gt)) gpuTemp = gt;
        if (double.IsFinite(cf)) cpuFan = cf;
        if (double.IsFinite(gf)) gpuFan = gf;
        return rc;
    }

    public static int LenovoSmartFanMode(int setMode, out int currentMode, out bool supportsWrite)
    {
        currentMode = -1;
        supportsWrite = false;
        if (!IsAvailable || _lenovoSmartFanMode is null)
        {
            return TiNativeConstants.ErrUnavailable;
        }

        int mode = -1;
        int write = 0;
        var rc = _lenovoSmartFanMode(setMode, &mode, &write);
        currentMode = mode;
        supportsWrite = write != 0;
        return rc;
    }
}
