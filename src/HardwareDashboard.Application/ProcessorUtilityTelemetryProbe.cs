// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;

namespace HardwareDashboard.Application;

/// <summary>
/// Reads the aggregate Windows processor-utility counter. This is the CPU
/// utilization definition used by Windows Task Manager on modern Windows;
/// unlike raw busy time, it accounts for processor performance states.
/// </summary>
internal interface IProcessorUtilityTelemetryProbe
{
    ProcessorUtilityProbeResult Capture();
}

internal readonly record struct ProcessorUtilityProbeResult(
    double? Percent,
    string? Diagnostic = null);

internal static class ProcessorUtilityTelemetryProbeFactory
{
    public static IProcessorUtilityTelemetryProbe Create() => OperatingSystem.IsWindows()
        ? new WindowsProcessorUtilityTelemetryProbe()
        : new UnsupportedProcessorUtilityTelemetryProbe();
}

internal sealed class UnsupportedProcessorUtilityTelemetryProbe : IProcessorUtilityTelemetryProbe
{
    public ProcessorUtilityProbeResult Capture() =>
        new(null, "Windows processor-utility telemetry is unavailable on this platform.");
}

internal sealed class WindowsProcessorUtilityTelemetryProbe : IProcessorUtilityTelemetryProbe, IDisposable
{
    private const uint ErrorSuccess = 0;
    private const uint PdhFmtDouble = 0x00000200;
    private const uint PdhFmtNoCap100 = 0x00008000;
    private const uint PdhCstatusValidData = 0;
    private const uint PdhCstatusNewData = 1;

    private readonly object _gate = new();
    private nint _query;
    private nint _utilityCounter;
    private string? _initializationDiagnostic;
    private int _disposeState;

    public WindowsProcessorUtilityTelemetryProbe()
    {
        var status = PdhNativeMethods.PdhOpenQueryW(null, nint.Zero, out _query);
        if (status != ErrorSuccess)
        {
            Fail("PdhOpenQuery", status);
            return;
        }

        status = PdhNativeMethods.PdhAddEnglishCounterW(
            _query,
            @"\Processor Information(_Total)\% Processor Utility",
            nint.Zero,
            out _utilityCounter);
        if (status != ErrorSuccess)
        {
            Fail("PdhAddEnglishCounter(% Processor Utility)", status);
        }
    }

    public ProcessorUtilityProbeResult Capture()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);
            if (_query == nint.Zero)
            {
                return new ProcessorUtilityProbeResult(null, _initializationDiagnostic);
            }

            var status = PdhNativeMethods.PdhCollectQueryData(_query);
            if (status != ErrorSuccess)
            {
                return new ProcessorUtilityProbeResult(null, Diagnostic("PdhCollectQueryData", status));
            }

            status = PdhNativeMethods.PdhGetFormattedCounterValue(
                _utilityCounter,
                PdhFmtDouble | PdhFmtNoCap100,
                nint.Zero,
                out var value);
            var percent = value.Value.DoubleValue;
            if (status != ErrorSuccess ||
                value.CStatus is not (PdhCstatusValidData or PdhCstatusNewData) ||
                !double.IsFinite(percent) || percent < 0 || percent > 200)
            {
                return new ProcessorUtilityProbeResult(null, Diagnostic("PdhGetFormattedCounterValue", status));
            }

            return new ProcessorUtilityProbeResult(
                percent,
                $"Windows Processor Information / % Processor Utility ({percent.ToString("0.##", CultureInfo.InvariantCulture)}%).");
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
            }
        }

        GC.SuppressFinalize(this);
    }

    private void Fail(string api, uint status)
    {
        _initializationDiagnostic = Diagnostic(api, status);
        if (_query != nint.Zero)
        {
            _ = PdhNativeMethods.PdhCloseQuery(_query);
            _query = nint.Zero;
        }
    }

    private static string Diagnostic(string api, uint status) =>
        $"{api} failed with PDH status 0x{status.ToString("X8", CultureInfo.InvariantCulture)}.";
}
