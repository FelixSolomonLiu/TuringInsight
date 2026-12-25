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

        return ClampToWorkingArea(workingArea, windowSize, new PixelPoint(x, y));
    }

    public static PixelPoint ClampToWorkingArea(
        PixelRect workingArea,
        PixelSize windowSize,
        PixelPoint position)
    {
        var maxX = workingArea.X + Math.Max(0, workingArea.Width - Math.Min(windowSize.Width, workingArea.Width));
        var maxY = workingArea.Y + Math.Max(0, workingArea.Height - Math.Min(windowSize.Height, workingArea.Height));
        return new PixelPoint(
            Math.Clamp(position.X, workingArea.X, maxX),
            Math.Clamp(position.Y, workingArea.Y, maxY));
    }

    /// <summary>
    /// Windows 10/11 can enforce a top-level minimum track width (up to ~136–152 px
    /// depending on DPI/theme), wider than the 22 DIP collapsed seam. Adopt the OS-reported
    /// size whenever collapsed so the docked edge seam never spills off the monitor edge.
    /// </summary>
    public static bool ShouldAdoptCollapsedSize(int actualExtent, int expectedExtent, int workingAreaExtent) =>
        actualExtent > 0 &&
        workingAreaExtent > 0 &&
        actualExtent >= expectedExtent &&
        actualExtent <= Math.Min(workingAreaExtent / 2, Math.Max(expectedExtent + 180, 240));
}
