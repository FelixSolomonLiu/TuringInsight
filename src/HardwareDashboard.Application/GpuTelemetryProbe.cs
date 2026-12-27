// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Runtime.InteropServices;

namespace HardwareDashboard.Application;

internal interface IGpuTelemetryProbe
{
    GpuTelemetryProbeResult Capture();
}

internal sealed record GpuTelemetryProbeResult(
    IReadOnlyList<GpuAdapterTelemetry> Adapters,
    string? Diagnostic = null,
    GpuSupplementalTelemetry? Supplemental = null);

internal sealed record GpuSupplementalTelemetry(
    double? TemperatureCelsius,
    double? PowerWatts,
    double? GraphicsClockMegahertz,
    double? FanPercent,
    double? FanRpm,
    string? TemperatureDiagnostic = null,
    string? PowerDiagnostic = null,
    string? GraphicsClockDiagnostic = null,
    string? FanDiagnostic = null,
    string? FanRpmDiagnostic = null,
    string? Source = null,
    double? MemoryClockMegahertz = null,
    double? PowerLimitWatts = null,
    string? MemoryClockDiagnostic = null,
    string? PowerLimitDiagnostic = null,
    double? HotSpotTemperatureCelsius = null,
    double? CoreVoltageVolts = null,
    double? MemoryControllerLoadPercent = null,
    double? BusInterfaceLoadPercent = null,
    ulong? NvmlTotalMemoryBytes = null,
    ulong? NvmlUsedMemoryBytes = null,
    bool IsPowerEstimated = false,
    double? NvmlGpuUtilizationPercent = null,
    string? AdapterName = null);

internal sealed record GpuEngineBreakdown(
    double? Engine3DPercent = null,
    double? EngineCopyPercent = null,
    double? EngineVideoDecodePercent = null,
    double? EngineVideoEncodePercent = null);

internal sealed record GpuAdapterTelemetry(
    string StableId,
    string Name,
    string? Manufacturer,
    ulong DedicatedMemoryCapacityBytes,
    double? UtilizationPercent,
    ulong? DedicatedMemoryUsageBytes,
    string? UtilizationDiagnostic = null,
    string? MemoryDiagnostic = null,
    ulong? SharedMemoryUsageBytes = null,
    GpuEngineBreakdown? EngineBreakdown = null);

internal readonly record struct GpuCounterValue(string InstanceName, double Value);

internal static class GpuTelemetryProbeFactory
{
    public static IGpuTelemetryProbe Create() => OperatingSystem.IsWindows()
        ? new WindowsGpuTelemetryProbe()
        : OperatingSystem.IsLinux()
            ? new Linux.LinuxGpuTelemetryProbe()
            : new UnsupportedGpuTelemetryProbe();
}

internal sealed class UnsupportedGpuTelemetryProbe : IGpuTelemetryProbe
{
    public GpuTelemetryProbeResult Capture() =>
        new([], "Real GPU telemetry is currently supported on Windows 10 and Windows 11 only.");
}

internal sealed class WindowsGpuTelemetryProbe : IGpuTelemetryProbe, IDisposable
{
    private const string UtilizationCounterPath = @"\GPU Engine(*)\Utilization Percentage";
    private const string DedicatedUsageCounterPath = @"\GPU Adapter Memory(*)\Dedicated Usage";
    private const string SharedUsageCounterPath = @"\GPU Adapter Memory(*)\Shared Usage";
    private const uint ErrorSuccess = 0;
    private const uint PdhFmtDouble = 0x00000200;
    private const uint PdhFmtNoCap100 = 0x00008000;
    private const uint PdhMoreData = 0x800007D2;
    private const uint PdhCstatusValidData = 0x00000000;
    private const uint PdhCstatusNewData = 0x00000001;
    private const int DxgiErrorNotFound = unchecked((int)0x887A0002);
    private const uint DxgiAdapterFlagSoftware = 2;

    private readonly object _gate = new();
    private NvmlGpuTelemetryProbe? _nvmlProbe;
    private nint _query;
    private nint _utilizationCounter;
    private nint _dedicatedUsageCounter;
    private nint _sharedUsageCounter;
    private string? _initializationDiagnostic;
    private bool _hasCollected;
    private int _disposeState;

    public WindowsGpuTelemetryProbe()
    {
        InitializePdhQuery();
    }

    public GpuTelemetryProbeResult Capture()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);
            var inventory = EnumerateAdapters();
            if (inventory.Adapters.Count == 0)
            {
                return new([], inventory.Diagnostic ?? _initializationDiagnostic);
            }

            IReadOnlyDictionary<string, double> utilizationByAdapter =
                new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            IReadOnlyDictionary<string, GpuEngineBreakdown> enginesByAdapter =
                new Dictionary<string, GpuEngineBreakdown>(StringComparer.OrdinalIgnoreCase);
            IReadOnlyDictionary<string, ulong> memoryByAdapter =
                new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
            IReadOnlyDictionary<string, ulong> sharedMemoryByAdapter =
                new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
            string? utilizationDiagnostic = _initializationDiagnostic;
            string? memoryDiagnostic = _initializationDiagnostic;

            if (_query != nint.Zero)
            {
                var collectStatus = PdhNativeMethods.PdhCollectQueryData(_query);
                if (collectStatus == ErrorSuccess)
                {
                    var utilizationRead = ReadFormattedArray(_utilizationCounter);
                    var memoryRead = ReadFormattedArray(_dedicatedUsageCounter);
                    utilizationByAdapter = WindowsGpuCounterParser.AggregateUtilization(
                        utilizationRead.Values);
                    enginesByAdapter = WindowsGpuCounterParser.AggregateUtilizationByEngineType(
                        utilizationRead.Values);
                    memoryByAdapter = WindowsGpuCounterParser.AggregateDedicatedMemory(
                        memoryRead.Values);
                    if (_sharedUsageCounter != nint.Zero)
                    {
                        var sharedRead = ReadFormattedArray(_sharedUsageCounter);
                        sharedMemoryByAdapter = WindowsGpuCounterParser.AggregateDedicatedMemory(
                            sharedRead.Values);
                    }
                    utilizationDiagnostic = utilizationByAdapter.Count == 0
                        ? (!_hasCollected
                            ? "Waiting for a second GPU engine counter sample."
                            : utilizationRead.Diagnostic ?? "No valid GPU engine counters were returned.")
                        : null;
                    memoryDiagnostic = memoryByAdapter.Count == 0
                        ? memoryRead.Diagnostic ?? "No valid dedicated-memory counters were returned."
                        : null;
                    _hasCollected = true;
                }
                else
                {
                    var diagnostic = PdhDiagnostic("PdhCollectQueryData", collectStatus);
                    utilizationDiagnostic = diagnostic;
                    memoryDiagnostic = diagnostic;
                }
            }

            var rawAdapters = inventory.Adapters
                .Select(adapter =>
                {
                    var hasUtilization = utilizationByAdapter.TryGetValue(
                        adapter.CounterKey,
                        out var utilization);
                    var hasMemory = memoryByAdapter.TryGetValue(
                        adapter.CounterKey,
                        out var memory);
                    var hasShared = sharedMemoryByAdapter.TryGetValue(
                        adapter.CounterKey,
                        out var sharedMemory);
                    enginesByAdapter.TryGetValue(adapter.CounterKey, out var breakdown);
                    return new GpuAdapterTelemetry(
                        adapter.StableId,
                        adapter.Name,
                        VendorName(adapter.VendorId),
                        adapter.DedicatedMemoryBytes,
                        hasUtilization ? utilization : null,
                        hasMemory ? memory : null,
                        hasUtilization ? null : utilizationDiagnostic,
                        hasMemory ? null : memoryDiagnostic,
                        hasShared ? sharedMemory : null,
                        breakdown);
                })
                .ToArray();
            var adapters = DeduplicateVirtualCloneAdapters(rawAdapters);

            GpuSupplementalTelemetry? supplemental = null;
            if (inventory.Adapters.Any(static adapter => adapter.VendorId == 0x10DE))
            {
                _nvmlProbe ??= new NvmlGpuTelemetryProbe();
                supplemental = _nvmlProbe.Capture();
            }
            else if (Native.TuringNativeInterop.TryReadGpus(8) is { Length: > 0 } nativeGpus)
            {
                var gpu = nativeGpus.FirstOrDefault(static g => g.VendorId is 0x1002 or 0x1022 or 0x8086);
                if (gpu.VendorId != 0)
                {
                    supplemental = new GpuSupplementalTelemetry(
                        double.IsFinite(gpu.TempC) ? gpu.TempC : null,
                        double.IsFinite(gpu.PowerW) ? gpu.PowerW : null,
                        double.IsFinite(gpu.CoreMhz) ? gpu.CoreMhz : null,
                        double.IsFinite(gpu.FanDutyPct) ? gpu.FanDutyPct : null,
                        double.IsFinite(gpu.FanRpm) ? gpu.FanRpm : null,
                        Source: gpu.GetBackend(),
                        MemoryClockMegahertz: double.IsFinite(gpu.MemMhz) ? gpu.MemMhz : null,
                        PowerLimitWatts: double.IsFinite(gpu.PowerLimitW) ? gpu.PowerLimitW : null,
                        HotSpotTemperatureCelsius: double.IsFinite(gpu.HotspotC) ? gpu.HotspotC : null,
                        CoreVoltageVolts: double.IsFinite(gpu.VoltageV) ? gpu.VoltageV : null,
                        NvmlTotalMemoryBytes: double.IsFinite(gpu.VramTotalMib) && gpu.VramTotalMib > 0 ? (ulong)(gpu.VramTotalMib * 1024d * 1024d) : null,
                        NvmlUsedMemoryBytes: double.IsFinite(gpu.VramUsedMib) && gpu.VramUsedMib >= 0 ? (ulong)(gpu.VramUsedMib * 1024d * 1024d) : null,
                        NvmlGpuUtilizationPercent: double.IsFinite(gpu.UtilPct) ? gpu.UtilPct : null,
                        AdapterName: gpu.GetName());
                }
            }

            return new GpuTelemetryProbeResult(adapters, inventory.Diagnostic, supplemental);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposeState, 1) != 0)
        {
            return;
        }

        lock (_gate)
        {
            if (_query != nint.Zero)
            {
                _ = PdhNativeMethods.PdhCloseQuery(_query);
                _query = nint.Zero;
                _utilizationCounter = nint.Zero;
                _dedicatedUsageCounter = nint.Zero;
                _sharedUsageCounter = nint.Zero;
            }

            _nvmlProbe?.Dispose();
            _nvmlProbe = null;
        }

        GC.SuppressFinalize(this);
    }

    private void InitializePdhQuery()
    {
        var status = PdhNativeMethods.PdhOpenQueryW(null, nint.Zero, out _query);
        if (status != ErrorSuccess)
        {
            _initializationDiagnostic = PdhDiagnostic("PdhOpenQuery", status);
            _query = nint.Zero;
            return;
        }

        status = PdhNativeMethods.PdhAddEnglishCounterW(
            _query,
            UtilizationCounterPath,
            nint.Zero,
            out _utilizationCounter);
        if (status != ErrorSuccess)
        {
            FailInitialization("PdhAddEnglishCounter(GPU Engine)", status);
            return;
        }

        status = PdhNativeMethods.PdhAddEnglishCounterW(
            _query,
            DedicatedUsageCounterPath,
            nint.Zero,
            out _dedicatedUsageCounter);
        if (status != ErrorSuccess)
        {
            FailInitialization("PdhAddEnglishCounter(GPU Adapter Memory)", status);
            return;
        }

        // Optional shared GPU memory counter; non-fatal if absent on older drivers.
        if (PdhNativeMethods.PdhAddEnglishCounterW(
                _query,
                SharedUsageCounterPath,
                nint.Zero,
                out var sharedCounter) == ErrorSuccess)
        {
            _sharedUsageCounter = sharedCounter;
        }
    }

    private void FailInitialization(string api, uint status)
    {
        _initializationDiagnostic = PdhDiagnostic(api, status);
        if (_query != nint.Zero)
        {
            _ = PdhNativeMethods.PdhCloseQuery(_query);
        }

        _query = nint.Zero;
        _utilizationCounter = nint.Zero;
        _dedicatedUsageCounter = nint.Zero;
        _sharedUsageCounter = nint.Zero;
    }

    private static PdhArrayReadResult ReadFormattedArray(nint counter)
    {
        if (counter == nint.Zero)
        {
            return new([], "The PDH counter was not initialized.");
        }

        uint bufferSize = 0;
        uint itemCount = 0;
        var status = PdhNativeMethods.PdhGetFormattedCounterArrayW(
            counter,
            PdhFmtDouble | PdhFmtNoCap100,
            ref bufferSize,
            ref itemCount,
            nint.Zero);
        if (status != PdhMoreData || bufferSize == 0)
        {
            return new([], PdhDiagnostic("PdhGetFormattedCounterArray(size)", status));
        }

        var buffer = Marshal.AllocHGlobal(checked((int)bufferSize));
        try
        {
            status = PdhNativeMethods.PdhGetFormattedCounterArrayW(
                counter,
                PdhFmtDouble | PdhFmtNoCap100,
                ref bufferSize,
                ref itemCount,
                buffer);
            if (status != ErrorSuccess)
            {
                return new([], PdhDiagnostic("PdhGetFormattedCounterArray(data)", status));
            }

            var itemSize = Marshal.SizeOf<PdhNativeMethods.PdhFmtCounterValueItem>();
            var values = new List<GpuCounterValue>(checked((int)itemCount));
            for (var index = 0; index < itemCount; index++)
            {
                var itemAddress = nint.Add(buffer, checked((int)(index * itemSize)));
                var item = Marshal.PtrToStructure<PdhNativeMethods.PdhFmtCounterValueItem>(itemAddress);
                if (item.FmtValue.CStatus is not (PdhCstatusValidData or PdhCstatusNewData) ||
                    !double.IsFinite(item.FmtValue.Value.DoubleValue) ||
                    item.FmtValue.Value.DoubleValue < 0)
                {
                    continue;
                }

                var name = Marshal.PtrToStringUni(item.Name);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    values.Add(new GpuCounterValue(name, item.FmtValue.Value.DoubleValue));
                }
            }

            return new(values);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static DxgiInventoryResult EnumerateAdapters()
    {
        var interfaceId = new Guid("770AAE78-F26F-4DBA-A829-253C83D1B387");
        var result = NativeMethods.CreateDXGIFactory1(ref interfaceId, out var factory);
        if (result < 0 || factory == nint.Zero)
        {
            return new([], HResultDiagnostic("CreateDXGIFactory1", result));
        }

        try
        {
            var enumAdapters = GetVtableDelegate<NativeMethods.EnumAdapters1Delegate>(factory, 12);
            var adapters = new List<DxgiAdapter>();
            for (uint index = 0; ; index++)
            {
                result = enumAdapters(factory, index, out var adapter);
                if (result == DxgiErrorNotFound)
                {
                    break;
                }

                if (result < 0 || adapter == nint.Zero)
                {
                    return new(adapters, HResultDiagnostic("IDXGIFactory1.EnumAdapters1", result));
                }

                try
                {
                    var getDescription = GetVtableDelegate<NativeMethods.GetDesc1Delegate>(adapter, 10);
                    result = getDescription(adapter, out var description);
                    if (result < 0)
                    {
                        continue;
                    }

                    if ((description.Flags & DxgiAdapterFlagSoftware) != 0)
                    {
                        continue;
                    }

                    var counterKey = WindowsGpuCounterParser.AdapterKey(
                        description.AdapterLuid.HighPart,
                        description.AdapterLuid.LowPart);
                    adapters.Add(new DxgiAdapter(
                        $"luid-{description.AdapterLuid.HighPart:x8}-{description.AdapterLuid.LowPart:x8}",
                        string.IsNullOrWhiteSpace(description.Description)
                            ? "Windows GPU adapter"
                            : description.Description.Trim(),
                        description.VendorId,
                        (ulong)description.DedicatedVideoMemory,
                        counterKey));
                }
                finally
                {
                    _ = Marshal.Release(adapter);
                }
            }

            return new(adapters);
        }
        catch (Exception exception) when (exception is ArgumentException
            or MarshalDirectiveException
            or InvalidCastException)
        {
            return new([], $"DXGI adapter enumeration failed ({exception.GetType().Name}).");
        }
        finally
        {
            _ = Marshal.Release(factory);
        }
    }

    private static T GetVtableDelegate<T>(nint instance, int slot)
        where T : Delegate
    {
        var vtable = Marshal.ReadIntPtr(instance);
        var function = Marshal.ReadIntPtr(vtable, checked(slot * nint.Size));
        return Marshal.GetDelegateForFunctionPointer<T>(function);
    }

    internal static GpuAdapterTelemetry[] DeduplicateVirtualCloneAdapters(
        IReadOnlyList<GpuAdapterTelemetry> adapters)
    {
        if (adapters.Count <= 1)
        {
            return adapters is GpuAdapterTelemetry[] arr ? arr : [.. adapters];
        }

        // Indirect Display Drivers (e.g. OrayIddDriver / virtual monitor drivers)
        // register a secondary DXGI LUID carrying the render GPU's exact name and
        // dedicated memory descriptor, while exposing zero WDDM counter instances.
        // Removing only counterless exact-match clones avoids doubling VRAM capacity
        // and prevents false DEGRADED/Estimated quality on single-GPU desktops.
        return adapters
            .Where(candidate =>
                candidate.UtilizationPercent.HasValue ||
                candidate.DedicatedMemoryUsageBytes.HasValue ||
                !adapters.Any(other =>
                    !ReferenceEquals(other, candidate) &&
                    string.Equals(other.Name, candidate.Name, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(other.Manufacturer, candidate.Manufacturer, StringComparison.OrdinalIgnoreCase) &&
                    other.DedicatedMemoryCapacityBytes == candidate.DedicatedMemoryCapacityBytes &&
                    (other.UtilizationPercent.HasValue || other.DedicatedMemoryUsageBytes.HasValue)))
            .ToArray();
    }

    private static string? VendorName(uint vendorId) => vendorId switch
    {
        0x1002 or 0x1022 => "AMD",
        0x10DE => "NVIDIA",
        0x8086 => "Intel",
        0x1414 => "Microsoft",
        _ => null,
    };

    private static string PdhDiagnostic(string api, uint status) =>
        $"{api} failed with PDH status 0x{status.ToString("X8", CultureInfo.InvariantCulture)}.";

    private static string HResultDiagnostic(string api, int result) =>
        $"{api} failed with HRESULT 0x{result.ToString("X8", CultureInfo.InvariantCulture)}.";

    private sealed record PdhArrayReadResult(
        IReadOnlyList<GpuCounterValue> Values,
        string? Diagnostic = null);

    private sealed record DxgiInventoryResult(
        IReadOnlyList<DxgiAdapter> Adapters,
        string? Diagnostic = null);

    private sealed record DxgiAdapter(
        string StableId,
        string Name,
        uint VendorId,
        ulong DedicatedMemoryBytes,
        string CounterKey);

    private static class NativeMethods
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct Luid
        {
            public uint LowPart;
            public int HighPart;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct DxgiAdapterDesc1
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string Description;
            public uint VendorId;
            public uint DeviceId;
            public uint SubSystemId;
            public uint Revision;
            public nuint DedicatedVideoMemory;
            public nuint DedicatedSystemMemory;
            public nuint SharedSystemMemory;
            public Luid AdapterLuid;
            public uint Flags;
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        internal delegate int EnumAdapters1Delegate(nint factory, uint adapterIndex, out nint adapter);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        internal delegate int GetDesc1Delegate(nint adapter, out DxgiAdapterDesc1 description);

        [DllImport("dxgi.dll")]
        internal static extern int CreateDXGIFactory1(ref Guid interfaceId, out nint factory);
    }
}

internal static class WindowsGpuCounterParser
{
    private const string LuidMarker = "luid_0x";
    private const string PhysicalMarker = "_phys_";
    private const string EngineMarker = "_eng_";
    private const string EngineTypeMarker = "_engtype_";

    public static IReadOnlyDictionary<string, double> AggregateUtilization(
        IEnumerable<GpuCounterValue> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var engines = new Dictionary<(string Adapter, string Engine), double>();

        foreach (var value in values)
        {
            if (!double.IsFinite(value.Value) || value.Value < 0 ||
                !TryParse(value.InstanceName, requireEngine: true, out var adapter, out var engine))
            {
                continue;
            }

            var key = (adapter, engine!);
            engines[key] = engines.GetValueOrDefault(key) + value.Value;
        }

        return engines
            .GroupBy(static entry => entry.Key.Adapter, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                static group => group.Key,
                static group => Math.Clamp(group.Max(static entry => entry.Value), 0, 100),
                StringComparer.OrdinalIgnoreCase);
    }

    public static IReadOnlyDictionary<string, GpuEngineBreakdown> AggregateUtilizationByEngineType(
        IEnumerable<GpuCounterValue> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var perEngine = new Dictionary<(string Adapter, string Engine, string Category), double>();

        foreach (var value in values)
        {
            if (!double.IsFinite(value.Value) || value.Value < 0 ||
                !TryParseWithType(value.InstanceName, out var adapter, out var engine, out var engineType))
            {
                continue;
            }

            var category = ClassifyEngineType(engineType);
            if (category is null)
            {
                continue;
            }

            var key = (adapter, engine, category);
            perEngine[key] = perEngine.GetValueOrDefault(key) + value.Value;
        }

        return perEngine
            .GroupBy(static entry => entry.Key.Adapter, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                static group => group.Key,
                static group =>
                {
                    double? MaxFor(string category)
                    {
                        var matches = group.Where(entry => entry.Key.Category == category).ToArray();
                        return matches.Length == 0 ? null : Math.Clamp(matches.Max(entry => entry.Value), 0, 100);
                    }

                    return new GpuEngineBreakdown(
                        MaxFor("3D"),
                        MaxFor("Copy"),
                        MaxFor("VideoDecode"),
                        MaxFor("VideoEncode"));
                },
                StringComparer.OrdinalIgnoreCase);
    }

    private static string? ClassifyEngineType(string engineType)
    {
        if (string.Equals(engineType, "3d", StringComparison.OrdinalIgnoreCase))
        {
            return "3D";
        }

        if (engineType.StartsWith("copy", StringComparison.OrdinalIgnoreCase))
        {
            return "Copy";
        }

        if (engineType.StartsWith("videodecode", StringComparison.OrdinalIgnoreCase))
        {
            return "VideoDecode";
        }

        if (engineType.StartsWith("videoencode", StringComparison.OrdinalIgnoreCase))
        {
            return "VideoEncode";
        }

        return null;
    }

    private static bool TryParseWithType(
        string instanceName,
        out string adapter,
        out string engine,
        out string engineType)
    {
        adapter = string.Empty;
        engine = string.Empty;
        engineType = string.Empty;
        if (!TryParse(instanceName, requireEngine: true, out adapter, out var parsedEngine) ||
            parsedEngine is null)
        {
            return false;
        }

        var typeIndex = instanceName.IndexOf(EngineTypeMarker, StringComparison.OrdinalIgnoreCase);
        if (typeIndex < 0)
        {
            return false;
        }

        var rawType = instanceName[(typeIndex + EngineTypeMarker.Length)..].Trim();
        if (rawType.Length == 0)
        {
            return false;
        }

        engine = parsedEngine;
        engineType = rawType;
        return true;
    }

    public static IReadOnlyDictionary<string, ulong> AggregateDedicatedMemory(
        IEnumerable<GpuCounterValue> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var result = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in values)
        {
            if (!double.IsFinite(value.Value) || value.Value < 0 ||
                !TryParse(value.InstanceName, requireEngine: false, out var adapter, out _))
            {
                continue;
            }

            var bytes = value.Value >= ulong.MaxValue
                ? ulong.MaxValue
                : (ulong)Math.Round(value.Value, MidpointRounding.AwayFromZero);
            result[adapter] = Math.Max(result.GetValueOrDefault(adapter), bytes);
        }

        return result;
    }

    public static string AdapterKey(int highPart, uint lowPart) =>
        $"luid_0x{unchecked((uint)highPart):x8}_0x{lowPart:x8}";

    private static bool TryParse(
        string instanceName,
        bool requireEngine,
        out string adapter,
        out string? engine)
    {
        adapter = string.Empty;
        engine = null;
        if (string.IsNullOrWhiteSpace(instanceName))
        {
            return false;
        }

        var luidStart = instanceName.IndexOf(LuidMarker, StringComparison.OrdinalIgnoreCase);
        if (luidStart < 0)
        {
            return false;
        }

        var physicalStart = instanceName.IndexOf(
            PhysicalMarker,
            luidStart + LuidMarker.Length,
            StringComparison.OrdinalIgnoreCase);
        if (physicalStart < 0)
        {
            return false;
        }

        adapter = instanceName[luidStart..physicalStart].ToLowerInvariant();
        if (!requireEngine)
        {
            return true;
        }

        var engineStart = instanceName.IndexOf(
            EngineMarker,
            physicalStart + PhysicalMarker.Length,
            StringComparison.OrdinalIgnoreCase);
        var engineTypeStart = engineStart < 0
            ? -1
            : instanceName.IndexOf(
                EngineTypeMarker,
                engineStart + EngineMarker.Length,
                StringComparison.OrdinalIgnoreCase);
        if (engineStart < 0 || engineTypeStart < 0)
        {
            return false;
        }

        engine = instanceName[physicalStart..engineTypeStart].ToLowerInvariant();
        return true;
    }
}
