using HardwareDashboard.UI.Services;

namespace HardwareDashboard.UI.ViewModels;

public partial class MainViewModel
{
    private string _collectionStatus = "Waiting";
    public string CollectionStatusLabel => IsEnglishLanguage ? "Collection status" : "采集状态";
    public bool IsCollectionHealthy => _collectionStatus == "Healthy";
    public bool IsCollectionDegraded => _collectionStatus == "Degraded";
    public bool IsCollectionError => _collectionStatus == "Error" || ProviderHealthText == "STREAM ERROR";
    public string CollectionStatusText => IsCollectionError ? (IsEnglishLanguage ? "Disconnected" : "采集中断") : _collectionStatus switch
    {
        "Healthy" => IsEnglishLanguage ? "Normal" : "正常",
        "Degraded" => IsEnglishLanguage ? "Partially degraded" : "部分降级",
        _ => IsEnglishLanguage ? "Waiting for samples" : "等待采集",
    };
    public string CollectionStatusTip => $"{CollectionStatusLabel} · {CollectionStatusText}";
    public string CollectionStatusExplanation => IsEnglishLanguage
        ? "Shows collection availability. Hardware alerts remain separate. Device-specific providers may not apply to this PC."
        : "此处显示数据采集是否可用，硬件告警另行显示。专用机型采集模块可能不适用于本机。";

    private void NotifyCollectionStatus()
    {
        OnPropertyChanged(nameof(CollectionStatusLabel));
        OnPropertyChanged(nameof(CollectionStatusText));
        OnPropertyChanged(nameof(CollectionStatusTip));
        OnPropertyChanged(nameof(CollectionStatusExplanation));
        OnPropertyChanged(nameof(IsCollectionHealthy));
        OnPropertyChanged(nameof(IsCollectionDegraded));
        OnPropertyChanged(nameof(IsCollectionError));
    }
}
