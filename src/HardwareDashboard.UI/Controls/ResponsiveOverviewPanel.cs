using Avalonia;
using Avalonia.Controls;

namespace HardwareDashboard.UI.Controls;

/// <summary>Keeps the chart readable by moving the status panel below it on narrow windows.</summary>
public sealed class ResponsiveOverviewPanel : Panel
{
    public const double HorizontalThreshold = 1180;
    public const double StatusWidth = 350;
    public const double Spacing = 14;

    public static readonly StyledProperty<double> ThresholdProperty =
        AvaloniaProperty.Register<ResponsiveOverviewPanel, double>(nameof(Threshold), HorizontalThreshold);
    public static readonly StyledProperty<double> SideWidthProperty =
        AvaloniaProperty.Register<ResponsiveOverviewPanel, double>(nameof(SideWidth), StatusWidth);
    public static readonly StyledProperty<bool> SideFirstProperty =
        AvaloniaProperty.Register<ResponsiveOverviewPanel, bool>(nameof(SideFirst));

    static ResponsiveOverviewPanel()
    {
        AffectsMeasure<ResponsiveOverviewPanel>(ThresholdProperty, SideWidthProperty, SideFirstProperty);
    }

    public double Threshold { get => GetValue(ThresholdProperty); set => SetValue(ThresholdProperty, value); }
    public double SideWidth { get => GetValue(SideWidthProperty); set => SetValue(SideWidthProperty, value); }
    public bool SideFirst { get => GetValue(SideFirstProperty); set => SetValue(SideFirstProperty, value); }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count != 2)
        {
            throw new InvalidOperationException("A responsive split requires exactly two regions.");
        }

        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : Threshold;
        var horizontal = width >= Math.Max(Threshold, SideWidth + Spacing + 300);
        Children[0].Measure(new Size(horizontal ? SideFirst ? SideWidth : width - SideWidth - Spacing : width, double.PositiveInfinity));
        Children[1].Measure(new Size(horizontal ? SideFirst ? width - SideWidth - Spacing : SideWidth : width, double.PositiveInfinity));
        var height = horizontal
            ? Math.Max(Children[0].DesiredSize.Height, Children[1].DesiredSize.Height)
            : Children[0].DesiredSize.Height + Spacing + Children[1].DesiredSize.Height;
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (finalSize.Width >= Math.Max(Threshold, SideWidth + Spacing + 300))
        {
            var trendWidth = SideFirst ? SideWidth : finalSize.Width - SideWidth - Spacing;
            Children[0].Arrange(new Rect(0, 0, trendWidth, finalSize.Height));
            Children[1].Arrange(new Rect(trendWidth + Spacing, 0, finalSize.Width - trendWidth - Spacing, finalSize.Height));
        }
        else
        {
            var remainingHeight = Math.Max(0, finalSize.Height - Spacing - Children[1].DesiredSize.Height);
            var trendHeight = Math.Max(Children[0].DesiredSize.Height, remainingHeight);
            Children[0].Arrange(new Rect(0, 0, finalSize.Width, trendHeight));
            var sideHeight = Math.Max(Children[1].DesiredSize.Height, finalSize.Height - trendHeight - Spacing);
            Children[1].Arrange(new Rect(0, trendHeight + Spacing, finalSize.Width, sideHeight));
        }

        return finalSize;
    }
}
