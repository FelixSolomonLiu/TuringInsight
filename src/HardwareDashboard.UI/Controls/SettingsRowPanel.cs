using Avalonia;
using Avalonia.Controls;

namespace HardwareDashboard.UI.Controls;

/// <summary>Preserves settings descriptions and actions when three columns no longer fit.</summary>
public sealed class SettingsRowPanel : Panel
{
    private const double LabelWidth = 180;
    private const double Gap = 10;
    private bool _horizontal;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count is < 2 or > 3)
        {
            throw new InvalidOperationException("A settings row requires a label, description and optional actions.");
        }

        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : 1000;
        var actionsWidth = 0d;
        if (Children.Count == 3)
        {
            Children[2].Measure(new Size(width, double.PositiveInfinity));
            actionsWidth = Children[2].DesiredSize.Width;
        }

        _horizontal = width >= LabelWidth + 240 + actionsWidth + Gap * 2;
        Children[0].Measure(new Size(_horizontal ? LabelWidth : width, double.PositiveInfinity));
        Children[1].Measure(new Size(_horizontal ? width - LabelWidth - actionsWidth - Gap * 2 : width, double.PositiveInfinity));
        var height = _horizontal ? Children.Max(child => child.DesiredSize.Height)
            : Children.Sum(child => child.DesiredSize.Height) + Gap * (Children.Count - 1);
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (_horizontal)
        {
            var actionsWidth = Children.Count == 3 ? Children[2].DesiredSize.Width : 0;
            Children[0].Arrange(new Rect(0, 0, LabelWidth, finalSize.Height));
            Children[1].Arrange(new Rect(LabelWidth + Gap, 0,
                finalSize.Width - LabelWidth - actionsWidth - Gap * 2, finalSize.Height));
            if (Children.Count == 3)
            {
                Children[2].Arrange(new Rect(finalSize.Width - actionsWidth, 0, actionsWidth, finalSize.Height));
            }
        }
        else
        {
            var y = 0d;
            foreach (var child in Children)
            {
                child.Arrange(new Rect(0, y, finalSize.Width, child.DesiredSize.Height));
                y += child.DesiredSize.Height + Gap;
            }
        }

        return finalSize;
    }
}
