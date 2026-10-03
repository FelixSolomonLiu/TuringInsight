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

    private static readonly HardwareDevice Device = new(
        CpuDeviceId,
        ProviderId,
        "Windows Processor Clock",
        HardwareDeviceKind.Cpu,
        HardwareCapability.Inventory | HardwareCapability.Telemetry | HardwareCapability.Clock,
        properties: new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["source"] = "Windows PDH Processor Information / CallNtPowerInformation",
            ["measurement"] = "Aggregate effective processor clock",
        });

    private static readonly SensorDescriptor Sensor = new(
        CpuClockSensorId,
        CpuDeviceId,
        "CPU Effective Clock",
        SensorKind.Clock,
        SensorUnit.Megahertz,
        1,
        20_000);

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

        return ValueTask.FromResult(new HardwareSnapshot(
            Interlocked.Increment(ref _sequence),
            capturedAt,
            [Device],
            [Sensor],
            [reading],
            [new ProviderStatus(
                ProviderId,
                DisplayName,
                valid ? ProviderHealth.Healthy : ProviderHealth.Unavailable,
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

internal readonly record struct ProcessorClockProbeResult(
    double? Megahertz,
    string? Diagnostic = null);

internal static class ProcessorClockTelemetryProbeFactory
{
    public static IProcessorClockTelemetryProbe Create() => OperatingSystem.IsWindows()
        ? new WindowsProcessorClockTelemetryProbe()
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
    private const uint PdhCstatusValidData = 0;
    private const uint PdhCstatusNewData = 1;
    private const int ProcessorInformationLevel = 11;

    private readonly object _gate = new();
    private nint _query;
    private nint _performanceCounter;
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
            if (!_baseMegahertz.HasValue || _query == nint.Zero)
            {
                return new ProcessorClockProbeResult(null, _initializationDiagnostic);
            }

            var status = NativeMethods.PdhCollectQueryData(_query);
            if (status != ErrorSuccess)
            {
                return new ProcessorClockProbeResult(null, PdhDiagnostic("PdhCollectQueryData", status));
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
                    PdhDiagnostic("PdhGetFormattedCounterValue", status));
            }

            var megahertz = _baseMegahertz.Value * value.Value.DoubleValue / 100d;
            return megahertz is >= 1 and <= 20_000 && double.IsFinite(megahertz)
                ? new ProcessorClockProbeResult(
                    megahertz,
                    $"Windows aggregate processor performance {value.Value.DoubleValue.ToString("0.##", CultureInfo.InvariantCulture)}% × base {_baseMegahertz.Value.ToString("0", CultureInfo.InvariantCulture)} MHz.")
                : new ProcessorClockProbeResult(null, "Windows processor clock calculation returned an invalid value.");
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
        }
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
