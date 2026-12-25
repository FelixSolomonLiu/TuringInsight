// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Runtime.InteropServices;

namespace HardwareDashboard.Application;

/// <summary>
/// Uses only read-only NVML and NvAPI query functions supplied by an installed NVIDIA display
/// driver. No NVML or NvAPI command/set/control function is imported or resolved by this type.
/// </summary>
internal sealed class NvmlGpuTelemetryProbe : IDisposable
{
    private const int NvmlSuccess = 0;
    private const uint GpuTemperatureSensor = 0;
    private const uint GraphicsClock = 0;
    private const uint MemoryClock = 2;
    private readonly NvApiReadOnlyProbe _nvApi = new();
    private bool _initialized;
    private string? _initializationDiagnostic;
    private int _disposeState;

    public NvmlGpuTelemetryProbe()
    {
        try
        {
            var status = NativeMethods.NvmlInitV2();
            _initialized = status == NvmlSuccess;
            if (!_initialized)
            {
                _initializationDiagnostic = Diagnostic("nvmlInit_v2", status);
            }
        }
        catch (Exception exception) when (IsInteropFailure(exception))
        {
            _initializationDiagnostic = $"NVML is unavailable ({exception.GetType().Name}).";
        }
    }

    public GpuSupplementalTelemetry Capture()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);
        var nvApiSample = _nvApi.Capture();
        if (!_initialized)
        {
            return Unavailable(_initializationDiagnostic ?? "NVML is not initialized.");
        }

        try
        {
            var countStatus = NativeMethods.NvmlDeviceGetCountV2(out var deviceCount);
            if (countStatus != NvmlSuccess || deviceCount == 0)
            {
                return Unavailable(countStatus == NvmlSuccess
                    ? "NVML returned no accessible NVIDIA devices."
                    : Diagnostic("nvmlDeviceGetCount_v2", countStatus));
            }

            var temperatures = new List<double>();
            var powers = new List<double>();
            var fanPercents = new List<double>();
            var fanRpms = new List<double>();
            var graphicsClocks = new List<double>();
            var memoryClocks = new List<double>();
            var powerLimits = new List<double>();
            ulong totalVramBytes = 0;
            ulong usedVramBytes = 0;
            var gpuUtils = new List<double>();
            var memCtrlUtils = new List<double>();
            string? firstAdapterName = null;
            var temperatureDiagnostics = new List<string>();
            var powerDiagnostics = new List<string>();
            var fanDiagnostics = new List<string>();
            var fanRpmDiagnostics = new List<string>();
            var graphicsClockDiagnostics = new List<string>();
            var memoryClockDiagnostics = new List<string>();
            var powerLimitDiagnostics = new List<string>();

            for (uint index = 0; index < deviceCount; index++)
            {
                var handleStatus = NativeMethods.NvmlDeviceGetHandleByIndexV2(index, out var device);
                if (handleStatus != NvmlSuccess)
                {
                    var diagnostic = Diagnostic("nvmlDeviceGetHandleByIndex_v2", handleStatus);
                    temperatureDiagnostics.Add(diagnostic);
                    powerDiagnostics.Add(diagnostic);
                    fanDiagnostics.Add(diagnostic);
                    fanRpmDiagnostics.Add(diagnostic);
                    graphicsClockDiagnostics.Add(diagnostic);
                    memoryClockDiagnostics.Add(diagnostic);
                    powerLimitDiagnostics.Add(diagnostic);
                    continue;
                }

                AddReading(
                    NativeMethods.NvmlDeviceGetTemperature(device, GpuTemperatureSensor, out var temperature),
                    temperature,
                    temperatures,
                    temperatureDiagnostics,
                    "nvmlDeviceGetTemperature");

                var powerStatus = NativeMethods.NvmlDeviceGetPowerUsage(device, out var powerMilliwatts);
                if (powerStatus == NvmlSuccess)
                {
                    powers.Add(powerMilliwatts / 1_000d);
                }
                else
                {
                    powerDiagnostics.Add(Diagnostic("nvmlDeviceGetPowerUsage", powerStatus));
                }

                AddReading(
                    NativeMethods.NvmlDeviceGetClockInfo(device, GraphicsClock, out var graphicsClockMegahertz),
                    graphicsClockMegahertz,
                    graphicsClocks,
                    graphicsClockDiagnostics,
                    "nvmlDeviceGetClockInfo");

                AddReading(
                    NativeMethods.NvmlDeviceGetClockInfo(device, MemoryClock, out var memoryClockMegahertz),
                    memoryClockMegahertz,
                    memoryClocks,
                    memoryClockDiagnostics,
                    "nvmlDeviceGetClockInfo(mem)");

                TryReadPowerLimit(device, powerLimits, powerLimitDiagnostics);
                TryReadMemoryInfo(device, ref totalVramBytes, ref usedVramBytes);

                if (NativeMethods.NvmlDeviceGetUtilizationRates(device, out var util) == NvmlSuccess)
                {
                    if (util.Gpu <= 100) gpuUtils.Add(util.Gpu);
                    if (util.Memory <= 100) memCtrlUtils.Add(util.Memory);
                }

                if (firstAdapterName is null)
                {
                    var nameBuf = new byte[96];
                    if (NativeMethods.NvmlDeviceGetName(device, nameBuf, (uint)nameBuf.Length) == NvmlSuccess)
                    {
                        var nullIdx = Array.IndexOf(nameBuf, (byte)0);
                        var len = nullIdx >= 0 ? nullIdx : nameBuf.Length;
                        var parsed = System.Text.Encoding.UTF8.GetString(nameBuf, 0, len).Trim();
                        if (parsed.Length > 0) firstAdapterName = parsed;
                    }
                }

                AddReading(
                    NativeMethods.NvmlDeviceGetFanSpeed(device, out var fanPercent),
                    fanPercent,
                    fanPercents,
                    fanDiagnostics,
                    "nvmlDeviceGetFanSpeed");

                TryReadFanRpm(device, fanRpms, fanRpmDiagnostics);
            }

            if (fanRpms.Count == 0 && nvApiSample.FanRpm is > 0)
            {
                fanRpms.Add(nvApiSample.FanRpm.Value);
                fanRpmDiagnostics.Clear();
            }

            if (fanPercents.Count == 0 && nvApiSample.FanPercent is >= 0 and <= 100)
            {
                fanPercents.Add(nvApiSample.FanPercent.Value);
                fanDiagnostics.Clear();
            }

            double? resolvedPowerWatts = powers.Count == 0 ? null : powers.Sum();
            var resolvedPowerLimitWatts = powerLimits.Count == 0 ? (double?)null : powerLimits.Sum();
            var isPowerEstimated = false;

            // Some Turing desktop drivers (e.g. GTX 1660 SUPER 536.x) report 10-15 mW (0.01 W)
            // from nvmlDeviceGetPowerUsage while NvAPI Power Topology accurately reports % TDP.
            if (resolvedPowerWatts is null or < 0.5)
            {
                if (nvApiSample.BoardPowerPercentOfTdp is > 0.5 and <= 200 &&
                    resolvedPowerLimitWatts is > 1)
                {
                    resolvedPowerWatts = Math.Round(
                        resolvedPowerLimitWatts.Value * nvApiSample.BoardPowerPercentOfTdp.Value / 100d,
                        2,
                        MidpointRounding.AwayFromZero);
                    isPowerEstimated = true;
                    powerDiagnostics.Clear();
                    powerDiagnostics.Add(
                        $"Estimated from NVIDIA NvAPI Board Power ({nvApiSample.BoardPowerPercentOfTdp.Value:0.#}% TDP × {resolvedPowerLimitWatts.Value:0} W limit).");
                }
                else if (resolvedPowerWatts is > 0 and < 0.5)
                {
                    resolvedPowerWatts = null;
                    powerDiagnostics.Add("NVML returned sub-0.5 W firmware placeholder; board power rail not directly exposed.");
                }
            }

            return new GpuSupplementalTelemetry(
                temperatures.Count == 0 ? nvApiSample.CoreTemperatureCelsius : temperatures.Max(),
                resolvedPowerWatts,
                graphicsClocks.Count == 0 ? null : graphicsClocks.Max(),
                fanPercents.Count == 0 ? null : Math.Clamp(fanPercents.Max(), 0, 100),
                fanRpms.Count == 0 ? null : fanRpms.Max(),
                Join(temperatureDiagnostics),
                Join(powerDiagnostics),
                Join(graphicsClockDiagnostics),
                Join(fanDiagnostics),
                Join(fanRpmDiagnostics),
                nvApiSample.IsAvailable
                    ? "NVIDIA NVML + NvAPI / installed display driver"
                    : "NVIDIA NVML / installed display driver",
                memoryClocks.Count == 0 ? null : memoryClocks.Max(),
                resolvedPowerLimitWatts,
                Join(memoryClockDiagnostics),
                Join(powerLimitDiagnostics),
                nvApiSample.HotSpotTemperatureCelsius,
                nvApiSample.CoreVoltageVolts,
                nvApiSample.MemoryControllerLoadPercent ?? (memCtrlUtils.Count == 0 ? null : memCtrlUtils.Max()),
                nvApiSample.BusInterfaceLoadPercent,
                totalVramBytes > 0 ? totalVramBytes : null,
                usedVramBytes > 0 ? usedVramBytes : null,
                isPowerEstimated,
                gpuUtils.Count == 0 ? null : gpuUtils.Max(),
                firstAdapterName);
        }
        catch (Exception exception) when (IsInteropFailure(exception))
        {
            return Unavailable($"NVML query failed ({exception.GetType().Name}).");
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposeState, 1) != 0)
        {
            return;
        }

        if (_initialized)
        {
            try
            {
                _ = NativeMethods.NvmlShutdown();
            }
            catch (Exception exception) when (IsInteropFailure(exception))
            {
                // The display driver may disappear during shutdown. There is no write state to restore.
            }

            _initialized = false;
        }

        GC.SuppressFinalize(this);
    }

    private static int _fanSpeedRpmUnsupported;
    private static int _powerLimitUnsupported;
    private static int _memoryInfoUnsupported;

    private static void TryReadFanRpm(
        nint device,
        ICollection<double> values,
        ICollection<string> diagnostics)
    {
        if (Volatile.Read(ref _fanSpeedRpmUnsupported) != 0)
        {
            diagnostics.Add("nvmlDeviceGetFanSpeedRPM is not exported by the installed driver.");
            return;
        }

        try
        {
            var info = new NativeMethods.NvmlFanSpeedInfo
            {
                Version = (uint)(Marshal.SizeOf<NativeMethods.NvmlFanSpeedInfo>() | (1 << 24)),
                Fan = 0,
            };
            var status = NativeMethods.NvmlDeviceGetFanSpeedRpm(device, ref info);
            if (status == NvmlSuccess)
            {
                values.Add(info.Speed);
            }
            else
            {
                diagnostics.Add(Diagnostic("nvmlDeviceGetFanSpeedRPM", status));
            }
        }
        catch (EntryPointNotFoundException)
        {
            Volatile.Write(ref _fanSpeedRpmUnsupported, 1);
            diagnostics.Add("nvmlDeviceGetFanSpeedRPM is not exported by the installed driver.");
        }
    }

    private static void TryReadPowerLimit(
        nint device,
        ICollection<double> values,
        ICollection<string> diagnostics)
    {
        if (Volatile.Read(ref _powerLimitUnsupported) != 0)
        {
            diagnostics.Add("nvmlDeviceGetPowerManagementLimit is not exported by the installed driver.");
            return;
        }

        try
        {
            var status = NativeMethods.NvmlDeviceGetPowerManagementLimit(device, out var limitMilliwatts);
            if (status == NvmlSuccess && limitMilliwatts > 0)
            {
                values.Add(limitMilliwatts / 1_000d);
            }
            else if (status != NvmlSuccess)
            {
                diagnostics.Add(Diagnostic("nvmlDeviceGetPowerManagementLimit", status));
            }
        }
        catch (EntryPointNotFoundException)
        {
            Volatile.Write(ref _powerLimitUnsupported, 1);
            diagnostics.Add("nvmlDeviceGetPowerManagementLimit is not exported by the installed driver.");
        }
    }

    private static void TryReadMemoryInfo(nint device, ref ulong totalBytes, ref ulong usedBytes)
    {
        if (Volatile.Read(ref _memoryInfoUnsupported) != 0)
        {
            return;
        }

        try
        {
            if (NativeMethods.NvmlDeviceGetMemoryInfo(device, out var info) == NvmlSuccess && info.Total > 0)
            {
                totalBytes += info.Total;
                usedBytes += info.Used;
            }
        }
        catch (EntryPointNotFoundException)
        {
            Volatile.Write(ref _memoryInfoUnsupported, 1);
            // Optional VRAM precision calibration.
        }
    }

    private static void AddReading(
        int status,
        uint value,
        ICollection<double> values,
        ICollection<string> diagnostics,
        string api)
    {
        if (status == NvmlSuccess)
        {
            values.Add(value);
        }
        else
        {
            diagnostics.Add(Diagnostic(api, status));
        }
    }

    private static GpuSupplementalTelemetry Unavailable(string diagnostic) =>
        new(null, null, null, null, null, diagnostic, diagnostic, diagnostic, diagnostic, diagnostic, "NVIDIA NVML");

    private static string? Join(IEnumerable<string> diagnostics)
    {
        var values = diagnostics.Distinct(StringComparer.Ordinal).ToArray();
        return values.Length == 0 ? null : string.Join("; ", values);
    }

    private static bool IsInteropFailure(Exception exception) => exception is DllNotFoundException
        or EntryPointNotFoundException
        or BadImageFormatException
        or MarshalDirectiveException;

    private static string Diagnostic(string api, int status) =>
        $"{api} returned NVML status {status.ToString(CultureInfo.InvariantCulture)}.";

    private static class NativeMethods
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct NvmlFanSpeedInfo
        {
            public uint Version;
            public uint Fan;
            public uint Speed;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct NvmlMemoryInfo
        {
            public ulong Total;
            public ulong Free;
            public ulong Used;
        }

        static NativeMethods()
        {
            NativeLibrary.SetDllImportResolver(typeof(NativeMethods).Assembly, ResolveNvmlLibrary);
        }

        private static nint ResolveNvmlLibrary(string libraryName, System.Reflection.Assembly assembly, DllImportSearchPath? searchPath)
        {
            if (!string.Equals(libraryName, "nvml.dll", StringComparison.OrdinalIgnoreCase))
            {
                return nint.Zero;
            }

            if (OperatingSystem.IsLinux())
            {
                foreach (var candidate in new[] { "libnvidia-ml.so.1", "libnvidia-ml.so", "/usr/lib/x86_64-linux-gnu/libnvidia-ml.so.1", "/usr/lib64/libnvidia-ml.so.1" })
                {
                    if (NativeLibrary.TryLoad(candidate, out var handle))
                    {
                        return handle;
                    }
                }

                return nint.Zero;
            }

            if (OperatingSystem.IsWindows())
            {
                if (NativeLibrary.TryLoad("nvml.dll", assembly, searchPath, out var defaultHandle))
                {
                    return defaultHandle;
                }

                // Legacy Win10 drivers store nvml.dll under NVSMI instead of System32.
                var programW64 = Environment.GetEnvironmentVariable("ProgramW6432")
                    ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                if (!string.IsNullOrWhiteSpace(programW64))
                {
                    var legacyPath = Path.Combine(programW64, "NVIDIA Corporation", "NVSMI", "nvml.dll");
                    if (File.Exists(legacyPath) && NativeLibrary.TryLoad(legacyPath, out var legacyHandle))
                    {
                        return legacyHandle;
                    }
                }
            }

            return nint.Zero;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct NvmlUtilization
        {
            public uint Gpu;
            public uint Memory;
        }

        [DllImport("nvml.dll", EntryPoint = "nvmlInit_v2", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int NvmlInitV2();

        [DllImport("nvml.dll", EntryPoint = "nvmlShutdown", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int NvmlShutdown();

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetCount_v2", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int NvmlDeviceGetCountV2(out uint deviceCount);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByIndex_v2", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int NvmlDeviceGetHandleByIndexV2(uint index, out nint device);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetTemperature", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int NvmlDeviceGetTemperature(nint device, uint sensorType, out uint temperature);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetPowerUsage", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int NvmlDeviceGetPowerUsage(nint device, out uint powerMilliwatts);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetClockInfo", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int NvmlDeviceGetClockInfo(nint device, uint clockType, out uint clockMegahertz);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetFanSpeed", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int NvmlDeviceGetFanSpeed(nint device, out uint speedPercent);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetFanSpeedRPM", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int NvmlDeviceGetFanSpeedRpm(nint device, ref NvmlFanSpeedInfo fanSpeed);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetPowerManagementLimit", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int NvmlDeviceGetPowerManagementLimit(nint device, out uint limitMilliwatts);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetMemoryInfo", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int NvmlDeviceGetMemoryInfo(nint device, out NvmlMemoryInfo memory);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetUtilizationRates", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int NvmlDeviceGetUtilizationRates(nint device, out NvmlUtilization utilization);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetName", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int NvmlDeviceGetName(nint device, [Out] byte[] name, uint length);
    }
}

/// <summary>
/// Strictly read-only NvAPI query helper for tachometer RPM, Hot Spot temperature, core voltage,
/// memory-controller / bus utilization, and board power % TDP when NVML omits them.
/// </summary>
internal sealed class NvApiReadOnlyProbe
{
    private const int NvApiOk = 0;
    private const int MaxPhysicalGpus = 64;
    private readonly bool _available;
    private readonly EnumPhysicalGpusDelegate? _enumGpus;
    private readonly GetTachReadingDelegate? _getTachReading;
    private readonly ClientFanCoolersGetStatusDelegate? _getFanCoolersStatus;
    private readonly GetThermalSensorsDelegate? _getThermalSensors;
    private readonly ClientVoltRailsGetStatusDelegate? _getVoltRailsStatus;
    private readonly ClientPowerTopologyGetStatusDelegate? _getPowerTopologyStatus;
    private readonly GetDynamicPstatesInfoExDelegate? _getDynamicPstates;

    public NvApiReadOnlyProbe()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            var init = QueryDelegate<InitializeDelegate>(0x0150E828);
            if (init is null || init() != NvApiOk)
            {
                return;
            }

            _enumGpus = QueryDelegate<EnumPhysicalGpusDelegate>(0xE5AC921F);
            if (_enumGpus is null)
            {
                return;
            }

            _getTachReading = QueryDelegate<GetTachReadingDelegate>(0x5F608315);
            _getFanCoolersStatus = QueryDelegate<ClientFanCoolersGetStatusDelegate>(0x35AED5E8);
            _getThermalSensors = QueryDelegate<GetThermalSensorsDelegate>(0x65FE3AAD);
            _getVoltRailsStatus = QueryDelegate<ClientVoltRailsGetStatusDelegate>(0x465F9BCF);
            _getPowerTopologyStatus = QueryDelegate<ClientPowerTopologyGetStatusDelegate>(0xEDCF624E);
            _getDynamicPstates = QueryDelegate<GetDynamicPstatesInfoExDelegate>(0x60DED2ED);
            _available = true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _available = false;
        }
    }

    public NvApiGpuSample Capture()
    {
        if (!_available || _enumGpus is null)
        {
            return default;
        }

        try
        {
            var handles = new nint[MaxPhysicalGpus];
            if (_enumGpus(handles, out var count) != NvApiOk || count <= 0)
            {
                return default;
            }

            double? maxRpm = null;
            double? maxDuty = null;
            double? maxCoreTemp = null;
            double? maxHotSpot = null;
            double? maxVolts = null;
            double? maxBoardPowerPct = null;
            double? maxMemCtrlLoad = null;
            double? maxBusLoad = null;

            var gpuCount = Math.Min(count, MaxPhysicalGpus);
            for (var i = 0; i < gpuCount; i++)
            {
                var gpu = handles[i];
                if (gpu == nint.Zero)
                {
                    continue;
                }

                if (_getTachReading is not null && _getTachReading(gpu, out var tachRpm) == NvApiOk && tachRpm is >= 0 and <= 20_000)
                {
                    maxRpm = Math.Max(maxRpm ?? 0d, tachRpm);
                }

                if (_getFanCoolersStatus is not null)
                {
                    var coolers = new NvFanCoolersStatus
                    {
                        Version = (uint)(Marshal.SizeOf<NvFanCoolersStatus>() | (1 << 16)),
                        Items = new NvFanCoolersStatusItem[32],
                    };
                    for (var c = 0; c < 32; c++)
                    {
                        coolers.Items[c].Reserved = new uint[8];
                    }

                    if (_getFanCoolersStatus(gpu, ref coolers) == NvApiOk && coolers.Count > 0)
                    {
                        var limit = Math.Min((int)coolers.Count, 32);
                        for (var c = 0; c < limit; c++)
                        {
                            var rpm = coolers.Items[c].CurrentRpm;
                            var level = coolers.Items[c].CurrentLevel;
                            if (rpm <= 20_000 && (maxRpm is null || rpm > maxRpm.Value))
                            {
                                maxRpm = rpm;
                            }

                            if (level <= 100 && (maxDuty is null || level > maxDuty.Value))
                            {
                                maxDuty = level;
                            }
                        }
                    }
                }

                if (_getThermalSensors is not null)
                {
                    TryReadThermalSensors(gpu, ref maxCoreTemp, ref maxHotSpot);
                }

                if (_getVoltRailsStatus is not null)
                {
                    var volt = new NvClientVoltRailsStatus
                    {
                        Version = (uint)(Marshal.SizeOf<NvClientVoltRailsStatus>() | (1 << 16)),
                        LeadingReserved = new byte[36],
                        TrailingReserved = new byte[32],
                    };
                    if (_getVoltRailsStatus(gpu, ref volt) == NvApiOk && volt.CoreMicrovolts is > 100_000 and < 3_000_000)
                    {
                        var v = Math.Round(volt.CoreMicrovolts / 1_000_000d, 4);
                        maxVolts = Math.Max(maxVolts ?? 0d, v);
                    }
                }

                if (_getPowerTopologyStatus is not null)
                {
                    var topo = new NvPowerTopologyStatus
                    {
                        Version = (uint)(Marshal.SizeOf<NvPowerTopologyStatus>() | (1 << 16)),
                        Entries = new NvPowerTopologyEntry[4],
                    };
                    if (_getPowerTopologyStatus(gpu, ref topo) == NvApiOk && topo.Count > 0)
                    {
                        var limit = Math.Min((int)topo.Count, 4);
                        for (var t = 0; t < limit; t++)
                        {
                            // Domain 1 = Board / Total GPU TDP percentage (in millipercent)
                            var entry = topo.Entries[t];
                            if (entry.Domain == 1 && entry.PowerUsageMilliPercent is > 0 and <= 300_000)
                            {
                                var pct = entry.PowerUsageMilliPercent / 1_000d;
                                maxBoardPowerPct = Math.Max(maxBoardPowerPct ?? 0d, pct);
                            }
                        }
                    }
                }

                if (_getDynamicPstates is not null)
                {
                    var pstates = new NvDynamicPstatesInfo
                    {
                        Version = (uint)(Marshal.SizeOf<NvDynamicPstatesInfo>() | (1 << 16)),
                        Utilizations = new NvDynamicPstateEntry[8],
                    };
                    if (_getDynamicPstates(gpu, ref pstates) == NvApiOk)
                    {
                        // Index 1 = Memory Controller, Index 3 = Bus Interface
                        if (pstates.Utilizations[1].IsPresent != 0 && pstates.Utilizations[1].Percentage is >= 0 and <= 100)
                        {
                            maxMemCtrlLoad = Math.Max(maxMemCtrlLoad ?? 0d, pstates.Utilizations[1].Percentage);
                        }

                        if (pstates.Utilizations[3].IsPresent != 0 && pstates.Utilizations[3].Percentage is >= 0 and <= 100)
                        {
                            maxBusLoad = Math.Max(maxBusLoad ?? 0d, pstates.Utilizations[3].Percentage);
                        }
                    }
                }
            }

            return new NvApiGpuSample(
                true,
                maxRpm,
                maxDuty,
                maxCoreTemp,
                maxHotSpot,
                maxVolts,
                maxBoardPowerPct,
                maxMemCtrlLoad,
                maxBusLoad);
        }
        catch
        {
            return default;
        }
    }

    private void TryReadThermalSensors(nint gpu, ref double? maxCoreTemp, ref double? maxHotSpot)
    {
        if (_getThermalSensors is null)
        {
            return;
        }

        for (var bit = 0; bit < 32; bit++)
        {
            var mask = 1u << bit;
            var sensors = CreateThermalSensors(mask);
            if (_getThermalSensors(gpu, ref sensors) != NvApiOk)
            {
                if (bit >= 2)
                {
                    break;
                }

                continue;
            }

            var temp = sensors.Temperatures[bit] / 256.0d;
            if (temp is <= 0d or >= 130d)
            {
                continue;
            }

            if (bit == 0)
            {
                maxCoreTemp = Math.Max(maxCoreTemp ?? 0d, Math.Round(temp, 1));
            }
            else if (bit == 1)
            {
                maxHotSpot = Math.Max(maxHotSpot ?? 0d, Math.Round(temp, 1));
            }
        }
    }

    private static NvThermalSensors CreateThermalSensors(uint mask) => new()
    {
        Version = (uint)(Marshal.SizeOf<NvThermalSensors>() | (2 << 16)),
        Mask = mask,
        Reserved = new int[8],
        Temperatures = new int[32],
    };

    private static T? QueryDelegate<T>(uint id) where T : Delegate
    {
        var ptr = NvApiQueryInterface(id);
        return ptr == nint.Zero ? null : Marshal.GetDelegateForFunctionPointer<T>(ptr);
    }

    [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint NvApiQueryInterface(uint interfaceId);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int InitializeDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int EnumPhysicalGpusDelegate([Out] nint[] gpuHandles, out int gpuCount);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetTachReadingDelegate(nint gpuHandle, out int rpm);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ClientFanCoolersGetStatusDelegate(nint gpuHandle, ref NvFanCoolersStatus status);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetThermalSensorsDelegate(nint gpuHandle, ref NvThermalSensors sensors);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ClientVoltRailsGetStatusDelegate(nint gpuHandle, ref NvClientVoltRailsStatus status);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ClientPowerTopologyGetStatusDelegate(nint gpuHandle, ref NvPowerTopologyStatus status);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetDynamicPstatesInfoExDelegate(nint gpuHandle, ref NvDynamicPstatesInfo info);

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    private struct NvFanCoolersStatusItem
    {
        public uint CoolerId;
        public uint CurrentRpm;
        public uint CurrentMinLevel;
        public uint CurrentMaxLevel;
        public uint CurrentLevel;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
        public uint[] Reserved;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    private struct NvFanCoolersStatus
    {
        public uint Version;
        public uint Count;
        public ulong Reserved1;
        public ulong Reserved2;
        public ulong Reserved3;
        public ulong Reserved4;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public NvFanCoolersStatusItem[] Items;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    private struct NvThermalSensors
    {
        public uint Version;
        public uint Mask;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
        public int[] Reserved;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public int[] Temperatures;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct NvClientVoltRailsStatus
    {
        public uint Version;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 36)]
        public byte[] LeadingReserved;
        public uint CoreMicrovolts;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] TrailingReserved;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    private struct NvPowerTopologyEntry
    {
        public uint Domain;
        public uint Reserved1;
        public uint PowerUsageMilliPercent;
        public uint Reserved2;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    private struct NvPowerTopologyStatus
    {
        public uint Version;
        public uint Count;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public NvPowerTopologyEntry[] Entries;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    private struct NvDynamicPstateEntry
    {
        public uint IsPresent;
        public int Percentage;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    private struct NvDynamicPstatesInfo
    {
        public uint Version;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
        public NvDynamicPstateEntry[] Utilizations;
    }
}

internal readonly record struct NvApiGpuSample(
    bool IsAvailable,
    double? FanRpm,
    double? FanPercent,
    double? CoreTemperatureCelsius,
    double? HotSpotTemperatureCelsius,
    double? CoreVoltageVolts,
    double? BoardPowerPercentOfTdp,
    double? MemoryControllerLoadPercent,
    double? BusInterfaceLoadPercent);
