using System.Globalization;
using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HardwareDashboard.Application;
using HardwareDashboard.Domain;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.UI.ViewModels;

public partial class MainViewModel
{
    [RelayCommand]
    private async Task ExportHistoryAsync()
    {
        if (_snapshotHistory.Count == 0)
        {
            CsvPreviewText = IsEnglishLanguage
                ? "No telemetry snapshots are available yet."
                : "当前还没有可导出的遥测快照。";
            CsvPreviewStatusText = IsEnglishLanguage ? "NO DATA" : "暂无数据";
            return;
        }

        CsvPreviewStatusText = IsEnglishLanguage ? "EXPORTING..." : "正在导出…";
        try
        {
            var result = await _historyExporter
                .ExportAsync(_snapshotHistory.ToArray())
                .ConfigureAwait(true);
            CsvPreviewText = IsEnglishLanguage
                ? $"CSV: {result.CsvPath}{Environment.NewLine}JSON: {result.JsonPath}"
                : $"CSV：{result.CsvPath}{Environment.NewLine}JSON：{result.JsonPath}";
            CsvPreviewStatusText = IsEnglishLanguage
                ? $"SAVED · RECENT {HistorySpanText} · {result.SnapshotCount} SNAPSHOTS · {result.ReadingCount} READINGS"
                : $"已保存 · 最近 {HistorySpanText} · {result.SnapshotCount} 个快照 · {result.ReadingCount} 条读数";
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or NotSupportedException)
        {
            CsvPreviewText = IsEnglishLanguage
                ? $"Export failed: {exception.GetType().Name}"
                : $"导出失败：{exception.GetType().Name}";
            CsvPreviewStatusText = IsEnglishLanguage ? "EXPORT FAILED" : "导出失败";
        }
    }

    [RelayCommand]
    private void PreviewDiagnosticReport()
    {
        var snapshots = _snapshotHistory.ToArray();
        var sensorCount = snapshots.LastOrDefault()?.Sensors.Count ?? 0;
        _pendingDiagnosticReport = new DiagnosticReportInput(
            snapshots,
            SelectedTelemetryMode,
            CurrentAlertState,
            AgentConnectionState,
            AgentIpcEnabled,
            _agentLogPath,
            SettingsPersistenceState,
            PersistentHistoryState,
            _runtimeSettings.SamplingInterval,
            _runtimeSettings.HistoryWindow,
            _localSensorAccessReadiness.Status,
            CpuTemperatureDiagnosticState);
        DiagnosticReportPreviewText = IsEnglishLanguage
            ? $"{snapshots.Length} recent snapshots · {sensorCount} sensors · Agent {AgentConnectionState}"
            : $"{snapshots.Length} 个近期快照 · {sensorCount} 项传感器 · Agent {AgentConnectionState}";
        IsDiagnosticReportPreviewOpen = true;
    }

    [RelayCommand]
    private void CancelDiagnosticReportPreview()
    {
        IsDiagnosticReportPreviewOpen = false;
        _pendingDiagnosticReport = null;
    }

    [RelayCommand]
    private async Task ExportDiagnosticReportAsync()
    {
        if (_pendingDiagnosticReport is not { } input)
        {
            return;
        }

        CancelDiagnosticReportPreview();
        DiagnosticReportStatusText = IsEnglishLanguage ? "EXPORTING..." : "正在导出…";
        try
        {
            var result = await _diagnosticReportExporter.ExportAsync(input).ConfigureAwait(true);
            DiagnosticReportStatusText = IsEnglishLanguage
                ? $"SAVED · {result.SnapshotCount} SNAPSHOTS · {result.SensorCount} SENSORS"
                : $"已保存 · {result.SnapshotCount} 个快照 · {result.SensorCount} 个传感器";
            DiagnosticReportDetailText = IsEnglishLanguage
                ? $"TEXT: {result.TextPath}{Environment.NewLine}JSON: {result.JsonPath}"
                : $"文本：{result.TextPath}{Environment.NewLine}JSON：{result.JsonPath}";
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or NotSupportedException)
        {
            DiagnosticReportStatusText = IsEnglishLanguage ? "EXPORT FAILED" : "导出失败";
            DiagnosticReportDetailText = exception.GetType().Name;
        }
    }

    [RelayCommand]
    private async Task ExportComparisonCaptureAsync()
    {
        var snapshot = _snapshotHistory.LastOrDefault();
        if (snapshot is null)
        {
            ComparisonCaptureStatusText = IsEnglishLanguage ? "NO SNAPSHOT" : "暂无快照";
            ComparisonCaptureDetailText = IsEnglishLanguage
                ? "Wait for a local snapshot before exporting a comparison capture."
                : "请等待本机快照到达后再导出对照采样。";
            return;
        }

        ComparisonCaptureStatusText = IsEnglishLanguage ? "EXPORTING..." : "正在导出…";
        ComparisonCaptureDetailText = string.Empty;
        try
        {
            var result = await _telemetryComparisonExporter.ExportAsync(
                snapshot,
                _runtimeSettings.SamplingInterval,
                _samplingCancellation.Token).ConfigureAwait(true);
            ComparisonCaptureStatusText = IsEnglishLanguage
                ? $"SAVED · {result.ReadingCount} ROWS · {result.AvailableReadingCount} AVAILABLE"
                : $"已保存 · {result.ReadingCount} 条 · {result.AvailableReadingCount} 条可用";
            ComparisonCaptureDetailText = IsEnglishLanguage
                ? $"CSV: {result.CsvPath}{Environment.NewLine}JSON: {result.JsonPath}{Environment.NewLine}REFERENCE TEMPLATE: {result.ReferenceTemplatePath}"
                : $"CSV：{result.CsvPath}{Environment.NewLine}JSON：{result.JsonPath}{Environment.NewLine}外部参考模板：{result.ReferenceTemplatePath}";
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or NotSupportedException)
        {
            ComparisonCaptureStatusText = IsEnglishLanguage ? "EXPORT FAILED" : "导出失败";
            ComparisonCaptureDetailText = exception.GetType().Name;
        }
    }

    public async Task ImportTelemetryReferenceAsync(string referenceTemplatePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(referenceTemplatePath);
        var snapshot = _snapshotHistory.LastOrDefault();
        if (snapshot is null)
        {
            ComparisonCaptureStatusText = IsEnglishLanguage ? "NO SNAPSHOT" : "暂无快照";
            ComparisonCaptureDetailText = IsEnglishLanguage
                ? "Wait for a local snapshot before importing an external reference."
                : "请等待本机快照到达后再导入外部参考值。";
            return;
        }

        ComparisonCaptureStatusText = IsEnglishLanguage ? "COMPARING..." : "正在对照…";
        ComparisonCaptureDetailText = string.Empty;
        try
        {
            var result = await _telemetryReferenceComparisonService.CompareAsync(
                snapshot,
                referenceTemplatePath,
                _samplingCancellation.Token).ConfigureAwait(true);
            ComparisonCaptureStatusText = IsEnglishLanguage
                ? $"COMPARED {result.ComparedCount} · MATCH {result.MatchCount} · VARIANCE {result.VarianceCount}"
                : $"已对照 {result.ComparedCount} 项 · 匹配 {result.MatchCount} · 偏差 {result.VarianceCount}";
            ComparisonCaptureDetailText = IsEnglishLanguage
                ? $"Skipped {result.SkippedCount}{Environment.NewLine}REPORT: {result.ReportPath}"
                : $"跳过 {result.SkippedCount} 项{Environment.NewLine}报告：{result.ReportPath}";
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or NotSupportedException
            or FormatException)
        {
            ComparisonCaptureStatusText = IsEnglishLanguage ? "COMPARISON FAILED" : "对照失败";
            ComparisonCaptureDetailText = exception.Message;
        }
    }
}
