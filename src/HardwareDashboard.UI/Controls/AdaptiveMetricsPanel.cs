using Avalonia;
using Avalonia.Controls;

namespace HardwareDashboard.UI.Controls;

/// <summary>Equal metric cards which reflow instead of squeezing their readings.</summary>
public sealed class AdaptiveMetricsPanel : Panel
{
    // Five cards need 1250 DIP in the approved desktop layout. The old 270 DIP
    // threshold pushed a normal 1440px window into an unbalanced 3+2 layout.
    public const double MinimumCardWidth = 250;

    public static int GetColumnCount(double width) => width >= MinimumCardWidth * 5
        ? 5
        : width >= MinimumCardWidth * 3 ? 3 : width >= MinimumCardWidth * 2 ? 2 : 1;

    public static int GetColumnCount(double width, int cardCount)
    {
        var columns = GetColumnCount(width);
        // The narrowest inventory card still needs room for its gauge and
        // longest memory/throughput readings. The old 270px threshold let
        // those values spill into neighbouring cards at 1280px windows.
        if (cardCount == 4 && width >= 300 * 4)
        {
            return 4;
        }

        // Four inventory cards should form 2+2, not leave one oversized orphan.
        if (cardCount == 4 && columns == 3)
        {
            return 2;
        }

        return Math.Max(1, Math.Min(cardCount, columns));
    }

    private int ColumnsFor(double width) => GetColumnCount(width, Children.Count);

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : MinimumCardWidth * 5;
        var columns = ColumnsFor(width);
        var rowHeights = new double[(Children.Count + columns - 1) / columns];
        for (var start = 0; start < Children.Count; start += columns)
        {
            var count = Math.Min(columns, Children.Count - start);
            for (var index = start; index < start + count; index++)
            {
                Children[index].Measure(new Size(width / count, double.PositiveInfinity));
                rowHeights[start / columns] = Math.Max(rowHeights[start / columns], Children[index].DesiredSize.Height);
            }
        }

        return new Size(width, rowHeights.Sum());
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var columns = ColumnsFor(finalSize.Width);
        var y = 0d;
        for (var start = 0; start < Children.Count; start += columns)
        {
            var count = Math.Min(columns, Children.Count - start);
            var cellWidth = finalSize.Width / count;
            var rowHeight = Enumerable.Range(start, count).Max(index => Children[index].DesiredSize.Height);
            for (var column = 0; column < count; column++)
            {
                Children[start + column].Arrange(new Rect(column * cellWidth, y, cellWidth, rowHeight));
            }

            y += rowHeight;
        }

        return finalSize;
    }
}
