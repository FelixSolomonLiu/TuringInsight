using System.Xml.Linq;
using SkiaSharp;

internal static class IconStyleComparison
{
    public static void Run(string repository, string outPath)
    {
        var iconsDoc = XDocument.Load(Path.Combine(repository, "src", "HardwareDashboard.UI", "Styles", "Icons.axaml"));
        var solidMap = iconsDoc.Descendants()
            .Where(e => e.Name.LocalName == "StreamGeometry")
            .ToDictionary(
                e => e.Attributes().First(a => a.Name.LocalName == "Key").Value,
                e => e.Value.Trim(),
                StringComparer.Ordinal);

        // Exact Lucide 24x24 outline stroke paths (matching MainWindow sidebar & QuickOverviewWindow)
        var outlineMap = new (string Label, string SolidKey, string OutlinePath)[]
        {
            ("CPU", "IconCpu", "M12 20V22M12 2V4M17 20V22M17 2V4M2 12H4M2 17H4M2 7H4M20 12H22M20 17H22M20 7H22M7 20V22M7 2V4M6 4H18A2 2 0 0 1 20 6V18A2 2 0 0 1 18 20H6A2 2 0 0 1 4 18V6A2 2 0 0 1 6 4ZM9 8H15A1 1 0 0 1 16 9V15A1 1 0 0 1 15 16H9A1 1 0 0 1 8 15V9A1 1 0 0 1 9 8Z"),
            ("GPU", "IconGpu", "M2 17h18M4 7h14a2 2 0 0 1 2 2v8H4V7ZM8 12h.01M12 12h.01M16 12h.01M4 17v2M18 17v2"),
            ("RAM", "IconMemory", "M6 19v-3M10 19v-3M14 19v-3M18 19v-3M4 8a2 2 0 0 1 2-2h12a2 2 0 0 1 2 2v6a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V8ZM8 10h2v2H8ZM14 10h2v2h-2Z"),
            ("Disk", "IconHardDrive", "M22 12H2M5.45 5.11L2 12v6a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2v-6l-3.45-6.89A2 2 0 0 0 16.76 4H7.24a2 2 0 0 0-1.79 1.11ZM6 16h.01M10 16h.01"),
            ("Net", "IconNetwork", "M9 2h6v6H9ZM16 16h6v6h-6ZM2 16h6v6H2ZM5 16v-3a1 1 0 0 1 1-1h12a1 1 0 0 1 1 1v3M12 12V8"),
            ("Temp", "IconThermometer", "M14 4v10.54a4 4 0 1 1-4 0V4a2 2 0 0 1 4 0Z"),
            ("Fan", "IconFan", "M10.827 16.379a6.082 6.082 0 0 1-8.618-7.002l5.412 1.45a6.082 6.082 0 0 1 7.002-8.618l-1.45 5.412a6.082 6.082 0 0 1 8.618 7.002l-5.412-1.45a6.082 6.082 0 0 1-7.002 8.618l1.45-5.412ZM12 12v.01"),
            ("Power", "IconBolt", "M13 2L3 14h9l-1 8 10-12h-9l1-8z"),
            ("Alert", "IconBell", "M6 8a6 6 0 0 1 12 0c0 7 3 9 3 9H3s3-2 3-9M10.3 21a1.94 1.94 0 0 0 3.4 0"),
            ("Shield", "IconShield", "M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z"),
            ("History", "IconHistory", "M3 12a9 9 0 1 0 9-9 9.75 9.75 0 0 0-6.74 2.74L3 8M3 3v5h5M12 7v5l4 2"),
            ("Set", "IconSliders", "M10 5H3M12 19H3M14 3v4M16 17v4M21 12h-9M21 19h-5M21 5h-7M8 10v4M8 12H3"),
        };

        var cjkCandidates = new[]
        {
            @"C:\Windows\Fonts\msyh.ttc",
            @"C:\Windows\Fonts\msyh.ttf",
            @"C:\Windows\Fonts\simhei.ttf",
            Path.Combine(repository, "src", "HardwareDashboard.Overlay", "Assets", "Fonts", "CJK", "HarmonyOS_Sans_SC_Regular.ttf"),
        };
        var fontFile = cjkCandidates.FirstOrDefault(File.Exists);
        using var typeface = fontFile is not null
            ? SKTypeface.FromFile(fontFile)
            : SKFontManager.Default.MatchCharacter('设') ?? SKTypeface.Default;

        const int W = 1360;
        const int H = 760;
        using var surface = SKSurface.Create(new SKImageInfo(W, H));
        var c = surface.Canvas;
        c.Clear(SKColor.Parse("#060A0E"));

        using var titleFont = new SKFont(typeface, 24);
        using var subFont = new SKFont(typeface, 14);
        using var hdrFont = new SKFont(typeface, 17);
        using var lblFont = new SKFont(typeface, 12);
        using var textWhite = new SKPaint { Color = SKColor.Parse("#E8F4F8"), IsAntialias = true };
        using var textMuted = new SKPaint { Color = SKColor.Parse("#94B3C2"), IsAntialias = true };
        using var accentPaint = new SKPaint { Color = SKColor.Parse("#00D9FF"), IsAntialias = true };

        c.DrawText("全站图标统一方案对比（基于当前真实矢量图标渲染）", 32, 46, titleFont, textWhite);
        c.DrawText("现状混用了 3 套风格：136 处 Font Awesome 实心 + 21 处 Lucide 描边 + 2 处字符符号（闪电/刷新）", 32, 74, subFont, textMuted);

        SKColor[] palette =
        [
            SKColor.Parse("#00D9FF"), SKColor.Parse("#B66CFF"), SKColor.Parse("#5EF29A"), SKColor.Parse("#FF8A34"),
            SKColor.Parse("#5CA8FF"), SKColor.Parse("#45E6A8"), SKColor.Parse("#FF55A8"), SKColor.Parse("#FFE066"),
            SKColor.Parse("#FFB020"), SKColor.Parse("#00D9FF"), SKColor.Parse("#94B3C2"), SKColor.Parse("#00D9FF"),
        ];

        DrawPanel(c, 32, 102, 1296, 176, "#0B131A", "#213B4A", 8);
        c.DrawText("现状 · 混用（问题）", 54, 134, hdrFont, new SKPaint { Color = SKColor.Parse("#FF6B7E"), IsAntialias = true });
        c.DrawText("同一界面里：侧边栏是细描边、卡片标题是粗实心、网络箭头又是细描边、功耗还是字符闪电", 230, 134, subFont, textMuted);
        for (var i = 0; i < outlineMap.Length; i++)
        {
            var cx = 92 + i * 102;
            var useOutline = i is 1 or 5 or 7 or 10 or 11; // simulate current mixed state
            if (useOutline)
                DrawOutlineIcon(c, outlineMap[i].OutlinePath, cx, 198, 28, palette[i], 2.0f);
            else
                DrawSolidIcon(c, solidMap[outlineMap[i].SolidKey], cx, 198, 28, palette[i]);
            DrawCenteredText(c, outlineMap[i].Label, cx, 244, lblFont, textMuted);
            var tag = useOutline ? "描边" : "实心";
            DrawCenteredText(c, tag, cx, 263, new SKFont(typeface, 10), new SKPaint { Color = useOutline ? SKColor.Parse("#FFB020") : SKColor.Parse("#6E8896"), IsAntialias = true });
        }

        // Option A: Unified Solid (Font Awesome 6 Solid)
        DrawPanel(c, 32, 300, 1296, 204, "#0B131A", "#00D9FF", 8, 1.5f);
        c.DrawText("方案 A · 全站统一实心（Font Awesome 6 Solid）", 54, 332, hdrFont, accentPaint);
        c.DrawText("136 处已是实心，仅需替换 21 处描边与符号 · 小尺寸（11-14px）最清晰锐利 · 视觉饱满统一", 460, 332, subFont, textMuted);
        for (var i = 0; i < outlineMap.Length; i++)
        {
            var cx = 92 + i * 102;
            DrawSolidIcon(c, solidMap[outlineMap[i].SolidKey], cx, 394, 28, palette[i]);
            // Small 14px preview row underneath
            DrawSolidIcon(c, solidMap[outlineMap[i].SolidKey], cx, 444, 14, palette[i]);
            DrawCenteredText(c, outlineMap[i].Label, cx, 482, lblFont, textMuted);
        }
        c.DrawText("28px", 40, 398, new SKFont(typeface, 10), textMuted);
        c.DrawText("14px", 40, 448, new SKFont(typeface, 10), textMuted);

        // Option B: Unified Outline (Lucide 1.85px Stroke)
        DrawPanel(c, 32, 526, 1296, 204, "#0B131A", "#213B4A", 8, 1.2f);
        c.DrawText("方案 B · 全站统一线性描边（Lucide 1.85px）", 54, 558, hdrFont, new SKPaint { Color = SKColor.Parse("#5EF29A"), IsAntialias = true });
        c.DrawText("轻量现代极客风 · 与侧边栏、示波微格、极光毛玻璃、TUI 高度契合 · 需重绘 38 个全局图标资源", 448, 558, subFont, textMuted);
        for (var i = 0; i < outlineMap.Length; i++)
        {
            var cx = 92 + i * 102;
            DrawOutlineIcon(c, outlineMap[i].OutlinePath, cx, 620, 28, palette[i], 1.85f);
            DrawOutlineIcon(c, outlineMap[i].OutlinePath, cx, 670, 14, palette[i], 1.85f);
            DrawCenteredText(c, outlineMap[i].Label, cx, 708, lblFont, textMuted);
        }
        c.DrawText("28px", 40, 624, new SKFont(typeface, 10), textMuted);
        c.DrawText("14px", 40, 674, new SKFont(typeface, 10), textMuted);

        // Highlight subtle light-mode mini-chip in right corners of A and B
        DrawLightChip(c, 1188, 314, solidMap["IconCpu"], solidMap["IconNetwork"], solid: true, typeface);
        DrawLightChip(c, 1188, 540, outlineMap[0].OutlinePath, outlineMap[4].OutlinePath, solid: false, typeface);

        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        using var snap = surface.Snapshot();
        using var data = snap.Encode(SKEncodedImageFormat.Png, 95);
        using var fs = File.OpenWrite(outPath);
        data.SaveTo(fs);
        Console.WriteLine($"Icon comparison written to {outPath}");
    }

    private static void DrawLightChip(SKCanvas c, float x, float y, string p1, string p2, bool solid, SKTypeface tf)
    {
        DrawPanel(c, x, y, 120, 30, "#F8FAFC", "#CBD5E1", 6);
        using var font = new SKFont(tf, 11);
        using var ink = new SKPaint { Color = SKColor.Parse("#0F172A"), IsAntialias = true };
        c.DrawText("浅色", x + 10, y + 19, font, ink);
        if (solid)
        {
            DrawSolidIcon(c, p1, x + 56, y + 15, 14, SKColor.Parse("#1D4ED8"));
            DrawSolidIcon(c, p2, x + 88, y + 15, 14, SKColor.Parse("#0369A1"));
        }
        else
        {
            DrawOutlineIcon(c, p1, x + 56, y + 15, 14, SKColor.Parse("#1D4ED8"), 1.85f);
            DrawOutlineIcon(c, p2, x + 88, y + 15, 14, SKColor.Parse("#0369A1"), 1.85f);
        }
    }

    private static void DrawPanel(SKCanvas c, float x, float y, float w, float h, string bg, string border, float r, float sw = 1f)
    {
        using var fill = new SKPaint { Color = SKColor.Parse(bg), IsAntialias = true };
        using var stroke = new SKPaint { Color = SKColor.Parse(border), Style = SKPaintStyle.Stroke, StrokeWidth = sw, IsAntialias = true };
        var rr = new SKRoundRect(new SKRect(x, y, x + w, y + h), r, r);
        c.DrawRoundRect(rr, fill);
        c.DrawRoundRect(rr, stroke);
    }

    private static void DrawSolidIcon(SKCanvas c, string svg, float cx, float cy, float targetSize, SKColor color)
    {
        using var path = SKPath.ParseSvgPathData(svg);
        if (path is null) return;
        var b = path.Bounds;
        var maxDim = Math.Max(b.Width, b.Height);
        if (maxDim <= 0) return;
        var s = targetSize / maxDim;
        using var paint = new SKPaint { Color = color, IsAntialias = true, Style = SKPaintStyle.Fill };
        c.Save();
        c.Translate(cx, cy);
        c.Scale(s);
        c.Translate(-b.MidX, -b.MidY);
        c.DrawPath(path, paint);
        c.Restore();
    }

    private static void DrawOutlineIcon(SKCanvas c, string svg, float cx, float cy, float targetSize, SKColor color, float strokeWidth)
    {
        using var path = SKPath.ParseSvgPathData(svg);
        if (path is null) return;
        var s = targetSize / 24f;
        using var paint = new SKPaint
        {
            Color = color,
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = strokeWidth,
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round,
        };
        c.Save();
        c.Translate(cx, cy);
        c.Scale(s);
        c.Translate(-12, -12);
        c.DrawPath(path, paint);
        c.Restore();
    }

    private static void DrawCenteredText(SKCanvas c, string txt, float cx, float y, SKFont font, SKPaint paint)
    {
        var w = font.MeasureText(txt);
        c.DrawText(txt, cx - w / 2f, y, font, paint);
    }
}
