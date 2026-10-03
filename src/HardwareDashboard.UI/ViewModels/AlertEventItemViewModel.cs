namespace HardwareDashboard.UI.ViewModels;

public sealed record AlertEventItemViewModel(
    string TimeText,
    string Severity,
    string Message)
{
    public bool IsNormal => Severity is "INFO" or "NORMAL";

    public bool IsWarning => Severity == "WARNING";

    public bool IsCritical => Severity is "CRITICAL" or "ERROR";
}
