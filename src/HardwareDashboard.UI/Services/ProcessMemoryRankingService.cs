// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Runtime.InteropServices;

namespace HardwareDashboard.UI.Services;

public sealed record RawProcessMemorySample(
    int ProcessId,
    string Name,
    ulong WorkingSetBytes,
    ulong PrivateBytes);

public sealed record RankedMemoryProcess(
    int Rank,
    string DisplayName,
    string ProcessName,
    int ProcessCount,
    int PrimaryProcessId,
    ulong Bytes,
    double PercentOfTotal,
    string DetailSummary,
    string? ExecutablePath = null);

/// <summary>
/// Fast, low-allocation Windows process memory snapshot reader using Toolhelp32 +
/// K32GetProcessMemoryInfo. Strictly read-only: skips inaccessible protected
/// processes cleanly without throwing or fabricating values.
/// </summary>
public static class ProcessMemoryRankingService
{
    private const uint Th32csSnapProcess = 0x00000002;
    private const uint ProcessQueryLimitedInformation = 0x00001000;
    private static readonly IntPtr InvalidHandleValue = new(-1);

    public static IReadOnlyList<RankedMemoryProcess> CaptureTop(
        ulong totalPhysicalBytes,
        int topCount,
        bool groupByName,
        bool usePrivateBytes)
    {
        if (!OperatingSystem.IsWindows())
        {
            return Array.Empty<RankedMemoryProcess>();
        }

        var samples = EnumerateWindowsProcessMemory();
        var ranked = RankSnapshots(samples, totalPhysicalBytes, topCount, groupByName, usePrivateBytes);
        if (ranked.Count == 0)
        {
            return ranked;
        }

        // Resolve executable paths strictly for the winning Top N entries.
        var enriched = new RankedMemoryProcess[ranked.Count];
        for (var i = 0; i < ranked.Count; i++)
        {
            var item = ranked[i];
            enriched[i] = item with { ExecutablePath = TryGetProcessExecutablePath((uint)item.PrimaryProcessId) };
        }

        return enriched;
    }

    public static IReadOnlyList<RankedMemoryProcess> RankSnapshots(
        IReadOnlyList<RawProcessMemorySample> samples,
        ulong totalPhysicalBytes,
        int topCount,
        bool groupByName,
        bool usePrivateBytes)
    {
        if (samples.Count == 0 || topCount <= 0)
        {
            return Array.Empty<RankedMemoryProcess>();
        }

        var limit = Math.Clamp(topCount, 1, 20);
        var denominator = totalPhysicalBytes > 0 ? (double)totalPhysicalBytes : 0d;

        if (groupByName)
        {
            var grouped = samples
                .Select(s => (Sample: s, Bytes: usePrivateBytes ? s.PrivateBytes : s.WorkingSetBytes))
                .Where(static x => x.Bytes > 0 && !string.IsNullOrWhiteSpace(x.Sample.Name))
                .GroupBy(static x => x.Sample.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g =>
                {
                    var ordered = g.OrderByDescending(static x => x.Bytes).ToArray();
                    var totalBytes = ordered.Aggregate(0UL, static (acc, item) => unchecked(acc + item.Bytes));
                    var count = ordered.Length;
                    var primary = ordered[0].Sample;
                    var displayName = count > 1 ? $"{primary.Name} ({count})" : primary.Name;
                    var topPidList = string.Join(", ", ordered.Take(3).Select(x =>
                        $"PID {x.Sample.ProcessId}: {FormatCompactBytes(x.Bytes)}"));
                    var percent = denominator > 0d ? Math.Clamp(totalBytes / denominator * 100d, 0d, 100d) : 0d;
                    return (
                        DisplayName: displayName,
                        ProcessName: primary.Name,
                        Count: count,
                        PrimaryPid: primary.ProcessId,
                        Bytes: totalBytes,
                        Percent: percent,
                        Detail: count > 1 ? $"{count} procs · {topPidList}" : topPidList);
                })
                .OrderByDescending(static x => x.Bytes)
                .Take(limit)
                .ToArray();

            var result = new RankedMemoryProcess[grouped.Length];
            for (var i = 0; i < grouped.Length; i++)
            {
                var item = grouped[i];
                result[i] = new RankedMemoryProcess(
                    i + 1,
                    item.DisplayName,
                    item.ProcessName,
                    item.Count,
                    item.PrimaryPid,
                    item.Bytes,
                    item.Percent,
                    item.Detail);
            }

            return result;
        }
        else
        {
            var ordered = samples
                .Select(s => (Sample: s, Bytes: usePrivateBytes ? s.PrivateBytes : s.WorkingSetBytes))
                .Where(static x => x.Bytes > 0 && !string.IsNullOrWhiteSpace(x.Sample.Name))
                .OrderByDescending(static x => x.Bytes)
                .Take(limit)
                .ToArray();

            var result = new RankedMemoryProcess[ordered.Length];
            for (var i = 0; i < ordered.Length; i++)
            {
                var item = ordered[i];
                var percent = denominator > 0d ? Math.Clamp(item.Bytes / denominator * 100d, 0d, 100d) : 0d;
                result[i] = new RankedMemoryProcess(
                    i + 1,
                    item.Sample.Name,
                    item.Sample.Name,
                    1,
                    item.Sample.ProcessId,
                    item.Bytes,
                    percent,
                    $"PID {item.Sample.ProcessId}: {FormatCompactBytes(item.Bytes)}");
            }

            return result;
        }
    }

    public static string FormatCompactBytes(ulong bytes)
    {
        const double GiB = 1024d * 1024d * 1024d;
        const double MiB = 1024d * 1024d;
        if (bytes >= (ulong)GiB)
        {
            return (bytes / GiB).ToString("0.0", CultureInfo.InvariantCulture) + " GiB";
        }

        if (bytes >= (ulong)MiB)
        {
            return (bytes / MiB).ToString("0", CultureInfo.InvariantCulture) + " MiB";
        }

        return (bytes / 1024d).ToString("0", CultureInfo.InvariantCulture) + " KiB";
    }

    private static List<RawProcessMemorySample> EnumerateWindowsProcessMemory()
    {
        var results = new List<RawProcessMemorySample>(192);
        var snapshot = CreateToolhelp32Snapshot(Th32csSnapProcess, 0);
        if (snapshot == IntPtr.Zero || snapshot == InvalidHandleValue)
        {
            return results;
        }

        try
        {
            var entry = new ProcessEntry32W
            {
                dwSize = (uint)Marshal.SizeOf<ProcessEntry32W>(),
            };
            if (!Process32FirstW(snapshot, ref entry))
            {
                return results;
            }

            do
            {
                var pid = (int)entry.th32ProcessID;
                if (pid <= 4)
                {
                    continue;
                }

                var name = TrimExecutableExtension(entry.szExeFile);
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                var processHandle = OpenProcess(ProcessQueryLimitedInformation, false, entry.th32ProcessID);
                if (processHandle == IntPtr.Zero)
                {
                    continue;
                }

                try
                {
                    var counters = new ProcessMemoryCountersEx
                    {
                        cb = (uint)Marshal.SizeOf<ProcessMemoryCountersEx>(),
                    };
                    if (K32GetProcessMemoryInfo(processHandle, out counters, counters.cb))
                    {
                        results.Add(new RawProcessMemorySample(
                            pid,
                            name,
                            counters.WorkingSetSize.ToUInt64(),
                            counters.PrivateUsage.ToUInt64()));
                    }
                }
                finally
                {
                    CloseHandle(processHandle);
                }
            }
            while (Process32NextW(snapshot, ref entry));
        }
        finally
        {
            CloseHandle(snapshot);
        }

        return results;
    }

    private static string TrimExecutableExtension(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        return raw.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? raw[..^4]
            : raw;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32W
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessMemoryCountersEx
    {
        public uint cb;
        public uint PageFaultCount;
        public UIntPtr PeakWorkingSetSize;
        public UIntPtr WorkingSetSize;
        public UIntPtr QuotaPeakPagedPoolUsage;
        public UIntPtr QuotaPagedPoolUsage;
        public UIntPtr QuotaPeakNonPagedPoolUsage;
        public UIntPtr QuotaNonPagedPoolUsage;
        public UIntPtr PagefileUsage;
        public UIntPtr PeakPagefileUsage;
        public UIntPtr PrivateUsage;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32FirstW(IntPtr hSnapshot, ref ProcessEntry32W lppe);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32NextW(IntPtr hSnapshot, ref ProcessEntry32W lppe);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool K32GetProcessMemoryInfo(IntPtr hProcess, out ProcessMemoryCountersEx ppsmemCounters, uint cb);

    private static string? TryGetProcessExecutablePath(uint processId)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var buffer = new char[1024];
            var size = (uint)buffer.Length;
            return QueryFullProcessImageNameW(handle, 0, buffer, ref size) && size > 0
                ? new string(buffer, 0, (int)size)
                : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(
        IntPtr hProcess,
        uint dwFlags,
        [Out] char[] lpExeName,
        ref uint lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);
}
