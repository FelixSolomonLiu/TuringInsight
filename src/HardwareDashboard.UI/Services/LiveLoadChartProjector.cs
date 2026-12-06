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

    /// <summary>
    /// Picks one shared set of snapshot columns for a multi-series chart.  In
    /// addition to the endpoints, each time bucket contributes the local low
    /// and high for every supplied series.  This keeps brief real spikes from
    /// disappearing when a long live window is rendered in a fixed width.
    /// </summary>
    public static IReadOnlyList<int> SelectRenderIndices(
        IReadOnlyList<IReadOnlyList<double?>> series,
        int maximumRenderedPoints = MaximumRenderedPoints)
    {
        ArgumentNullException.ThrowIfNull(series);
        var sampleCount = series.Count == 0 ? 0 : series.Max(static values => values?.Count ?? 0);
        if (sampleCount <= 0)
        {
            return Array.Empty<int>();
        }

        maximumRenderedPoints = Math.Max(2, maximumRenderedPoints);
        if (sampleCount <= maximumRenderedPoints || series.Count == 0)
        {
            return SelectRenderIndices(sampleCount);
        }

        // A bucket may add a min and max for each line.  Choosing the bucket
        // count from that upper bound means the resulting shared index list
        // remains bounded without silently dropping a line's extrema.
        var bucketCount = Math.Max(1, (maximumRenderedPoints - 2) / Math.Max(1, series.Count * 2));
        var selected = new SortedSet<int> { 0, sampleCount - 1 };
        for (var bucket = 0; bucket < bucketCount; bucket++)
        {
            var start = (int)Math.Floor(bucket * sampleCount / (double)bucketCount);
            var endExclusive = (int)Math.Floor((bucket + 1) * sampleCount / (double)bucketCount);
            endExclusive = Math.Clamp(Math.Max(start + 1, endExclusive), 1, sampleCount);

            foreach (var values in series)
            {
                if (values is null || values.Count == 0)
                {
                    continue;
                }

                var upperBound = Math.Min(endExclusive, values.Count);
                var minimum = double.PositiveInfinity;
                var maximum = double.NegativeInfinity;
                var minimumIndex = -1;
                var maximumIndex = -1;
                for (var index = Math.Min(start, values.Count); index < upperBound; index++)
                {
                    if (values[index] is not { } value || !double.IsFinite(value))
                    {
                        continue;
                    }

                    if (value < minimum)
                    {
                        minimum = value;
                        minimumIndex = index;
                    }

                    if (value > maximum)
                    {
                        maximum = value;
                        maximumIndex = index;
                    }
                }

                if (minimumIndex >= 0)
                {
                    selected.Add(minimumIndex);
                }

                if (maximumIndex >= 0)
                {
                    selected.Add(maximumIndex);
                }
            }
        }

        // In the unlikely all-missing case retain a stable evenly-spaced
        // timeline so cursor semantics stay deterministic.
        return selected.Count > 2 ? selected.ToArray() : SelectRenderIndices(sampleCount);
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

    public static double ToChartX(DateTimeOffset capturedAt, DateTimeOffset rightEdge, TimeSpan window) =>
        Math.Clamp(1d + (capturedAt - rightEdge).Ticks / (double)window.Ticks, 0d, 1d) * 1000d;

    public static IList<Point> ToTimedPercentPoints(
        IReadOnlyList<double?> values,
        IReadOnlyList<DateTimeOffset> timestamps,
        IReadOnlyList<bool> startsSegment,
        IReadOnlyList<int> renderIndices,
        TimeSpan window)
    {
        if (timestamps.Count == 0 || renderIndices.Count == 0)
        {
            return Array.Empty<Point>();
        }

        var rightEdge = timestamps[^1];
        var points = new List<Point>(renderIndices.Count);
        var nextColumn = 0;
        var needsBreak = false;
        for (var index = 0; index < values.Count && nextColumn < renderIndices.Count; index++)
        {
            var value = values[index];
            var valid = value.HasValue && double.IsFinite(value.Value);
            needsBreak |= startsSegment[index] || !valid;
            if (renderIndices[nextColumn] != index)
            {
                continue;
            }

            nextColumn++;
            if (!valid)
            {
                continue;
            }

            if (needsBreak && points.Count > 0)
            {
                points.Add(new Point(double.NaN, double.NaN));
            }

            points.Add(new Point(
                ToChartX(timestamps[index], rightEdge, window),
                210d - Math.Clamp(value!.Value, 0d, 100d) * 2d));
            needsBreak = false;
        }

        return points;
    }

    public static int SelectRenderColumn(
        double normalizedX,
        IReadOnlyList<DateTimeOffset> timestamps,
        IReadOnlyList<int> renderIndices,
        TimeSpan window)
    {
        var targetX = Math.Clamp(normalizedX, 0d, 1d) * 1000d;
        var nearest = 0;
        var distance = double.PositiveInfinity;
        for (var column = 0; column < renderIndices.Count; column++)
        {
            var x = ToChartX(timestamps[renderIndices[column]], timestamps[^1], window);
            var currentDistance = Math.Abs(targetX - x);
            if (currentDistance < distance)
            {
                nearest = column;
                distance = currentDistance;
            }
        }

        return nearest;
    }
}
