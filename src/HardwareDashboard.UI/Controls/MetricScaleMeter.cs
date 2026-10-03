using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using HardwareDashboard.Contracts;

namespace HardwareDashboard.UI.Controls;

/// <summary>
/// Compact read-only scale used for clock and fan telemetry. A missing real
/// reading leaves the neutral track visible but deliberately omits fill and marker.
/// </summary>
public sealed class MetricScaleMeter : Control
{
    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<MetricScaleMeter, double>(nameof(Value));

    public static readonly StyledProperty<double> MaximumProperty =
        AvaloniaProperty.Register<MetricScaleMeter, double>(nameof(Maximum), 100d);

    public static readonly StyledProperty<bool> IsValueAvailableProperty =
        AvaloniaProperty.Register<MetricScaleMeter, bool>(nameof(IsValueAvailable));

    public static readonly StyledProperty<IBrush?> TrackBrushProperty =
        AvaloniaProperty.Register<MetricScaleMeter, IBrush?>(nameof(TrackBrush));

    public static readonly StyledProperty<IBrush?> FillBrushProperty =
        AvaloniaProperty.Register<MetricScaleMeter, IBrush?>(nameof(FillBrush));

    public static readonly StyledProperty<IBrush?> MarkerBrushProperty =
        AvaloniaProperty.Register<MetricScaleMeter, IBrush?>(nameof(MarkerBrush));

    private const double TrackHeight = 6;

    static MetricScaleMeter()
    {
        AffectsRender<MetricScaleMeter>(
            ValueProperty,
            MaximumProperty,
            IsValueAvailableProperty,
            TrackBrushProperty,
            FillBrushProperty,
            MarkerBrushProperty);
    }

    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double Maximum
    {
        get => GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public bool IsValueAvailable
    {
        get => GetValue(IsValueAvailableProperty);
        set => SetValue(IsValueAvailableProperty, value);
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

    public IBrush? MarkerBrush
    {
        get => GetValue(MarkerBrushProperty);
        set => SetValue(MarkerBrushProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Bounds.Width <= 2 || Bounds.Height <= 0)
        {
            return;
        }

        var y = Math.Max(0, (Bounds.Height - TrackHeight) / 2);
        var width = Bounds.Width;
        context.DrawRectangle(TrackBrush, null, new Rect(0, y, width, TrackHeight));
        if (!IsValueAvailable || !double.IsFinite(Value) || !double.IsFinite(Maximum) || Maximum <= 0)
        {
            return;
        }

        var markerX = Math.Clamp(Value, 0, Maximum) / Maximum * width;
        markerX = Math.Clamp(markerX, 1, width - 1);
        var color = FillBrush is ISolidColorBrush solid
            ? solid.Color
            : Color.Parse(TelemetryColorTokens.Cpu);
        var fill = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
            GradientStops = new GradientStops
            {
                new(Color.FromArgb(150, color.R, color.G, color.B), 0),
                new(color, 1),
            },
        };
        context.DrawRectangle(fill, null, new Rect(0, y, markerX, TrackHeight));
        context.DrawLine(
            new Pen(MarkerBrush, 2),
            new Point(markerX, Math.Max(0, y - 2)),
            new Point(markerX, Math.Min(Bounds.Height, y + TrackHeight + 2)));
    }
}
