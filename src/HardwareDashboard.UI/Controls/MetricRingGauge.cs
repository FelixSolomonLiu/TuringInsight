using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.UI.Controls;

/// <summary>
/// Renders the neutral ring and value arc in the same coordinate system. A Path
/// control lays out a short arc by its own bounds, which can shift the colored
/// stroke away from an independently centered Ellipse at low percentages.
/// </summary>
public sealed class MetricRingGauge : Control
{
    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<MetricRingGauge, double>(nameof(Value));

    public static readonly StyledProperty<IBrush?> TrackBrushProperty =
        AvaloniaProperty.Register<MetricRingGauge, IBrush?>(nameof(TrackBrush));

    public static readonly StyledProperty<IBrush?> FillBrushProperty =
        AvaloniaProperty.Register<MetricRingGauge, IBrush?>(nameof(FillBrush));

    static MetricRingGauge()
    {
        AffectsRender<MetricRingGauge>(ValueProperty, TrackBrushProperty, FillBrushProperty);
    }

    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public IBrush? TrackBrush
    {
        get => GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public IBrush? FillBrush
    {
        get => GetValue(FillBrushProperty);
        set => SetValue(FillBrushProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size <= 0)
        {
            return;
        }

        var scale = size / MetricGaugeGeometry.ViewportSize;
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var radius = MetricGaugeGeometry.TrackSize / 2 * scale;
        var thickness = 5 * scale;
        context.DrawEllipse(null, new Pen(TrackBrush, thickness), center, radius, radius);
        if (!double.IsFinite(Value) || Value <= 0 || FillBrush is null)
        {
            return;
        }

        // Both strokes use the exact same center and radius in render pixels.
        context.DrawGeometry(null, new Pen(FillBrush, thickness, lineCap: PenLineCap.Round),
            MetricGaugeGeometry.CreateArc(Value, center.X, center.Y, radius));
    }
}
