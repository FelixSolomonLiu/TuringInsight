// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Overlay.Views;

namespace HardwareDashboard.Application.Tests;

public sealed class GameOverlayClickThroughPolicyTests
{
    [Fact]
    public void HitTest_ReturnsTransparentAndMarksMessageHandled()
    {
        var handled = false;

        var result = GameOverlayClickThroughPolicy.HandleWindowMessage(
            GameOverlayClickThroughPolicy.WmNcHitTest,
            ref handled);

        Assert.True(handled);
        Assert.Equal(GameOverlayClickThroughPolicy.HtTransparent, result.ToInt32());
    }

    [Fact]
    public void OtherMessages_AreNotIntercepted()
    {
        var handled = false;

        var result = GameOverlayClickThroughPolicy.HandleWindowMessage(0x0200, ref handled);

        Assert.False(handled);
        Assert.Equal(IntPtr.Zero, result);
    }
}
