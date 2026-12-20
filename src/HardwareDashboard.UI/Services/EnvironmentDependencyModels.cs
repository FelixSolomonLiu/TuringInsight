// SPDX-License-Identifier: GPL-3.0-or-later

namespace HardwareDashboard.UI.Services;

public enum EnvironmentCheckCategory
{
    Companion,
    Drivers,
    Permissions,
    Optional,
}

public enum EnvironmentItemHealth
{
    Ready,
    SignOutRequired,
    ActionRequired,
    OptionalInactive,
    NotApplicable,
}

public enum EnvironmentActionKind
{
    None,
    DirectDownload,
    OpenOfficialUrl,
    GrantPresentMonAccess,
    EnableOrElevateAgent,
    RebuildPdhCounters,
    CheckRepairSqlite,
    PreviewGameHud,
    OpenServicesMsc,
}

public sealed record EnvironmentCheckEntry(
    string Id,
    EnvironmentCheckCategory Category,
    EnvironmentItemHealth Health,
    string TitleZh,
    string TitleEn,
    string StatusTextZh,
    string StatusTextEn,
    string ImpactTextZh,
    string ImpactTextEn,
    EnvironmentActionKind PrimaryAction,
    string? DownloadSpecId = null,
    string? OfficialPageUrl = null,
    string? LocalPath = null);

public sealed record EnvironmentReadinessReport(
    DateTimeOffset InspectedAt,
    IReadOnlyList<EnvironmentCheckEntry> Entries,
    int ReadyCount,
    int ActionRequiredCount,
    int OptionalCount,
    string ImpactHeadlineZh,
    string ImpactHeadlineEn);

public enum DependencyInstallMode
{
    /// <summary>Verify locked SHA-256 and atomically deploy directly to the target runtime path.</summary>
    AutoDeploySingleFile,

    /// <summary>Download official portable ZIP + SHA256SUMS.txt, verify hash, and extract the named companion executable.</summary>
    RestoreCompanionFromOfficialRelease,

    /// <summary>Save installer/archive to the user's Downloads\TuringInsight-Downloads folder for explicit user launch.</summary>
    SaveToUserDownloads,
}

public sealed record DependencyDownloadSpec(
    string Id,
    string DisplayNameZh,
    string DisplayNameEn,
    string DirectUrl,
    string OfficialPageUrl,
    string FileName,
    DependencyInstallMode InstallMode,
    string? ExpectedSha256 = null,
    string? TargetRelativePath = null,
    bool VerifyAuthenticode = false);

public sealed record DependencyDownloadProgress(
    string SpecId,
    long BytesReceived,
    long? TotalBytes,
    string PhaseZh,
    string PhaseEn)
{
    public double? Percent => TotalBytes is > 0
        ? Math.Clamp(BytesReceived * 100d / TotalBytes.Value, 0d, 100d)
        : null;
}

public sealed record DependencyDownloadResult(
    bool Succeeded,
    bool AutoDeployed,
    string? SavedFilePath,
    string? Sha256Hex,
    bool? AuthenticodeValid,
    string MessageZh,
    string MessageEn);
