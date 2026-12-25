// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.UI.ViewModels;

public partial class MainViewModel
{
    private IEnvironmentReadinessService? _environmentReadinessService;
    private IDependencyDownloadService? _dependencyDownloadService;
    private EnvironmentReadinessReport? _latestEnvironmentReport;
    private List<EnvironmentCheckItemViewModel>? _allEnvironmentItems;
    private object? _environmentScanSync;
    private Task? _activeEnvironmentScanTask;

    private object EnvironmentScanSync =>
        LazyInitializer.EnsureInitialized(ref _environmentScanSync)!;

    private IEnvironmentReadinessService ReadinessService =>
        _environmentReadinessService ??= new EnvironmentReadinessService();

    private IDependencyDownloadService DownloadService =>
        _dependencyDownloadService ??= new DependencyDownloadService();

    private List<EnvironmentCheckItemViewModel> AllEnvironmentItems =>
        _allEnvironmentItems ??= [];

    public bool IsSettingsTabEnvironment => SelectedSettingsTab == "Environment";

    [ObservableProperty]
    private bool _isEnvironmentScanBusy;

    [ObservableProperty]
    private bool _showMissingEnvironmentItemsOnly;

    [ObservableProperty]
    private int _environmentActionRequiredCount;

    [ObservableProperty]
    private string _environmentSummaryCountsText = "--";

    [ObservableProperty]
    private string _environmentCausalHeadlineText = string.Empty;

    [ObservableProperty]
    private string _environmentLastCheckedText = "--";

    [ObservableProperty]
    private string _environmentOperationBannerText = string.Empty;

    [ObservableProperty]
    private IReadOnlyList<EnvironmentCheckItemViewModel> _environmentCompanionItems =
        Array.Empty<EnvironmentCheckItemViewModel>();

    [ObservableProperty]
    private IReadOnlyList<EnvironmentCheckItemViewModel> _environmentDriverItems =
        Array.Empty<EnvironmentCheckItemViewModel>();

    [ObservableProperty]
    private IReadOnlyList<EnvironmentCheckItemViewModel> _environmentPermissionItems =
        Array.Empty<EnvironmentCheckItemViewModel>();

    [ObservableProperty]
    private IReadOnlyList<EnvironmentCheckItemViewModel> _environmentOptionalItems =
        Array.Empty<EnvironmentCheckItemViewModel>();

    public bool HasEnvironmentActionRequired => EnvironmentActionRequiredCount > 0;

    public bool HasEnvironmentOperationBanner => !string.IsNullOrWhiteSpace(EnvironmentOperationBannerText);

    public bool HasEnvironmentCompanionItems => EnvironmentCompanionItems.Count > 0;

    public bool HasEnvironmentDriverItems => EnvironmentDriverItems.Count > 0;

    public bool HasEnvironmentPermissionItems => EnvironmentPermissionItems.Count > 0;

    public bool HasEnvironmentOptionalItems => EnvironmentOptionalItems.Count > 0;

    public bool HasNoFilteredEnvironmentItems =>
        _latestEnvironmentReport is not null &&
        EnvironmentCompanionItems.Count == 0 &&
        EnvironmentDriverItems.Count == 0 &&
        EnvironmentPermissionItems.Count == 0 &&
        EnvironmentOptionalItems.Count == 0;

    public void ConfigureEnvironmentServices(
        IEnvironmentReadinessService readinessService,
        IDependencyDownloadService downloadService)
    {
        _environmentReadinessService = readinessService ?? throw new ArgumentNullException(nameof(readinessService));
        _dependencyDownloadService = downloadService ?? throw new ArgumentNullException(nameof(downloadService));
    }

    partial void OnEnvironmentActionRequiredCountChanged(int value) =>
        OnPropertyChanged(nameof(HasEnvironmentActionRequired));

    partial void OnEnvironmentOperationBannerTextChanged(string value) =>
        OnPropertyChanged(nameof(HasEnvironmentOperationBanner));

    partial void OnShowMissingEnvironmentItemsOnlyChanged(bool value) =>
        ProjectEnvironmentCategoryLists();

    [RelayCommand]
    private void OpenEnvironmentSettings()
    {
        SelectedSettingsTab = "Environment";
        NavigateToPage("Settings");
        _ = RefreshEnvironmentChecksAsync();
    }

    [RelayCommand]
    private void ToggleMissingEnvironmentItemsOnly()
    {
        ShowMissingEnvironmentItemsOnly = !ShowMissingEnvironmentItemsOnly;
    }

    [RelayCommand]
    public Task RefreshEnvironmentChecksAsync()
    {
        lock (EnvironmentScanSync)
        {
            if (_activeEnvironmentScanTask is { IsCompleted: false } inFlight)
            {
                return inFlight;
            }

            var scanTask = RunEnvironmentChecksCoreAsync();
            _activeEnvironmentScanTask = scanTask;
            return scanTask;
        }
    }

    private async Task RunEnvironmentChecksCoreAsync()
    {
        IsEnvironmentScanBusy = true;
        try
        {
            var context = new EnvironmentRuntimeContext(
                AgentIpcEnabled,
                AgentConnectionState ?? "IN-PROCESS",
                _agentIsElevated,
                _persistentHistoryStore?.FilePath ?? string.Empty);
            var report = await ReadinessService.InspectAsync(context).ConfigureAwait(false);

            void ApplyReport()
            {
                _latestEnvironmentReport = report;
                MergeEnvironmentEntries(report.Entries);
                UpdateEnvironmentHeaderTexts();
                ProjectEnvironmentCategoryLists();
            }

            if (Avalonia.Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime ||
                Dispatcher.UIThread.CheckAccess())
            {
                ApplyReport();
            }
            else
            {
                await Dispatcher.UIThread.InvokeAsync(ApplyReport);
            }
        }
        catch (Exception ex)
        {
            ApplicationRuntimeLog.Write("EnvironmentCheck", ex);
        }
        finally
        {
            if (Avalonia.Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime ||
                Dispatcher.UIThread.CheckAccess())
            {
                IsEnvironmentScanBusy = false;
            }
            else
            {
                Dispatcher.UIThread.Post(() => IsEnvironmentScanBusy = false);
            }
            lock (EnvironmentScanSync)
            {
                _activeEnvironmentScanTask = null;
            }
        }
    }

    [RelayCommand]
    private void OpenEnvironmentDownloadsFolder()
    {
        try
        {
            Directory.CreateDirectory(DownloadService.DownloadsDirectory);
            OpenPathInExplorer(DownloadService.DownloadsDirectory, selectFile: false);
        }
        catch (Exception ex)
        {
            EnvironmentOperationBannerText = IsEnglishLanguage
                ? $"Could not open downloads folder: {ex.Message}"
                : $"无法打开下载目录：{ex.Message}";
        }
    }

    public async Task ImportEnvironmentDependencyFileAsync(
        EnvironmentCheckItemViewModel item,
        string localFilePath)
    {
        if (item.DownloadSpec is not { } spec)
        {
            return;
        }

        var token = item.BeginDownloadSession();
        try
        {
            item.ProgressText = IsEnglishLanguage ? "Verifying local file..." : "正在校验本地文件哈希与签名...";
            var result = await DownloadService
                .ImportLocalFileAsync(spec, localFilePath, token)
                .ConfigureAwait(true);

            item.IsOperationError = !result.Succeeded;
            item.OperationFeedbackText = IsEnglishLanguage ? result.MessageEn : result.MessageZh;
            if (result.Succeeded && !result.AutoDeployed && !string.IsNullOrWhiteSpace(result.SavedFilePath))
            {
                item.DownloadedInstallerPath = result.SavedFilePath;
            }
            else if (result.Succeeded && result.AutoDeployed)
            {
                await RefreshEnvironmentChecksAsync().ConfigureAwait(true);
            }
        }
        finally
        {
            item.EndDownloadSession();
        }
    }

    private void EnsureEnvironmentChecksLoadedOnSettingsVisit()
    {
        if (_latestEnvironmentReport is null && !IsEnvironmentScanBusy)
        {
            _ = RefreshEnvironmentChecksAsync();
        }
    }

    private void RefreshEnvironmentLanguage()
    {
        foreach (var item in AllEnvironmentItems)
        {
            item.RefreshLanguage();
        }

        UpdateEnvironmentHeaderTexts();
    }

    private void MergeEnvironmentEntries(IReadOnlyList<EnvironmentCheckEntry> entries)
    {
        var items = AllEnvironmentItems;
        var existingById = items.ToDictionary(static i => i.Id, StringComparer.Ordinal);
        items.Clear();

        foreach (var entry in entries)
        {
            if (existingById.TryGetValue(entry.Id, out var existing))
            {
                existing.UpdateEntry(entry);
                if (entry.Health == EnvironmentItemHealth.Ready &&
                    entry.DownloadSpecId is "presentmon-2.6.0" or "companion-agent" or "companion-overlay")
                {
                    existing.DownloadedInstallerPath = null;
                }

                items.Add(existing);
            }
            else
            {
                items.Add(new EnvironmentCheckItemViewModel(
                    entry,
                    Text,
                    ExecuteEnvironmentPrimaryActionAsync,
                    OpenEnvironmentBrowserDownload,
                    CopyEnvironmentDirectUrl,
                    OpenEnvironmentOfficialWebsite,
                    OpenEnvironmentItemFolder,
                    LaunchEnvironmentDownloadedInstaller));
            }
        }
    }

    private void UpdateEnvironmentHeaderTexts()
    {
        if (_latestEnvironmentReport is not { } report)
        {
            EnvironmentSummaryCountsText = IsEnglishLanguage
                ? "Click Re-scan to inspect all 14 runtime dependencies"
                : "正在准备检测全部 14 项运行环境与驱动依赖...";
            EnvironmentCausalHeadlineText = string.Empty;
            EnvironmentLastCheckedText = "--";
            return;
        }

        EnvironmentActionRequiredCount = report.ActionRequiredCount;
        EnvironmentSummaryCountsText = IsEnglishLanguage
            ? $"{report.ReadyCount} Ready  ·  {report.ActionRequiredCount} Missing / Action Needed  ·  {report.OptionalCount} Optional"
            : $"{report.ReadyCount} 项已就绪  ·  {report.ActionRequiredCount} 项缺失/受限  ·  {report.OptionalCount} 项可选未开启";
        if (report.ActionRequiredCount == 0)
        {
            EnvironmentCausalHeadlineText = IsEnglishLanguage
                ? "All required drivers, permissions, and bundled telemetry tools are ready."
                : "全部核心采集组件、驱动与系统权限均已就绪。";
        }
        else
        {
            var missingNames = report.Entries
                .Where(static e => e.Health is EnvironmentItemHealth.ActionRequired or EnvironmentItemHealth.SignOutRequired)
                .Select(e => IsEnglishLanguage ? e.TitleEn : e.TitleZh)
                .ToArray();
            EnvironmentCausalHeadlineText = IsEnglishLanguage
                ? $"Action needed ({missingNames.Length}): {string.Join(", ", missingNames)} — use the buttons below for official one-click download or authorization."
                : $"待处理（{missingNames.Length} 项）：{string.Join("、", missingNames)} —— 点击下方对应按钮即可官方直链补齐或一键授权。";
        }
        EnvironmentLastCheckedText = IsEnglishLanguage
            ? $"Checked {report.InspectedAt.ToString("HH:mm:ss", CultureInfo.InvariantCulture)}"
            : $"最近检测 {report.InspectedAt.ToString("HH:mm:ss", CultureInfo.InvariantCulture)}";
    }

    private void ProjectEnvironmentCategoryLists()
    {
        bool Filter(EnvironmentCheckItemViewModel item) =>
            !ShowMissingEnvironmentItemsOnly || item.IsWarningBadge;

        var items = AllEnvironmentItems;
        EnvironmentCompanionItems = items
            .Where(item => item.Category == EnvironmentCheckCategory.Companion && Filter(item))
            .ToArray();
        EnvironmentDriverItems = items
            .Where(item => item.Category == EnvironmentCheckCategory.Drivers && Filter(item))
            .ToArray();
        EnvironmentPermissionItems = items
            .Where(item => item.Category == EnvironmentCheckCategory.Permissions && Filter(item))
            .ToArray();
        EnvironmentOptionalItems = items
            .Where(item => item.Category == EnvironmentCheckCategory.Optional && Filter(item))
            .ToArray();

        OnPropertyChanged(nameof(HasEnvironmentCompanionItems));
        OnPropertyChanged(nameof(HasEnvironmentDriverItems));
        OnPropertyChanged(nameof(HasEnvironmentPermissionItems));
        OnPropertyChanged(nameof(HasEnvironmentOptionalItems));
        OnPropertyChanged(nameof(HasNoFilteredEnvironmentItems));
    }

    private async Task ExecuteEnvironmentPrimaryActionAsync(EnvironmentCheckItemViewModel item)
    {
        switch (item.Entry.PrimaryAction)
        {
            case EnvironmentActionKind.DirectDownload:
                await DownloadEnvironmentDependencyAsync(item).ConfigureAwait(true);
                break;

            case EnvironmentActionKind.OpenOfficialUrl:
                OpenEnvironmentOfficialWebsite(item);
                break;

            case EnvironmentActionKind.GrantPresentMonAccess:
                await RequestPresentMonAccessAsync().ConfigureAwait(true);
                await RefreshEnvironmentChecksAsync().ConfigureAwait(true);
                break;

            case EnvironmentActionKind.EnableOrElevateAgent:
                if (!AgentIpcEnabled)
                {
                    await ToggleAgentIpcAsync().ConfigureAwait(true);
                }
                else
                {
                    await RestartLocalAgentAsync(requestElevation: true).ConfigureAwait(true);
                }

                await Task.Delay(350).ConfigureAwait(true);
                await RefreshEnvironmentChecksAsync().ConfigureAwait(true);
                break;

            case EnvironmentActionKind.RebuildPdhCounters:
            {
                item.IsBusy = true;
                item.IsProgressIndeterminate = true;
                item.ProgressText = IsEnglishLanguage
                    ? "Waiting for UAC confirmation to run lodctr /R..."
                    : "正在请求 UAC 授权执行系统性能计数器重建 (lodctr /R)...";
                try
                {
                    var (ok, msgZh, msgEn) = await ReadinessService.RebuildPdhCountersAsync().ConfigureAwait(true);
                    item.IsOperationError = !ok;
                    item.OperationFeedbackText = IsEnglishLanguage ? msgEn : msgZh;
                    if (ok)
                    {
                        await RefreshEnvironmentChecksAsync().ConfigureAwait(true);
                    }
                }
                finally
                {
                    item.EndDownloadSession();
                }

                break;
            }

            case EnvironmentActionKind.CheckRepairSqlite:
                await CheckAndRepairHistoryDatabaseAsync().ConfigureAwait(true);
                item.IsOperationError = false;
                item.OperationFeedbackText = HistoryMaintenanceStatusText;
                await RefreshEnvironmentChecksAsync().ConfigureAwait(true);
                break;

            case EnvironmentActionKind.PreviewGameHud:
                PreviewGameHudCommand.Execute(null);
                item.IsOperationError = false;
                item.OperationFeedbackText = IsEnglishLanguage
                    ? "Triggered 8-second desktop HUD preview."
                    : "已触发 8 秒游戏 HUD 桌面预览。";
                break;

            case EnvironmentActionKind.OpenServicesMsc:
                if (OperatingSystem.IsWindows())
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = Path.Combine(Environment.SystemDirectory, "mmc.exe"),
                            Arguments = Path.Combine(Environment.SystemDirectory, "services.msc"),
                            UseShellExecute = true,
                        });
                    }
                    catch (Exception ex)
                    {
                        item.IsOperationError = true;
                        item.OperationFeedbackText = ex.Message;
                    }
                }

                break;
        }
    }

    private async Task DownloadEnvironmentDependencyAsync(EnvironmentCheckItemViewModel item)
    {
        if (item.DownloadSpec is not { } spec)
        {
            OpenEnvironmentOfficialWebsite(item);
            return;
        }

        var token = item.BeginDownloadSession();
        try
        {
            var progress = new Progress<DependencyDownloadProgress>(report =>
            {
                if (report.Percent is { } pct)
                {
                    item.IsProgressIndeterminate = false;
                    item.DownloadPercent = pct;
                }
                else
                {
                    item.IsProgressIndeterminate = true;
                }

                item.ProgressText = IsEnglishLanguage ? report.PhaseEn : report.PhaseZh;
            });

            var result = await DownloadService
                .DownloadAsync(spec, progress, token)
                .ConfigureAwait(true);

            item.IsOperationError = !result.Succeeded;
            item.OperationFeedbackText = IsEnglishLanguage ? result.MessageEn : result.MessageZh;

            if (result.Succeeded)
            {
                if (result.AutoDeployed)
                {
                    await RefreshEnvironmentChecksAsync().ConfigureAwait(true);
                }
                else if (!string.IsNullOrWhiteSpace(result.SavedFilePath))
                {
                    item.DownloadedInstallerPath = result.SavedFilePath;
                }
            }
        }
        finally
        {
            item.EndDownloadSession();
        }
    }

    private void LaunchEnvironmentDownloadedInstaller(EnvironmentCheckItemViewModel item)
    {
        var path = item.DownloadedInstallerPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return;
        }

        if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            OpenPathInExplorer(path, selectFile: true);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true,
            });
            item.IsOperationError = false;
            item.OperationFeedbackText = IsEnglishLanguage
                ? "Installer launched. Click 'Re-scan All' above after installation finishes."
                : "已启动安装向导；安装完成后点击顶部“重新全面检测”即可刷新状态。";
        }
        catch (System.ComponentModel.Win32Exception win32) when (win32.NativeErrorCode == 1223)
        {
            item.IsOperationError = true;
            item.OperationFeedbackText = IsEnglishLanguage
                ? "Installer launch was cancelled at the UAC prompt."
                : "已取消安装向导启动。";
        }
        catch (Exception ex)
        {
            item.IsOperationError = true;
            item.OperationFeedbackText = ex.Message;
        }
    }

    private void OpenEnvironmentBrowserDownload(EnvironmentCheckItemViewModel item)
    {
        var url = item.DownloadSpec?.DirectUrl ?? item.Entry.OfficialPageUrl;
        OpenHttpsUrlInBrowser(url, item);
    }

    private void OpenEnvironmentOfficialWebsite(EnvironmentCheckItemViewModel item)
    {
        var url = item.Entry.Id == "driver-gpu-vendor"
            ? ResolveLocalizedUrl(item.Entry.OfficialPageUrl)
            : item.Entry.OfficialPageUrl ?? item.DownloadSpec?.OfficialPageUrl;
        OpenHttpsUrlInBrowser(url, item);
    }

    private string? ResolveLocalizedUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !IsEnglishLanguage)
        {
            return url;
        }

        return url switch
        {
            DependencyDownloadCatalog.NvidiaDriverUrlZh => DependencyDownloadCatalog.NvidiaDriverUrlEn,
            DependencyDownloadCatalog.AmdDriverUrlZh => DependencyDownloadCatalog.AmdDriverUrlEn,
            DependencyDownloadCatalog.IntelDriverUrlZh => DependencyDownloadCatalog.IntelDriverUrlEn,
            DependencyDownloadCatalog.LenovoSupportUrlZh => DependencyDownloadCatalog.LenovoSupportUrlEn,
            _ => url,
        };
    }

    private void CopyEnvironmentDirectUrl(EnvironmentCheckItemViewModel item)
    {
        var url = item.DownloadSpec?.DirectUrl ?? item.Entry.OfficialPageUrl;
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        try
        {
            if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow.Clipboard: { } clipboard })
            {
                _ = clipboard.SetTextAsync(url);
                item.IsOperationError = false;
                item.OperationFeedbackText = IsEnglishLanguage
                    ? $"Copied official link: {url}"
                    : $"已复制官方直链：{url}";
            }
        }
        catch (Exception ex)
        {
            item.IsOperationError = true;
            item.OperationFeedbackText = ex.Message;
        }
    }

    private void OpenEnvironmentItemFolder(EnvironmentCheckItemViewModel item)
    {
        var candidate = !string.IsNullOrWhiteSpace(item.DownloadedInstallerPath) && File.Exists(item.DownloadedInstallerPath)
            ? item.DownloadedInstallerPath
            : item.Entry.LocalPath;
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return;
        }

        if (File.Exists(candidate))
        {
            OpenPathInExplorer(candidate, selectFile: true);
        }
        else if (Path.GetDirectoryName(candidate) is { } dir && Directory.Exists(dir))
        {
            OpenPathInExplorer(dir, selectFile: false);
        }
    }

    private void OpenHttpsUrlInBrowser(string? rawUrl, EnvironmentCheckItemViewModel item)
    {
        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri) ||
            !DependencyDownloadCatalog.IsAllowedHttpsUrl(uri))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = uri.AbsoluteUri,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            item.IsOperationError = true;
            item.OperationFeedbackText = ex.Message;
        }
    }

    private static void OpenPathInExplorer(string fullPath, bool selectFile)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = "explorer.exe",
            UseShellExecute = true,
        };
        if (selectFile)
        {
            startInfo.Arguments = $"/select,\"{fullPath}\"";
        }
        else
        {
            startInfo.Arguments = $"\"{fullPath}\"";
        }

        Process.Start(startInfo);
    }
}
