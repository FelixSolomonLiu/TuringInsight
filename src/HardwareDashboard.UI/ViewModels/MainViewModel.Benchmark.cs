// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using HardwareDashboard.Domain;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.UI.ViewModels;

public partial class MainViewModel
{
    private readonly ThermalBenchmarkSessionService _thermalBenchmark = new();
    private string _thermalBenchmarkExportFeedback = string.Empty;

    public ThermalBenchmarkSessionService ThermalBenchmarkService => _thermalBenchmark;

    public bool IsThermalBenchmarkRecordingBaseline =>
        _thermalBenchmark.Phase == ThermalBenchmarkPhase.RecordingBaseline;

    public bool IsThermalBenchmarkRecordingAfter =>
        _thermalBenchmark.Phase == ThermalBenchmarkPhase.RecordingAfter;

    public bool CanStartAfterThermalBenchmark =>
        _thermalBenchmark.Phase is ThermalBenchmarkPhase.BaselineReady
            or ThermalBenchmarkPhase.RecordingAfter
            or ThermalBenchmarkPhase.Completed;

    public bool CanResetThermalBenchmark =>
        _thermalBenchmark.Phase != ThermalBenchmarkPhase.Idle;

    public bool CanExportThermalBenchmark =>
        _thermalBenchmark.Comparison is not null;

    public bool HasThermalBenchmarkSummary =>
        _thermalBenchmark.Phase != ThermalBenchmarkPhase.Idle ||
        !string.IsNullOrEmpty(_thermalBenchmarkExportFeedback);

    public string StartBaselineBenchmarkButtonText => IsThermalBenchmarkRecordingBaseline
        ? Text.Get("ThermalBenchFinishBaseline")
        : Text.Get("ThermalBenchStartBaseline");

    public string StartAfterBenchmarkButtonText => IsThermalBenchmarkRecordingAfter
        ? Text.Get("ThermalBenchFinishAfter")
        : Text.Get("ThermalBenchStartAfter");

    public string ThermalBenchmarkStatusText
    {
        get
        {
            var phase = _thermalBenchmark.Phase;
            var targetSec = (int)Math.Round(_thermalBenchmark.TargetDuration.TotalSeconds);
            var (count, elapsed) = _thermalBenchmark.GetActiveProgress();
            return phase switch
            {
                ThermalBenchmarkPhase.RecordingBaseline => IsEnglishLanguage
                    ? $"RECORDING BASELINE · {(int)elapsed}/{targetSec}s ({count} frames)"
                    : $"正在录制调校前基线 · {(int)elapsed}/{targetSec} 秒（{count} 帧，可随时点击完成）",
                ThermalBenchmarkPhase.BaselineReady => IsEnglishLanguage
                    ? "BASELINE LOCKED · Adjust fan curve / profile, then record After"
                    : "基线已锁定 · 请调整风扇策略/清灰，随后点击“录制调校后对比”",
                ThermalBenchmarkPhase.RecordingAfter => IsEnglishLanguage
                    ? $"RECORDING AFTER · {(int)elapsed}/{targetSec}s ({count} frames)"
                    : $"正在录制调校后窗口 · {(int)elapsed}/{targetSec} 秒（{count} 帧，可随时点击完成）",
                ThermalBenchmarkPhase.Completed => IsEnglishLanguage
                    ? "COMPARISON READY · Ready to export Markdown + JSON"
                    : "前后对比已完成 · 可一键导出 Markdown + JSON 实测报告",
                _ => Text.Get("ThermalBenchIdleHint"),
            };
        }
    }

    public string ThermalBenchmarkSummaryText
    {
        get
        {
            if (!string.IsNullOrEmpty(_thermalBenchmarkExportFeedback))
            {
                return _thermalBenchmarkExportFeedback;
            }

            if (_thermalBenchmark.Comparison is { } comp)
            {
                return comp.FormatHeadline(IsEnglishLanguage);
            }

            if (_thermalBenchmark.BaselineSummary is { } baseSum)
            {
                var cpu = baseSum.AvgCpuTempC is { } c ? $"CPU {c:0.0}°C (peak {baseSum.PeakCpuTempC:0.0}°C)" : "CPU --";
                var gpu = baseSum.AvgGpuTempC is { } g ? $"GPU {g:0.0}°C (peak {baseSum.PeakGpuTempC:0.0}°C)" : "GPU --";
                var fan = baseSum.AvgFanRpm is { } f ? $"{f:0} RPM" : "-- RPM";
                return IsEnglishLanguage
                    ? $"Baseline ({baseSum.DurationSeconds:0}s): {cpu} · {gpu} · Fan {fan}"
                    : $"基线结果（{baseSum.DurationSeconds:0} 秒）：{cpu.Replace("peak", "峰值", StringComparison.Ordinal)} · {gpu.Replace("peak", "峰值", StringComparison.Ordinal)} · 风扇均值 {fan}";
            }

            return string.Empty;
        }
    }

    [RelayCommand]
    private void ToggleBaselineThermalBenchmark()
    {
        _thermalBenchmarkExportFeedback = string.Empty;
        if (_thermalBenchmark.Phase == ThermalBenchmarkPhase.RecordingBaseline)
        {
            if (!_thermalBenchmark.FinishBaselineEarly())
            {
                _thermalBenchmarkExportFeedback = IsEnglishLanguage
                    ? "Need at least 2 telemetry frames before locking baseline."
                    : "至少需要采集 2 帧实时数据后才能锁定基线。";
            }
        }
        else
        {
            _thermalBenchmark.StartBaseline();
        }
        NotifyThermalBenchmarkChanged();
    }

    [RelayCommand]
    private void ToggleAfterThermalBenchmark()
    {
        _thermalBenchmarkExportFeedback = string.Empty;
        if (_thermalBenchmark.Phase == ThermalBenchmarkPhase.RecordingAfter)
        {
            if (!_thermalBenchmark.FinishAfterEarly())
            {
                _thermalBenchmarkExportFeedback = IsEnglishLanguage
                    ? "Need at least 2 telemetry frames before completing comparison."
                    : "至少需要采集 2 帧实时数据后才能生成对比结果。";
            }
        }
        else
        {
            _ = _thermalBenchmark.StartAfter();
        }
        NotifyThermalBenchmarkChanged();
    }

    [RelayCommand]
    private void ResetThermalBenchmark()
    {
        _thermalBenchmarkExportFeedback = string.Empty;
        _thermalBenchmark.Reset();
        NotifyThermalBenchmarkChanged();
    }

    [RelayCommand]
    private void ExportThermalBenchmark()
    {
        if (_thermalBenchmark.Comparison is null)
        {
            return;
        }

        try
        {
            var exportDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "TuringInsight",
                "Exports");
            var machineSummary = $"{LocalMachineText} · {LocalProcessorText}".Trim(' ', '·');
            var (mdPath, _) = _thermalBenchmark.Export(exportDir, machineSummary);
            _thermalBenchmarkExportFeedback = IsEnglishLanguage
                ? $"{_thermalBenchmark.Comparison.FormatHeadline(true)} · Saved: {Path.GetFileName(mdPath)}"
                : $"{_thermalBenchmark.Comparison.FormatHeadline(false)} · 已导出至 文档\\TuringInsight\\Exports\\{Path.GetFileName(mdPath)}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _thermalBenchmarkExportFeedback = IsEnglishLanguage
                ? $"Export failed: {ex.Message}"
                : $"导出失败：{ex.Message}";
        }

        NotifyThermalBenchmarkChanged();
    }

    private void RecordThermalBenchmarkSample(HardwareSnapshot snapshot)
    {
        var phase = _thermalBenchmark.Phase;
        if (phase is not (ThermalBenchmarkPhase.RecordingBaseline or ThermalBenchmarkPhase.RecordingAfter))
        {
            return;
        }

        double? cpuTemp = CurrentSnapshotValue(snapshot, _activeCpuTemperatureSensorId);
        double? gpuTemp = CurrentSnapshotValue(snapshot, _activeGpuTemperatureSensorId);
        double? cpuPwr = CurrentSnapshotValue(snapshot, _activeCpuPowerSensorId);
        double? gpuPwr = CurrentSnapshotValue(snapshot, _activeGpuPowerSensorId);

        double? maxFan = null;
        foreach (var fanId in new[] { _activeCpuFanSensorId, _activeGpuFanRpmSensorId, _activeChassisFanSensorId })
        {
            if (CurrentSnapshotValue(snapshot, fanId) is { } rpm && rpm >= 0d)
            {
                maxFan = maxFan.HasValue ? Math.Max(maxFan.Value, rpm) : rpm;
            }
        }

        _ = _thermalBenchmark.Observe(new ThermalBenchmarkPoint(
            snapshot.CapturedAt,
            cpuTemp,
            gpuTemp,
            cpuPwr,
            gpuPwr,
            maxFan));
        NotifyThermalBenchmarkChanged();
    }

    private void NotifyThermalBenchmarkChanged()
    {
        OnPropertyChanged(nameof(IsThermalBenchmarkRecordingBaseline));
        OnPropertyChanged(nameof(IsThermalBenchmarkRecordingAfter));
        OnPropertyChanged(nameof(CanStartAfterThermalBenchmark));
        OnPropertyChanged(nameof(CanResetThermalBenchmark));
        OnPropertyChanged(nameof(CanExportThermalBenchmark));
        OnPropertyChanged(nameof(HasThermalBenchmarkSummary));
        OnPropertyChanged(nameof(StartBaselineBenchmarkButtonText));
        OnPropertyChanged(nameof(StartAfterBenchmarkButtonText));
        OnPropertyChanged(nameof(ThermalBenchmarkStatusText));
        OnPropertyChanged(nameof(ThermalBenchmarkSummaryText));
    }
}
