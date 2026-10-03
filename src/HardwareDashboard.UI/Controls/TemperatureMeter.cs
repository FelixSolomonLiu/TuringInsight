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
        context.DrawRectangle(TrackBrush, null, new Rect(0, y, width, TrackHeight));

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
        context.DrawRectangle(temperatureGradient, null, new Rect(0, y, width, TrackHeight));

        var markerX = Math.Clamp(Value, 0, MaximumTemperature) / MaximumTemperature * width;
        markerX = Math.Clamp(markerX, 1, width - 1);
        context.DrawLine(
            new Pen(MarkerBrush, 2),
            new Point(markerX, Math.Max(0, y - 2)),
            new Point(markerX, Math.Min(Bounds.Height, y + TrackHeight + 2)));
    }

    private static Color GetColor(IBrush? brush, Color fallback) =>
        brush is ISolidColorBrush solidColorBrush ? solidColorBrush.Color : fallback;
}
