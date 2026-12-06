// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia;

namespace HardwareDashboard.UI.Services;

internal static class QuickOverviewEdgePlacement
{
    public static PixelPoint Calculate(
        PixelRect workingArea,
        PixelSize windowSize,
        string edge,
        double offset,
        int collapsedInset)
    {
        var safeOffset = double.IsFinite(offset) ? Math.Clamp(offset, 0d, 1d) : 0d;
        var inset = Math.Max(0, collapsedInset);
        var availableX = Math.Max(0, workingArea.Width - windowSize.Width);
        var availableY = Math.Max(0, workingArea.Height - windowSize.Height);

        var x = edge switch
        {
            "Left" => workingArea.X + Math.Min(inset, availableX),
            "Top" => workingArea.X + (int)Math.Round(safeOffset * availableX),
            _ => workingArea.X + Math.Max(0, availableX - inset),
        };
        var y = edge == "Top"
            ? workingArea.Y + Math.Min(inset, availableY)
            : workingArea.Y + (int)Math.Round(safeOffset * availableY);

        return new PixelPoint(x, y);
    }
}
