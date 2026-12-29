// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Globalization;
using HardwareDashboard.Application.Native;

namespace HardwareDashboard.UI.Services;

public sealed record RankedDiskIoProcess(
    int Rank,
    string DisplayName,
    string ProcessName,
    int ProcessCount,
    int PrimaryProcessId,
    double TotalBytesPerSecond,
    double ReadBytesPerSecond,
    double WriteBytesPerSecond,
    string DetailSummary,
    string? ExecutablePath = null);

/// <summary>
/// Zero-handle per-process Disk I/O (Read + Write bytes/s) delta sampler backed by
/// C++20 `ti_read_top_processes` (`NtQuerySystemInformation` IO_COUNTERS on Windows,
/// `/proc/&lt;pid&gt;/io` on Linux). Opens zero per-process handles during enumeration.
/// </summary>
public sealed class ProcessDiskIoRankingService
{
    private readonly object _gate = new();
    private Dictionary<int, (ulong ReadBytes, ulong WriteBytes, string Name)> _previous = new();
    private long _previousTimestampTicks;
    private IReadOnlyList<RankedDiskIoProcess> _lastRanked = Array.Empty<RankedDiskIoProcess>();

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

    public IReadOnlyList<RankedDiskIoProcess> CaptureTop(int topCount, bool groupByName)
    {
        if ((!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux()) || topCount <= 0)
        {
            return Array.Empty<RankedDiskIoProcess>();
        }

        var nowTicks = Stopwatch.GetTimestamp();
        lock (_gate)
        {
            var quickElapsed = _previousTimestampTicks > 0
                ? (double)(nowTicks - _previousTimestampTicks) / Stopwatch.Frequency
                : 0d;
            if (_previous.Count > 0 && quickElapsed is >= 0d and < 0.15d)
            {
                return _lastRanked;
            }
        }

        var entries = TuringNativeInterop.TryReadTopProcesses(1024, TiNativeConstants.ProcSortIoBytes);
        if (entries is not { Length: > 0 })
        {
            return Array.Empty<RankedDiskIoProcess>();
        }

        var isWin = OperatingSystem.IsWindows();
        var current = new Dictionary<int, (ulong ReadBytes, ulong WriteBytes, string Name)>(entries.Length);
        foreach (var entry in entries)
        {
            var pid = (int)entry.Pid;
            if (pid <= 0) continue;
            var rawName = entry.GetName();
            var name = isWin ? Win32ProcessSnapshotHelper.NormalizeExecutableName(rawName) : rawName.Trim();
            if (name.Length > 0)
            {
                current[pid] = (entry.IoReadBytes, entry.IoWriteBytes, name);
            }
        }

        List<(int Pid, string Name, double ReadBps, double WriteBps)> deltas = [];
        lock (_gate)
        {
            var elapsedSeconds = _previousTimestampTicks > 0
                ? (double)(nowTicks - _previousTimestampTicks) / Stopwatch.Frequency
                : 0d;

            if (elapsedSeconds is >= 0.15d and <= 15d && _previous.Count > 0)
            {
                foreach (var (pid, info) in current)
                {
                    if (_previous.TryGetValue(pid, out var prev) &&
                        string.Equals(prev.Name, info.Name, StringComparison.OrdinalIgnoreCase) &&
                        info.ReadBytes >= prev.ReadBytes &&
                        info.WriteBytes >= prev.WriteBytes)
                    {
                        var readRate = (info.ReadBytes - prev.ReadBytes) / elapsedSeconds;
                        var writeRate = (info.WriteBytes - prev.WriteBytes) / elapsedSeconds;
                        if (double.IsFinite(readRate) && double.IsFinite(writeRate) && (readRate + writeRate) >= 512d)
                        {
                            deltas.Add((pid, info.Name, readRate, writeRate));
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
                _lastRanked = Array.Empty<RankedDiskIoProcess>();
            }
            return Array.Empty<RankedDiskIoProcess>();
        }

        var isLinux = OperatingSystem.IsLinux();
        var enriched = new RankedDiskIoProcess[ranked.Count];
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

    public static IReadOnlyList<RankedDiskIoProcess> RankDeltas(
        IReadOnlyList<(int Pid, string Name, double ReadBps, double WriteBps)> deltas,
        int topCount,
        bool groupByName)
    {
        if (deltas.Count == 0 || topCount <= 0)
        {
            return Array.Empty<RankedDiskIoProcess>();
        }

        var limit = Math.Clamp(topCount, 1, 20);
        if (groupByName)
        {
            var grouped = deltas
                .Where(static x => (x.ReadBps + x.WriteBps) > 0d && !string.IsNullOrWhiteSpace(x.Name))
                .GroupBy(static x => x.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g =>
                {
                    var ordered = g.OrderByDescending(static x => x.ReadBps + x.WriteBps).ToArray();
                    var readSum = ordered.Sum(static x => x.ReadBps);
                    var writeSum = ordered.Sum(static x => x.WriteBps);
                    var totalSum = readSum + writeSum;
                    var count = ordered.Length;
                    var primary = ordered[0];
                    var displayName = count > 1 ? $"{primary.Name} ({count})" : primary.Name;
                    var detail = $"R {FormatCompactRate(readSum)} · W {FormatCompactRate(writeSum)} · PID {primary.Pid}";
                    return (displayName, primary.Name, count, primary.Pid, totalSum, readSum, writeSum, detail);
                })
                .OrderByDescending(static x => x.totalSum)
                .Take(limit)
                .ToArray();

            var result = new RankedDiskIoProcess[grouped.Length];
            for (var i = 0; i < grouped.Length; i++)
            {
                var item = grouped[i];
                result[i] = new RankedDiskIoProcess(
                    i + 1,
                    item.displayName,
                    item.Name,
                    item.count,
                    item.Pid,
                    item.totalSum,
                    item.readSum,
                    item.writeSum,
                    item.detail);
            }
            return result;
        }

        var single = deltas
            .Where(static x => (x.ReadBps + x.WriteBps) > 0d && !string.IsNullOrWhiteSpace(x.Name))
            .OrderByDescending(static x => x.ReadBps + x.WriteBps)
            .Take(limit)
            .ToArray();

        var list = new RankedDiskIoProcess[single.Length];
        for (var i = 0; i < single.Length; i++)
        {
            var item = single[i];
            list[i] = new RankedDiskIoProcess(
                i + 1,
                item.Name,
                item.Name,
                1,
                item.Pid,
                item.ReadBps + item.WriteBps,
                item.ReadBps,
                item.WriteBps,
                $"R {FormatCompactRate(item.ReadBps)} · W {FormatCompactRate(item.WriteBps)} · PID {item.Pid}");
        }
        return list;
    }

    public static string FormatCompactRate(double bytesPerSecond)
    {
        if (!double.IsFinite(bytesPerSecond) || bytesPerSecond <= 0d)
        {
            return "0 KB/s";
        }

        if (bytesPerSecond >= 1024d * 1024d * 1024d)
        {
            return $"{(bytesPerSecond / (1024d * 1024d * 1024d)).ToString("0.0", CultureInfo.InvariantCulture)} GB/s";
        }

        if (bytesPerSecond >= 1024d * 1024d)
        {
            return $"{(bytesPerSecond / (1024d * 1024d)).ToString("0.0", CultureInfo.InvariantCulture)} MB/s";
        }

        return $"{Math.Max(0.1d, bytesPerSecond / 1024d).ToString("0.0", CultureInfo.InvariantCulture)} KB/s";
    }
}
