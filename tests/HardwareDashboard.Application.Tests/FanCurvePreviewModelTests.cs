// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.UI.ViewModels;

namespace HardwareDashboard.Application.Tests;

public sealed class FanCurvePreviewModelTests
{
    [Fact]
    public void Preview_UpdatesWhenEditedAndResetRestoresValidCurve()
    {
        var preview = new FanCurvePreviewModel { SimulatedTemperature = 55 };
        Assert.Equal("40 %", preview.PreviewDutyText);

        preview.Points[1].Duty = 50;
        Assert.Equal("50 %", preview.PreviewDutyText);

        preview.Points[1].Temperature = 10;
        Assert.True(preview.HasInvalidCurve);
        Assert.Empty(preview.Plot);
        Assert.Equal("--", preview.PreviewDutyText);

        preview.ResetCommand.Execute(null);
        Assert.False(preview.HasInvalidCurve);
        Assert.Equal(4, preview.Plot.Count);
    }
}
