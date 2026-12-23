// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Runtime.InteropServices;

namespace HardwareDashboard.Application;

internal interface IStorageTelemetryProbe
{
    StorageTelemetryProbeResult Capture();
}

internal readonly record struct StorageTelemetryProbeResult(
    double? ActivityPercent,
    double? ReadBytesPerSecond,
    double? WriteBytesPerSecond,
    string? Diagnostic = null,
    double? AverageResponseMilliseconds = null,
    double? CurrentQueueLength = null,
    string? ScopeName = null);

internal static class StorageTelemetryProbeFactory
{
    public static IStorageTelemetryProbe Create() => OperatingSystem.IsWindows()
        ? new WindowsStorageTelemetryProbe()
        : OperatingSystem.IsLinux()
            ? new Linux.LinuxStorageTelemetryProbe()
            : new UnsupportedStorageTelemetryProbe();
}

internal sealed class UnsupportedStorageTelemetryProbe : IStorageTelemetryProbe
{
    public StorageTelemetryProbeResult Capture() =>
        new(null, null, null, "Real storage activity is currently supported on Windows only.");
}

internal sealed class WindowsStorageTelemetryProbe : IStorageTelemetryProbe, IDisposable
{
    private const uint ErrorSuccess = 0;
    private const uint PdhFmtDouble = 0x00000200;
    private const uint PdhFmtNoCap100 = 0x00008000;
    private const uint PdhCstatusValidData = 0;
    private const uint PdhCstatusNewData = 1;
    private const string WarmUpDiagnostic = "Waiting for a second physical-disk counter sample.";

    private readonly object _gate = new();
    private nint _query;
    private nint _activityCounter;
    private nint _readCounter;
    private nint _writeCounter;
    private nint _responseCounter;
    private nint _queueCounter;
    private string? _initializationDiagnostic;
    private bool _hasCollected;
    private int _disposeState;

    public WindowsStorageTelemetryProbe()
    {
        Initialize();
    }

    public StorageTelemetryProbeResult Capture()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);
            if (_query == nint.Zero)
            {
                return new(null, null, null, _initializationDiagnostic);
            }

            var status = NativeMethods.PdhCollectQueryData(_query);
            if (status != ErrorSuccess)
            {
                return new(null, null, null, Diagnostic("PdhCollectQueryData", status));
            }

            var activity = Read(_activityCounter);
            var read = Read(_readCounter);
            var write = Read(_writeCounter);
            var responseSeconds = Read(_responseCounter);
            var queue = Read(_queueCounter);
            var warmUp = !_hasCollected;
            _hasCollected = true;
            var diagnostic = warmUp && (!activity.HasValue || !read.HasValue || !write.HasValue ||
                                         !responseSeconds.HasValue || !queue.HasValue)
                ? WarmUpDiagnostic
                : JoinDiagnostics(
                    activity.Diagnostic,
                    read.Diagnostic,
                    write.Diagnostic,
                    responseSeconds.Diagnostic,
                    queue.Diagnostic);
            return new(
                activity.Value,
                read.Value,
                write.Value,
                diagnostic,
                responseSeconds.Value * 1_000d,
                queue.Value,
                "_Total physical disks");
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

    private void Initialize()
    {
        var status = NativeMethods.PdhOpenQueryW(null, nint.Zero, out _query);
        if (status != ErrorSuccess)
        {
            Fail("PdhOpenQuery", status);
            return;
        }

        if (!Add(@"\PhysicalDisk(_Total)\% Disk Time", out _activityCounter, out status))
        {
            Fail("PdhAddEnglishCounter(% Disk Time)", status);
            return;
        }

        if (!Add(@"\PhysicalDisk(_Total)\Disk Read Bytes/sec", out _readCounter, out status))
        {
            Fail("PdhAddEnglishCounter(Disk Read Bytes/sec)", status);
            return;
        }

        if (!Add(@"\PhysicalDisk(_Total)\Disk Write Bytes/sec", out _writeCounter, out status))
        {
            Fail("PdhAddEnglishCounter(Disk Write Bytes/sec)", status);
            return;
        }

        if (!Add(@"\PhysicalDisk(_Total)\Avg. Disk sec/Transfer", out _responseCounter, out status))
        {
            Fail("PdhAddEnglishCounter(Avg. Disk sec/Transfer)", status);
            return;
        }

        if (!Add(@"\PhysicalDisk(_Total)\Current Disk Queue Length", out _queueCounter, out status))
        {
            Fail("PdhAddEnglishCounter(Current Disk Queue Length)", status);
        }
    }

    private bool Add(string path, out nint counter, out uint status)
    {
        status = NativeMethods.PdhAddEnglishCounterW(_query, path, nint.Zero, out counter);
        return status == ErrorSuccess;
    }

    private void Fail(string api, uint status)
    {
        _initializationDiagnostic = Diagnostic(api, status);
        if (_query != nint.Zero)
        {
            _ = NativeMethods.PdhCloseQuery(_query);
        }

        _query = nint.Zero;
    }

    private static CounterReadResult Read(nint counter)
    {
        var status = NativeMethods.PdhGetFormattedCounterValue(
            counter,
            PdhFmtDouble | PdhFmtNoCap100,
            nint.Zero,
            out var value);
        return status == ErrorSuccess &&
               value.CStatus is PdhCstatusValidData or PdhCstatusNewData &&
               double.IsFinite(value.Value.DoubleValue) &&
               value.Value.DoubleValue >= 0
            ? new CounterReadResult(value.Value.DoubleValue)
            : new CounterReadResult(null, Diagnostic("PdhGetFormattedCounterValue", status));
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

    private static string Diagnostic(string api, uint status) =>
        $"{api} failed with PDH status 0x{status.ToString("X8", CultureInfo.InvariantCulture)}.";

    private readonly record struct CounterReadResult(double? Value, string? Diagnostic = null)
    {
        public bool HasValue => Value.HasValue;
    }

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
    }
}
