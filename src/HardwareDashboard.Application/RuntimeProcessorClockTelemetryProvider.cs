// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Runtime.InteropServices;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application;

/// <summary>
/// Reads the aggregate effective CPU clock from Windows' English PDH counter.
/// The counter is multiplied by the processor base frequency returned by
/// CallNtPowerInformation, matching Windows' own processor-performance model.
/// </summary>
public sealed class RuntimeProcessorClockTelemetryProvider : IHardwareProvider, IDisposable
{
    public const string ProviderId = "runtime-processor-clock";
    public const string CpuDeviceId = "runtime-processor-clock/cpu/0";
    public const string CpuClockSensorId = "runtime-processor-clock/cpu/0/clock/effective";
    public const string CpuPackagePowerSensorId = "runtime-processor-clock/cpu/0/power/package";
    public const string CpuCoresPowerSensorId = "runtime-processor-clock/cpu/0/power/cores";

    public static string ThreadClockSensorId(int logicalIndex) =>
        $"runtime-processor-clock/cpu/0/thread/{logicalIndex}/clock/effective";

    private static readonly HardwareDevice Device = new(
        CpuDeviceId,
        ProviderId,
        "Windows Processor Clock",
        HardwareDeviceKind.Cpu,
        HardwareCapability.Inventory | HardwareCapability.Telemetry | HardwareCapability.Clock | HardwareCapability.Power,
        properties: new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["source"] = "Windows PDH Processor Information + RAPL Energy Meter / CallNtPowerInformation",
            ["measurement"] = "Aggregate & per-thread effective processor clock + RAPL power",
        });

    private static readonly SensorDescriptor Sensor = new(
        CpuClockSensorId,
        CpuDeviceId,
        "CPU Effective Clock",
        SensorKind.Clock,
        SensorUnit.Megahertz,
        1,
        20_000);

    private static readonly SensorDescriptor PackagePowerSensor = new(
        CpuPackagePowerSensorId,
        CpuDeviceId,
        "CPU Package Power",
        SensorKind.Power,
        SensorUnit.Watt,
        0,
        2_000);

    private static readonly SensorDescriptor CoresPowerSensor = new(
        CpuCoresPowerSensorId,
        CpuDeviceId,
        "CPU Cores Power",
        SensorKind.Power,
        SensorUnit.Watt,
        0,
        2_000);

    private readonly IProcessorClockTelemetryProbe _probe;
    private readonly TimeProvider _timeProvider;
    private long _sequence = -1;
    private int _disposeState;

    public RuntimeProcessorClockTelemetryProvider(TimeProvider? timeProvider = null)
        : this(ProcessorClockTelemetryProbeFactory.Create(), timeProvider)
    {
    }

    internal RuntimeProcessorClockTelemetryProvider(
        IProcessorClockTelemetryProbe probe,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(probe);
        _probe = probe;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public string Id => ProviderId;

    public string DisplayName => "Windows processor clock telemetry";

    public ValueTask<HardwareSnapshot> CaptureAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();
        var capturedAt = _timeProvider.GetUtcNow();
        ProcessorClockProbeResult result;
        try
        {
            result = _probe.Capture();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            result = new ProcessorClockProbeResult(
                null,
                $"Processor clock query failed ({exception.GetType().Name}).");
        }

        var valid = result.Megahertz is >= 1 and <= 20_000 &&
                    double.IsFinite(result.Megahertz.Value);
        var reading = valid
            ? new SensorReading(
                CpuClockSensorId,
                Math.Round(result.Megahertz!.Value, 2, MidpointRounding.AwayFromZero),
                SensorQuality.Good,
                capturedAt,
                result.Diagnostic)
            : new SensorReading(
                CpuClockSensorId,
                null,
                SensorQuality.Unavailable,
                capturedAt,
                result.Diagnostic ?? "Windows did not expose a valid effective processor clock.");

        var sensors = new List<SensorDescriptor> { Sensor };
        var readings = new List<SensorReading> { reading };

        if (result.PackagePowerWatts is >= 0.1 and <= 2_000 && double.IsFinite(result.PackagePowerWatts.Value))
        {
            sensors.Add(PackagePowerSensor);
            readings.Add(new SensorReading(
                CpuPackagePowerSensorId,
                Math.Round(result.PackagePowerWatts.Value, 2, MidpointRounding.AwayFromZero),
                SensorQuality.Good,
                capturedAt,
                "Windows RAPL Energy Meter (Package)."));
        }

        if (result.CorePowerWatts is >= 0.1 and <= 2_000 && double.IsFinite(result.CorePowerWatts.Value))
        {
            sensors.Add(CoresPowerSensor);
            readings.Add(new SensorReading(
                CpuCoresPowerSensorId,
                Math.Round(result.CorePowerWatts.Value, 2, MidpointRounding.AwayFromZero),
                SensorQuality.Good,
                capturedAt,
                "Windows RAPL Energy Meter (PP0 Cores)."));
        }

        if (result.PerLogicalClocks is { Count: > 0 } logicalClocks)
        {
            foreach (var sample in logicalClocks)
            {
                if (sample.EffectiveMegahertz is < 1 or > 20_000 || !double.IsFinite(sample.EffectiveMegahertz))
                {
                    continue;
                }

                var sensorId = ThreadClockSensorId(sample.LogicalIndex);
                sensors.Add(new SensorDescriptor(
                    sensorId,
                    CpuDeviceId,
                    $"CPU Thread #{sample.LogicalIndex + 1} Effective Clock",
                    SensorKind.Clock,
                    SensorUnit.Megahertz,
                    1,
                    20_000));
                readings.Add(new SensorReading(
                    sensorId,
                    Math.Round(sample.EffectiveMegahertz, 1, MidpointRounding.AwayFromZero),
                    SensorQuality.Good,
                    capturedAt,
                    $"PDH Processor Information ({sample.InstanceName}) {sample.PerformancePercent:0.#}%."));
            }
        }

        var anyValid = valid || readings.Any(static r => r.Quality == SensorQuality.Good);
        return ValueTask.FromResult(new HardwareSnapshot(
            Interlocked.Increment(ref _sequence),
            capturedAt,
            [Device],
            sensors,
            readings,
            [new ProviderStatus(
                ProviderId,
                DisplayName,
                anyValid ? ProviderHealth.Healthy : ProviderHealth.Unavailable,
                result.Diagnostic)]));
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposeState, 1) != 0)
        {
            return;
        }

        if (_probe is IDisposable disposable)
        {
            disposable.Dispose();
        }

        GC.SuppressFinalize(this);
    }
}

internal interface IProcessorClockTelemetryProbe
{
    ProcessorClockProbeResult Capture();
}

internal readonly record struct LogicalProcessorClockSample(
    string InstanceName,
    int LogicalIndex,
    double EffectiveMegahertz,
    double PerformancePercent);

internal readonly record struct ProcessorClockProbeResult(
    double? Megahertz,
    string? Diagnostic = null,
    double? PackagePowerWatts = null,
    double? CorePowerWatts = null,
    IReadOnlyList<LogicalProcessorClockSample>? PerLogicalClocks = null);

internal static class ProcessorClockTelemetryProbeFactory
{
    public static IProcessorClockTelemetryProbe Create() => OperatingSystem.IsWindows()
        ? new WindowsProcessorClockTelemetryProbe()
        : OperatingSystem.IsLinux()
            ? new Linux.LinuxProcessorClockTelemetryProbe()
            : new UnsupportedProcessorClockTelemetryProbe();
}

internal sealed class UnsupportedProcessorClockTelemetryProbe : IProcessorClockTelemetryProbe
{
    public ProcessorClockProbeResult Capture() =>
        new(null, "Effective processor-clock telemetry is currently supported on Windows only.");
}

internal sealed class WindowsProcessorClockTelemetryProbe : IProcessorClockTelemetryProbe, IDisposable
{
    private const uint ErrorSuccess = 0;
    private const uint PdhFmtDouble = 0x00000200;
    private const uint PdhFmtNoCap100 = 0x00008000;
    private const uint PdhMoreData = 0x800007D2;
    private const uint PdhCstatusValidData = 0;
    private const uint PdhCstatusNewData = 1;
    private const int ProcessorInformationLevel = 11;

    private readonly object _gate = new();
    private nint _query;
    private nint _performanceCounter;
    private nint _perCorePerformanceCounter;
    private nint _energyMeterPowerCounter;
    private readonly double? _baseMegahertz;
    private string? _initializationDiagnostic;
    private int _disposeState;

    public WindowsProcessorClockTelemetryProbe()
    {
        _baseMegahertz = ReadBaseMegahertz(out var baseDiagnostic);
        InitializePdh();
        _initializationDiagnostic = JoinDiagnostics(baseDiagnostic, _initializationDiagnostic);
    }

    public ProcessorClockProbeResult Capture()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);
            if (_query == nint.Zero)
            {
                return new ProcessorClockProbeResult(null, _initializationDiagnostic);
            }

            var status = NativeMethods.PdhCollectQueryData(_query);
            if (status != ErrorSuccess)
            {
                return new ProcessorClockProbeResult(null, PdhDiagnostic("PdhCollectQueryData", status));
            }

            var (packageWatts, coreWatts) = ReadEnergyMeterPowerWatts();

            if (!_baseMegahertz.HasValue || _performanceCounter == nint.Zero)
            {
                return new ProcessorClockProbeResult(null, _initializationDiagnostic, packageWatts, coreWatts);
            }

            status = NativeMethods.PdhGetFormattedCounterValue(
                _performanceCounter,
                PdhFmtDouble | PdhFmtNoCap100,
                nint.Zero,
                out var value);
            if (status != ErrorSuccess ||
                value.CStatus is not (PdhCstatusValidData or PdhCstatusNewData) ||
                !double.IsFinite(value.Value.DoubleValue) ||
                value.Value.DoubleValue <= 0)
            {
                return new ProcessorClockProbeResult(
                    null,
                    PdhDiagnostic("PdhGetFormattedCounterValue", status),
                    packageWatts,
                    coreWatts);
            }

            var perLogical = ReadPerLogicalClocks(_baseMegahertz.Value);
            var megahertz = _baseMegahertz.Value * value.Value.DoubleValue / 100d;
            return megahertz is >= 1 and <= 20_000 && double.IsFinite(megahertz)
                ? new ProcessorClockProbeResult(
                    megahertz,
                    $"Windows aggregate processor performance {value.Value.DoubleValue.ToString("0.##", CultureInfo.InvariantCulture)}% × base {_baseMegahertz.Value.ToString("0", CultureInfo.InvariantCulture)} MHz.",
                    packageWatts,
                    coreWatts,
                    perLogical)
                : new ProcessorClockProbeResult(null, "Windows processor clock calculation returned an invalid value.", packageWatts, coreWatts);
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
                _ = NativeMethods.PdhCloseQuery(_query);
                _query = nint.Zero;
                _performanceCounter = nint.Zero;
                _perCorePerformanceCounter = nint.Zero;
                _energyMeterPowerCounter = nint.Zero;
            }
        }

        GC.SuppressFinalize(this);
    }

    private void InitializePdh()
    {
        var status = NativeMethods.PdhOpenQueryW(null, nint.Zero, out _query);
        if (status != ErrorSuccess)
        {
            FailPdh("PdhOpenQuery", status);
            return;
        }

        status = NativeMethods.PdhAddEnglishCounterW(
            _query,
            @"\Processor Information(_Total)\% Processor Performance",
            nint.Zero,
            out _performanceCounter);
        if (status != ErrorSuccess)
        {
            FailPdh("PdhAddEnglishCounter(% Processor Performance)", status);
            return;
        }

        if (NativeMethods.PdhAddEnglishCounterW(
                _query,
                @"\Processor Information(*)\% Processor Performance",
                nint.Zero,
                out var perCoreCounter) == ErrorSuccess)
        {
            _perCorePerformanceCounter = perCoreCounter;
        }

        if (NativeMethods.PdhAddEnglishCounterW(
                _query,
                @"\Energy Meter(*)\Power",
                nint.Zero,
                out var energyCounter) == ErrorSuccess)
        {
            _energyMeterPowerCounter = energyCounter;
        }
    }

    private (double? PackageWatts, double? CoreWatts) ReadEnergyMeterPowerWatts()
    {
        if (_energyMeterPowerCounter == nint.Zero)
        {
            return (null, null);
        }

        var items = ReadCounterArray(_energyMeterPowerCounter);
        if (items.Count == 0)
        {
            return (null, null);
        }

        double pkgMilliwatts = 0d;
        var hasPkg = false;
        double coreMilliwatts = 0d;
        var hasCore = false;

        foreach (var (name, val) in items)
        {
            if (val is <= 100d or > 2_000_000d)
            {
                continue;
            }

            if (name.Contains("_pkg", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith("package", StringComparison.OrdinalIgnoreCase))
            {
                pkgMilliwatts += val;
                hasPkg = true;
            }
            else if (name.Contains("_pp0", StringComparison.OrdinalIgnoreCase) ||
                     name.Contains("_core", StringComparison.OrdinalIgnoreCase))
            {
                coreMilliwatts += val;
                hasCore = true;
            }
        }

        return (
            hasPkg ? pkgMilliwatts / 1_000d : null,
            hasCore ? coreMilliwatts / 1_000d : null);
    }

    private IReadOnlyList<LogicalProcessorClockSample>? ReadPerLogicalClocks(double baseMegahertz)
    {
        if (_perCorePerformanceCounter == nint.Zero)
        {
            return null;
        }

        var items = ReadCounterArray(_perCorePerformanceCounter);
        if (items.Count == 0)
        {
            return null;
        }

        var parsed = new List<(int Node, int Proc, string Name, double Pct)>();
        foreach (var (name, pct) in items)
        {
            if (pct <= 0d || name.Contains("_Total", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var comma = name.IndexOf(',');
            if (comma > 0 &&
                int.TryParse(name.AsSpan(0, comma), NumberStyles.Integer, CultureInfo.InvariantCulture, out var node) &&
                int.TryParse(name.AsSpan(comma + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var proc))
            {
                parsed.Add((node, proc, name, pct));
            }
        }

        if (parsed.Count == 0)
        {
            return null;
        }

        parsed.Sort(static (a, b) =>
        {
            var cmp = a.Node.CompareTo(b.Node);
            return cmp != 0 ? cmp : a.Proc.CompareTo(b.Proc);
        });

        var result = new LogicalProcessorClockSample[parsed.Count];
        for (var i = 0; i < parsed.Count; i++)
        {
            var entry = parsed[i];
            result[i] = new LogicalProcessorClockSample(
                entry.Name,
                i,
                baseMegahertz * entry.Pct / 100d,
                entry.Pct);
        }

        return result;
    }

    private static List<(string Name, double Value)> ReadCounterArray(nint counter)
    {
        var list = new List<(string Name, double Value)>();
        if (counter == nint.Zero)
        {
            return list;
        }

        uint bufferSize = 0;
        uint itemCount = 0;
        var status = NativeMethods.PdhGetFormattedCounterArrayW(
            counter,
            PdhFmtDouble | PdhFmtNoCap100,
            ref bufferSize,
            ref itemCount,
            nint.Zero);
        if (status != PdhMoreData || bufferSize == 0)
        {
            return list;
        }

        var buffer = Marshal.AllocHGlobal(checked((int)bufferSize));
        try
        {
            status = NativeMethods.PdhGetFormattedCounterArrayW(
                counter,
                PdhFmtDouble | PdhFmtNoCap100,
                ref bufferSize,
                ref itemCount,
                buffer);
            if (status != ErrorSuccess)
            {
                return list;
            }

            var itemSize = Marshal.SizeOf<NativeMethods.PdhFmtCounterValueItem>();
            for (var index = 0; index < itemCount; index++)
            {
                var itemAddress = nint.Add(buffer, checked((int)(index * itemSize)));
                var item = Marshal.PtrToStructure<NativeMethods.PdhFmtCounterValueItem>(itemAddress);
                if (item.Value.CStatus is not (PdhCstatusValidData or PdhCstatusNewData) ||
                    !double.IsFinite(item.Value.Value.DoubleValue))
                {
                    continue;
                }

                var name = Marshal.PtrToStringUni(item.Name);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    list.Add((name.Trim(), item.Value.Value.DoubleValue));
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return list;
    }

    private void FailPdh(string api, uint status)
    {
        _initializationDiagnostic = PdhDiagnostic(api, status);
        if (_query != nint.Zero)
        {
            _ = NativeMethods.PdhCloseQuery(_query);
        }

        _query = nint.Zero;
    }

    private static double? ReadBaseMegahertz(out string? diagnostic)
    {
        diagnostic = null;
        var processorCount = Math.Max(1, Environment.ProcessorCount);
        var itemSize = Marshal.SizeOf<NativeMethods.ProcessorPowerInformation>();
        var bufferSize = checked(itemSize * processorCount);
        var buffer = Marshal.AllocHGlobal(bufferSize);
        try
        {
            var status = NativeMethods.CallNtPowerInformation(
                ProcessorInformationLevel,
                nint.Zero,
                0,
                buffer,
                (uint)bufferSize);
            if (status != ErrorSuccess)
            {
                diagnostic = $"CallNtPowerInformation failed with status 0x{status.ToString("X8", CultureInfo.InvariantCulture)}.";
                return null;
            }

            var values = new List<uint>(processorCount);
            for (var index = 0; index < processorCount; index++)
            {
                var info = Marshal.PtrToStructure<NativeMethods.ProcessorPowerInformation>(
                    nint.Add(buffer, index * itemSize));
                if (info.MaxMhz is >= 1 and <= 20_000)
                {
                    values.Add(info.MaxMhz);
                }
            }

            if (values.Count == 0)
            {
                diagnostic = "CallNtPowerInformation returned no valid processor base frequency.";
                return null;
            }

            return values.Max();
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static string? JoinDiagnostics(params string?[] diagnostics)
    {
        var values = diagnostics
            .Where(static value => !string.IsNullOrWhiteSpace(value))
            .Cast<string>()
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return values.Length == 0 ? null : string.Join("; ", values);
    }

    private static string PdhDiagnostic(string api, uint status) =>
        $"{api} failed with PDH status 0x{status.ToString("X8", CultureInfo.InvariantCulture)}.";

    private static class NativeMethods
    {
        [StructLayout(LayoutKind.Explicit)]
        internal struct PdhValueUnion
        {
            [FieldOffset(0)]
            public double DoubleValue;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct PdhFmtCounterValue
        {
            public uint CStatus;
            public PdhValueUnion Value;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct PdhFmtCounterValueItem
        {
            public nint Name;
            public PdhFmtCounterValue Value;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct ProcessorPowerInformation
        {
            public uint Number;
            public uint MaxMhz;
            public uint CurrentMhz;
            public uint MhzLimit;
            public uint MaxIdleState;
            public uint CurrentIdleState;
        }

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        internal static extern uint PdhOpenQueryW(string? dataSource, nint userData, out nint query);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        internal static extern uint PdhAddEnglishCounterW(
            nint query,
            string fullCounterPath,
            nint userData,
            out nint counter);

        [DllImport("pdh.dll")]
        internal static extern uint PdhCollectQueryData(nint query);

        [DllImport("pdh.dll")]
        internal static extern uint PdhGetFormattedCounterValue(
            nint counter,
            uint format,
            nint counterType,
            out PdhFmtCounterValue value);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        internal static extern uint PdhGetFormattedCounterArrayW(
            nint counter,
            uint format,
            ref uint bufferSize,
            ref uint itemCount,
            nint itemBuffer);

        [DllImport("pdh.dll")]
        internal static extern uint PdhCloseQuery(nint query);

        [DllImport("powrprof.dll")]
        internal static extern uint CallNtPowerInformation(
            int informationLevel,
            nint inputBuffer,
            uint inputBufferLength,
            nint outputBuffer,
            uint outputBufferLength);
    }
}
