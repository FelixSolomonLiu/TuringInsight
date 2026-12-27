// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text;
using System.Text.Json;

namespace HardwareDashboard.UI.Services;

public enum ThermalBenchmarkPhase
{
    Idle = 0,
    RecordingBaseline = 1,
    BaselineReady = 2,
    RecordingAfter = 3,
    Completed = 4,
}

public readonly record struct ThermalBenchmarkPoint(
    DateTimeOffset CapturedAt,
    double? CpuTempC,
    double? GpuTempC,
    double? CpuPowerW,
    double? GpuPowerW,
    double? MaxFanRpm);

public sealed record ThermalBenchmarkWindowSummary(
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    int SampleCount,
    double DurationSeconds,
    double? AvgCpuTempC,
    double? PeakCpuTempC,
    double? AvgGpuTempC,
    double? PeakGpuTempC,
    double? AvgTotalPowerW,
    double? AvgFanRpm,
    double? PeakFanRpm);

public sealed record ThermalBenchmarkComparison(
    ThermalBenchmarkWindowSummary Baseline,
    ThermalBenchmarkWindowSummary After,
    double? DeltaAvgCpuTempC,
    double? DeltaPeakCpuTempC,
    double? DeltaAvgGpuTempC,
    double? DeltaPeakGpuTempC,
    double? DeltaAvgPowerW,
    double? DeltaAvgFanRpm)
{
    public string FormatHeadline(bool english)
    {
        var parts = new List<string>(4);
        if (DeltaAvgCpuTempC is { } dCpu)
        {
            var peakPart = DeltaPeakCpuTempC is { } dCpuPeak
                ? (english ? $", peak {FormatSigned(dCpuPeak, "0.0")}°C" : $"，峰值 {FormatSigned(dCpuPeak, "0.0")}°C")
                : string.Empty;
            parts.Add(english
                ? $"CPU avg {FormatSigned(dCpu, "0.0")}°C{peakPart}"
                : $"CPU 均温 {FormatSigned(dCpu, "0.0")}°C{peakPart}");
        }

        if (DeltaAvgGpuTempC is { } dGpu)
        {
            var peakPart = DeltaPeakGpuTempC is { } dGpuPeak
                ? (english ? $", peak {FormatSigned(dGpuPeak, "0.0")}°C" : $"，峰值 {FormatSigned(dGpuPeak, "0.0")}°C")
                : string.Empty;
            parts.Add(english
                ? $"GPU avg {FormatSigned(dGpu, "0.0")}°C{peakPart}"
                : $"GPU 均温 {FormatSigned(dGpu, "0.0")}°C{peakPart}");
        }

        if (DeltaAvgFanRpm is { } dFan)
        {
            parts.Add(english
                ? $"Fan {FormatSigned(dFan, "0")} RPM"
                : $"风扇 {FormatSigned(dFan, "0")} RPM");
        }

        if (DeltaAvgPowerW is { } dPwr)
        {
            parts.Add(english
                ? $"Power {FormatSigned(dPwr, "0.0")} W"
                : $"功耗 {FormatSigned(dPwr, "0.0")} W");
        }

        if (parts.Count == 0)
        {
            return english
                ? "Comparison complete (no overlapping numeric thermal sensors)."
                : "对比完成（窗口内无重叠可读温度/转速传感器）。";
        }

        return (english ? "Result: " : "实测结论：") + string.Join(" · ", parts);
    }

    public string ToMarkdownReport(string machineSummary, DateTimeOffset exportedAt)
    {
        var sb = new StringBuilder(1024);
        sb.AppendLine("# TuringInsight (图灵洞见) — 散热调校前后实测对比报告");
        sb.AppendLine();
        sb.AppendLine($"- **导出时间**: {exportedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)}");
        if (!string.IsNullOrWhiteSpace(machineSummary))
        {
            sb.AppendLine($"- **硬件平台**: {machineSummary}");
        }
        sb.AppendLine($"- **基线窗口 (Before)**: {Baseline.DurationSeconds.ToString("0.0", CultureInfo.InvariantCulture)} s ({Baseline.SampleCount} 帧)");
        sb.AppendLine($"- **调校后窗口 (After)**: {After.DurationSeconds.ToString("0.0", CultureInfo.InvariantCulture)} s ({After.SampleCount} 帧)");
        sb.AppendLine($"- **{FormatHeadline(english: false)}**");
        sb.AppendLine();
        sb.AppendLine("| 指标 | 调校前基线 (Before) | 调校后 (After) | 变化量 (Delta) |");
        sb.AppendLine("| --- | ---: | ---: | ---: |");
        AppendRow(sb, "CPU 平均温度", Baseline.AvgCpuTempC, After.AvgCpuTempC, DeltaAvgCpuTempC, "0.0", "°C");
        AppendRow(sb, "CPU 峰值温度", Baseline.PeakCpuTempC, After.PeakCpuTempC, DeltaPeakCpuTempC, "0.0", "°C");
        AppendRow(sb, "GPU 平均温度", Baseline.AvgGpuTempC, After.AvgGpuTempC, DeltaAvgGpuTempC, "0.0", "°C");
        AppendRow(sb, "GPU 峰值温度", Baseline.PeakGpuTempC, After.PeakGpuTempC, DeltaPeakGpuTempC, "0.0", "°C");
        AppendRow(sb, "风扇平均转速", Baseline.AvgFanRpm, After.AvgFanRpm, DeltaAvgFanRpm, "0", " RPM");
        AppendRow(sb, "核心平均总功耗", Baseline.AvgTotalPowerW, After.AvgTotalPowerW, DeltaAvgPowerW, "0.0", " W");
        return sb.ToString();
    }

    private static void AppendRow(
        StringBuilder sb,
        string label,
        double? before,
        double? after,
        double? delta,
        string fmt,
        string unit)
    {
        var bStr = before is { } b ? $"{b.ToString(fmt, CultureInfo.InvariantCulture)}{unit}" : "--";
        var aStr = after is { } a ? $"{a.ToString(fmt, CultureInfo.InvariantCulture)}{unit}" : "--";
        var dStr = delta is { } d ? $"{FormatSigned(d, fmt)}{unit}" : "--";
        sb.AppendLine($"| {label} | {bStr} | {aStr} | {dStr} |");
    }

    internal static string FormatSigned(double value, string format)
    {
        var num = value.ToString(format, CultureInfo.InvariantCulture);
        return value > 0d ? "+" + num : num;
    }
}

/// <summary>
/// Read-only 3-minute before/after thermal &amp; acoustic benchmark comparator.
/// Captures real sensor streams into Baseline and After windows, auto-completes when the target
/// window elapses (or on user finish), computes deltas, and exports sanitized Markdown + JSON.
/// </summary>
public sealed class ThermalBenchmarkSessionService
{
    public static readonly TimeSpan DefaultWindowDuration = TimeSpan.FromMinutes(3);
    private static readonly JsonSerializerOptions ExportJsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly object _gate = new();
    private readonly List<ThermalBenchmarkPoint> _baselineSamples = new(240);
    private readonly List<ThermalBenchmarkPoint> _afterSamples = new(240);
    private readonly TimeSpan _targetDuration;
    private ThermalBenchmarkPhase _phase = ThermalBenchmarkPhase.Idle;
    private ThermalBenchmarkWindowSummary? _baselineSummary;
    private ThermalBenchmarkComparison? _comparison;

    public ThermalBenchmarkSessionService(TimeSpan? targetDuration = null)
    {
        _targetDuration = targetDuration is { TotalSeconds: >= 3 } d ? d : DefaultWindowDuration;
    }

    public ThermalBenchmarkPhase Phase
    {
        get { lock (_gate) return _phase; }
    }

    public ThermalBenchmarkWindowSummary? BaselineSummary
    {
        get { lock (_gate) return _baselineSummary; }
    }

    public ThermalBenchmarkComparison? Comparison
    {
        get { lock (_gate) return _comparison; }
    }

    public TimeSpan TargetDuration => _targetDuration;

    public (int SampleCount, double ElapsedSeconds) GetActiveProgress()
    {
        lock (_gate)
        {
            var active = _phase == ThermalBenchmarkPhase.RecordingBaseline
                ? _baselineSamples
                : _phase == ThermalBenchmarkPhase.RecordingAfter
                    ? _afterSamples
                    : null;
            if (active is null || active.Count == 0)
            {
                return (0, 0d);
            }

            return (active.Count, Math.Max(0d, (active[^1].CapturedAt - active[0].CapturedAt).TotalSeconds));
        }
    }

    public void StartBaseline()
    {
        lock (_gate)
        {
            _baselineSamples.Clear();
            _afterSamples.Clear();
            _baselineSummary = null;
            _comparison = null;
            _phase = ThermalBenchmarkPhase.RecordingBaseline;
        }
    }

    public bool FinishBaselineEarly()
    {
        lock (_gate)
        {
            if (_phase != ThermalBenchmarkPhase.RecordingBaseline || _baselineSamples.Count < 2)
            {
                return false;
            }

            _baselineSummary = Summarize(_baselineSamples);
            _phase = ThermalBenchmarkPhase.BaselineReady;
            return true;
        }
    }

    public bool StartAfter()
    {
        lock (_gate)
        {
            if (_baselineSummary is null)
            {
                return false;
            }

            _afterSamples.Clear();
            _comparison = null;
            _phase = ThermalBenchmarkPhase.RecordingAfter;
            return true;
        }
    }

    public bool FinishAfterEarly()
    {
        lock (_gate)
        {
            if (_phase != ThermalBenchmarkPhase.RecordingAfter || _baselineSummary is null || _afterSamples.Count < 2)
            {
                return false;
            }

            var afterSummary = Summarize(_afterSamples);
            _comparison = Compare(_baselineSummary, afterSummary);
            _phase = ThermalBenchmarkPhase.Completed;
            return true;
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _baselineSamples.Clear();
            _afterSamples.Clear();
            _baselineSummary = null;
            _comparison = null;
            _phase = ThermalBenchmarkPhase.Idle;
        }
    }

    /// <summary>Records one live read-only sample; returns true when phase transitioned automatically.</summary>
    public bool Observe(ThermalBenchmarkPoint point)
    {
        lock (_gate)
        {
            if (_phase == ThermalBenchmarkPhase.RecordingBaseline)
            {
                _baselineSamples.Add(point);
                if (_baselineSamples.Count >= 2 &&
                    point.CapturedAt - _baselineSamples[0].CapturedAt >= _targetDuration)
                {
                    _baselineSummary = Summarize(_baselineSamples);
                    _phase = ThermalBenchmarkPhase.BaselineReady;
                    return true;
                }
            }
            else if (_phase == ThermalBenchmarkPhase.RecordingAfter && _baselineSummary is not null)
            {
                _afterSamples.Add(point);
                if (_afterSamples.Count >= 2 &&
                    point.CapturedAt - _afterSamples[0].CapturedAt >= _targetDuration)
                {
                    var afterSummary = Summarize(_afterSamples);
                    _comparison = Compare(_baselineSummary, afterSummary);
                    _phase = ThermalBenchmarkPhase.Completed;
                    return true;
                }
            }

            return false;
        }
    }

    public (string MarkdownPath, string JsonPath) Export(string exportDirectory, string machineSummary, DateTimeOffset? now = null)
    {
        ThermalBenchmarkComparison comparison;
        lock (_gate)
        {
            comparison = _comparison ?? throw new InvalidOperationException("No completed before/after benchmark comparison to export.");
        }

        Directory.CreateDirectory(exportDirectory);
        var stamp = (now ?? DateTimeOffset.UtcNow);
        var baseName = $"thermal-benchmark-{stamp.ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}";
        var mdPath = Path.Combine(exportDirectory, baseName + ".md");
        var jsonPath = Path.Combine(exportDirectory, baseName + ".json");

        var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        File.WriteAllText(mdPath, comparison.ToMarkdownReport(machineSummary, stamp), utf8NoBom);
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            exportedAtUtc = stamp,
            machine = machineSummary,
            comparison,
        }, ExportJsonOptions), utf8NoBom);

        return (mdPath, jsonPath);
    }

    internal static ThermalBenchmarkWindowSummary Summarize(IReadOnlyList<ThermalBenchmarkPoint> points)
    {
        var cpuTemps = points.Where(static p => p.CpuTempC is > 0 and < 150 && double.IsFinite(p.CpuTempC.Value)).Select(static p => p.CpuTempC!.Value).ToArray();
        var gpuTemps = points.Where(static p => p.GpuTempC is > 0 and < 150 && double.IsFinite(p.GpuTempC.Value)).Select(static p => p.GpuTempC!.Value).ToArray();
        var fans = points.Where(static p => p.MaxFanRpm is >= 0 and < 20_000 && double.IsFinite(p.MaxFanRpm.Value)).Select(static p => p.MaxFanRpm!.Value).ToArray();
        var powers = points
            .Where(static p =>
                p.CpuPowerW is >= 0 and < 2000 && double.IsFinite(p.CpuPowerW.Value) &&
                p.GpuPowerW is >= 0 and < 2500 && double.IsFinite(p.GpuPowerW.Value))
            .Select(static p => p.CpuPowerW!.Value + p.GpuPowerW!.Value)
            .ToArray();
        if (powers.Length == 0)
        {
            // Fall back to single-rail average only when the other rail is absent across the entire window.
            var cpuOnly = points.Where(static p => p.CpuPowerW is >= 0 and < 2000 && double.IsFinite(p.CpuPowerW.Value)).Select(static p => p.CpuPowerW!.Value).ToArray();
            var gpuOnly = points.Where(static p => p.GpuPowerW is >= 0 and < 2500 && double.IsFinite(p.GpuPowerW.Value)).Select(static p => p.GpuPowerW!.Value).ToArray();
            if (cpuOnly.Length > 0 && gpuOnly.Length == 0) powers = cpuOnly;
            else if (gpuOnly.Length > 0 && cpuOnly.Length == 0) powers = gpuOnly;
        }

        var first = points[0].CapturedAt;
        var last = points[^1].CapturedAt;
        return new ThermalBenchmarkWindowSummary(
            first,
            last,
            points.Count,
            Math.Max(0d, (last - first).TotalSeconds),
            cpuTemps.Length > 0 ? cpuTemps.Average() : null,
            cpuTemps.Length > 0 ? cpuTemps.Max() : null,
            gpuTemps.Length > 0 ? gpuTemps.Average() : null,
            gpuTemps.Length > 0 ? gpuTemps.Max() : null,
            powers.Length > 0 ? powers.Average() : null,
            fans.Length > 0 ? fans.Average() : null,
            fans.Length > 0 ? fans.Max() : null);
    }

    internal static ThermalBenchmarkComparison Compare(
        ThermalBenchmarkWindowSummary baseline,
        ThermalBenchmarkWindowSummary after) => new(
            baseline,
            after,
            Diff(baseline.AvgCpuTempC, after.AvgCpuTempC),
            Diff(baseline.PeakCpuTempC, after.PeakCpuTempC),
            Diff(baseline.AvgGpuTempC, after.AvgGpuTempC),
            Diff(baseline.PeakGpuTempC, after.PeakGpuTempC),
            Diff(baseline.AvgTotalPowerW, after.AvgTotalPowerW),
            Diff(baseline.AvgFanRpm, after.AvgFanRpm));

    private static double? Diff(double? before, double? after) =>
        before.HasValue && after.HasValue ? after.Value - before.Value : null;
}
