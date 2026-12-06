using Avalonia;
using Avalonia.Media;

namespace HardwareDashboard.UI.Services;

public static class MetricGaugeGeometry
{
    public const double ViewportSize = 84;
    public const double TrackSize = 68;

    public static Geometry CreateArc(double value) =>
        CreateArc(value, ViewportSize / 2, ViewportSize / 2, TrackSize / 2);

    public static Geometry CreateArc(double value, double centerX, double centerY, double radius)
    {
        var geometry = new StreamGeometry();
        if (!double.IsFinite(value) || value <= 0 ||
            !double.IsFinite(centerX) || !double.IsFinite(centerY) ||
            !double.IsFinite(radius) || radius <= 0)
        {
            return geometry;
        }

        var fraction = Math.Clamp(value, 0, 100) / 100;
        var radians = (-90 + fraction * 359.9) * Math.PI / 180;
        using var context = geometry.Open();
        context.BeginFigure(new Point(centerX, centerY - radius), false);
        context.ArcTo(
            new Point(centerX + radius * Math.Cos(radians), centerY + radius * Math.Sin(radians)),
            new Size(radius, radius), 0, fraction > 0.5, SweepDirection.Clockwise, true);
        return geometry;
    }
}
