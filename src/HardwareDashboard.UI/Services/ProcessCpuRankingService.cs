// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace HardwareDashboard.UI.Services;

public sealed record RankedCpuProcess(
    int Rank,
    string DisplayName,
    string ProcessName,
    int ProcessCount,
    int PrimaryProcessId,
    double CpuPercent,
    string DetailSummary,
    string? ExecutablePath = null);

/// <summary>
/// Strictly read-only, low-allocation Windows per-process CPU% sampler using
/// Toolhelp32 + GetProcessTimes delta. Safe against protected processes and
/// first-sample warmup (returns empty/zero delta cleanly without fabricating).
/// </summary>
public sealed class ProcessCpuRankingService
{
    private readonly object _gate = new();
    private Dictionary<int, (ulong TotalTicks, string Name)> _previous = new();
    private long _previousTimestampTicks;
    private IReadOnlyList<RankedCpuProcess> _lastRanked = Array.Empty<RankedCpuProcess>();

    public bool HasBaseline
    {
        get
        {
            lock (_gate)
            {
                return _previous.Count > 0 && _previousTimestampTicks > 0;
            }
        }
    }

    public IReadOnlyList<RankedCpuProcess> CaptureTop(int topCount, bool groupByName)
    {
        if ((!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux()) || topCount <= 0)
        {
            return Array.Empty<RankedCpuProcess>();
        }

        var nowTicks = Stopwatch.GetTimestamp();
        List<(int Pid, string Name, double Percent)> deltas = [];

        lock (_gate)
        {
            var elapsedSeconds = _previousTimestampTicks > 0
                ? (double)(nowTicks - _previousTimestampTicks) / Stopwatch.Frequency
                : 0d;

            // Rapid re-poll (e.g. click + timer sync in the same frame): keep the
            // baseline intact and return the cached ranking instead of resetting to 0.
            if (_previous.Count > 0 && elapsedSeconds is >= 0d and < 0.15d)
            {
                return _lastRanked;
            }
        }

        var isLinux = OperatingSystem.IsLinux();
        var usedNative = false;
        var current = TryEnumerateNativeProcessCpuTimes(out var nativeMap)
            ? (usedNative = true, nativeMap).nativeMap
            : isLinux
                ? LinuxProcessSnapshotHelper.EnumerateCpuTimes()
                : EnumerateProcessCpuTimes();

        lock (_gate)
        {
            var elapsedSeconds = _previousTimestampTicks > 0
                ? (double)(nowTicks - _previousTimestampTicks) / Stopwatch.Frequency
                : 0d;

            if (elapsedSeconds is >= 0.15d and <= 15d && _previous.Count > 0)
            {
                var logicalCores = Math.Max(1, Environment.ProcessorCount);
                // Native C++20 ABI v3 normalizes cpu_time_100ns to 100-ns ticks (1e7/s) on both Windows and Linux.
                var ticksPerSecond = (!usedNative && isLinux)
                    ? (double)LinuxProcessSnapshotHelper.ClockTicksPerSecond
                    : 10_000_000d;
                var totalCapacityTicks = elapsedSeconds * ticksPerSecond * logicalCores;
                foreach (var (pid, info) in current)
                {
                    if (pid == 0) continue; // Skip System Idle Process
                    if (_previous.TryGetValue(pid, out var prev) &&
                        string.Equals(prev.Name, info.Name, StringComparison.OrdinalIgnoreCase) &&
                        info.TotalTicks >= prev.TotalTicks)
                    {
                        var deltaTicks = info.TotalTicks - prev.TotalTicks;
                        var percent = deltaTicks / totalCapacityTicks * 100d;
                        if (percent >= 0.05d && double.IsFinite(percent))
                        {
                            deltas.Add((pid, info.Name, Math.Min(100d, percent)));
                        }
                    }
                }
            }

            if (nowTicks > _previousTimestampTicks)
            {
                _previous = current;
                _previousTimestampTicks = nowTicks;
            }
        }

        var ranked = RankDeltas(deltas, topCount, groupByName);
        if (ranked.Count == 0)
        {
            lock (_gate)
            {
                _lastRanked = Array.Empty<RankedCpuProcess>();
            }
            return Array.Empty<RankedCpuProcess>();
        }

        var enriched = new RankedCpuProcess[ranked.Count];
        for (var i = 0; i < ranked.Count; i++)
        {
            var item = ranked[i];
            var exePath = isLinux
                ? LinuxProcessSnapshotHelper.TryGetExecutablePath(item.PrimaryProcessId)
                : Win32ProcessSnapshotHelper.TryGetProcessExecutablePath((uint)item.PrimaryProcessId);
            enriched[i] = item with { ExecutablePath = exePath };
        }

        lock (_gate)
        {
            _lastRanked = enriched;
        }

        return enriched;
    }

    public static IReadOnlyList<RankedCpuProcess> RankDeltas(
        IReadOnlyList<(int Pid, string Name, double Percent)> deltas,
        int topCount,
        bool groupByName)
    {
        if (deltas.Count == 0 || topCount <= 0)
        {
            return Array.Empty<RankedCpuProcess>();
        }

        var limit = Math.Clamp(topCount, 1, 20);
        if (groupByName)
        {
            var grouped = deltas
                .Where(static x => x.Percent > 0d && !string.IsNullOrWhiteSpace(x.Name))
                .GroupBy(static x => x.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g =>
                {
                    var ordered = g.OrderByDescending(static x => x.Percent).ToArray();
                    var totalPct = Math.Min(100d, ordered.Sum(static x => x.Percent));
                    var count = ordered.Length;
                    var primary = ordered[0];
                    var displayName = count > 1 ? $"{primary.Name} ({count})" : primary.Name;
                    var detail = string.Join(", ", ordered.Take(3).Select(x =>
                        $"PID {x.Pid}: {x.Percent.ToString("0.0", CultureInfo.InvariantCulture)}%"));
                    return (displayName, primary.Name, count, primary.Pid, totalPct, detail);
                })
                .OrderByDescending(static x => x.totalPct)
                .Take(limit)
                .ToArray();

            var result = new RankedCpuProcess[grouped.Length];
            for (var i = 0; i < grouped.Length; i++)
            {
                var item = grouped[i];
                result[i] = new RankedCpuProcess(
                    i + 1,
                    item.displayName,
                    item.Name,
                    item.count,
                    item.Pid,
                    item.totalPct,
                    item.count > 1 ? $"{item.Name} ({item.count}) · {item.detail}" : $"{item.Name} · PID {item.Pid}");
            }
            return result;
        }
        else
        {
            var ordered = deltas
                .Where(static x => x.Percent > 0d && !string.IsNullOrWhiteSpace(x.Name))
                .OrderByDescending(static x => x.Percent)
                .Take(limit)
                .ToArray();

            var result = new RankedCpuProcess[ordered.Length];
            for (var i = 0; i < ordered.Length; i++)
            {
                var item = ordered[i];
                result[i] = new RankedCpuProcess(
                    i + 1,
                    item.Name,
                    item.Name,
                    1,
                    item.Pid,
                    item.Percent,
                    $"{item.Name} · PID {item.Pid}");
            }
            return result;
        }
    }

    public static bool OpenFolderSelectingFile(string? executablePath)
    {
        if (OperatingSystem.IsLinux())
        {
            return LinuxProcessSnapshotHelper.OpenFolderSelectingFile(executablePath);
        }

        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(executablePath))
        {
            return false;
        }

        try
        {
            var fullPath = Path.GetFullPath(executablePath);
            if (File.Exists(fullPath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{fullPath}\"")
                {
                    UseShellExecute = true,
                });
                return true;
            }

            var dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"")
                {
                    UseShellExecute = true,
                });
                return true;
            }
        }
        catch
        {
            // Keep UI responsive if shell launch fails.
        }

        return false;
    }

    public static void OpenTaskManager()
    {
        if (OperatingSystem.IsLinux())
        {
            LinuxProcessSnapshotHelper.OpenSystemMonitor();
            return;
        }

        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true });
        }
        catch
        {
            // Ignore shell launch failures.
        }
    }

    private static bool TryEnumerateNativeProcessCpuTimes(out Dictionary<int, (ulong TotalTicks, string Name)> map)
    {
        map = new Dictionary<int, (ulong, string)>();
        var entries = HardwareDashboard.Application.Native.TuringNativeInterop.TryReadTopProcesses(
            1024,
            HardwareDashboard.Application.Native.TiNativeConstants.ProcSortCpuTime);
        if (entries is not { Length: > 0 })
        {
            return false;
        }

        map = new Dictionary<int, (ulong, string)>(entries.Length);
        foreach (var entry in entries)
        {
            var pid = (int)entry.Pid;
            if (pid <= 0) continue;
            var rawName = entry.GetName();
            var name = OperatingSystem.IsWindows()
                ? Win32ProcessSnapshotHelper.NormalizeExecutableName(rawName)
                : rawName.Trim();
            if (name.Length > 0)
            {
                map[pid] = (entry.CpuTime100Ns, name);
            }
        }

        return map.Count > 0;
    }

    private static Dictionary<int, (ulong TotalTicks, string Name)> EnumerateProcessCpuTimes()
    {
        var map = new Dictionary<int, (ulong, string)>(256);
        var snapshot = Win32ProcessSnapshotHelper.CreateToolhelp32Snapshot(Win32ProcessSnapshotHelper.Th32csSnapProcess, 0);
        if (snapshot == Win32ProcessSnapshotHelper.InvalidHandleValue || snapshot == IntPtr.Zero)
        {
            return map;
        }

        try
        {
            var entry = new Win32ProcessSnapshotHelper.ProcessEntry32W
            {
                Size = (uint)Marshal.SizeOf<Win32ProcessSnapshotHelper.ProcessEntry32W>(),
            };
            if (!Win32ProcessSnapshotHelper.Process32FirstW(snapshot, ref entry))
            {
                return map;
            }

            do
            {
                var pid = (int)entry.ProcessId;
                if (pid <= 0)
                {
                    continue;
                }

                var proc = Win32ProcessSnapshotHelper.OpenProcess(
                    Win32ProcessSnapshotHelper.ProcessQueryLimitedInformation,
                    false,
                    entry.ProcessId);
                if (proc == IntPtr.Zero)
                {
                    continue;
                }

                try
                {
                    if (GetProcessTimes(proc, out _, out _, out var kernel, out var user))
                    {
                        var total = unchecked(kernel.ToUInt64() + user.ToUInt64());
                        var name = Win32ProcessSnapshotHelper.NormalizeExecutableName(entry.ExeFile);
                        if (name.Length > 0)
                        {
                            map[pid] = (total, name);
                        }
                    }
                }
                finally
                {
                    _ = Win32ProcessSnapshotHelper.CloseHandle(proc);
                }
            }
            while (Win32ProcessSnapshotHelper.Process32NextW(snapshot, ref entry));
        }
        finally
        {
            _ = Win32ProcessSnapshotHelper.CloseHandle(snapshot);
        }

        return map;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint LowDateTime;
        public uint HighDateTime;

        public ulong ToUInt64() => ((ulong)HighDateTime << 32) | LowDateTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessTimes(IntPtr process, out FileTime creation, out FileTime exit, out FileTime kernel, out FileTime user);
}
