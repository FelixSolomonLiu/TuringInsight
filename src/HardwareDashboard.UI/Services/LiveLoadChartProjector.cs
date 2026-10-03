// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia;

namespace HardwareDashboard.UI.Services;

/// <summary>
/// Projects captured live-load samples onto the fixed-size overview chart without
/// manufacturing intermediate readings. Every rendered series uses the same time
/// columns, so a hover column always identifies one captured snapshot.
/// </summary>
public static class LiveLoadChartProjector
{
    public const int MaximumRenderedPoints = 180;

    public static IReadOnlyList<int> SelectRenderIndices(int sampleCount)
    {
        if (sampleCount <= 0)
        {
            return Array.Empty<int>();
        }

        var renderedCount = Math.Min(sampleCount, MaximumRenderedPoints);
        if (renderedCount == 1)
        {
            return new[] { 0 };
        }

        return Enumerable.Range(0, renderedCount)
            .Select(column => (int)Math.Round(
                column * (sampleCount - 1d) / (renderedCount - 1d)))
            .ToArray();
    }

    public static IList<Point> ToPercentPoints(
        IReadOnlyList<double?> samples,
        IReadOnlyList<int> renderIndices)
    {
        if (samples.Count == 0 || renderIndices.Count == 0)
        {
            return Array.Empty<Point>();
        }

        var points = new List<Point>(renderIndices.Count);
        foreach (var sampleIndex in renderIndices)
        {
            if (sampleIndex < 0 || sampleIndex >= samples.Count ||
                samples[sampleIndex] is not { } sample || !double.IsFinite(sample))
            {
                continue;
            }

            points.Add(new Point(
                ToChartX(sampleIndex, samples.Count),
                210d - (Math.Clamp(sample, 0d, 100d) * 2d)));
        }

        return points;
    }

    public static int SelectRenderColumn(double normalizedX, int renderedCount)
    {
        if (renderedCount <= 1)
        {
            return 0;
        }

        return Math.Clamp(
            (int)Math.Round(Math.Clamp(normalizedX, 0d, 1d) * (renderedCount - 1d)),
            0,
            renderedCount - 1);
    }

    public static double ToChartX(int sampleIndex, int sampleCount) => sampleCount <= 1
        ? 0d
        : Math.Clamp(sampleIndex, 0, sampleCount - 1) * (1000d / (sampleCount - 1d));
}
