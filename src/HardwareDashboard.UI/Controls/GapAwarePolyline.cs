// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia;
using Avalonia.Controls.Shapes;
using Avalonia.Media;

namespace HardwareDashboard.UI.Controls;

/// <summary>A trend line where non-finite points mark intervals with no sampled data.</summary>
public sealed class GapAwarePolyline : Polyline
{
    protected override Type StyleKeyOverride => typeof(Polyline);

    protected override Geometry CreateDefiningGeometry()
    {
        var geometry = new StreamGeometry();
        using var context = geometry.Open();
        var inFigure = false;
        foreach (var point in Points)
        {
            if (!double.IsFinite(point.X) || !double.IsFinite(point.Y))
            {
                if (inFigure)
                {
                    context.EndFigure(isClosed: false);
                    inFigure = false;
                }
                continue;
            }

            if (inFigure)
            {
                context.LineTo(point);
            }
            else
            {
                context.BeginFigure(point, isFilled: false);
                inFigure = true;
            }
        }

        if (inFigure)
        {
            context.EndFigure(isClosed: false);
        }

        return geometry;
    }
}
