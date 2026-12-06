// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia;

namespace HardwareDashboard.UI.Services;

/// <summary>Places a tray flyout wholly inside the monitor work area, next to
/// whichever edge hosts the taskbar. Coordinates and sizes are physical pixels.</summary>
public static class TaskbarOverviewPlacement
{
    public static PixelPoint Calculate(
        PixelRect monitor, PixelRect workArea, PixelPoint anchor, PixelSize flyout,
        int gap = 8)
    {
        var leftGap = Math.Max(0, workArea.X - monitor.X);
        var topGap = Math.Max(0, workArea.Y - monitor.Y);
        var rightGap = Math.Max(0, monitor.Right - workArea.Right);
        var bottomGap = Math.Max(0, monitor.Bottom - workArea.Bottom);
        var largest = Math.Max(Math.Max(leftGap, rightGap), Math.Max(topGap, bottomGap));

        // Auto-hidden taskbars do not shrink the work area. The tray anchor is
        // then the only usable clue; do not assume the primary monitor's bottom.
        var side = largest > 2
            ? largest == leftGap ? Edge.Left
                : largest == rightGap ? Edge.Right
                : largest == topGap ? Edge.Top : Edge.Bottom
            : NearestEdge(monitor, anchor);

        var x = side switch
        {
            Edge.Left => workArea.X + gap,
            Edge.Right => workArea.Right - flyout.Width - gap,
            _ => anchor.X - flyout.Width / 2,
        };
        var y = side switch
        {
            Edge.Top => workArea.Y + gap,
            Edge.Bottom => workArea.Bottom - flyout.Height - gap,
            _ => anchor.Y - flyout.Height / 2,
        };
        return new PixelPoint(
            Math.Clamp(x, workArea.X, Math.Max(workArea.X, workArea.Right - flyout.Width)),
            Math.Clamp(y, workArea.Y, Math.Max(workArea.Y, workArea.Bottom - flyout.Height)));
    }

    private static Edge NearestEdge(PixelRect bounds, PixelPoint point)
    {
        var left = Math.Abs(point.X - bounds.X);
        var right = Math.Abs(bounds.Right - point.X);
        var top = Math.Abs(point.Y - bounds.Y);
        var bottom = Math.Abs(bounds.Bottom - point.Y);
        var minimum = Math.Min(Math.Min(left, right), Math.Min(top, bottom));
        return minimum == left ? Edge.Left
            : minimum == right ? Edge.Right
            : minimum == top ? Edge.Top : Edge.Bottom;
    }

    private enum Edge { Left, Right, Top, Bottom }
}
