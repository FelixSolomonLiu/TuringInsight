// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.UI.ViewModels;

public sealed partial class EnvironmentCheckItemViewModel : ViewModelBase
{
    private readonly UiTextCatalog _text;
    private readonly Func<EnvironmentCheckItemViewModel, Task> _executePrimaryAsync;
    private readonly Action<EnvironmentCheckItemViewModel> _openBrowserDownload;
    private readonly Action<EnvironmentCheckItemViewModel> _copyDirectUrl;
    private readonly Action<EnvironmentCheckItemViewModel> _openOfficialWebsite;
    private readonly Action<EnvironmentCheckItemViewModel> _openLocalFolder;
    private readonly Action<EnvironmentCheckItemViewModel> _launchInstaller;
    private CancellationTokenSource? _downloadCts;

    [ObservableProperty]
    private EnvironmentCheckEntry _entry;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private double _downloadPercent;

    [ObservableProperty]
    private bool _isProgressIndeterminate;

    [ObservableProperty]
    private string _progressText = string.Empty;

    [ObservableProperty]
    private string _operationFeedbackText = string.Empty;

    [ObservableProperty]
    private bool _isOperationError;

    [ObservableProperty]
    private string? _downloadedInstallerPath;

    public EnvironmentCheckItemViewModel(
        EnvironmentCheckEntry entry,
        UiTextCatalog text,
        Func<EnvironmentCheckItemViewModel, Task> executePrimaryAsync,
        Action<EnvironmentCheckItemViewModel> openBrowserDownload,
        Action<EnvironmentCheckItemViewModel> copyDirectUrl,
        Action<EnvironmentCheckItemViewModel> openOfficialWebsite,
        Action<EnvironmentCheckItemViewModel> openLocalFolder,
        Action<EnvironmentCheckItemViewModel> launchInstaller)
    {
        _entry = entry ?? throw new ArgumentNullException(nameof(entry));
        _text = text ?? throw new ArgumentNullException(nameof(text));
        _executePrimaryAsync = executePrimaryAsync ?? throw new ArgumentNullException(nameof(executePrimaryAsync));
        _openBrowserDownload = openBrowserDownload ?? throw new ArgumentNullException(nameof(openBrowserDownload));
        _copyDirectUrl = copyDirectUrl ?? throw new ArgumentNullException(nameof(copyDirectUrl));
        _openOfficialWebsite = openOfficialWebsite ?? throw new ArgumentNullException(nameof(openOfficialWebsite));
        _openLocalFolder = openLocalFolder ?? throw new ArgumentNullException(nameof(openLocalFolder));
        _launchInstaller = launchInstaller ?? throw new ArgumentNullException(nameof(launchInstaller));
    }

    public string Id => Entry.Id;

    public EnvironmentCheckCategory Category => Entry.Category;

    public bool IsEnglish => _text.Language == UiLanguage.English;

    public string Title => IsEnglish ? Entry.TitleEn : Entry.TitleZh;

    public string StatusText => IsEnglish ? Entry.StatusTextEn : Entry.StatusTextZh;

    public string ImpactLabelText => _text.Get("EnvMissingImpactPrefix");

    public string ImpactText => IsEnglish ? Entry.ImpactTextEn : Entry.ImpactTextZh;

    public string FullImpactText => ImpactLabelText + ImpactText;

    public bool IsReady => Entry.Health == EnvironmentItemHealth.Ready;

    public bool IsSignOutRequired => Entry.Health == EnvironmentItemHealth.SignOutRequired;

    public bool IsActionRequired => Entry.Health == EnvironmentItemHealth.ActionRequired;

    public bool IsWarningBadge => Entry.Health is EnvironmentItemHealth.ActionRequired or EnvironmentItemHealth.SignOutRequired;

    public bool IsOptionalBadge => Entry.Health == EnvironmentItemHealth.OptionalInactive;

    public bool IsNotApplicableBadge => Entry.Health == EnvironmentItemHealth.NotApplicable;

    public Geometry StatusIconGeometry => Entry.Health switch
    {
        EnvironmentItemHealth.Ready => UiIconCatalog.Healthy,
        EnvironmentItemHealth.SignOutRequired => UiIconCatalog.Warning,
        EnvironmentItemHealth.ActionRequired => UiIconCatalog.Warning,
        EnvironmentItemHealth.OptionalInactive => UiIconCatalog.Server,
        _ => UiIconCatalog.Shield,
    };

    public string HealthBadgeText => Entry.Health switch
    {
        EnvironmentItemHealth.Ready => _text.Get("EnvBadgeReady"),
        EnvironmentItemHealth.SignOutRequired => _text.Get("EnvBadgeSignOut"),
        EnvironmentItemHealth.ActionRequired => _text.Get("EnvBadgeActionRequired"),
        EnvironmentItemHealth.OptionalInactive => _text.Get("EnvBadgeOptional"),
        _ => _text.Get("EnvBadgeNotApplicable"),
    };

    public DependencyDownloadSpec? DownloadSpec => DependencyDownloadCatalog.TryGet(Entry.DownloadSpecId);

    public bool HasPrimaryAction => !IsBusy && !CanLaunchDownloadedInstaller && Entry.PrimaryAction != EnvironmentActionKind.None;

    public bool CanLaunchDownloadedInstaller =>
        !IsBusy &&
        !string.IsNullOrWhiteSpace(DownloadedInstallerPath) &&
        File.Exists(DownloadedInstallerPath);

    public string PrimaryActionText => Entry.PrimaryAction switch
    {
        EnvironmentActionKind.DirectDownload => Entry.DownloadSpecId is "presentmon-2.6.0" or "companion-agent" or "companion-overlay"
            ? _text.Get("EnvActionDownloadAutoDeploy")
            : _text.Get("EnvActionDirectDownload"),
        EnvironmentActionKind.OpenOfficialUrl => _text.Get("EnvActionOpenOfficialDriver"),
        EnvironmentActionKind.GrantPresentMonAccess => _text.Get("EnvActionGrantEtwAccess"),
        EnvironmentActionKind.EnableOrElevateAgent => _text.Get("EnvActionAuthorizeAgent"),
        EnvironmentActionKind.RebuildPdhCounters => _text.Get("EnvActionRebuildPdh"),
        EnvironmentActionKind.CheckRepairSqlite => _text.Get("EnvActionCheckSqlite"),
        EnvironmentActionKind.PreviewGameHud => _text.Get("EnvActionPreviewHud"),
        EnvironmentActionKind.OpenServicesMsc => _text.Get("EnvActionOpenServices"),
        _ => string.Empty,
    };

    public string LaunchInstallerText => DownloadedInstallerPath?.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) == true
        ? _text.Get("EnvActionRevealArchive")
        : _text.Get("EnvActionLaunchInstaller");

    public string CancelText => _text.Get("MinimizePromptCancel");

    public string MoreButtonText => _text.Get("EnvActionMore");

    public string MenuBrowserDownloadText => _text.Get("EnvMenuBrowserDownload");

    public string MenuCopyUrlText => _text.Get("EnvMenuCopyDirectUrl");

    public string MenuOfficialSiteText => _text.Get("EnvMenuOfficialWebsite");

    public string MenuImportLocalText => _text.Get("EnvMenuImportLocalFile");

    public string MenuOpenFolderText => _text.Get("EnvMenuOpenFolder");

    public bool HasDownloadUrl => DownloadSpec is not null;

    public bool HasOfficialWebsite => !string.IsNullOrWhiteSpace(Entry.OfficialPageUrl) || DownloadSpec is not null;

    public bool CanImportLocalFile => DownloadSpec is not null;

    public bool HasLocalFolder =>
        (!string.IsNullOrWhiteSpace(DownloadedInstallerPath) && File.Exists(DownloadedInstallerPath)) ||
        (!string.IsNullOrWhiteSpace(Entry.LocalPath) &&
         (File.Exists(Entry.LocalPath) || Directory.Exists(Path.GetDirectoryName(Entry.LocalPath))));

    public bool HasMoreMenu => HasDownloadUrl || HasOfficialWebsite || CanImportLocalFile || HasLocalFolder;

    public bool HasOperationFeedback => !string.IsNullOrWhiteSpace(OperationFeedbackText);

    public CancellationToken BeginDownloadSession()
    {
        _downloadCts?.Cancel();
        _downloadCts?.Dispose();
        _downloadCts = new CancellationTokenSource();
        IsBusy = true;
        IsProgressIndeterminate = true;
        DownloadPercent = 0;
        OperationFeedbackText = string.Empty;
        IsOperationError = false;
        return _downloadCts.Token;
    }

    public void EndDownloadSession()
    {
        IsBusy = false;
        ProgressText = string.Empty;
    }

    public void UpdateEntry(EnvironmentCheckEntry updated)
    {
        Entry = updated;
        RefreshLanguage();
    }

    public void RefreshLanguage()
    {
        OnPropertyChanged(nameof(IsEnglish));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(ImpactLabelText));
        OnPropertyChanged(nameof(ImpactText));
        OnPropertyChanged(nameof(FullImpactText));
        OnPropertyChanged(nameof(IsReady));
        OnPropertyChanged(nameof(IsSignOutRequired));
        OnPropertyChanged(nameof(IsActionRequired));
        OnPropertyChanged(nameof(IsWarningBadge));
        OnPropertyChanged(nameof(IsOptionalBadge));
        OnPropertyChanged(nameof(IsNotApplicableBadge));
        OnPropertyChanged(nameof(StatusIconGeometry));
        OnPropertyChanged(nameof(HealthBadgeText));
        OnPropertyChanged(nameof(HasPrimaryAction));
        OnPropertyChanged(nameof(CanLaunchDownloadedInstaller));
        OnPropertyChanged(nameof(PrimaryActionText));
        OnPropertyChanged(nameof(LaunchInstallerText));
        OnPropertyChanged(nameof(CancelText));
        OnPropertyChanged(nameof(MoreButtonText));
        OnPropertyChanged(nameof(MenuBrowserDownloadText));
        OnPropertyChanged(nameof(MenuCopyUrlText));
        OnPropertyChanged(nameof(MenuOfficialSiteText));
        OnPropertyChanged(nameof(MenuImportLocalText));
        OnPropertyChanged(nameof(MenuOpenFolderText));
        OnPropertyChanged(nameof(HasDownloadUrl));
        OnPropertyChanged(nameof(HasOfficialWebsite));
        OnPropertyChanged(nameof(CanImportLocalFile));
        OnPropertyChanged(nameof(HasLocalFolder));
        OnPropertyChanged(nameof(HasMoreMenu));
    }

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(HasPrimaryAction));
        OnPropertyChanged(nameof(CanLaunchDownloadedInstaller));
    }

    partial void OnDownloadedInstallerPathChanged(string? value)
    {
        OnPropertyChanged(nameof(HasPrimaryAction));
        OnPropertyChanged(nameof(CanLaunchDownloadedInstaller));
        OnPropertyChanged(nameof(LaunchInstallerText));
        OnPropertyChanged(nameof(HasLocalFolder));
        OnPropertyChanged(nameof(HasMoreMenu));
    }

    partial void OnOperationFeedbackTextChanged(string value) =>
        OnPropertyChanged(nameof(HasOperationFeedback));

    [RelayCommand]
    private async Task ExecutePrimaryActionAsync()
    {
        if (IsBusy)
        {
            return;
        }

        await _executePrimaryAsync(this).ConfigureAwait(true);
    }

    [RelayCommand]
    private void CancelDownload()
    {
        _downloadCts?.Cancel();
    }

    [RelayCommand]
    private void LaunchDownloadedInstaller()
    {
        _launchInstaller(this);
    }

    [RelayCommand]
    private void OpenBrowserDownload()
    {
        _openBrowserDownload(this);
    }

    [RelayCommand]
    private void CopyDirectUrl()
    {
        _copyDirectUrl(this);
    }

    [RelayCommand]
    private void OpenOfficialWebsite()
    {
        _openOfficialWebsite(this);
    }

    [RelayCommand]
    private void OpenLocalFolder()
    {
        _openLocalFolder(this);
    }
}
