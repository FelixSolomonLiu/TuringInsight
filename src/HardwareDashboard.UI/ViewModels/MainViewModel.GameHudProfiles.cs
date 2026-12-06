// SPDX-License-Identifier: GPL-3.0-or-later

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.UI.ViewModels;

public partial class MainViewModel
{
    private IReadOnlyList<GameHudProcessProfile> _gameHudProfiles = [];

    [ObservableProperty] private string _gameHudProfileProcess = string.Empty;
    [ObservableProperty] private bool _gameHudProfileHidden;

    public IReadOnlyList<string> GameHudProfileNames =>
        _gameHudProfiles.Select(static item => item.ProcessName).ToArray();

    internal GameHudProcessProfile? GetGameHudProfile(string processName)
    {
        var name = GameOverlayPreferences.NormalizeProcessToken(processName);
        return _gameHudProfiles.FirstOrDefault(profile =>
            string.Equals(profile.ProcessName, name, StringComparison.OrdinalIgnoreCase));
    }

    private void LoadGameHudProfiles(IReadOnlyList<GameHudProcessProfile>? profiles)
    {
        _gameHudProfiles = GameHudProcessProfile.NormalizeAll(profiles);
        OnPropertyChanged(nameof(GameHudProfileNames));
    }

    [RelayCommand]
    private void SaveGameHudProcessProfile()
    {
        var name = GameOverlayPreferences.NormalizeProcessToken(GameHudProfileProcess);
        if (name.Length is 0 or > 96)
        {
            return;
        }

        var profile = new GameHudProcessProfile(name, !GameHudProfileHidden, CaptureGameHudPreferences());
        LoadGameHudProfiles([profile, .. _gameHudProfiles]);
        GameHudProfileProcess = name;
        SavePreferences();
    }

    [RelayCommand]
    private void LoadGameHudProcessProfile()
    {
        if (GetGameHudProfile(GameHudProfileProcess) is not { } profile)
        {
            return;
        }

        var global = CaptureGameHudPreferences();
        ApplyGameHudPreferences(profile.Appearance with
        {
            Enabled = global.Enabled,
            AutoStartWithGame = global.AutoStartWithGame,
            SetupCompleted = global.SetupCompleted,
            IncludedProcesses = global.IncludedProcesses,
            ExcludedProcesses = global.ExcludedProcesses,
        });
        GameHudProfileHidden = !profile.DisplayEnabled;
        SavePreferences();
    }

    [RelayCommand]
    private void RemoveGameHudProcessProfile()
    {
        var name = GameOverlayPreferences.NormalizeProcessToken(GameHudProfileProcess);
        LoadGameHudProfiles(_gameHudProfiles.Where(profile =>
            !string.Equals(profile.ProcessName, name, StringComparison.OrdinalIgnoreCase)).ToArray());
        SavePreferences();
    }
}
