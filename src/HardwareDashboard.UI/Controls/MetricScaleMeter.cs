using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using HardwareDashboard.Contracts;
using HardwareDashboard.UI.Services;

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

    public static readonly StyledProperty<double> ReferenceValueProperty =
        AvaloniaProperty.Register<MetricScaleMeter, double>(nameof(ReferenceValue));

    public static readonly StyledProperty<bool> IsReferenceValueAvailableProperty =
        AvaloniaProperty.Register<MetricScaleMeter, bool>(nameof(IsReferenceValueAvailable));

    private const double TrackHeight = 6;

    static MetricScaleMeter()
    {
        AffectsRender<MetricScaleMeter>(
            ValueProperty,
            MaximumProperty,
            IsValueAvailableProperty,
            TrackBrushProperty,
            FillBrushProperty,
            MarkerBrushProperty,
            ReferenceValueProperty,
            IsReferenceValueAvailableProperty);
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

    public double ReferenceValue
    {
        get => GetValue(ReferenceValueProperty);
        set => SetValue(ReferenceValueProperty, value);
    }

    public bool IsReferenceValueAvailable
    {
        get => GetValue(IsReferenceValueAvailableProperty);
        set => SetValue(IsReferenceValueAvailableProperty, value);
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
        var radius = Math.Clamp(ThemeVisualState.CurrentControlCornerRadius * 0.45, 0d, TrackHeight / 2);
        var color = FillBrush is ISolidColorBrush solid
            ? solid.Color
            : Color.Parse(TelemetryColorTokens.Cpu);

        if (ThemeVisualState.CurrentSegmentedBars)
        {
            const int segments = 12;
            const double gap = 2d;
            var segWidth = Math.Max(1.5, (width - (gap * (segments - 1))) / segments);
            var activeCount = IsValueAvailable && double.IsFinite(Value) && double.IsFinite(Maximum) && Maximum > 0
                ? (int)Math.Round(Math.Clamp(Value, 0, Maximum) / Maximum * segments)
                : 0;
            for (var i = 0; i < segments; i++)
            {
                var sx = i * (segWidth + gap);
                if (i < activeCount)
                {
                    var alpha = (byte)(155 + (i * 100 / Math.Max(1, segments - 1)));
                    var brush = ThemeVisualState.CurrentEnableGlowEffects
                        ? new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B))
                        : (FillBrush ?? new SolidColorBrush(color));
                    context.DrawRectangle(brush, null, new Rect(sx, y, segWidth, TrackHeight), radius, radius);
                }
                else
                {
                    context.DrawRectangle(TrackBrush, null, new Rect(sx, y, segWidth, TrackHeight), radius, radius);
                }
            }
            return;
        }

        context.DrawRectangle(TrackBrush, null, new Rect(0, y, width, TrackHeight), radius, radius);
        if (!IsValueAvailable || !double.IsFinite(Value) || !double.IsFinite(Maximum) || Maximum <= 0)
        {
            return;
        }

        var fillX = Math.Clamp(Value, 0, Maximum) / Maximum * width;
        fillX = Math.Clamp(fillX, 1, width);
        var fill = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
            GradientStops = new GradientStops
            {
                new(Color.FromArgb(ThemeVisualState.CurrentIsLight ? (byte)195 : (byte)160, color.R, color.G, color.B), 0),
                new(color, 1),
            },
        };
        context.DrawRectangle(fill, null, new Rect(0, y, fillX, TrackHeight), radius, radius);
        var markerValue = IsReferenceValueAvailable && double.IsFinite(ReferenceValue)
            ? ReferenceValue
            : Value;
        var rawMarkerX = Math.Clamp(markerValue, 0, Maximum) / Maximum * width;
        if (ThemeVisualState.CurrentUseRoundBarMarker)
        {
            const double outerRadius = 4.4;
            const double innerRadius = 2.6;
            var margin = Math.Min(width / 2, outerRadius + 0.5);
            var markerX = width <= outerRadius * 2 + 1
                ? width / 2
                : Math.Clamp(rawMarkerX, margin, width - margin);
            var center = new Point(markerX, y + TrackHeight / 2);
            var haloPen = ThemeVisualState.CurrentIsLight
                ? new Pen(new SolidColorBrush(Color.FromArgb(52, 15, 23, 42)), 0.75)
                : null;
            context.DrawEllipse(Brushes.White, haloPen, center, outerRadius, outerRadius);
            context.DrawEllipse(new SolidColorBrush(color), null, center, innerRadius, innerRadius);
        }
        else
        {
            var markerX = Math.Clamp(rawMarkerX, 1, width - 1);
            context.DrawLine(
                new Pen(MarkerBrush, 2),
                new Point(markerX, Math.Max(0, y - 2)),
                new Point(markerX, Math.Min(Bounds.Height, y + TrackHeight + 2)));
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ThemeVisualState.Changed += OnThemeChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ThemeVisualState.Changed -= OnThemeChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnThemeChanged(object? sender, EventArgs e) => InvalidateVisual();
}
