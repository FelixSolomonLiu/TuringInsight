using Avalonia;
using Avalonia.Media;

namespace HardwareDashboard.UI.Services;

public static class MetricGaugeGeometry
{
    public const double ViewportSize = 84;
    public const double TrackSize = 68;

    public static Geometry CreateArc(double value)
    {
        var geometry = new StreamGeometry();
        if (!double.IsFinite(value) || value <= 0)
        {
            return geometry;
        }

        var center = ViewportSize / 2;
        var radius = TrackSize / 2;
        var fraction = Math.Clamp(value, 0, 100) / 100;
        var radians = (-90 + fraction * 359.9) * Math.PI / 180;
        using var context = geometry.Open();
        context.BeginFigure(new Point(center, center - radius), false);
        context.ArcTo(
            new Point(center + radius * Math.Cos(radians), center + radius * Math.Sin(radians)),
            new Size(radius, radius), 0, fraction > 0.5, SweepDirection.Clockwise, true);
        return geometry;
    }
}
