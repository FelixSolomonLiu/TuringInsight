// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Input.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HardwareDashboard.Application;
using HardwareDashboard.Domain;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.UI.ViewModels;

public sealed partial class MainViewModel
{
    private string _cachedLocalDataSizeText = string.Empty;
    private long _cachedLocalDataSizeTimestamp;

    private string GetCachedLocalDataSizeText()
    {
        var now = Environment.TickCount64;
        if (!string.IsNullOrEmpty(_cachedLocalDataSizeText) && now - _cachedLocalDataSizeTimestamp < 30_000)
        {
            return _cachedLocalDataSizeText;
        }

        _cachedLocalDataSizeTimestamp = now;
        try
        {
            var dataDir = Path.GetDirectoryName(ProductDataPaths.LocalFile("preferences.json"));
            if (!string.IsNullOrWhiteSpace(dataDir) && Directory.Exists(dataDir))
            {
                var totalBytes = Directory.EnumerateFiles(dataDir, "*", SearchOption.AllDirectories)
                    .Sum(static f => new FileInfo(f).Length);
                _cachedLocalDataSizeText = FormatBytes((ulong)Math.Max(0L, totalBytes));
                return _cachedLocalDataSizeText;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        _cachedLocalDataSizeText = "--";
        return _cachedLocalDataSizeText;
    }

    public string AboutVersionSummaryText
    {
        get
        {
            var size = GetCachedLocalDataSizeText();
            var sizePart = size == "--"
                ? "%LOCALAPPDATA%\\TuringInsight"
                : (IsEnglishLanguage ? $"Local data {size}" : $"本地历史与配置 {size}");
            return IsEnglishLanguage
                ? $"TuringInsight {BuildIdentity.Current}  ·  {sizePart}"
                : $"图灵洞见 {BuildIdentity.Current}  ·  {sizePart}";
        }
    }

    [RelayCommand]
    private void OpenProductDataFolder()
    {
        try
        {
            var dataDir = Path.GetDirectoryName(ProductDataPaths.LocalFile("preferences.json"));
            if (!string.IsNullOrWhiteSpace(dataDir))
            {
                Directory.CreateDirectory(dataDir);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = dataDir,
                    UseShellExecute = true,
                });
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
        }
    }

    [RelayCommand]
    private void OpenConfigurationBackupFolder()
    {
        try
        {
            var dir = _configurationBackupService.DirectoryPath;
            Directory.CreateDirectory(dir);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = dir,
                UseShellExecute = true,
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
        }
    }

    [RelayCommand]
    private void OpenProjectRepository()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "https://github.com/FelixSolomonLiu/TuringInsight",
                UseShellExecute = true,
            });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
        }
    }

    // Settings Game HUD live examples
    public string GameHudLiveExamplesText =>
        $"CPU {CpuUsageText} {CpuTemperatureText} {CpuClockText}  |  GPU {GpuUsageText} {GpuTemperatureText} {GpuMemoryCompactText}  |  RAM {MemoryUsageText} {MemoryCapacityUsageText}";

    [RelayCommand]
    private void SelectPerformanceTab(string? tab)
    {
        SelectedPerformanceTab = tab is "Gpu" or "Memory" or "Io" ? tab : "Cpu";
    }

    [RelayCommand]
    private void SelectSettingsTab(string? tab)
    {
        SelectedSettingsTab = tab is "Sampling" or "QuickOverview" or "GameHud" or "Environment" or "About" ? tab : "General";
    }

    [RelayCommand]
    private void SelectAlertSeverityFilter(string? severity)
    {
        SelectedAlertSeverityFilter = severity is "Warning" or "Critical" ? severity : "All";
    }

    [RelayCommand]
    private void ToggleSensorIssuesOnly()
    {
        ShowSensorIssuesOnly = !ShowSensorIssuesOnly;
        if (ShowSensorIssuesOnly)
        {
            ShowGoodSensorsOnly = false;
        }

        UpdateSensorFilter();
    }

    [RelayCommand]
    private void ToggleGoodSensorsOnly()
    {
        ShowGoodSensorsOnly = !ShowGoodSensorsOnly;
        if (ShowGoodSensorsOnly)
        {
            ShowSensorIssuesOnly = false;
        }

        UpdateSensorFilter();
    }

    [RelayCommand]
    private void InspectSensor(SensorReadingItemViewModel? sensor)
    {
        InspectedSensor = sensor;
        foreach (var item in AllSensorReadings)
        {
            item.IsInspected = sensor is not null && string.Equals(item.Id, sensor.Id, StringComparison.Ordinal);
        }

        if (sensor is not null)
        {
            sensor.IsInspected = true;
            BeginSensorAliasEdit(sensor);
        }

        NotifyInspectedSensorChanged();
    }

    [RelayCommand]
    private void ToggleInspectedSensorFavorite()
    {
        if (InspectedSensor is null)
        {
            return;
        }

        ToggleSensorFavoriteCommand.Execute(InspectedSensor);
        NotifyInspectedSensorChanged();
        OnPropertyChanged(nameof(PinnedFavoriteSensors));
        OnPropertyChanged(nameof(OverviewFocusSensorsHeadingText));
    }

    [RelayCommand]
    private void CreateAlertFromInspectedSensor()
    {
        if (InspectedSensor is null)
        {
            return;
        }

        JumpToPersistentSensor(InspectedSensor.Id);
    }

    [RelayCommand]
    private void ViewHistoryFromInspectedSensor()
    {
        if (InspectedSensor is null)
        {
            return;
        }

        JumpToPersistentSensor(InspectedSensor.Id);
    }

    [RelayCommand]
    private void FocusAlertRow(AlertEventItemViewModel? alert)
    {
        if (alert is null)
        {
            return;
        }

        HistoryFocusAlert = alert;
        JumpToHistoryAlert();
    }

    [RelayCommand]
    private void NavigateToSettingsFromCapabilities()
    {
        NavigateToPage("Settings");
    }

    [RelayCommand]
    private void NavigateToCapabilitiesFromChrome()
    {
        NavigateToPage("Capabilities");
    }

    [RelayCommand]
    private void NavigateToHistoryFromHeader()
    {
        NavigateToPage("History");
    }

    public string BuildSanitizedHardwareSpecSheet()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# {Text.Get("AppName")} · Hardware Spec Sheet");
        sb.AppendLine($"- {Text.Get("Machine")}: {LocalMachineText}");
        sb.AppendLine($"- {Text.Get("OperatingSystem")}: {LocalOperatingSystemText} ({LocalArchitectureText})");
        foreach (var group in LocalHardwareGroups)
        {
            sb.AppendLine($"- {group.Label}: {group.Summary}");
        }

        return sb.ToString().TrimEnd();
    }

    public void MarkHardwareSpecCopied()
    {
        HardwareSpecCopyStatusText = Text.Get("HardwareCopySpecCopied");
    }

    [RelayCommand]
    private void SelectSavedAlertRule(SavedAlertRuleItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        JumpToPersistentSensor(item.SensorId);
    }

    private void NotifySavedAlertRulesChanged()
    {
        OnPropertyChanged(nameof(SavedAlertRuleItems));
        OnPropertyChanged(nameof(HasSavedAlertRules));
        OnPropertyChanged(nameof(HasNoSavedAlertRules));
        OnPropertyChanged(nameof(HasAlertRuleStatusSummary));
        OnPropertyChanged(nameof(AlertRuleStatusSummaryText));
        OnPropertyChanged(nameof(CustomAlertRulesSettingSummaryText));
    }
}
