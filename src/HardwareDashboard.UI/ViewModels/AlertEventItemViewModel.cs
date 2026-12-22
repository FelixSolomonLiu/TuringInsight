using Avalonia.Media;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.UI.ViewModels;

public sealed record AlertEventItemViewModel(
    string TimeText,
    string Severity,
    string Message,
    DateTimeOffset? CapturedAt = null,
    string? SensorId = null,
    bool IsEnglish = false)
{
    public bool IsNormal => Severity is "INFO" or "NORMAL";

    public bool IsWarning => Severity == "WARNING";

    public bool IsCritical => Severity is "CRITICAL" or "ERROR";

    public string SeverityDisplayText => IsEnglish
        ? Severity
        : Severity switch
        {
            "NORMAL" => "恢复正常",
            "INFO" => "提示",
            "WARNING" => "警告",
            "CRITICAL" => "严重",
            "ERROR" => "错误",
            _ => Severity,
        };

    public Geometry SeverityIconGeometry => UiIconCatalog.ForAlertSeverity(IsCritical, IsWarning);

    internal static AlertEventItemViewModel[] MergeRecent(
        IEnumerable<AlertEventItemViewModel> liveNewestFirst,
        IEnumerable<AlertEventItemViewModel> storedNewestFirst,
        int capacity) => liveNewestFirst
        .Concat(storedNewestFirst)
        .OrderByDescending(item => item.CapturedAt)
        // SQLite stores whole milliseconds and caps the message length.
        .DistinctBy(item => (
            CapturedAtMs: item.CapturedAt?.ToUnixTimeMilliseconds(),
            FallbackTime: item.CapturedAt is null ? item.TimeText : null,
            item.Severity,
            item.SensorId,
            Message: TelemetryAlertEvent.TruncateMessage(item.Message)))
        .Take(capacity)
        .ToArray();
}
