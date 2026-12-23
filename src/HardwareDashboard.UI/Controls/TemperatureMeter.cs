using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using HardwareDashboard.Contracts;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.UI.Controls;

/// <summary>
/// Compact read-only temperature scale for overview cards. The fixed zones mirror the
/// dashboard alert thresholds: normal below 80 C, warning from 80 C, critical from 90 C.
/// An unavailable reading deliberately renders no marker so the UI never implies a value.
/// </summary>
public sealed class TemperatureMeter : Control
{
    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<TemperatureMeter, double>(nameof(Value));

    public static readonly StyledProperty<bool> IsValueAvailableProperty =
        AvaloniaProperty.Register<TemperatureMeter, bool>(nameof(IsValueAvailable));

    public static readonly StyledProperty<IBrush?> TrackBrushProperty =
        AvaloniaProperty.Register<TemperatureMeter, IBrush?>(nameof(TrackBrush));

    public static readonly StyledProperty<IBrush?> NormalBrushProperty =
        AvaloniaProperty.Register<TemperatureMeter, IBrush?>(nameof(NormalBrush));

    public static readonly StyledProperty<IBrush?> WarningBrushProperty =
        AvaloniaProperty.Register<TemperatureMeter, IBrush?>(nameof(WarningBrush));

    public static readonly StyledProperty<IBrush?> CriticalBrushProperty =
        AvaloniaProperty.Register<TemperatureMeter, IBrush?>(nameof(CriticalBrush));

    public static readonly StyledProperty<IBrush?> MarkerBrushProperty =
        AvaloniaProperty.Register<TemperatureMeter, IBrush?>(nameof(MarkerBrush));

    private const double TrackHeight = 6;
    private const double WarningThreshold = 80;
    private const double CriticalThreshold = 90;
    /// <summary>
    /// Visual ceiling shared by the overview and thermal pages. This is a display
    /// scale, not a safe operating limit; alert thresholds remain 80 C and 90 C.
    /// </summary>
    public const double MaximumTemperature = TelemetryVisualScales.TemperatureCelsiusMaximum;
    private const double TransitionHalfWidth = 0.025;

    static TemperatureMeter()
    {
        AffectsRender<TemperatureMeter>(
            ValueProperty,
            IsValueAvailableProperty,
            TrackBrushProperty,
            NormalBrushProperty,
            WarningBrushProperty,
            CriticalBrushProperty,
            MarkerBrushProperty);
    }

    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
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

    public IBrush? NormalBrush
    {
        get => GetValue(NormalBrushProperty);
        set => SetValue(NormalBrushProperty, value);
    }

    public IBrush? WarningBrush
    {
        get => GetValue(WarningBrushProperty);
        set => SetValue(WarningBrushProperty, value);
    }

    public IBrush? CriticalBrush
    {
        get => GetValue(CriticalBrushProperty);
        set => SetValue(CriticalBrushProperty, value);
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
        var radius = Math.Clamp(ThemeVisualState.CurrentControlCornerRadius * 0.45, 0d, TrackHeight / 2);
        context.DrawRectangle(TrackBrush, null, new Rect(0, y, width, TrackHeight), radius, radius);

        if (!IsValueAvailable || !double.IsFinite(Value))
        {
            return;
        }

        // Keep the alert thresholds exact while softening only a narrow area around
        // each boundary. This avoids the visibly segmented "traffic light" effect
        // without turning the whole temperature scale into a decorative rainbow.
        var warningOffset = WarningThreshold / MaximumTemperature;
        var criticalOffset = CriticalThreshold / MaximumTemperature;
        var normalColor = GetColor(NormalBrush, Color.Parse(TelemetryColorTokens.Healthy));
        var warningColor = GetColor(WarningBrush, Color.Parse(TelemetryColorTokens.Warning));
        var criticalColor = GetColor(CriticalBrush, Color.Parse(TelemetryColorTokens.Critical));
        if (ThemeVisualState.CurrentIsLight)
        {
            // Slightly calm temperature zone saturation on light mist cards so the
            // scale matches surrounding rounded meters without traffic-light glare.
            var alpha = (byte)205;
            normalColor = Color.FromArgb(alpha, normalColor.R, normalColor.G, normalColor.B);
            warningColor = Color.FromArgb(alpha, warningColor.R, warningColor.G, warningColor.B);
            criticalColor = Color.FromArgb(alpha, criticalColor.R, criticalColor.G, criticalColor.B);
        }
        var temperatureGradient = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
            GradientStops = new GradientStops
            {
                new(normalColor, 0),
                new(normalColor, warningOffset - TransitionHalfWidth),
                new(warningColor, warningOffset + TransitionHalfWidth),
                new(warningColor, criticalOffset - TransitionHalfWidth),
                new(criticalColor, criticalOffset + TransitionHalfWidth),
                new(criticalColor, 1)
            }
        };
        context.DrawRectangle(temperatureGradient, null, new Rect(0, y, width, TrackHeight), radius, radius);

        var rawMarkerX = Math.Clamp(Value, 0, MaximumTemperature) / MaximumTemperature * width;
        if (ThemeVisualState.CurrentUseRoundBarMarker)
        {
            const double outerRadius = 4.4;
            const double innerRadius = 2.6;
            var margin = Math.Min(width / 2, outerRadius + 0.5);
            var markerX = width <= outerRadius * 2 + 1
                ? width / 2
                : Math.Clamp(rawMarkerX, margin, width - margin);
            var center = new Point(markerX, y + TrackHeight / 2);
            var dotColor = Value >= CriticalThreshold ? criticalColor : Value >= WarningThreshold ? warningColor : normalColor;
            var opaqueDot = Color.FromArgb(255, dotColor.R, dotColor.G, dotColor.B);
            var haloPen = ThemeVisualState.CurrentIsLight
                ? new Pen(new SolidColorBrush(Color.FromArgb(52, 15, 23, 42)), 0.75)
                : null;
            context.DrawEllipse(Brushes.White, haloPen, center, outerRadius, outerRadius);
            context.DrawEllipse(new SolidColorBrush(opaqueDot), null, center, innerRadius, innerRadius);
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

    private static Color GetColor(IBrush? brush, Color fallback) =>
        brush is ISolidColorBrush solidColorBrush ? solidColorBrush.Color : fallback;
}
