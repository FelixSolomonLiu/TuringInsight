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

    private static readonly DashStyle ReticleDash = new([4, 3], 0);
    private static readonly DashStyle DashedHudDash = new([2.2, 1.4], 0);
    private static readonly DashStyle TerminalBlockDash = new([1.3, 1.15], 0);
    private static readonly SolidColorBrush MinorTickBrush = new(Color.FromArgb(130, 148, 179, 194));

    private Pen? _minorTickPen;
    private double _minorTickWidth;
    private Pen? _majorTickPen;
    private Color _majorTickColor;
    private double _majorTickWidth;
    private Pen? _reticlePen;
    private Color _reticleColor;
    private double _reticleWidth;
    private Pen? _trackPen;
    private IBrush? _trackPenBrush;
    private double _trackPenThickness;
    private ThemeGaugeStyle _trackPenStyle;
    private Pen? _haloPen;
    private Color _haloColor;
    private double _haloThickness;
    private ThemeGaugeStyle _haloStyle;
    private Pen? _fillPen;
    private IBrush? _fillPenBrush;
    private double _fillPenThickness;
    private ThemeGaugeStyle _fillPenStyle;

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
            var minorW = Math.Max(0.75, 0.85 * scale);
            if (_minorTickPen is null || !_minorTickWidth.Equals(minorW))
            {
                _minorTickWidth = minorW;
                _minorTickPen = new Pen(MinorTickBrush, minorW);
            }
            var majorW = Math.Max(1.0, 1.3 * scale);
            if (_majorTickPen is null || _majorTickColor != fillColor || !_majorTickWidth.Equals(majorW))
            {
                _majorTickColor = fillColor;
                _majorTickWidth = majorW;
                _majorTickPen = new Pen(new SolidColorBrush(Color.FromArgb(190, fillColor.R, fillColor.G, fillColor.B)), majorW);
            }
            for (var deg = 0; deg < 360; deg += 15)
            {
                var rad = deg * Math.PI / 180d;
                var cos = Math.Cos(rad);
                var sin = Math.Sin(rad);
                var isMajor = deg % 90 == 0;
                var tickOut = isMajor ? majorOut : minorOut;
                context.DrawLine(
                    isMajor ? _majorTickPen : _minorTickPen,
                    new Point(center.X + (cos * tickIn), center.Y + (sin * tickIn)),
                    new Point(center.X + (cos * tickOut), center.Y + (sin * tickOut)));
            }
        }
        else if (style == ThemeGaugeStyle.DashedHudRing)
        {
            // Cockpit tactical outer reticle arc + cardinal pips
            var reticleW = Math.Max(0.8, 0.9 * scale);
            if (_reticlePen is null || _reticleColor != fillColor || !_reticleWidth.Equals(reticleW))
            {
                _reticleColor = fillColor;
                _reticleWidth = reticleW;
                _reticlePen = new Pen(new SolidColorBrush(Color.FromArgb(95, fillColor.R, fillColor.G, fillColor.B)), reticleW, ReticleDash);
            }
            context.DrawEllipse(null, _reticlePen, center, radius + (4.6 * scale), radius + (4.6 * scale));
        }

        if (_trackPen is null || !ReferenceEquals(_trackPenBrush, TrackBrush) || !_trackPenThickness.Equals(thickness) || _trackPenStyle != style)
        {
            _trackPenBrush = TrackBrush;
            _trackPenThickness = thickness;
            _trackPenStyle = style;
            _trackPen = style switch
            {
                ThemeGaugeStyle.DashedHudRing => new Pen(TrackBrush, thickness, DashedHudDash),
                ThemeGaugeStyle.TerminalBlockArc => new Pen(TrackBrush, thickness, TerminalBlockDash),
                _ => new Pen(TrackBrush, thickness),
            };
        }
        context.DrawEllipse(null, _trackPen, center, radius, radius);
        if (!double.IsFinite(Value) || Value <= 0 || FillBrush is null)
        {
            return;
        }

        var arc = MetricGaugeGeometry.CreateArc(Value, center.X, center.Y, radius);
        if (ThemeVisualState.CurrentEnableGlowEffects && !ThemeVisualState.CurrentIsLight)
        {
            var haloW = thickness + (3.8 * scale);
            if (_haloPen is null || _haloColor != fillColor || !_haloThickness.Equals(haloW) || _haloStyle != style)
            {
                _haloColor = fillColor;
                _haloThickness = haloW;
                _haloStyle = style;
                _haloPen = new Pen(
                    new SolidColorBrush(Color.FromArgb(52, fillColor.R, fillColor.G, fillColor.B)),
                    haloW,
                    style == ThemeGaugeStyle.DashedHudRing ? DashedHudDash : null,
                    style is ThemeGaugeStyle.DashedHudRing or ThemeGaugeStyle.TerminalBlockArc ? PenLineCap.Flat : PenLineCap.Round);
            }
            context.DrawGeometry(null, _haloPen, arc);
        }

        if (_fillPen is null || !ReferenceEquals(_fillPenBrush, FillBrush) || !_fillPenThickness.Equals(thickness) || _fillPenStyle != style)
        {
            _fillPenBrush = FillBrush;
            _fillPenThickness = thickness;
            _fillPenStyle = style;
            _fillPen = style switch
            {
                ThemeGaugeStyle.DashedHudRing => new Pen(FillBrush, thickness, DashedHudDash, PenLineCap.Flat),
                ThemeGaugeStyle.TerminalBlockArc => new Pen(FillBrush, thickness, TerminalBlockDash, PenLineCap.Flat),
                _ => new Pen(FillBrush, thickness, lineCap: PenLineCap.Round),
            };
        }
        // Both strokes use the exact same center and radius in render pixels.
        context.DrawGeometry(null, _fillPen, arc);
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
