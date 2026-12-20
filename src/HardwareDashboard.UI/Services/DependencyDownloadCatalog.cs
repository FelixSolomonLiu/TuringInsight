// SPDX-License-Identifier: GPL-3.0-or-later

namespace HardwareDashboard.UI.Services;

/// <summary>
/// Compile-time whitelist of verified primary upstream HTTPS URLs and expected cryptographic hashes.
/// Arbitrary or user-modified URLs are rejected by the in-app downloader.
/// </summary>
public static class DependencyDownloadCatalog
{
    /// <summary>Pinned official Intel PresentMon 2.6.0 x64 console binary SHA-256 from THIRD_PARTY.md.</summary>
    public const string PresentMon260Sha256 =
        "B2A706BC6AD475749E3B7E3409263AA1E6906D45BDCF993F6DBC0F660188F1AF";

    public const string TuringInsightReleasesLatestPage =
        "https://github.com/FelixSolomonLiu/TuringInsight/releases/latest";

    public const string TuringInsightReleasesLatestApi =
        "https://api.github.com/repos/FelixSolomonLiu/TuringInsight/releases/latest";

    public const string NvidiaDriverUrlZh = "https://www.nvidia.cn/Download/index.aspx?lang=cn";
    public const string NvidiaDriverUrlEn = "https://www.nvidia.com/Download/index.aspx";
    public const string AmdDriverUrlZh = "https://www.amd.com/zh-cn/support/download/drivers.html";
    public const string AmdDriverUrlEn = "https://www.amd.com/en/support/download/drivers.html";
    public const string IntelDriverUrlZh = "https://www.intel.cn/content/www/cn/zh/download/785597/intel-arc-iris-xe-graphics-windows.html";
    public const string IntelDriverUrlEn = "https://www.intel.com/content/www/us/en/download/785597/intel-arc-iris-xe-graphics-windows.html";
    public const string LenovoSupportUrlZh = "https://newsupport.lenovo.com.cn/";
    public const string LenovoSupportUrlEn = "https://pcsupport.lenovo.com/";

    private static readonly IReadOnlyDictionary<string, DependencyDownloadSpec> Specs =
        new Dictionary<string, DependencyDownloadSpec>(StringComparer.Ordinal)
        {
            ["presentmon-2.6.0"] = new(
                "presentmon-2.6.0",
                "Intel PresentMon 2.6.0 逐帧采集器",
                "Intel PresentMon 2.6.0 Frame Monitor",
                "https://github.com/GameTechDev/PresentMon/releases/download/v2.6.0/PresentMon-2.6.0-x64.exe",
                "https://github.com/GameTechDev/PresentMon/releases/tag/v2.6.0",
                "PresentMon-2.6.0-x64.exe",
                DependencyInstallMode.AutoDeploySingleFile,
                ExpectedSha256: PresentMon260Sha256,
                TargetRelativePath: @"Tools\PresentMon\PresentMon-2.6.0-x64.exe"),

            ["companion-agent"] = new(
                "companion-agent",
                "TuringInsight.Agent 隔离采集守护进程",
                "TuringInsight.Agent Isolated Companion",
                TuringInsightReleasesLatestPage,
                TuringInsightReleasesLatestPage,
                "TuringInsight.Agent.exe",
                DependencyInstallMode.RestoreCompanionFromOfficialRelease,
                TargetRelativePath: "TuringInsight.Agent.exe"),

            ["companion-overlay"] = new(
                "companion-overlay",
                "TuringInsight.Overlay 独立游戏 HUD 进程",
                "TuringInsight.Overlay Standalone Game HUD",
                TuringInsightReleasesLatestPage,
                TuringInsightReleasesLatestPage,
                "TuringInsight.Overlay.exe",
                DependencyInstallMode.RestoreCompanionFromOfficialRelease,
                TargetRelativePath: "TuringInsight.Overlay.exe"),

            ["pawnio-setup"] = new(
                "pawnio-setup",
                "PawnIO 签名硬件访问驱动安装包",
                "PawnIO Signed Hardware-Access Driver Setup",
                "https://github.com/namazso/PawnIO.Setup/releases/latest/download/PawnIO_setup.exe",
                "https://pawnio.eu/",
                "PawnIO_setup.exe",
                DependencyInstallMode.SaveToUserDownloads,
                VerifyAuthenticode: true),

            ["lhm-0.9.6"] = new(
                "lhm-0.9.6",
                "LibreHardwareMonitor v0.9.6 独立版 (.zip)",
                "LibreHardwareMonitor v0.9.6 Standalone (.zip)",
                "https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases/download/v0.9.6/LibreHardwareMonitor.zip",
                "https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases/tag/v0.9.6",
                "LibreHardwareMonitor-v0.9.6.zip",
                DependencyInstallMode.SaveToUserDownloads),

            ["dotnet10-desktop-x64"] = new(
                "dotnet10-desktop-x64",
                "Microsoft .NET 10 Desktop Runtime (win-x64)",
                "Microsoft .NET 10 Desktop Runtime (win-x64)",
                "https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe",
                "https://dotnet.microsoft.com/download/dotnet/10.0",
                "windowsdesktop-runtime-10.0-win-x64.exe",
                DependencyInstallMode.SaveToUserDownloads,
                VerifyAuthenticode: true),
        };

    private static readonly HashSet<string> AllowedHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "github.com",
        "api.github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com",
        "aka.ms",
        "dotnet.microsoft.com",
        "builds.dotnet.microsoft.com",
        "download.visualstudio.microsoft.com",
        "pawnio.eu",
        "www.nvidia.cn",
        "www.nvidia.com",
        "www.amd.com",
        "www.intel.cn",
        "www.intel.com",
        "newsupport.lenovo.com.cn",
        "pcsupport.lenovo.com",
    };

    public static IReadOnlyDictionary<string, DependencyDownloadSpec> All => Specs;

    public static DependencyDownloadSpec? TryGet(string? specId) =>
        !string.IsNullOrWhiteSpace(specId) && Specs.TryGetValue(specId, out var spec) ? spec : null;

    public static bool IsAllowedHttpsUrl(Uri? uri) =>
        uri is not null &&
        uri.IsAbsoluteUri &&
        string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
        AllowedHosts.Contains(uri.Host);

    public static string GetGpuOfficialUrl(string gpuVendor, bool english) => gpuVendor switch
    {
        "NVIDIA" => english ? NvidiaDriverUrlEn : NvidiaDriverUrlZh,
        "AMD" => english ? AmdDriverUrlEn : AmdDriverUrlZh,
        "Intel" => english ? IntelDriverUrlEn : IntelDriverUrlZh,
        _ => english ? NvidiaDriverUrlEn : NvidiaDriverUrlZh,
    };
}
