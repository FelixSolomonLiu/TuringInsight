// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace HardwareDashboard.Application.Linux;

/// <summary>
/// Read-only Linux physical-disk throughput, activity %, response latency, and queue depth
/// sampler backed by /proc/diskstats. Filters loop, ram, zram, and partition entries.
/// </summary>
internal sealed class LinuxStorageTelemetryProbe : IStorageTelemetryProbe
{
    private const double SectorSizeBytes = 512d;
    private readonly string _procRoot;
    private readonly object _gate = new();
    private Dictionary<string, DiskStatRow> _previous = new(StringComparer.Ordinal);
    private long _previousTimestampTicks;

    public LinuxStorageTelemetryProbe(string procRoot = "/proc")
    {
        _procRoot = string.IsNullOrWhiteSpace(procRoot) ? "/proc" : procRoot;
    }

    public StorageTelemetryProbeResult Capture() => CaptureAtTimestamp(Stopwatch.GetTimestamp());

    public StorageTelemetryProbeResult CaptureAtTimestamp(long nowTicks)
    {
        var rows = ParseDiskStats(LinuxTelemetryFiles.ReadAllLinesSafe(Path.Combine(_procRoot, "diskstats")));
        if (rows.Count == 0)
        {
            return new StorageTelemetryProbeResult(null, null, null, "No physical block devices found in /proc/diskstats.");
        }

        lock (_gate)
        {
            var prev = _previous;
            var prevTicks = _previousTimestampTicks;
            _previous = rows;
            _previousTimestampTicks = nowTicks;

            if (prev.Count == 0 || prevTicks <= 0 || nowTicks <= prevTicks)
            {
                return new StorageTelemetryProbeResult(null, null, null, "Waiting for a second /proc/diskstats sample.", ScopeName: "physical-disks");
            }

            var elapsedSec = (double)(nowTicks - prevTicks) / Stopwatch.Frequency;
            var elapsedMs = elapsedSec * 1_000d;
            if (elapsedSec is < 0.05d or > 60d)
            {
                return new StorageTelemetryProbeResult(null, null, null, "Waiting for a fresh /proc/diskstats interval.", ScopeName: "physical-disks");
            }

            double readBytesPerSec = 0;
            double writeBytesPerSec = 0;
            double maxActivity = 0;
            double totalIosDelta = 0;
            double totalIoTimeMsDelta = 0;
            double totalQueue = 0;

            foreach (var (name, now) in rows)
            {
                totalQueue += now.InFlight;
                if (!prev.TryGetValue(name, out var old)) continue;
                if (now.ReadSectors >= old.ReadSectors)
                {
                    readBytesPerSec += (now.ReadSectors - old.ReadSectors) * SectorSizeBytes / elapsedSec;
                }

                if (now.WriteSectors >= old.WriteSectors)
                {
                    writeBytesPerSec += (now.WriteSectors - old.WriteSectors) * SectorSizeBytes / elapsedSec;
                }

                if (now.IoTicksMs >= old.IoTicksMs)
                {
                    var act = (now.IoTicksMs - old.IoTicksMs) / elapsedMs * 100d;
                    maxActivity = Math.Max(maxActivity, Math.Clamp(act, 0d, 100d));
                }

                var dReads = now.ReadsCompleted >= old.ReadsCompleted ? now.ReadsCompleted - old.ReadsCompleted : 0UL;
                var dWrites = now.WritesCompleted >= old.WritesCompleted ? now.WritesCompleted - old.WritesCompleted : 0UL;
                var dReadMs = now.ReadTimeMs >= old.ReadTimeMs ? now.ReadTimeMs - old.ReadTimeMs : 0UL;
                var dWriteMs = now.WriteTimeMs >= old.WriteTimeMs ? now.WriteTimeMs - old.WriteTimeMs : 0UL;
                totalIosDelta += dReads + dWrites;
                totalIoTimeMsDelta += dReadMs + dWriteMs;
            }

            double? avgRespMs = totalIosDelta > 0 ? totalIoTimeMsDelta / totalIosDelta : 0d;
            return new StorageTelemetryProbeResult(
                ActivityPercent: maxActivity,
                ReadBytesPerSecond: readBytesPerSec,
                WriteBytesPerSecond: writeBytesPerSec,
                Diagnostic: $"/proc/diskstats ({rows.Count} physical disk(s))",
                AverageResponseMilliseconds: avgRespMs,
                CurrentQueueLength: totalQueue,
                ScopeName: $"{rows.Count} disk(s)");
        }
    }

    public static bool IsPhysicalDiskName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        // Include whole NVMe namespaces (nvme0n1), SATA/SCSI whole disks (sda), virtio (vda), eMMC (mmcblk0).
        return Regex.IsMatch(name, @"^(nvme\d+n\d+|sd[a-z]+|vd[a-z]+|hd[a-z]+|mmcblk\d+)$", RegexOptions.CultureInvariant);
    }

    private static Dictionary<string, DiskStatRow> ParseDiskStats(IEnumerable<string> lines)
    {
        var map = new Dictionary<string, DiskStatRow>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 14) continue;
            var name = parts[2];
            if (!IsPhysicalDiskName(name)) continue;

            if (TryU64(parts[3], out var readsCompleted) &&
                TryU64(parts[5], out var readSectors) &&
                TryU64(parts[6], out var readTimeMs) &&
                TryU64(parts[7], out var writesCompleted) &&
                TryU64(parts[9], out var writeSectors) &&
                TryU64(parts[10], out var writeTimeMs) &&
                TryU64(parts[11], out var inFlight) &&
                TryU64(parts[12], out var ioTicksMs))
            {
                map[name] = new DiskStatRow(readsCompleted, readSectors, readTimeMs, writesCompleted, writeSectors, writeTimeMs, inFlight, ioTicksMs);
            }
        }

        return map;
    }

    private static bool TryU64(string text, out ulong value) =>
        ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

    private readonly record struct DiskStatRow(
        ulong ReadsCompleted,
        ulong ReadSectors,
        ulong ReadTimeMs,
        ulong WritesCompleted,
        ulong WriteSectors,
        ulong WriteTimeMs,
        ulong InFlight,
        ulong IoTicksMs);
}
