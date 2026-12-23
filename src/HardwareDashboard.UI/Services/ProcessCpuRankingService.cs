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
    private const uint Th32csSnapProcess = 0x00000002;
    private const uint ProcessQueryLimitedInformation = 0x00001000;
    private static readonly IntPtr InvalidHandleValue = new(-1);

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
        if (!OperatingSystem.IsWindows() || topCount <= 0)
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

        var current = EnumerateProcessCpuTimes();

        lock (_gate)
        {
            var elapsedSeconds = _previousTimestampTicks > 0
                ? (double)(nowTicks - _previousTimestampTicks) / Stopwatch.Frequency
                : 0d;

            if (elapsedSeconds is >= 0.15d and <= 15d && _previous.Count > 0)
            {
                var logicalCores = Math.Max(1, Environment.ProcessorCount);
                // 1 FILETIME tick = 100 ns = 1e-7 s
                var totalCapacityTicks = elapsedSeconds * 10_000_000d * logicalCores;
                foreach (var (pid, info) in current)
                {
                    if (pid == 0) continue; // Skip System Idle Process
                    if (_previous.TryGetValue(pid, out var prev) &&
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

            _previous = current;
            _previousTimestampTicks = nowTicks;
        }

        var ranked = RankDeltas(deltas, topCount, groupByName);
        if (ranked.Count == 0)
        {
            return Array.Empty<RankedCpuProcess>();
        }

        var enriched = new RankedCpuProcess[ranked.Count];
        for (var i = 0; i < ranked.Count; i++)
        {
            var item = ranked[i];
            enriched[i] = item with { ExecutablePath = TryGetProcessExecutablePath((uint)item.PrimaryProcessId) };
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

    private static Dictionary<int, (ulong TotalTicks, string Name)> EnumerateProcessCpuTimes()
    {
        var map = new Dictionary<int, (ulong, string)>(256);
        var snapshot = CreateToolhelp32Snapshot(Th32csSnapProcess, 0);
        if (snapshot == InvalidHandleValue || snapshot == IntPtr.Zero)
        {
            return map;
        }

        try
        {
            var entry = new ProcessEntry32W { Size = (uint)Marshal.SizeOf<ProcessEntry32W>() };
            if (!Process32FirstW(snapshot, ref entry))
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

                var proc = OpenProcess(ProcessQueryLimitedInformation, false, entry.ProcessId);
                if (proc == IntPtr.Zero)
                {
                    continue;
                }

                try
                {
                    if (GetProcessTimes(proc, out _, out _, out var kernel, out var user))
                    {
                        var total = unchecked(kernel.ToUInt64() + user.ToUInt64());
                        var name = NormalizeName(entry.ExeFile);
                        if (name.Length > 0)
                        {
                            map[pid] = (total, name);
                        }
                    }
                }
                finally
                {
                    _ = CloseHandle(proc);
                }
            }
            while (Process32NextW(snapshot, ref entry));
        }
        finally
        {
            _ = CloseHandle(snapshot);
        }

        return map;
    }

    private static string NormalizeName(string? exeFile)
    {
        if (string.IsNullOrWhiteSpace(exeFile))
        {
            return string.Empty;
        }

        var trimmed = exeFile.Trim();
        return trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^4]
            : trimmed;
    }

    private static string? TryGetProcessExecutablePath(uint processId)
    {
        if (processId == 0)
        {
            return null;
        }

        var proc = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (proc == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var buffer = new char[1024];
            var size = (uint)buffer.Length;
            if (QueryFullProcessImageNameW(proc, 0, buffer, ref size) && size > 0)
            {
                return new string(buffer, 0, (int)size);
            }
        }
        finally
        {
            _ = CloseHandle(proc);
        }

        return null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint LowDateTime;
        public uint HighDateTime;

        public ulong ToUInt64() => ((ulong)HighDateTime << 32) | LowDateTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32W
    {
        public uint Size;
        public uint Usage;
        public uint ProcessId;
        public IntPtr DefaultHeapId;
        public uint ModuleId;
        public uint Threads;
        public uint ParentProcessId;
        public int PriorityClassBase;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string ExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32FirstW(IntPtr snapshot, ref ProcessEntry32W entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32NextW(IntPtr snapshot, ref ProcessEntry32W entry);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessTimes(IntPtr process, out FileTime creation, out FileTime exit, out FileTime kernel, out FileTime user);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, [Out] char[] exeName, ref uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
