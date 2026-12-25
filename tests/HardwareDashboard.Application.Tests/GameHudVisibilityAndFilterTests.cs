// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Contracts;
using HardwareDashboard.Overlay.Controls;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class GameHudVisibilityAndFilterTests
{
    [Theory]
    [InlineData("WeChat.exe")]
    [InlineData("Weixin")]
    [InlineData("QQ")]
    [InlineData("steamwebhelper")]
    [InlineData("Discord")]
    [InlineData("PotPlayerMini64")]
    [InlineData("wallpaper64")]
    [InlineData("WindowsTerminal")]
    [InlineData("msedgewebview2")]
    [InlineData("NVIDIA Overlay")]
    [InlineData("obs64")]
    [InlineData("TuringInsight")]
    [InlineData("   ")]
    public void ForegroundWindowProbe_ExcludesNonGameDesktopApps(string processName)
    {
        Assert.True(ForegroundWindowProbe.IsExcludedProcess(processName));
    }

    [Theory]
    [InlineData("Cyberpunk2077")]
    [InlineData("cs2.exe")]
    [InlineData("eldenring")]
    [InlineData("BlackMythWukong")]
    public void ForegroundWindowProbe_AllowsActualGames(string processName)
    {
        Assert.False(ForegroundWindowProbe.IsExcludedProcess(processName));
    }

    [Fact]
    public void ShouldShowOverlay_NeverShowsWhenDisabledOrNoGame()
    {
        Assert.False(GameOverlayCoordinator.ShouldShowOverlay(
            manualEnabled: false,
            autoEnabled: false,
            manualHidden: false,
            hasConnectedGame: true,
            autoSuppressed: false,
            profileAllows: true));

        Assert.False(GameOverlayCoordinator.ShouldShowOverlay(
            manualEnabled: false,
            autoEnabled: true,
            manualHidden: false,
            hasConnectedGame: false,
            autoSuppressed: false,
            profileAllows: true));

        Assert.False(GameOverlayCoordinator.ShouldShowOverlay(
            manualEnabled: false,
            autoEnabled: true,
            manualHidden: false,
            hasConnectedGame: true,
            autoSuppressed: true,
            profileAllows: true));

        Assert.False(GameOverlayCoordinator.ShouldShowOverlay(
            manualEnabled: true,
            autoEnabled: true,
            manualHidden: false,
            hasConnectedGame: true,
            autoSuppressed: false,
            profileAllows: false));
    }

    [Fact]
    public void ShouldShowOverlay_ShowsForManualOrUnpressedAutoGame()
    {
        Assert.True(GameOverlayCoordinator.ShouldShowOverlay(
            manualEnabled: true,
            autoEnabled: false,
            manualHidden: false,
            hasConnectedGame: false,
            autoSuppressed: false,
            profileAllows: true));

        Assert.True(GameOverlayCoordinator.ShouldShowOverlay(
            manualEnabled: false,
            autoEnabled: true,
            manualHidden: false,
            hasConnectedGame: true,
            autoSuppressed: false,
            profileAllows: true));
    }

    [Fact]
    public void KeepCaptureDuringForegroundLoss_RespectsFocusGraceWindow()
    {
        Assert.True(GameOverlayCoordinator.KeepCaptureDuringForegroundLoss(1234, 1234, TimeSpan.FromSeconds(1)));
        Assert.False(GameOverlayCoordinator.KeepCaptureDuringForegroundLoss(1234, 5678, TimeSpan.FromSeconds(0.5)));
        Assert.False(GameOverlayCoordinator.KeepCaptureDuringForegroundLoss(1234, 1234, TimeSpan.FromSeconds(2)));
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, true, true, true)]
    [InlineData(true, true, false, true)]
    [InlineData(true, true, true, true)]
    public void ShouldShowOverlay_MatchesThreeStateModeMatrix(
        bool manualEnabled,
        bool autoEnabled,
        bool hasConnectedGame,
        bool expectedVisible)
    {
        var actual = GameOverlayCoordinator.ShouldShowOverlay(
            manualEnabled,
            autoEnabled,
            manualHidden: false,
            hasConnectedGame,
            autoSuppressed: false,
            profileAllows: true);
        Assert.Equal(expectedVisible, actual);
    }

    [Fact]
    public void DiagnosticLayoutSizing_MatchesViewModelPreviewHeight()
    {
        var snapshot = new GameOverlaySnapshot(
            GameOverlaySnapshot.CurrentProtocolVersion,
            DateTimeOffset.UtcNow,
            true,
            "PREVIEW",
            "Preview",
            0, 0, 0, 1920, 1080,
            "Diagnostic", "Standard", "TopLeft", 0.78,
            true, true, true, true, true, true, false, false, true, true, "Balanced",
            true, true, true, true, true,
            null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null);
        var size = GameHudLayoutSizing.ResolveDesignSize(snapshot);
        Assert.Equal(470, size.Width);
        Assert.Equal(174, size.Height);
    }
}
