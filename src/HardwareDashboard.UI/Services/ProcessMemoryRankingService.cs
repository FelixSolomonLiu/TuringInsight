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
    public static IReadOnlyList<RankedMemoryProcess> CaptureTop(
        ulong totalPhysicalBytes,
        int topCount,
        bool groupByName,
        bool usePrivateBytes)
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
        {
            return Array.Empty<RankedMemoryProcess>();
        }

        var isLinux = OperatingSystem.IsLinux();
        IReadOnlyList<RawProcessMemorySample> samples;
        var sortMode = usePrivateBytes
            ? HardwareDashboard.Application.Native.TiNativeConstants.ProcSortPrivateBytes
            : HardwareDashboard.Application.Native.TiNativeConstants.ProcSortWorkingSet;
        var fetchCount = groupByName ? 1024 : Math.Clamp(topCount * 2, 32, 256);
        if (HardwareDashboard.Application.Native.TuringNativeInterop.IsAvailable &&
            HardwareDashboard.Application.Native.TuringNativeInterop.TryReadTopProcesses(fetchCount, sortMode) is { Length: > 0 } nativeEntries)
        {
            var nativeList = new List<RawProcessMemorySample>(nativeEntries.Length);
            for (var i = 0; i < nativeEntries.Length; i++)
            {
                var entry = nativeEntries[i];
                var pid = unchecked((int)entry.Pid);
                if (pid <= 4) continue;
                var rawName = entry.GetName();
                var name = isLinux ? rawName.Trim() : Win32ProcessSnapshotHelper.NormalizeExecutableName(rawName);
                if (name.Length == 0) continue;
                nativeList.Add(new RawProcessMemorySample(
                    pid,
                    name,
                    entry.WorkingSetBytes,
                    entry.PrivateBytes > 0 ? entry.PrivateBytes : entry.WorkingSetBytes));
            }
            samples = nativeList;
        }
        else
        {
            samples = isLinux
                ? LinuxProcessSnapshotHelper.EnumerateMemorySamples()
                : EnumerateWindowsProcessMemory();
        }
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
            var exePath = isLinux
                ? LinuxProcessSnapshotHelper.TryGetExecutablePath(item.PrimaryProcessId)
                : Win32ProcessSnapshotHelper.TryGetProcessExecutablePath((uint)item.PrimaryProcessId);
            enriched[i] = item with { ExecutablePath = exePath };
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
        var snapshot = Win32ProcessSnapshotHelper.CreateToolhelp32Snapshot(Win32ProcessSnapshotHelper.Th32csSnapProcess, 0);
        if (snapshot == IntPtr.Zero || snapshot == Win32ProcessSnapshotHelper.InvalidHandleValue)
        {
            return results;
        }

        try
        {
            var entry = new Win32ProcessSnapshotHelper.ProcessEntry32W
            {
                Size = (uint)Marshal.SizeOf<Win32ProcessSnapshotHelper.ProcessEntry32W>(),
            };
            if (!Win32ProcessSnapshotHelper.Process32FirstW(snapshot, ref entry))
            {
                return results;
            }

            do
            {
                var pid = (int)entry.ProcessId;
                if (pid <= 4)
                {
                    continue;
                }

                var name = Win32ProcessSnapshotHelper.NormalizeExecutableName(entry.ExeFile);
                if (name.Length == 0)
                {
                    continue;
                }

                var processHandle = Win32ProcessSnapshotHelper.OpenProcess(
                    Win32ProcessSnapshotHelper.ProcessQueryLimitedInformation,
                    false,
                    entry.ProcessId);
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
                    _ = Win32ProcessSnapshotHelper.CloseHandle(processHandle);
                }
            }
            while (Win32ProcessSnapshotHelper.Process32NextW(snapshot, ref entry));
        }
        finally
        {
            _ = Win32ProcessSnapshotHelper.CloseHandle(snapshot);
        }

        return results;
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
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool K32GetProcessMemoryInfo(IntPtr hProcess, out ProcessMemoryCountersEx ppsmemCounters, uint cb);
}
