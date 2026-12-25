// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Media;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.UI.Controls;

/// <summary>
/// A trend line where non-finite points mark intervals with no sampled data.
/// Dynamically adapts rendering style to the active ThemePack:
/// crisp oscilloscope AreaFill, luminous Aurora fill, or digital SteppedLine.
/// </summary>
public sealed class GapAwarePolyline : Control
{
    public static readonly StyledProperty<IList<Point>> PointsProperty =
        AvaloniaProperty.Register<GapAwarePolyline, IList<Point>>(nameof(Points), defaultValue: new AvaloniaList<Point>());

    public static readonly StyledProperty<IBrush?> StrokeProperty =
        AvaloniaProperty.Register<GapAwarePolyline, IBrush?>(nameof(Stroke));

    public static readonly StyledProperty<double> StrokeThicknessProperty =
        AvaloniaProperty.Register<GapAwarePolyline, double>(nameof(StrokeThickness), 1d);

    public static readonly StyledProperty<AvaloniaList<double>?> StrokeDashArrayProperty =
        AvaloniaProperty.Register<GapAwarePolyline, AvaloniaList<double>?>(nameof(StrokeDashArray));

    public static readonly StyledProperty<PenLineCap> StrokeLineCapProperty =
        AvaloniaProperty.Register<GapAwarePolyline, PenLineCap>(nameof(StrokeLineCap), PenLineCap.Round);

    private DashStyle? _cachedDash;
    private double[]? _cachedDashValues;
    private LinearGradientBrush? _cachedFill;
    private Color _cachedFillColor;
    private byte _cachedFillTopAlpha;
    private byte _cachedFillBottomAlpha;
    private Pen? _cachedPen;
    private IBrush? _cachedPenStroke;
    private double _cachedPenThickness;
    private PenLineCap _cachedPenCap;
    private IDashStyle? _cachedPenDash;
    private Pen? _cachedHaloPen;
    private Color _cachedHaloColor;
    private double _cachedHaloThickness;
    private PenLineCap _cachedHaloCap;
    private IDashStyle? _cachedHaloDash;

    static GapAwarePolyline()
    {
        AffectsRender<GapAwarePolyline>(PointsProperty, StrokeProperty, StrokeThicknessProperty, StrokeDashArrayProperty, StrokeLineCapProperty);
    }

    public IList<Point> Points
    {
        get => GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public IBrush? Stroke
    {
        get => GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public double StrokeThickness
    {
        get => GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    public AvaloniaList<double>? StrokeDashArray
    {
        get => GetValue(StrokeDashArrayProperty);
        set => SetValue(StrokeDashArrayProperty, value);
    }

    public PenLineCap StrokeLineCap
    {
        get => GetValue(StrokeLineCapProperty);
        set => SetValue(StrokeLineCapProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var points = Points;
        var stroke = Stroke;
        if (points is null || points.Count < 2 || stroke is null || StrokeThickness <= 0)
        {
            return;
        }

        var style = ThemeVisualState.CurrentChartStyle;
        var lineGeometry = new StreamGeometry();
        using (var ctx = lineGeometry.Open())
        {
            var inFigure = false;
            Point prev = default;
            for (var i = 0; i < points.Count; i++)
            {
                var pt = points[i];
                if (!double.IsFinite(pt.X) || !double.IsFinite(pt.Y))
                {
                    if (inFigure)
                    {
                        ctx.EndFigure(isClosed: false);
                        inFigure = false;
                    }
                    continue;
                }

                if (inFigure)
                {
                    if (style == ThemeChartStyle.SteppedLine)
                    {
                        ctx.LineTo(new Point(pt.X, prev.Y));
                    }
                    ctx.LineTo(pt);
                }
                else
                {
                    ctx.BeginFigure(pt, isFilled: false);
                    inFigure = true;
                }

                prev = pt;
            }

            if (inFigure)
            {
                ctx.EndFigure(isClosed: false);
            }
        }

        if (style == ThemeChartStyle.AreaFill && stroke is ISolidColorBrush solid)
        {
            var baseline = (Parent as Control)?.Bounds.Height is > 0 and var ph ? ph : (Bounds.Height > 0 ? Bounds.Height : 220d);
            var areaGeometry = new StreamGeometry();
            using (var ctx = areaGeometry.Open())
            {
                var inFigure = false;
                Point first = default;
                Point last = default;
                for (var i = 0; i < points.Count; i++)
                {
                    var pt = points[i];
                    if (!double.IsFinite(pt.X) || !double.IsFinite(pt.Y))
                    {
                        if (inFigure)
                        {
                            ctx.LineTo(new Point(last.X, baseline));
                            ctx.LineTo(new Point(first.X, baseline));
                            ctx.EndFigure(isClosed: true);
                            inFigure = false;
                        }
                        continue;
                    }

                    if (!inFigure)
                    {
                        first = pt;
                        ctx.BeginFigure(pt, isFilled: true);
                        inFigure = true;
                    }
                    else
                    {
                        ctx.LineTo(pt);
                    }
                    last = pt;
                }

                if (inFigure)
                {
                    ctx.LineTo(new Point(last.X, baseline));
                    ctx.LineTo(new Point(first.X, baseline));
                    ctx.EndFigure(isClosed: true);
                }
            }

            byte topAlpha = ThemeVisualState.CurrentAreaFillTopAlpha > 0
                ? ThemeVisualState.CurrentAreaFillTopAlpha
                : ThemeVisualState.CurrentIsLight
                    ? (byte)76
                    : ThemeVisualState.CurrentSurfaceKind == ThemeSurfaceKind.AuroraGlass
                        ? (byte)80
                        : (byte)64;
            byte bottomAlpha = ThemeVisualState.CurrentAreaFillTopAlpha > 0
                ? (byte)2
                : ThemeVisualState.CurrentIsLight ? (byte)6 : (byte)4;
            var fill = GetOrCreateFillBrush(solid.Color, topAlpha, bottomAlpha);
            context.DrawGeometry(fill, null, areaGeometry);
        }

        IDashStyle? dash = GetOrCreateDashStyle(StrokeDashArray);
        var cap = style == ThemeChartStyle.SteppedLine ? PenLineCap.Flat : StrokeLineCap;
        if (ThemeVisualState.CurrentEnableGlowEffects && !ThemeVisualState.CurrentIsLight && stroke is ISolidColorBrush glowSolid)
        {
            var haloPen = GetOrCreateHaloPen(glowSolid.Color, StrokeThickness + 2.8, dash, cap);
            context.DrawGeometry(null, haloPen, lineGeometry);
        }

        var pen = GetOrCreatePen(stroke, StrokeThickness, dash, cap);
        context.DrawGeometry(null, pen, lineGeometry);
    }

    private IDashStyle? GetOrCreateDashStyle(AvaloniaList<double>? arr)
    {
        if (arr is null || arr.Count == 0)
        {
            return null;
        }

        var count = arr.Count;
        if (_cachedDash is not null && _cachedDashValues is not null && _cachedDashValues.Length == count)
        {
            var match = true;
            for (var i = 0; i < count; i++)
            {
                if (!_cachedDashValues[i].Equals(arr[i]))
                {
                    match = false;
                    break;
                }
            }
            if (match) return _cachedDash;
        }

        var copy = new double[count];
        for (var i = 0; i < count; i++) copy[i] = arr[i];
        _cachedDashValues = copy;
        _cachedDash = new DashStyle(copy, 0);
        return _cachedDash;
    }

    private LinearGradientBrush GetOrCreateFillBrush(Color color, byte topAlpha, byte bottomAlpha)
    {
        if (_cachedFill is not null &&
            _cachedFillColor == color &&
            _cachedFillTopAlpha == topAlpha &&
            _cachedFillBottomAlpha == bottomAlpha)
        {
            return _cachedFill;
        }

        _cachedFillColor = color;
        _cachedFillTopAlpha = topAlpha;
        _cachedFillBottomAlpha = bottomAlpha;
        _cachedFill = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0.5, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
            GradientStops = new GradientStops
            {
                new(Color.FromArgb(topAlpha, color.R, color.G, color.B), 0),
                new(Color.FromArgb(bottomAlpha, color.R, color.G, color.B), 1),
            },
        };
        return _cachedFill;
    }

    private Pen GetOrCreateHaloPen(Color color, double thickness, IDashStyle? dash, PenLineCap cap)
    {
        if (_cachedHaloPen is not null &&
            _cachedHaloColor == color &&
            _cachedHaloThickness.Equals(thickness) &&
            _cachedHaloCap == cap &&
            ReferenceEquals(_cachedHaloDash, dash))
        {
            return _cachedHaloPen;
        }

        _cachedHaloColor = color;
        _cachedHaloThickness = thickness;
        _cachedHaloCap = cap;
        _cachedHaloDash = dash;
        _cachedHaloPen = new Pen(
            new SolidColorBrush(Color.FromArgb(46, color.R, color.G, color.B)),
            thickness,
            dash,
            cap,
            PenLineJoin.Round);
        return _cachedHaloPen;
    }

    private Pen GetOrCreatePen(IBrush stroke, double thickness, IDashStyle? dash, PenLineCap cap)
    {
        if (_cachedPen is not null &&
            ReferenceEquals(_cachedPenStroke, stroke) &&
            _cachedPenThickness.Equals(thickness) &&
            _cachedPenCap == cap &&
            ReferenceEquals(_cachedPenDash, dash))
        {
            return _cachedPen;
        }

        _cachedPenStroke = stroke;
        _cachedPenThickness = thickness;
        _cachedPenCap = cap;
        _cachedPenDash = dash;
        _cachedPen = new Pen(stroke, thickness, dash, cap, PenLineJoin.Round);
        return _cachedPen;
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
