// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;

namespace HardwareDashboard.Application;

/// <summary>
/// Single unified source of truth for Windows PDH (pdh.dll) P/Invoke declarations,
/// status codes, and value structs shared across all telemetry and readiness probes.
/// </summary>
internal static class PdhNativeMethods
{
    public const uint ErrorSuccess = 0;
    public const uint PdhFmtDouble = 0x00000200;
    public const uint PdhFmtNoCap100 = 0x00008000;
    public const uint PdhMoreData = 0x800007D2;
    public const uint PdhCstatusValidData = 0x00000000;
    public const uint PdhCstatusNewData = 0x00000001;

    [StructLayout(LayoutKind.Sequential)]
    internal struct PdhFmtCounterValue
    {
        public uint CStatus;
        public PdhValueUnion Value;
    }

    [StructLayout(LayoutKind.Explicit)]
    internal struct PdhValueUnion
    {
        [FieldOffset(0)]
        public int LongValue;

        [FieldOffset(0)]
        public double DoubleValue;

        [FieldOffset(0)]
        public long LargeValue;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PdhFmtCounterValueItem
    {
        public nint Name;
        public PdhFmtCounterValue FmtValue;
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
}
