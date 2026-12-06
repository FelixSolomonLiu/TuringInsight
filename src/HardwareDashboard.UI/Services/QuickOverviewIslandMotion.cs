// SPDX-License-Identifier: GPL-3.0-or-later

namespace HardwareDashboard.UI.Services;

/// <param name="NormalScale">Size perpendicular to the selected screen edge.</param>
/// <param name="CrossScale">Size along the selected screen edge.</param>
/// <param name="CrossShift">Position of the small capsule along the edge.</param>
/// <param name="ContentOpacity">The live cards fade in during the middle of the one-sided reveal.</param>
internal readonly record struct QuickOverviewIslandFrame(
    double NormalScale, double CrossScale, double CrossShift, double ContentOpacity);

/// <summary>
/// One-sided edge reveal. Geometry and card opacity follow the same reversible
/// timeline; the expensive card tree is clipped, never scaled or relaid out.
/// </summary>
internal static class QuickOverviewIslandMotion
{
    public const double OpeningDurationMs = 300d;
    public const double ClosingDurationMs = 300d;
    public const double HandleNormalLength = 22d;
    public const double HandleCrossLength = 144d;

    public static QuickOverviewIslandFrame Hidden(double sheetNormalLength, double sheetCrossLength,
        double crossShift, double handleNormalLength = HandleNormalLength,
        double handleCrossLength = HandleCrossLength) => new(
        Math.Clamp(handleNormalLength / sheetNormalLength, 0d, 1d),
        Math.Clamp(handleCrossLength / sheetCrossLength, 0d, 1d),
        crossShift,
        0d);

    public static QuickOverviewIslandFrame Shown => new(1d, 1d, 0d, 1d);

    public static QuickOverviewIslandFrame Opening(
        double fraction, QuickOverviewIslandFrame from)
    {
        var t = Math.Clamp(fraction, 0d, 1d);
        if (t >= 1d)
        {
            return Shown;
        }

        var normalProgress = SmoothStep(t);
        // Start as a small island near the edge; expand inward first, then
        // grow along the edge. Growing both axes together made a tall, empty
        // rectangle dominate the middle of the transition.
        var crossProgress = SmoothStep((t - 0.50d) / 0.50d);
        // A full-width card tree looks broken if it appears while the edge
        // sheet still clips half of each card. Let the shell form first, then
        // fade the content in over its last part of travel.
        var contentProgress = SmoothStep((t - 0.76d) / 0.22d);
        return new QuickOverviewIslandFrame(
            Lerp(from.NormalScale, 1d, normalProgress),
            Lerp(from.CrossScale, 1d, crossProgress),
            Lerp(from.CrossShift, 0d, crossProgress),
            Lerp(from.ContentOpacity, 1d, contentProgress));
    }

    public static QuickOverviewIslandFrame Closing(
        double fraction, QuickOverviewIslandFrame from, QuickOverviewIslandFrame hidden)
    {
        var t = Math.Clamp(fraction, 0d, 1d);
        if (t >= 1d)
        {
            return hidden;
        }

        if (from == Shown)
        {
            return Opening(1d - t, hidden);
        }

        // An interrupted opening starts the return from the exact rendered
        // frame, without jumping to the full-size pose first.
        var progress = SmoothStep(t);
        return new QuickOverviewIslandFrame(
            Lerp(from.NormalScale, hidden.NormalScale, progress),
            Lerp(from.CrossScale, hidden.CrossScale, progress),
            Lerp(from.CrossShift, hidden.CrossShift, progress),
            Lerp(from.ContentOpacity, 0d, progress));
    }

    public static double CornerRadius(
        QuickOverviewIslandFrame frame, QuickOverviewIslandFrame hidden)
    {
        var progress = Math.Clamp(
            (frame.CrossScale - hidden.CrossScale) / Math.Max(0.001d, 1d - hidden.CrossScale),
            0d, 1d);
        var remaining = 1d - progress;
        // The base border is scaled non-uniformly: a large initial radius
        // becomes a narrow pill, then relaxes into the sheet's 12 px radius.
        return 12d + 228d * remaining * remaining;
    }

    public static double PreviewOpacity(
        QuickOverviewIslandFrame frame, QuickOverviewIslandFrame hidden)
    {
        var progress = Math.Clamp(
            (frame.NormalScale - hidden.NormalScale) / Math.Max(0.001d, 1d - hidden.NormalScale),
            0d, 1d);
        return SmoothStep((progress - 0.32d) / 0.18d) *
            (1d - SmoothStep((progress - 0.72d) / 0.18d));
    }

    private static double Lerp(double from, double to, double progress) =>
        from + (to - from) * progress;

    private static double SmoothStep(double value)
    {
        var t = Math.Clamp(value, 0d, 1d);
        return t * t * (3d - 2d * t);
    }
}
