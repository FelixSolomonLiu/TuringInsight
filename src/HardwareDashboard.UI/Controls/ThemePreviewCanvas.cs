// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.UI.Controls;

/// <summary>
/// Draws an authentic miniature UI snapshot for a ThemePack card in SettingsPage,
/// showcasing real surface texture, corner radius, gauge geometry, bar style, and chart waveform.
/// </summary>
public sealed class ThemePreviewCanvas : Control
{
    public static readonly StyledProperty<string> ThemeIdProperty =
        AvaloniaProperty.Register<ThemePreviewCanvas, string>(nameof(ThemeId), ThemePackCatalog.DefaultId);

    static ThemePreviewCanvas()
    {
        AffectsRender<ThemePreviewCanvas>(ThemeIdProperty);
    }

    public string ThemeId
    {
        get => GetValue(ThemeIdProperty);
        set => SetValue(ThemeIdProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 20 || h < 20)
        {
            return;
        }

        var pack = ThemePackCatalog.Get(ThemeId);
        var bg = Color.Parse(pack.SurfaceColors["AppBackgroundBrush"]);
        var panel = Color.Parse(pack.SurfaceColors["PanelBrush"]);
        var sidebar = Color.Parse(pack.SurfaceColors["SidebarBrush"]);
        var line = Color.Parse(pack.SurfaceColors["HairlineBrush"]);
        var accent = Color.Parse(pack.SurfaceColors["AccentBrush"]);
        var cpu = Color.Parse(pack.SemanticColors["SharedCpuBrush"]);
        var gpu = Color.Parse(pack.SemanticColors["SharedGpuBrush"]);
        var mem = Color.Parse(pack.SemanticColors["SharedMemoryBrush"]);
        var disk = Color.Parse(pack.SemanticColors["SharedDiskBrush"]);
        var track = Color.Parse(pack.SurfaceColors["MetricTrackBrush"]);
        var r = Math.Clamp(pack.CardCornerRadius * 0.65, 0, 8);

        var outerRect = new Rect(0, 0, w, h);
        using var clip = context.PushClip(new RoundedRect(outerRect, r));

        // 1. Background surface texture
        context.FillRectangle(new SolidColorBrush(bg), outerRect);
        if (pack.SurfaceKind == ThemeSurfaceKind.MicroGrid)
        {
            var gridPen = new Pen(new SolidColorBrush(Color.FromArgb(26, accent.R, accent.G, accent.B)), 0.7);
            for (var x = 10d; x < w; x += 10d) context.DrawLine(gridPen, new Point(x, 0), new Point(x, h));
            for (var y = 10d; y < h; y += 10d) context.DrawLine(gridPen, new Point(0, y), new Point(w, y));
        }
        else if (pack.SurfaceKind == ThemeSurfaceKind.LightAuroraGlass)
        {
            var dawn = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = { new(Color.Parse("#EEF5FF"), 0), new(Color.Parse("#F5F2FF"), 0.55), new(Color.Parse("#ECFDF7"), 1) },
            };
            context.FillRectangle(dawn, outerRect);
            var orb1 = new RadialGradientBrush
            {
                Center = new RelativePoint(0.24, 0.22, RelativeUnit.Relative),
                GradientOrigin = new RelativePoint(0.24, 0.22, RelativeUnit.Relative),
                RadiusX = new RelativeScalar(0.58, RelativeUnit.Relative),
                RadiusY = new RelativeScalar(0.75, RelativeUnit.Relative),
                GradientStops = { new(Color.FromArgb(120, 56, 189, 248), 0), new(Color.FromArgb(0, 56, 189, 248), 1) },
            };
            var orb2 = new RadialGradientBrush
            {
                Center = new RelativePoint(0.84, 0.72, RelativeUnit.Relative),
                GradientOrigin = new RelativePoint(0.84, 0.72, RelativeUnit.Relative),
                RadiusX = new RelativeScalar(0.58, RelativeUnit.Relative),
                RadiusY = new RelativeScalar(0.75, RelativeUnit.Relative),
                GradientStops = { new(Color.FromArgb(115, 167, 139, 250), 0), new(Color.FromArgb(0, 167, 139, 250), 1) },
            };
            context.FillRectangle(orb1, outerRect);
            context.FillRectangle(orb2, outerRect);
        }
        else if (pack.SurfaceKind == ThemeSurfaceKind.AuroraGlass)
        {
            var orb1 = new RadialGradientBrush
            {
                Center = new RelativePoint(0.2, 0.25, RelativeUnit.Relative),
                GradientOrigin = new RelativePoint(0.2, 0.25, RelativeUnit.Relative),
                RadiusX = new RelativeScalar(0.55, RelativeUnit.Relative),
                RadiusY = new RelativeScalar(0.75, RelativeUnit.Relative),
                GradientStops = { new(Color.FromArgb(165, 50, 200, 255), 0), new(Color.FromArgb(0, 50, 200, 255), 1) },
            };
            var orb2 = new RadialGradientBrush
            {
                Center = new RelativePoint(0.84, 0.72, RelativeUnit.Relative),
                GradientOrigin = new RelativePoint(0.84, 0.72, RelativeUnit.Relative),
                RadiusX = new RelativeScalar(0.55, RelativeUnit.Relative),
                RadiusY = new RelativeScalar(0.75, RelativeUnit.Relative),
                GradientStops = { new(Color.FromArgb(155, 168, 92, 255), 0), new(Color.FromArgb(0, 168, 92, 255), 1) },
            };
            context.FillRectangle(orb1, outerRect);
            context.FillRectangle(orb2, outerRect);
        }
        else if (pack.SurfaceKind == ThemeSurfaceKind.OledBlack)
        {
            var hp = new Pen(new SolidColorBrush(Color.FromArgb(160, accent.R, accent.G, accent.B)), 1.2);
            context.DrawLine(hp, new Point(2, 2), new Point(8, 2));
            context.DrawLine(hp, new Point(2, 2), new Point(2, 8));
            context.DrawLine(hp, new Point(w - 2, h - 2), new Point(w - 8, h - 2));
            context.DrawLine(hp, new Point(w - 2, h - 2), new Point(w - 2, h - 8));
        }
        else if (pack.SurfaceKind == ThemeSurfaceKind.FlatTerminal)
        {
            var dot = new SolidColorBrush(Color.FromArgb(55, 148, 163, 184));
            for (var y = 6d; y < h; y += 8d)
                for (var x = 6d; x < w; x += 8d)
                    context.FillRectangle(dot, new Rect(x, y, 1.2, 1.2));
        }

        // 2. Mini sidebar rail (shows dark logo contrast badge on CloudPaper/IceGlass!)
        var sbWidth = 11d;
        var logoBadge = pack.SurfaceColors.TryGetValue("LogoTileBgBrush", out var lbg) ? Color.Parse(lbg) : accent;
        context.FillRectangle(new SolidColorBrush(sidebar), new Rect(0, 0, sbWidth, h));
        context.DrawLine(new Pen(new SolidColorBrush(line), 0.7), new Point(sbWidth, 0), new Point(sbWidth, h));
        context.DrawRectangle(new SolidColorBrush(pack.IsLight ? logoBadge : accent), null, new Rect(3, 8, 5, 5), Math.Min(r, 2), Math.Min(r, 2));
        context.DrawRectangle(new SolidColorBrush(pack.IsLight ? accent : track), null, new Rect(3, 17, 5, 4), Math.Min(r, 2), Math.Min(r, 2));
        context.DrawRectangle(new SolidColorBrush(track), null, new Rect(3, 25, 5, 4), Math.Min(r, 2), Math.Min(r, 2));

        // 3. Mini top card with ring gauge & metric bars
        var cardLeft = sbWidth + 6;
        var cardW = Math.Max(20, w - cardLeft - 6);
        var topCard = new Rect(cardLeft, 6, cardW, 22);
        var cr = Math.Clamp(pack.CardCornerRadius * 0.45, 0, 5);
        context.DrawRectangle(new SolidColorBrush(panel), new Pen(new SolidColorBrush(line), 0.8), topCard, cr, cr);

        // Mini gauge
        var gc = new Point(cardLeft + 11, 17);
        var gr = 6.2;
        var gTrack = pack.GaugeStyle switch
        {
            ThemeGaugeStyle.DashedHudRing => new Pen(new SolidColorBrush(track), 2.1, new DashStyle([2, 1.3], 0)),
            ThemeGaugeStyle.TerminalBlockArc => new Pen(new SolidColorBrush(track), 2.2, new DashStyle([1.2, 1.1], 0)),
            _ => new Pen(new SolidColorBrush(track), 2.1),
        };
        context.DrawEllipse(null, gTrack, gc, gr, gr);
        if (pack.GaugeStyle == ThemeGaugeStyle.TickedRing)
        {
            var tp = new Pen(new SolidColorBrush(Color.FromArgb(145, accent.R, accent.G, accent.B)), 0.7);
            for (var deg = 0; deg < 360; deg += 45)
            {
                var rad = deg * Math.PI / 180d;
                context.DrawLine(tp,
                    new Point(gc.X + Math.Cos(rad) * 7.6, gc.Y + Math.Sin(rad) * 7.6),
                    new Point(gc.X + Math.Cos(rad) * 9.0, gc.Y + Math.Sin(rad) * 9.0));
            }
        }
        var gFill = pack.GaugeStyle switch
        {
            ThemeGaugeStyle.DashedHudRing => new Pen(new SolidColorBrush(cpu), 2.1, new DashStyle([2, 1.3], 0), PenLineCap.Flat),
            ThemeGaugeStyle.TerminalBlockArc => new Pen(new SolidColorBrush(cpu), 2.2, new DashStyle([1.2, 1.1], 0), PenLineCap.Flat),
            _ => new Pen(new SolidColorBrush(cpu), 2.1, lineCap: PenLineCap.Round),
        };
        context.DrawGeometry(null, gFill, MetricGaugeGeometry.CreateArc(68, gc.X, gc.Y, gr));

        // Mini bars (smooth vs segmented LED/block)
        var bx = cardLeft + 24;
        var bw = Math.Max(14, cardW - 30);
        Color[] barColors = [cpu, gpu, mem];
        double[] barRatios = [0.76, 0.54, 0.88];
        for (var row = 0; row < 3; row++)
        {
            var by = 10.5 + row * 5.2;
            if (pack.SegmentedBars)
            {
                const int segs = 7;
                var sw = Math.Max(1.5, (bw - (segs - 1) * 1.4) / segs);
                var active = (int)Math.Round(barRatios[row] * segs);
                for (var s = 0; s < segs; s++)
                {
                    context.DrawRectangle(
                        new SolidColorBrush(s < active ? barColors[row] : track),
                        null,
                        new Rect(bx + s * (sw + 1.4), by, sw, 2.6));
                }
            }
            else
            {
                var br = pack.IsLight || pack.SurfaceKind == ThemeSurfaceKind.AuroraGlass ? 1.3 : 0.6;
                context.DrawRectangle(new SolidColorBrush(track), null, new Rect(bx, by, bw, 2.6), br, br);
                context.DrawRectangle(new SolidColorBrush(barColors[row]), null, new Rect(bx, by, bw * barRatios[row], 2.6), br, br);
            }
        }

        // 4. Mini chart card with AreaFill vs SteppedLine
        var chartTop = 32d;
        var chartH = Math.Max(14, h - chartTop - 5);
        var chartCard = new Rect(cardLeft, chartTop, cardW, chartH);
        context.DrawRectangle(new SolidColorBrush(panel), new Pen(new SolidColorBrush(line), 0.8), chartCard, cr, cr);

        double[] samples = [0.68, 0.42, 0.52, 0.25, 0.44, 0.18, 0.36, 0.50, 0.28];
        var padX = 4d;
        var padY = 4d;
        var plotW = Math.Max(8, cardW - padX * 2);
        var plotH = Math.Max(6, chartH - padY * 2);
        var pts = new Point[samples.Length];
        for (var i = 0; i < samples.Length; i++)
        {
            pts[i] = new Point(cardLeft + padX + plotW * i / (samples.Length - 1), chartTop + padY + plotH * samples[i]);
        }

        var waveGeo = new StreamGeometry();
        using (var ctx = waveGeo.Open())
        {
            ctx.BeginFigure(pts[0], isFilled: false);
            for (var i = 1; i < pts.Length; i++)
            {
                if (pack.ChartStyle == ThemeChartStyle.SteppedLine)
                    ctx.LineTo(new Point(pts[i].X, pts[i - 1].Y));
                ctx.LineTo(pts[i]);
            }
            ctx.EndFigure(false);
        }

        if (pack.ChartStyle == ThemeChartStyle.AreaFill)
        {
            var areaGeo = new StreamGeometry();
            using (var ctx = areaGeo.Open())
            {
                ctx.BeginFigure(pts[0], isFilled: true);
                for (var i = 1; i < pts.Length; i++) ctx.LineTo(pts[i]);
                ctx.LineTo(new Point(pts[^1].X, chartTop + chartH - 1));
                ctx.LineTo(new Point(pts[0].X, chartTop + chartH - 1));
                ctx.EndFigure(true);
            }
            var fill = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0.5, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
                GradientStops = { new(Color.FromArgb(pack.AreaFillTopAlpha > 0 ? pack.AreaFillTopAlpha : (pack.IsLight ? (byte)95 : (byte)85), cpu.R, cpu.G, cpu.B), 0), new(Color.FromArgb(pack.IsLight && pack.AreaFillTopAlpha > 0 ? (byte)4 : (byte)8, cpu.R, cpu.G, cpu.B), 1) },
            };
            context.DrawGeometry(fill, null, areaGeo);
        }

        context.DrawGeometry(null, new Pen(new SolidColorBrush(cpu), 1.3), waveGeo);

        // Secondary disk accent micro-wave
        var wave2 = new StreamGeometry();
        using (var ctx = wave2.Open())
        {
            ctx.BeginFigure(new Point(cardLeft + padX, chartTop + padY + plotH * 0.85), false);
            for (var i = 1; i < samples.Length; i++)
            {
                var y = chartTop + padY + plotH * (0.85 - (i % 3) * 0.14);
                var x = cardLeft + padX + plotW * i / (samples.Length - 1);
                if (pack.ChartStyle == ThemeChartStyle.SteppedLine)
                    ctx.LineTo(new Point(x, chartTop + padY + plotH * (0.85 - ((i - 1) % 3) * 0.14)));
                ctx.LineTo(new Point(x, y));
            }
            ctx.EndFigure(false);
        }
        context.DrawGeometry(null, new Pen(new SolidColorBrush(disk), 1.0), wave2);

        // Outer border for crisp edge (stronger on light theme thumbnails)
        var outerBorder = pack.IsLight ? Color.Parse("#94A3B8") : line;
        context.DrawRectangle(null, new Pen(new SolidColorBrush(outerBorder), pack.IsLight ? 1.0 : 0.9), outerRect, r, r);
    }
}
