// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.UI.Controls;

/// <summary>
/// Renders theme-specific atmospheric surfaces behind transparent/translucent panels
/// so each ThemePack delivers an unmistakable visual texture and spatial depth.
/// </summary>
public sealed class ThemeBackdropCanvas : Control
{
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 4 || h <= 4)
        {
            return;
        }

        var rect = new Rect(0, 0, w, h);
        var kind = ThemeVisualState.CurrentSurfaceKind;
        var accent = ThemeVisualState.CurrentAccentColor;

        switch (kind)
        {
            case ThemeSurfaceKind.MicroGrid:
            {
                // Subtle oscilloscope cyan-slate ambient wash + crisp 28px engineering grid
                var wash = new RadialGradientBrush
                {
                    Center = new RelativePoint(0.18, 0.08, RelativeUnit.Relative),
                    GradientOrigin = new RelativePoint(0.18, 0.08, RelativeUnit.Relative),
                    RadiusX = new RelativeScalar(0.65, RelativeUnit.Relative),
                    RadiusY = new RelativeScalar(0.55, RelativeUnit.Relative),
                    GradientStops = new GradientStops
                    {
                        new(Color.FromArgb(26, accent.R, accent.G, accent.B), 0),
                        new(Color.FromArgb(0, accent.R, accent.G, accent.B), 1),
                    },
                };
                context.FillRectangle(wash, rect);

                var gridPen = new Pen(new SolidColorBrush(Color.FromArgb(16, 120, 195, 225)), 1);
                var majorPen = new Pen(new SolidColorBrush(Color.FromArgb(26, 120, 195, 225)), 1);
                const double step = 28d;
                var idx = 0;
                for (var x = step; x < w; x += step)
                {
                    idx++;
                    context.DrawLine(idx % 4 == 0 ? majorPen : gridPen, new Point(x, 0), new Point(x, h));
                }
                idx = 0;
                for (var y = step; y < h; y += step)
                {
                    idx++;
                    context.DrawLine(idx % 4 == 0 ? majorPen : gridPen, new Point(0, y), new Point(w, y));
                }
                break;
            }

            case ThemeSurfaceKind.PaperLight:
            {
                // Cold-mist anti-glare overcast gradient — soft matte slate, zero bright white flash
                var paper = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                    GradientStops = new GradientStops
                    {
                        new(Color.Parse("#E7ECF2"), 0),
                        new(Color.Parse("#E1E7EF"), 0.55),
                        new(Color.Parse("#D7E0EA"), 1),
                    },
                };
                context.FillRectangle(paper, rect);
                break;
            }

            case ThemeSurfaceKind.LightPaperClean:
            {
                // CloudPaper: pure calm Linear/Stripe fog-white — zero dot noise
                var cleanPaper = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                    GradientStops = new GradientStops
                    {
                        new(Color.Parse("#F8FAFC"), 0),
                        new(Color.Parse("#F5F7FB"), 0.55),
                        new(Color.Parse("#EEF2F7"), 1),
                    },
                };
                context.FillRectangle(cleanPaper, rect);
                break;
            }

            case ThemeSurfaceKind.LightAuroraGlass:
            {
                // IceGlass: serene dawn pastel aurora visible beneath frosted translucent white cards
                var baseGrad = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                    GradientStops = new GradientStops
                    {
                        new(Color.Parse("#EEF5FF"), 0),
                        new(Color.Parse("#F5F2FF"), 0.52),
                        new(Color.Parse("#ECFDF7"), 1),
                    },
                };
                context.FillRectangle(baseGrad, rect);

                var orb1 = new RadialGradientBrush
                {
                    Center = new RelativePoint(0.20, 0.16, RelativeUnit.Relative),
                    GradientOrigin = new RelativePoint(0.20, 0.16, RelativeUnit.Relative),
                    RadiusX = new RelativeScalar(0.50, RelativeUnit.Relative),
                    RadiusY = new RelativeScalar(0.50, RelativeUnit.Relative),
                    GradientStops = { new(Color.FromArgb(95, 56, 189, 248), 0), new(Color.FromArgb(0, 56, 189, 248), 1) },
                };
                var orb2 = new RadialGradientBrush
                {
                    Center = new RelativePoint(0.84, 0.24, RelativeUnit.Relative),
                    GradientOrigin = new RelativePoint(0.84, 0.24, RelativeUnit.Relative),
                    RadiusX = new RelativeScalar(0.48, RelativeUnit.Relative),
                    RadiusY = new RelativeScalar(0.48, RelativeUnit.Relative),
                    GradientStops = { new(Color.FromArgb(90, 167, 139, 250), 0), new(Color.FromArgb(0, 167, 139, 250), 1) },
                };
                var orb3 = new RadialGradientBrush
                {
                    Center = new RelativePoint(0.55, 0.88, RelativeUnit.Relative),
                    GradientOrigin = new RelativePoint(0.55, 0.88, RelativeUnit.Relative),
                    RadiusX = new RelativeScalar(0.46, RelativeUnit.Relative),
                    RadiusY = new RelativeScalar(0.42, RelativeUnit.Relative),
                    GradientStops = { new(Color.FromArgb(80, 52, 211, 153), 0), new(Color.FromArgb(0, 52, 211, 153), 1) },
                };
                context.FillRectangle(orb1, rect);
                context.FillRectangle(orb2, rect);
                context.FillRectangle(orb3, rect);
                break;
            }

            case ThemeSurfaceKind.AuroraGlass:
            {
                // Multi-orb aurora luminance shining visibly through translucent glass panels
                var orb1 = new RadialGradientBrush
                {
                    Center = new RelativePoint(0.22, 0.16, RelativeUnit.Relative),
                    GradientOrigin = new RelativePoint(0.22, 0.16, RelativeUnit.Relative),
                    RadiusX = new RelativeScalar(0.50, RelativeUnit.Relative),
                    RadiusY = new RelativeScalar(0.48, RelativeUnit.Relative),
                    GradientStops = new GradientStops
                    {
                        new(Color.FromArgb(120, 40, 195, 255), 0),
                        new(Color.FromArgb(38, 40, 135, 235), 0.45),
                        new(Color.FromArgb(0, 15, 25, 60), 1),
                    },
                };
                var orb2 = new RadialGradientBrush
                {
                    Center = new RelativePoint(0.82, 0.28, RelativeUnit.Relative),
                    GradientOrigin = new RelativePoint(0.82, 0.28, RelativeUnit.Relative),
                    RadiusX = new RelativeScalar(0.48, RelativeUnit.Relative),
                    RadiusY = new RelativeScalar(0.50, RelativeUnit.Relative),
                    GradientStops = new GradientStops
                    {
                        new(Color.FromArgb(115, 165, 92, 255), 0),
                        new(Color.FromArgb(35, 120, 72, 215), 0.48),
                        new(Color.FromArgb(0, 20, 14, 48), 1),
                    },
                };
                var orb3 = new RadialGradientBrush
                {
                    Center = new RelativePoint(0.54, 0.88, RelativeUnit.Relative),
                    GradientOrigin = new RelativePoint(0.54, 0.88, RelativeUnit.Relative),
                    RadiusX = new RelativeScalar(0.46, RelativeUnit.Relative),
                    RadiusY = new RelativeScalar(0.42, RelativeUnit.Relative),
                    GradientStops = new GradientStops
                    {
                        new(Color.FromArgb(90, 56, 224, 184), 0),
                        new(Color.FromArgb(0, 10, 32, 48), 1),
                    },
                };
                context.FillRectangle(orb1, rect);
                context.FillRectangle(orb2, rect);
                context.FillRectangle(orb3, rect);
                break;
            }

            case ThemeSurfaceKind.OledBlack:
            {
                // Pure pitch-black tactical cockpit with crisp amber corner reticle brackets
                var hudPen = new Pen(new SolidColorBrush(Color.FromArgb(95, accent.R, accent.G, accent.B)), 1.4);
                var faintPen = new Pen(new SolidColorBrush(Color.FromArgb(24, accent.R, accent.G, accent.B)), 1);
                const double m = 10d;
                const double len = 22d;
                // Top-left & bottom-right cockpit brackets around content viewport
                context.DrawLine(hudPen, new Point(m, m), new Point(m + len, m));
                context.DrawLine(hudPen, new Point(m, m), new Point(m, m + len));
                context.DrawLine(hudPen, new Point(w - m, m), new Point(w - m - len, m));
                context.DrawLine(hudPen, new Point(w - m, m), new Point(w - m, m + len));
                context.DrawLine(hudPen, new Point(m, h - m), new Point(m + len, h - m));
                context.DrawLine(hudPen, new Point(m, h - m), new Point(m, h - m - len));
                context.DrawLine(hudPen, new Point(w - m, h - m), new Point(w - m - len, h - m));
                context.DrawLine(hudPen, new Point(w - m, h - m), new Point(w - m, h - m - len));
                // Subtle HUD horizon ticks
                context.DrawLine(faintPen, new Point(0, 62), new Point(w, 62));
                break;
            }

            case ThemeSurfaceKind.FlatTerminal:
            {
                // Calm engineering TUI dot-matrix — zero glow, zero distraction
                var dotBrush = new SolidColorBrush(Color.FromArgb(30, 148, 163, 184));
                const double step = 18d;
                for (var y = 9d; y < h; y += step)
                {
                    for (var x = 9d; x < w; x += step)
                    {
                        context.FillRectangle(dotBrush, new Rect(x, y, 1.4, 1.4));
                    }
                }
                break;
            }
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
