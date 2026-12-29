// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text.RegularExpressions;

namespace HardwareDashboard.Application.Linux;

/// <summary>
/// Read-only Linux CPU effective clock and per-logical-thread utilization/clock sampler
/// backed by /sys/devices/system/cpu/cpufreq and /proc/stat (with /proc/cpuinfo fallback).
/// </summary>
internal sealed class LinuxProcessorClockTelemetryProbe : IProcessorClockTelemetryProbe
{
    private readonly string _procRoot;
    private readonly string _sysRoot;
    private readonly object _gate = new();
    private Dictionary<int, (ulong Total, ulong Idle)> _prevCoreTimes = new();

    public LinuxProcessorClockTelemetryProbe(string procRoot = "/proc", string sysRoot = "/sys")
    {
        _procRoot = string.IsNullOrWhiteSpace(procRoot) ? "/proc" : procRoot;
        _sysRoot = string.IsNullOrWhiteSpace(sysRoot) ? "/sys" : sysRoot;
    }

    public ProcessorClockProbeResult Capture()
    {
        var clocksByCore = ReadCpufreqMegahertz();
        if (clocksByCore.Count == 0)
        {
            clocksByCore = ReadCpuInfoMegahertz();
        }

        var coreUtilByIndex = ReadPerCoreUtilization();

        var logicalSamples = new List<LogicalProcessorClockSample>();
        var allIndices = clocksByCore.Keys.Union(coreUtilByIndex.Keys).OrderBy(static i => i).ToArray();
        foreach (var index in allIndices)
        {
            // Never fabricate 0% utilization or 0 MHz clock during warm-up or when a node is absent.
            if (!clocksByCore.TryGetValue(index, out var mhz) || !coreUtilByIndex.TryGetValue(index, out var util))
            {
                continue;
            }
            logicalSamples.Add(new LogicalProcessorClockSample(
                $"cpu{index.ToString(CultureInfo.InvariantCulture)}",
                index,
                mhz,
                util));
        }

        double? averageMhz = clocksByCore.Count > 0
            ? clocksByCore.Values.Average()
            : null;
        var diag = averageMhz.HasValue
            ? $"Linux cpufreq/procfs ({clocksByCore.Count} logical CPUs)"
            : "Linux CPU frequency files are unavailable.";

        return new ProcessorClockProbeResult(
            averageMhz,
            diag,
            PackagePowerWatts: null,
            CorePowerWatts: null,
            PerLogicalClocks: logicalSamples.Count > 0 ? logicalSamples : null);
    }

    private Dictionary<int, double> ReadCpufreqMegahertz()
    {
        var result = new Dictionary<int, double>();
        var cpuBase = Path.Combine(_sysRoot, "devices", "system", "cpu");
        foreach (var dir in LinuxTelemetryFiles.EnumerateDirectoriesSafe(cpuBase))
        {
            var match = Regex.Match(Path.GetFileName(dir), @"^cpu(\d+)$", RegexOptions.CultureInvariant);
            if (!match.Success) continue;
            var index = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            var khz = LinuxTelemetryFiles.ReadInt64(Path.Combine(dir, "cpufreq", "scaling_cur_freq"))
                ?? LinuxTelemetryFiles.ReadInt64(Path.Combine(dir, "cpufreq", "cpuinfo_cur_freq"));
            if (khz is > 0)
            {
                result[index] = khz.Value / 1_000d;
            }
        }

        return result;
    }

    private Dictionary<int, double> ReadCpuInfoMegahertz()
    {
        var result = new Dictionary<int, double>();
        var currentProcessor = -1;
        foreach (var line in LinuxTelemetryFiles.ReadAllLinesSafe(Path.Combine(_procRoot, "cpuinfo")))
        {
            var colon = line.IndexOf(':');
            if (colon <= 0) continue;
            var key = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            if (key.Equals("processor", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx))
            {
                currentProcessor = idx;
            }
            else if (currentProcessor >= 0 &&
                     key.Equals("cpu MHz", StringComparison.OrdinalIgnoreCase) &&
                     double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var mhz) &&
                     mhz > 0)
            {
                result[currentProcessor] = mhz;
            }
        }

        return result;
    }

    private Dictionary<int, double> ReadPerCoreUtilization()
    {
        var current = new Dictionary<int, (ulong Total, ulong Idle)>();
        foreach (var line in LinuxTelemetryFiles.ReadAllLinesSafe(Path.Combine(_procRoot, "stat")))
        {
            if (!line.StartsWith("cpu", StringComparison.Ordinal) || line.Length < 5 || !char.IsDigit(line[3]))
            {
                continue;
            }

            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 5) continue;
            if (!int.TryParse(parts[0].AsSpan(3), NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx))
            {
                continue;
            }

            ulong total = 0;
            ulong idle = 0;
            for (var i = 1; i < parts.Length && i <= 8; i++)
            {
                if (!ulong.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)) continue;
                total = unchecked(total + v);
                if (i is 4 or 5) idle = unchecked(idle + v); // idle + iowait
            }

            current[idx] = (total, idle);
        }

        var utilization = new Dictionary<int, double>();
        lock (_gate)
        {
            foreach (var (idx, now) in current)
            {
                if (_prevCoreTimes.TryGetValue(idx, out var prev) &&
                    now.Total > prev.Total && now.Idle >= prev.Idle)
                {
                    var totalDelta = now.Total - prev.Total;
                    var idleDelta = now.Idle - prev.Idle;
                    var busy = totalDelta > idleDelta ? (totalDelta - idleDelta) / (double)totalDelta * 100d : 0d;
                    utilization[idx] = Math.Clamp(busy, 0d, 100d);
                }
            }

            _prevCoreTimes = current;
        }

        return utilization;
    }
}
