// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.UI.ViewModels;

public sealed record AboutDependencyItem(string Name, string Version, string Role, string License);

public sealed partial class MainViewModel
{
    [ObservableProperty] private string _updateCheckStatusText = string.Empty;
    [ObservableProperty] private bool _isCheckingForUpdates;
    public bool HasUpdateCheckStatus => !string.IsNullOrWhiteSpace(UpdateCheckStatusText);
    partial void OnUpdateCheckStatusTextChanged(string value) => OnPropertyChanged(nameof(HasUpdateCheckStatus));

    [RelayCommand]
    private async Task CheckForUpdatesAsync()
    {
        if (IsCheckingForUpdates)
        {
            return;
        }

        IsCheckingForUpdates = true;
        UpdateCheckStatusText = IsEnglishLanguage ? "Checking GitHub Releases..." : "正在查询 GitHub Releases…";
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("TuringInsight-UpdateCheck/1.0");
            using var response = await client.GetAsync(
                "https://api.github.com/repos/FelixSolomonLiu/TuringInsight/releases/latest").ConfigureAwait(true);
            if (!response.IsSuccessStatusCode)
            {
                UpdateCheckStatusText = IsEnglishLanguage
                    ? $"Check failed (HTTP {(int)response.StatusCode})"
                    : $"检查失败（HTTP {(int)response.StatusCode}）";
                return;
            }

            await using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(true);
            using var doc = await JsonDocument.ParseAsync(stream).ConfigureAwait(true);
            var tag = doc.RootElement.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString() : null;
            if (string.IsNullOrWhiteSpace(tag))
            {
                UpdateCheckStatusText = IsEnglishLanguage ? "No release tag found." : "未检测到发行标签。";
                return;
            }

            var current = $"v{BuildIdentity.Current.Replace("+", "-", StringComparison.Ordinal)}";
            UpdateCheckStatusText = string.Equals(tag, current, StringComparison.OrdinalIgnoreCase)
                ? (IsEnglishLanguage ? $"Up to date ({current})" : $"已是最新版本（{current}）")
                : (IsEnglishLanguage ? $"Latest available: {tag} (current {current})" : $"发现新版本：{tag}（当前 {current}）");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            UpdateCheckStatusText = IsEnglishLanguage
                ? "Unable to reach GitHub (offline or timed out)."
                : "无法连接 GitHub（离线或超时）。";
        }
        finally
        {
            IsCheckingForUpdates = false;
        }
    }

    public bool IsSettingsTabAbout => SelectedSettingsTab == "About";

    public string AboutBuildVersionText => BuildIdentity.Current;

    public string AboutRuntimeText =>
        $".NET {Environment.Version}  ·  {RuntimeInformation.OSArchitecture}";

    public string AboutOperatingSystemText =>
        RuntimeInformation.OSDescription.Trim();

    public string AboutActiveThemeText
    {
        get
        {
            var pack = ThemePackCatalog.Get(SelectedTheme);
            return IsEnglishLanguage ? $"{pack.NameEn} ({pack.TagEn})" : $"{pack.NameZh}（{pack.TagZh}）";
        }
    }

    public string AboutLocalDataText
    {
        get
        {
            var size = GetCachedLocalDataSizeText();
            return size == "--"
                ? "%LOCALAPPDATA%\\TuringInsight"
                : (IsEnglishLanguage ? $"{size}  ·  Local user directory" : $"{size}  ·  当前用户目录");
        }
    }

    public string AboutAuthorHandleText => "FelixSolomonLiu  (L1u0pen)";

    public string AboutShortcutSummaryText =>
        IsEnglishLanguage
            ? "Ctrl + Shift + Space  Quick Overview   ·   Ctrl + Shift + O  Game HUD"
            : "Ctrl + Shift + Space  快捷总览   ·   Ctrl + Shift + O  游戏 HUD";

    public IReadOnlyList<AboutDependencyItem> AboutThirdPartyItems => IsEnglishLanguage
        ?
        [
            new(".NET", "10.0", "Runtime & SDK", "MIT"),
            new("Avalonia", "12.1.3", "Cross-platform desktop UI", "MIT"),
            new("CommunityToolkit.Mvvm", "8.4.2", "MVVM helpers", "MIT"),
            new("LibreHardwareMonitorLib", "0.9.6", "Read-only sensor telemetry", "MPL-2.0"),
            new("Microsoft.Data.Sqlite", "10.0.12", "30-day local history DB", "MIT"),
            new("PresentMon Console", "2.6.0", "Zero-injection game frame ETW", "MIT"),
            new("Font Awesome 6 Free", "v6", "Solid hardware & UI icons", "CC BY 4.0"),
            new("Lucide Icons", "SVG", "Network & settings icons", "ISC / MIT"),
            new("IBM Plex Sans / Mono", "OFL", "Latin & tabular metric fonts", "SIL OFL-1.1"),
            new("Noto Sans CJK SC", "VF", "Simplified Chinese UI font", "SIL OFL-1.1"),
        ]
        :
        [
            new(".NET", "10.0", "运行时与 SDK", "MIT"),
            new("Avalonia", "12.1.3", "跨平台桌面 UI 框架", "MIT"),
            new("CommunityToolkit.Mvvm", "8.4.2", "MVVM 基础设施", "MIT"),
            new("LibreHardwareMonitorLib", "0.9.6", "只读传感器遥测采集", "MPL-2.0"),
            new("Microsoft.Data.Sqlite", "10.0.12", "30 天本地历史数据库", "MIT"),
            new("PresentMon Console", "2.6.0", "零注入游戏帧率 ETW 采集", "MIT"),
            new("Font Awesome 6 Free", "v6", "实心硬件与界面图标", "CC BY 4.0"),
            new("Lucide Icons", "SVG", "网络与设置线条图标", "ISC / MIT"),
            new("IBM Plex Sans / Mono", "OFL", "拉丁字符与等宽数字字体", "SIL OFL-1.1"),
            new("Noto Sans CJK SC", "VF", "简体中文界面字体", "SIL OFL-1.1"),
        ];

    public string BuildSanitizedAboutInfoText()
    {
        var pack = ThemePackCatalog.Get(SelectedTheme);
        return string.Join(
            Environment.NewLine,
            [
                $"App: TuringInsight (图灵洞见) {BuildIdentity.Current}",
                $"Author: FelixSolomonLiu (L1u0pen)",
                $"License: GPL-3.0-or-later",
                $"OS: {RuntimeInformation.OSDescription.Trim()}",
                $"Runtime: .NET {Environment.Version} ({RuntimeInformation.OSArchitecture})",
                $"Theme: {pack.Id} ({pack.NameEn})",
                $"Language: {(IsEnglishLanguage ? "English" : "zh-CN")}",
                $"Local Data: {GetCachedLocalDataSizeText()}",
                $"Repo: https://github.com/FelixSolomonLiu/TuringInsight",
            ]);
    }

    [RelayCommand]
    private void OpenExternalProjectLink(string? target)
    {
        var url = target switch
        {
            "Repo" => "https://github.com/FelixSolomonLiu/TuringInsight",
            "Author" => "https://github.com/FelixSolomonLiu",
            "Releases" => "https://github.com/FelixSolomonLiu/TuringInsight/releases/latest",
            "Issues" => "https://github.com/FelixSolomonLiu/TuringInsight/issues/new",
            "Contributing" => "https://github.com/FelixSolomonLiu/TuringInsight/blob/main/CONTRIBUTING.md",
            "Security" => "https://github.com/FelixSolomonLiu/TuringInsight/blob/main/SECURITY.md",
            "License" => "https://github.com/FelixSolomonLiu/TuringInsight/blob/main/LICENSE",
            "ThirdParty" => "https://github.com/FelixSolomonLiu/TuringInsight/blob/main/THIRD_PARTY.md",
            _ => null,
        };
        if (url is null)
        {
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true,
            });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
        }
    }

    private void NotifyAboutProperties()
    {
        OnPropertyChanged(nameof(AboutActiveThemeText));
        OnPropertyChanged(nameof(AboutLocalDataText));
        OnPropertyChanged(nameof(AboutShortcutSummaryText));
        OnPropertyChanged(nameof(AboutThirdPartyItems));
    }
}
