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
        var style = ThemeVisualState.CurrentGaugeStyle;
        var thickness = (style == ThemeGaugeStyle.TerminalBlockArc ? 4.8 : 5.0) * scale;
        var fillColor = FillBrush is ISolidColorBrush sb ? sb.Color : ThemeVisualState.CurrentAccentColor;

        if (style == ThemeGaugeStyle.TickedRing)
        {
            // Precision oscilloscope dial: minor ticks every 15°, emphasized cardinal ticks every 90°
            var tickIn = radius + (2.6 * scale);
            var minorOut = radius + (4.5 * scale);
            var majorOut = radius + (6.0 * scale);
            var minorPen = new Pen(new SolidColorBrush(Color.FromArgb(130, 148, 179, 194)), Math.Max(0.75, 0.85 * scale));
            var majorPen = new Pen(new SolidColorBrush(Color.FromArgb(190, fillColor.R, fillColor.G, fillColor.B)), Math.Max(1.0, 1.3 * scale));
            for (var deg = 0; deg < 360; deg += 15)
            {
                var rad = deg * Math.PI / 180d;
                var cos = Math.Cos(rad);
                var sin = Math.Sin(rad);
                var isMajor = deg % 90 == 0;
                var tickOut = isMajor ? majorOut : minorOut;
                context.DrawLine(
                    isMajor ? majorPen : minorPen,
                    new Point(center.X + (cos * tickIn), center.Y + (sin * tickIn)),
                    new Point(center.X + (cos * tickOut), center.Y + (sin * tickOut)));
            }
        }
        else if (style == ThemeGaugeStyle.DashedHudRing)
        {
            // Cockpit tactical outer reticle arc + cardinal pips
            var reticlePen = new Pen(new SolidColorBrush(Color.FromArgb(95, fillColor.R, fillColor.G, fillColor.B)), Math.Max(0.8, 0.9 * scale), new DashStyle([4, 3], 0));
            context.DrawEllipse(null, reticlePen, center, radius + (4.6 * scale), radius + (4.6 * scale));
        }

        var trackPen = style switch
        {
            ThemeGaugeStyle.DashedHudRing => new Pen(TrackBrush, thickness, new DashStyle([2.2, 1.4], 0)),
            ThemeGaugeStyle.TerminalBlockArc => new Pen(TrackBrush, thickness, new DashStyle([1.3, 1.15], 0)),
            _ => new Pen(TrackBrush, thickness),
        };
        context.DrawEllipse(null, trackPen, center, radius, radius);
        if (!double.IsFinite(Value) || Value <= 0 || FillBrush is null)
        {
            return;
        }

        var arc = MetricGaugeGeometry.CreateArc(Value, center.X, center.Y, radius);
        if (ThemeVisualState.CurrentEnableGlowEffects && !ThemeVisualState.CurrentIsLight)
        {
            var haloPen = new Pen(
                new SolidColorBrush(Color.FromArgb(52, fillColor.R, fillColor.G, fillColor.B)),
                thickness + (3.8 * scale),
                style == ThemeGaugeStyle.DashedHudRing ? new DashStyle([2.2, 1.4], 0) : null,
                style is ThemeGaugeStyle.DashedHudRing or ThemeGaugeStyle.TerminalBlockArc ? PenLineCap.Flat : PenLineCap.Round);
            context.DrawGeometry(null, haloPen, arc);
        }

        var fillPen = style switch
        {
            ThemeGaugeStyle.DashedHudRing => new Pen(FillBrush, thickness, new DashStyle([2.2, 1.4], 0), PenLineCap.Flat),
            ThemeGaugeStyle.TerminalBlockArc => new Pen(FillBrush, thickness, new DashStyle([1.3, 1.15], 0), PenLineCap.Flat),
            _ => new Pen(FillBrush, thickness, lineCap: PenLineCap.Round),
        };
        // Both strokes use the exact same center and radius in render pixels.
        context.DrawGeometry(null, fillPen, arc);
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
