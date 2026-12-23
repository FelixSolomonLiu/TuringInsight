using SkiaSharp;

internal static class ArcticPaperComparison
{
    private sealed record Scheme(
        string Badge,
        string Title,
        string Subtitle,
        string CanvasTop,
        string CanvasMid,
        string CanvasBot,
        string Sidebar,
        string CardFill,
        string CardBorder,
        string InnerBorder,
        string ShadowHex,
        string LogoTileBg,
        string TextInk,
        string MutedInk,
        string Track,
        string Accent,
        string AccentSoft,
        string Cpu,
        string Gpu,
        string Mem,
        string Disk,
        string PowerPillBg,
        string PowerPillBorder,
        string PowerPillInk,
        float CardRadius,
        bool HasDots,
        bool HasAurora,
        bool HasWhiteRim,
        bool IsCurrent,
        byte AreaAlpha,
        string SwatchNote);

    public static void Run(string repository, string outPath)
    {
        var cjkCandidates = new[]
        {
            @"C:\Windows\Fonts\msyh.ttc",
            @"C:\Windows\Fonts\msyh.ttf",
            @"C:\Windows\Fonts\simhei.ttf",
        };
        var fontFile = cjkCandidates.FirstOrDefault(File.Exists);
        using var tf = fontFile is not null
            ? SKTypeface.FromFile(fontFile)
            : SKFontManager.Default.MatchCharacter('设') ?? SKTypeface.Default;

        Scheme[] schemes =
        [
            new(
                Badge: "现状",
                Title: "当前 ArcticPaper",
                Subtitle: "点阵偏冷 · 曲线叠灰 · Logo 发虚 · 硬边黄囊",
                CanvasTop: "#F7FAFD", CanvasMid: "#ECF1F7", CanvasBot: "#E3EAF3",
                Sidebar: "#E3EAF2", CardFill: "#FFFFFF", CardBorder: "#CBD5E1", InnerBorder: "#CBD5E1",
                ShadowHex: "#140F172A", LogoTileBg: "#E2E8F0",
                TextInk: "#0F172A", MutedInk: "#64748B", Track: "#E2E8F0",
                Accent: "#2563EB", AccentSoft: "#DBEAFE",
                Cpu: "#1D4ED8", Gpu: "#7C3AED", Mem: "#059669", Disk: "#C2410C",
                PowerPillBg: "#FEF3C7", PowerPillBorder: "#D97706", PowerPillInk: "#B45309",
                CardRadius: 10f, HasDots: true, HasAurora: false, HasWhiteRim: false, IsCurrent: true,
                AreaAlpha: 82, SwatchNote: "问题：发灰发脏 / 暗黄偏土 / 霓虹残影"),
            new(
                Badge: "方案 A · 推荐",
                Title: "云白极简（Linear / Stripe 风）",
                Subtitle: "零噪点雾白 · 双层柔影 · 深色 Logo 底座 · 通透曲线",
                CanvasTop: "#F8FAFC", CanvasMid: "#F5F7FB", CanvasBot: "#F1F5F9",
                Sidebar: "#EEF2F7", CardFill: "#FFFFFF", CardBorder: "#E2E8F0", InnerBorder: "#EEF2F6",
                ShadowHex: "#0E0F172A", LogoTileBg: "#0F172A",
                TextInk: "#0F172A", MutedInk: "#64748B", Track: "#EDF1F7",
                Accent: "#2563EB", AccentSoft: "#EFF6FF",
                Cpu: "#2563EB", Gpu: "#7C3AED", Mem: "#059669", Disk: "#EA580C",
                PowerPillBg: "#FFFBEB", PowerPillBorder: "#FCD34D", PowerPillInk: "#B45309",
                CardRadius: 10f, HasDots: false, HasAurora: false, HasWhiteRim: false, IsCurrent: false,
                AreaAlpha: 34, SwatchNote: "办公演示最佳 · 对比清晰克制高级"),
            new(
                Badge: "方案 B · 果味",
                Title: "冰晶磨砂（macOS Glass 风）",
                Subtitle: "晨曦极光底 · 半透明冰白卡 · 纯白内高光 · 14px 大圆角",
                CanvasTop: "#EEF5FF", CanvasMid: "#F4F1FF", CanvasBot: "#ECFDF7",
                Sidebar: "#B8F1F6FE", CardFill: "#CFFFFFFF", CardBorder: "#CFE0F5", InnerBorder: "#E2EBF8",
                ShadowHex: "#181E3A8A", LogoTileBg: "#0C2447",
                TextInk: "#0F172A", MutedInk: "#475569", Track: "#DCE7F5",
                Accent: "#0284C7", AccentSoft: "#E0F2FE",
                Cpu: "#0284C7", Gpu: "#7C3AED", Mem: "#0D9488", Disk: "#EA580C",
                PowerPillBg: "#FFF7ED", PowerPillBorder: "#FDBA74", PowerPillInk: "#C2410C",
                CardRadius: 14f, HasDots: false, HasAurora: true, HasWhiteRim: true, IsCurrent: false,
                AreaAlpha: 40, SwatchNote: "真正「磨砂」质感 · 轻盈灵动通透"),
            new(
                Badge: "方案 C · 护眼",
                Title: "暖纸书卷（Notion / Craft 风）",
                Subtitle: "燕麦暖纸底 · 象牙白卡 · 亚麻细边 · 低蓝光柔和配色",
                CanvasTop: "#F9F6F0", CanvasMid: "#F6F2EB", CanvasBot: "#F1ECE3",
                Sidebar: "#EDE8DF", CardFill: "#FFFDFA", CardBorder: "#E3DCD0", InnerBorder: "#EFEAE0",
                ShadowHex: "#123C2F1E", LogoTileBg: "#24201B",
                TextInk: "#1F1D1A", MutedInk: "#6F675C", Track: "#ECE6DC",
                Accent: "#2563EB", AccentSoft: "#EAE4D8",
                Cpu: "#1D4ED8", Gpu: "#6D28D9", Mem: "#15803D", Disk: "#C2410C",
                PowerPillBg: "#FAF2DF", PowerPillBorder: "#E2C07A", PowerPillInk: "#92400E",
                CardRadius: 9f, HasDots: false, HasAurora: false, HasWhiteRim: false, IsCurrent: false,
                AreaAlpha: 34, SwatchNote: "久看不累眼 · 温柔书卷设计感"),
        ];

        const int W = 1480;
        const int H = 980;
        using var surface = SKSurface.Create(new SKImageInfo(W, H));
        var c = surface.Canvas;
        c.Clear(SKColor.Parse("#080D12"));

        using var h1 = new SKFont(tf, 24);
        using var sub = new SKFont(tf, 13.5f);
        using var white = new SKPaint { Color = SKColor.Parse("#E8F4F8"), IsAntialias = true };
        using var muted = new SKPaint { Color = SKColor.Parse("#94B3C2"), IsAntialias = true };
        c.DrawText("极简磨砂浅色（ArcticPaper）深度研究与 3 套重设计方案", 34, 46, h1, white);
        c.DrawText("基于 4 张实机页面截图诊断：同步修复 Logo 发虚、曲线叠灰发脏、硬边框、黄囊抢眼、霓虹青阴影残影与弹窗暗色漏网", 34, 72, sub, muted);

        var pad = 28f;
        var gap = 22f;
        var cardW = (W - pad * 2 - gap) / 2f;
        var cardH = 420f;
        var topY = 96f;

        for (var i = 0; i < schemes.Length; i++)
        {
            var col = i % 2;
            var row = i / 2;
            var x = pad + col * (cardW + gap);
            var y = topY + row * (cardH + gap);
            DrawSchemeBoard(c, x, y, cardW, cardH, schemes[i], tf);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        using var snap = surface.Snapshot();
        using var data = snap.Encode(SKEncodedImageFormat.Png, 95);
        using var fs = File.OpenWrite(outPath);
        data.SaveTo(fs);
        Console.WriteLine($"ArcticPaper comparison written to {outPath}");
    }

    private static void DrawSchemeBoard(SKCanvas c, float x, float y, float w, float h, Scheme s, SKTypeface tf)
    {
        // Outer dark presentation frame
        var frameRect = new SKRect(x, y, x + w, y + h);
        var frameBorder = s.Badge.Contains("推荐") ? "#38BDF8" : s.IsCurrent ? "#F43F5E" : "#263B4B";
        using (var bg = new SKPaint { Color = SKColor.Parse("#0D151D"), IsAntialias = true })
        using (var br = new SKPaint { Color = SKColor.Parse(frameBorder), Style = SKPaintStyle.Stroke, StrokeWidth = s.Badge.Contains("推荐") ? 2f : 1.2f, IsAntialias = true })
        {
            var rr = new SKRoundRect(frameRect, 12, 12);
            c.DrawRoundRect(rr, bg);
            c.DrawRoundRect(rr, br);
        }

        // Board header
        using var titleF = new SKFont(tf, 16);
        using var subF = new SKFont(tf, 12);
        using var badgeF = new SKFont(tf, 11);
        var badgeColor = s.IsCurrent ? "#BE123C" : s.Badge.Contains("推荐") ? "#0284C7" : s.Badge.Contains("果味") ? "#7C3AED" : "#B45309";
        var bw = badgeF.MeasureText(s.Badge) + 16;
        using (var bp = new SKPaint { Color = SKColor.Parse(badgeColor), IsAntialias = true })
            c.DrawRoundRect(new SKRoundRect(new SKRect(x + 14, y + 12, x + 14 + bw, y + 34), 6, 6), bp);
        using (var bt = new SKPaint { Color = SKColors.White, IsAntialias = true })
            c.DrawText(s.Badge, x + 22, y + 27, badgeF, bt);
        using (var tp = new SKPaint { Color = SKColor.Parse("#F1F5F9"), IsAntialias = true })
            c.DrawText(s.Title, x + 24 + bw, y + 29, titleF, tp);
        using (var sp = new SKPaint { Color = SKColor.Parse("#94B3C2"), IsAntialias = true })
            c.DrawText(s.Subtitle, x + 14, y + 52, subF, sp);

        // Live UI miniature viewport
        var vx = x + 14;
        var vy = y + 64;
        var vw = w - 28;
        var vh = h - 108;
        var vRect = new SKRect(vx, vy, vx + vw, vy + vh);
        var vrr = new SKRoundRect(vRect, 10, 10);

        c.Save();
        c.ClipRoundRect(vrr, antialias: true);

        // Background gradient
        using (var bgGrad = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(
                new SKPoint(vx, vy), new SKPoint(vx + vw, vy + vh),
                [SKColor.Parse(s.CanvasTop), SKColor.Parse(s.CanvasMid), SKColor.Parse(s.CanvasBot)],
                [0f, 0.55f, 1f], SKShaderTileMode.Clamp),
        })
        {
            c.DrawRect(vRect, bgGrad);
        }

        if (s.HasDots)
        {
            using var dot = new SKPaint { Color = new SKColor(100, 116, 139, 36), IsAntialias = true };
            for (var dy = vy + 12; dy < vy + vh; dy += 20)
                for (var dx = vx + 12; dx < vx + vw; dx += 20)
                    c.DrawRect(dx, dy, 1.4f, 1.4f, dot);
        }

        if (s.HasAurora)
        {
            DrawOrb(c, vx + vw * 0.22f, vy + vh * 0.20f, 220f, new SKColor(56, 189, 248, 72));
            DrawOrb(c, vx + vw * 0.80f, vy + vh * 0.24f, 230f, new SKColor(167, 139, 250, 70));
            DrawOrb(c, vx + vw * 0.55f, vy + vh * 0.88f, 210f, new SKColor(52, 211, 153, 62));
        }

        // Sidebar
        var sbW = 48f;
        using (var sbP = new SKPaint { Color = SKColor.Parse(s.Sidebar), IsAntialias = true })
            c.DrawRect(vx, vy, sbW, vh, sbP);
        using (var lineP = new SKPaint { Color = SKColor.Parse(s.CardBorder), StrokeWidth = 1f, IsAntialias = true })
            c.DrawLine(vx + sbW, vy, vx + sbW, vy + vh, lineP);

        // Logo tile — shows massive contrast fix!
        using (var logoBg = new SKPaint { Color = SKColor.Parse(s.LogoTileBg), IsAntialias = true })
            c.DrawRoundRect(new SKRoundRect(new SKRect(vx + 10, vy + 12, vx + 38, vy + 40), Math.Min(s.CardRadius, 8), Math.Min(s.CardRadius, 8)), logoBg);
        using (var logoRing = new SKPaint { Color = SKColor.Parse(s.IsCurrent ? "#7DD3FC" : "#00D9FF"), Style = SKPaintStyle.Stroke, StrokeWidth = 2.4f, IsAntialias = true, StrokeCap = SKStrokeCap.Round })
            c.DrawArc(new SKRect(vx + 17, vy + 19, vx + 31, vy + 33), -40, 260, false, logoRing);

        // Active sidebar indicator + 4 nav stubs
        using (var actP = new SKPaint { Color = SKColor.Parse(s.AccentSoft), IsAntialias = true })
            c.DrawRoundRect(new SKRoundRect(new SKRect(vx + 8, vy + 56, vx + 40, vy + 86), Math.Min(s.CardRadius, 8), Math.Min(s.CardRadius, 8)), actP);
        using (var actIcon = new SKPaint { Color = SKColor.Parse(s.Accent), IsAntialias = true })
            c.DrawRoundRect(new SKRoundRect(new SKRect(vx + 18, vy + 65, vx + 30, vy + 77), 2, 2), actIcon);
        for (var n = 1; n <= 4; n++)
        {
            using var navIcon = new SKPaint { Color = SKColor.Parse(s.MutedInk), IsAntialias = true };
            c.DrawRoundRect(new SKRoundRect(new SKRect(vx + 18, vy + 65 + n * 38, vx + 30, vy + 77 + n * 38), 2, 2), navIcon);
        }

        // Top mini header + PowerEnergyPill
        var cx = vx + sbW + 14;
        var cw = vw - sbW - 28;
        using (var ink = new SKPaint { Color = SKColor.Parse(s.TextInk), IsAntialias = true })
            c.DrawText("系统总览", cx, vy + 29, new SKFont(tf, 16), ink);
        var pillW = 104f;
        var pillRect = new SKRect(cx + cw - pillW, vy + 12, cx + cw, vy + 34);
        using (var pf = new SKPaint { Color = SKColor.Parse(s.PowerPillBg), IsAntialias = true })
        using (var pb = new SKPaint { Color = SKColor.Parse(s.PowerPillBorder), Style = SKPaintStyle.Stroke, StrokeWidth = 1f, IsAntialias = true })
        {
            c.DrawRoundRect(new SKRoundRect(pillRect, 11, 11), pf);
            c.DrawRoundRect(new SKRoundRect(pillRect, 11, 11), pb);
        }
        using (var pt = new SKPaint { Color = SKColor.Parse(s.PowerPillInk), IsAntialias = true })
            c.DrawText("140 W · 0.41 Wh", pillRect.Left + 10, pillRect.Top + 15, new SKFont(tf, 10.5f), pt);

        // Top KPI Row: 2 crisp cards (CPU + GPU)
        var kpiY = vy + 46f;
        var kpiH = 98f;
        var kpiW = (cw - 12f) / 2f;
        DrawKpiCard(c, cx, kpiY, kpiW, kpiH, "CPU", "38%", "61°C", "42 W", 38, s.Cpu, s, highlightActive: true, tf);
        DrawKpiCard(c, cx + kpiW + 12, kpiY, kpiW, kpiH, "GPU", "62%", "56°C", "98 W", 62, s.Gpu, s, highlightActive: false, tf);

        // Middle Chart Card (shows overlapping AreaFill muddiness vs clean airiness!)
        var chY = kpiY + kpiH + 12f;
        var chH = 114f;
        DrawElevatedCard(c, new SKRect(cx, chY, cx + cw, chY + chH), s);
        using (var ink = new SKPaint { Color = SKColor.Parse(s.TextInk), IsAntialias = true })
            c.DrawText("实时负载 · 多线叠加区域透明度对比", cx + 12, chY + 20, new SKFont(tf, 11.5f), ink);

        var plotL = cx + 12;
        var plotR = cx + cw - 12;
        var plotT = chY + 30;
        var plotB = chY + chH - 12;
        using (var gPen = new SKPaint { Color = SKColor.Parse(s.InnerBorder), StrokeWidth = 1f, IsAntialias = true })
        {
            c.DrawLine(plotL, plotT, plotR, plotT, gPen);
            c.DrawLine(plotL, (plotT + plotB) / 2f, plotR, (plotT + plotB) / 2f, gPen);
            c.DrawLine(plotL, plotB, plotR, plotB, gPen);
        }

        DrawSeries(c, plotL, plotR, plotT, plotB, 0.22f, 0.0f, s.Cpu, s.AreaAlpha, s.IsCurrent ? 2.0f : 1.8f);
        DrawSeries(c, plotL, plotR, plotT, plotB, 0.36f, 1.1f, s.Gpu, s.AreaAlpha, 1.7f);
        DrawSeries(c, plotL, plotR, plotT, plotB, 0.52f, 2.2f, s.Mem, s.AreaAlpha, 1.7f);
        DrawSeries(c, plotL, plotR, plotT, plotB, 0.66f, 3.0f, s.Disk, s.AreaAlpha, 1.6f);

        // Mini Controls Row (shows Toggle + Select + Active Button + Disabled Button)
        var ctY = chY + chH + 10f;
        DrawMiniControlsRow(c, cx, ctY, cw, s, tf);

        // Callout markers on Current scheme highlighting real bugs
        if (s.IsCurrent)
        {
            DrawBugTag(c, vx + 44, vy + 18, "Logo 发灰", tf);
            DrawBugTag(c, cx + 122, kpiY + 76, "霓虹青残影", tf);
            DrawBugTag(c, cx + cw - 135, chY + 86, "叠灰发脏", tf);
        }

        c.Restore();

        // Outer hairline around viewport
        using (var vbr = new SKPaint { Color = SKColor.Parse(s.CardBorder), Style = SKPaintStyle.Stroke, StrokeWidth = 1f, IsAntialias = true })
            c.DrawRoundRect(vrr, vbr);

        // Bottom Swatch Strip
        var sy = y + h - 34;
        string[] swatches = [s.CanvasMid, s.CardFill, s.Accent, s.Cpu, s.Gpu, s.Mem, s.Disk];
        for (var k = 0; k < swatches.Length; k++)
        {
            var sx = x + 14 + k * 24;
            using var sf = new SKPaint { Color = SKColor.Parse(swatches[k]), IsAntialias = true };
            using var sb = new SKPaint { Color = new SKColor(255, 255, 255, 70), Style = SKPaintStyle.Stroke, StrokeWidth = 0.8f, IsAntialias = true };
            c.DrawRoundRect(new SKRoundRect(new SKRect(sx, sy + 2, sx + 18, sy + 20), 4, 4), sf);
            c.DrawRoundRect(new SKRoundRect(new SKRect(sx, sy + 2, sx + 18, sy + 20), 4, 4), sb);
        }
        using var nf = new SKFont(tf, 11.5f);
        using var np = new SKPaint { Color = SKColor.Parse(s.IsCurrent ? "#FDA4AF" : "#94B3C2"), IsAntialias = true };
        c.DrawText(s.SwatchNote, x + 190, sy + 15, nf, np);
    }

    private static void DrawKpiCard(SKCanvas c, float x, float y, float w, float h, string label, string pct, string temp, string pwr, float val, string colorHex, Scheme s, bool highlightActive, SKTypeface tf)
    {
        var rect = new SKRect(x, y, x + w, y + h);
        // On Current scheme, reproduce the out-of-place cyan neon glow on active CPU card!
        if (highlightActive && s.IsCurrent)
        {
            using var glow = new SKPaint { Color = new SKColor(0, 217, 255, 85), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 7f), IsAntialias = true };
            c.DrawRoundRect(new SKRoundRect(rect, s.CardRadius, s.CardRadius), glow);
        }
        DrawElevatedCard(c, rect, s, highlightActive ? colorHex : null);

        using var hdrP = new SKPaint { Color = SKColor.Parse(colorHex), IsAntialias = true };
        c.DrawRoundRect(new SKRoundRect(new SKRect(x + 12, y + 10, x + 22, y + 20), 2, 2), hdrP);
        c.DrawText(label, x + 27, y + 19, new SKFont(tf, 12), hdrP);

        // Ring gauge
        var rc = new SKPoint(x + 36, y + 58);
        using (var tr = new SKPaint { Color = SKColor.Parse(s.Track), Style = SKPaintStyle.Stroke, StrokeWidth = 5f, IsAntialias = true })
            c.DrawCircle(rc, 22f, tr);
        using (var fl = new SKPaint { Color = SKColor.Parse(colorHex), Style = SKPaintStyle.Stroke, StrokeWidth = 5f, StrokeCap = SKStrokeCap.Round, IsAntialias = true })
            c.DrawArc(new SKRect(rc.X - 22, rc.Y - 22, rc.X + 22, rc.Y + 22), -90, 360 * val / 100f, false, fl);
        using (var ink = new SKPaint { Color = SKColor.Parse(s.TextInk), IsAntialias = true })
        {
            var f = new SKFont(tf, 12);
            var tw = f.MeasureText(pct);
            c.DrawText(pct, rc.X - tw / 2f, rc.Y + 4, f, ink);
        }

        // Bars
        var bx = x + 76;
        var bw = w - 90;
        DrawBar(c, bx, y + 36, bw, "温度", temp, 0.62f, s.Mem, s, tf);
        DrawBar(c, bx, y + 58, bw, "功耗", pwr, 0.45f, s.PowerPillInk, s, tf);
        DrawBar(c, bx, y + 80, bw, "负载", pct, val / 100f, colorHex, s, tf);
    }

    private static void DrawBar(SKCanvas c, float x, float y, float w, string lbl, string val, float ratio, string colorHex, Scheme s, SKTypeface tf)
    {
        using var mp = new SKPaint { Color = SKColor.Parse(s.MutedInk), IsAntialias = true };
        using var ip = new SKPaint { Color = SKColor.Parse(s.TextInk), IsAntialias = true };
        c.DrawText(lbl, x, y + 2, new SKFont(tf, 10), mp);
        var vf = new SKFont(tf, 10);
        c.DrawText(val, x + w - vf.MeasureText(val), y + 2, vf, ip);

        var trackRect = new SKRect(x + 26, y - 5, x + w - 34, y + 1);
        if (trackRect.Width < 18) return;
        using (var tp = new SKPaint { Color = SKColor.Parse(s.Track), IsAntialias = true })
            c.DrawRoundRect(new SKRoundRect(trackRect, 3, 3), tp);
        using (var fp = new SKPaint { Color = SKColor.Parse(colorHex), IsAntialias = true })
            c.DrawRoundRect(new SKRoundRect(new SKRect(trackRect.Left, trackRect.Top, trackRect.Left + trackRect.Width * ratio, trackRect.Bottom), 3, 3), fp);

        // White-haloed marker on upgraded themes vs harsh black tick on current!
        var mx = trackRect.Left + trackRect.Width * ratio;
        if (s.IsCurrent)
        {
            using var mk = new SKPaint { Color = SKColor.Parse("#0F172A"), StrokeWidth = 2f };
            c.DrawLine(mx, trackRect.Top - 2, mx, trackRect.Bottom + 2, mk);
        }
        else
        {
            using var halo = new SKPaint { Color = SKColors.White, IsAntialias = true };
            using var dot = new SKPaint { Color = SKColor.Parse(colorHex), IsAntialias = true };
            c.DrawCircle(mx, trackRect.MidY, 4.2f, halo);
            c.DrawCircle(mx, trackRect.MidY, 2.6f, dot);
        }
    }

    private static void DrawElevatedCard(SKCanvas c, SKRect rect, Scheme s, string? activeBorder = null)
    {
        var sh = SKColor.Parse(s.ShadowHex);
        if (!s.IsCurrent)
        {
            // Ambient soft elevation shadow
            using var s1 = new SKPaint { Color = sh, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 8f), IsAntialias = true };
            c.DrawRoundRect(new SKRoundRect(new SKRect(rect.Left, rect.Top + 4, rect.Right, rect.Bottom + 5), s.CardRadius, s.CardRadius), s1);
        }
        else
        {
            using var s0 = new SKPaint { Color = sh, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 4f), IsAntialias = true };
            c.DrawRoundRect(new SKRoundRect(new SKRect(rect.Left, rect.Top + 2, rect.Right, rect.Bottom + 2), s.CardRadius, s.CardRadius), s0);
        }

        using var fill = new SKPaint { Color = SKColor.Parse(s.CardFill), IsAntialias = true };
        c.DrawRoundRect(new SKRoundRect(rect, s.CardRadius, s.CardRadius), fill);

        var borderHex = activeBorder ?? s.CardBorder;
        var bw = activeBorder is not null ? 1.5f : 1f;
        using var stroke = new SKPaint { Color = SKColor.Parse(borderHex), Style = SKPaintStyle.Stroke, StrokeWidth = bw, IsAntialias = true };
        c.DrawRoundRect(new SKRoundRect(rect, s.CardRadius, s.CardRadius), stroke);

        if (s.HasWhiteRim)
        {
            using var rim = new SKPaint { Color = new SKColor(255, 255, 255, 225), Style = SKPaintStyle.Stroke, StrokeWidth = 1f, IsAntialias = true };
            c.DrawRoundRect(new SKRoundRect(new SKRect(rect.Left + 1, rect.Top + 1, rect.Right - 1, rect.Bottom - 1), s.CardRadius - 1, s.CardRadius - 1), rim);
        }
    }

    private static void DrawSeries(SKCanvas c, float l, float r, float t, float b, float baseRatio, float phase, string hex, byte topAlpha, float sw)
    {
        var col = SKColor.Parse(hex);
        const int n = 48;
        var line = new SKPath();
        var area = new SKPath();
        for (var i = 0; i <= n; i++)
        {
            var u = i / (float)n;
            var px = l + (r - l) * u;
            var py = t + (b - t) * (baseRatio + 0.11f * MathF.Sin(u * 11f + phase));
            if (i == 0) { line.MoveTo(px, py); area.MoveTo(px, py); }
            else { line.LineTo(px, py); area.LineTo(px, py); }
        }
        area.LineTo(r, b);
        area.LineTo(l, b);
        area.Close();

        using (var af = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(
                new SKPoint(l, t), new SKPoint(l, b),
                [new SKColor(col.Red, col.Green, col.Blue, topAlpha), new SKColor(col.Red, col.Green, col.Blue, 2)],
                SKShaderTileMode.Clamp),
        })
            c.DrawPath(area, af);

        using var lp = new SKPaint { Color = col, Style = SKPaintStyle.Stroke, StrokeWidth = sw, StrokeJoin = SKStrokeJoin.Round, IsAntialias = true };
        c.DrawPath(line, lp);
    }

    private static void DrawMiniControlsRow(SKCanvas c, float x, float y, float w, Scheme s, SKTypeface tf)
    {
        var cr = Math.Min(s.CardRadius * 0.7f, 8f);
        // Active accent pill button
        using (var p = new SKPaint { Color = SKColor.Parse(s.Accent), IsAntialias = true })
            c.DrawRoundRect(new SKRoundRect(new SKRect(x, y, x + 82, y + 24), cr, cr), p);
        using (var wt = new SKPaint { Color = SKColors.White, IsAntialias = true })
            c.DrawText("保存设置", x + 17, y + 16, new SKFont(tf, 10.5f), wt);

        // Secondary outline button
        using (var bf = new SKPaint { Color = SKColor.Parse(s.CardFill), IsAntialias = true })
        using (var bb = new SKPaint { Color = SKColor.Parse(s.CardBorder), Style = SKPaintStyle.Stroke, StrokeWidth = 1f, IsAntialias = true })
        {
            c.DrawRoundRect(new SKRoundRect(new SKRect(x + 92, y, x + 174, y + 24), cr, cr), bf);
            c.DrawRoundRect(new SKRoundRect(new SKRect(x + 92, y, x + 174, y + 24), cr, cr), bb);
        }
        using (var bt = new SKPaint { Color = SKColor.Parse(s.TextInk), IsAntialias = true })
            c.DrawText("打开目录", x + 111, y + 16, new SKFont(tf, 10.5f), bt);

        // Disabled button (clearer contrast on upgraded themes!)
        using (var df = new SKPaint { Color = SKColor.Parse(s.Track), IsAntialias = true })
            c.DrawRoundRect(new SKRoundRect(new SKRect(x + 184, y, x + 266, y + 24), cr, cr), df);
        using (var dt = new SKPaint { Color = SKColor.Parse(s.MutedInk), IsAntialias = true })
            c.DrawText("暂无告警", x + 204, y + 16, new SKFont(tf, 10.5f), dt);

        // Toggle ON & OFF
        var tx = x + w - 98;
        using (var ton = new SKPaint { Color = SKColor.Parse(s.Accent), IsAntialias = true })
            c.DrawRoundRect(new SKRoundRect(new SKRect(tx, y + 2, tx + 38, y + 22), 10, 10), ton);
        using (var kn = new SKPaint { Color = SKColors.White, IsAntialias = true })
            c.DrawCircle(tx + 28, y + 12, 7.5f, kn);

        var tx2 = x + w - 48;
        using (var toff = new SKPaint { Color = SKColor.Parse(s.Track), IsAntialias = true })
        using (var tofb = new SKPaint { Color = SKColor.Parse(s.CardBorder), Style = SKPaintStyle.Stroke, StrokeWidth = 1f, IsAntialias = true })
        {
            c.DrawRoundRect(new SKRoundRect(new SKRect(tx2, y + 2, tx2 + 38, y + 22), 10, 10), toff);
            c.DrawRoundRect(new SKRoundRect(new SKRect(tx2, y + 2, tx2 + 38, y + 22), 10, 10), tofb);
        }
        using (var kno = new SKPaint { Color = SKColor.Parse(s.CardFill), IsAntialias = true })
            c.DrawCircle(tx2 + 10, y + 12, 7.5f, kno);
    }

    private static void DrawOrb(SKCanvas c, float cx, float cy, float r, SKColor color)
    {
        using var paint = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateRadialGradient(
                new SKPoint(cx, cy), r,
                [color, new SKColor(color.Red, color.Green, color.Blue, 0)],
                SKShaderTileMode.Clamp),
        };
        c.DrawCircle(cx, cy, r, paint);
    }

    private static void DrawBugTag(SKCanvas c, float x, float y, string text, SKTypeface tf)
    {
        var f = new SKFont(tf, 9.5f);
        var w = f.MeasureText(text) + 10;
        using var bg = new SKPaint { Color = SKColor.Parse("#BE123C"), IsAntialias = true };
        using var tx = new SKPaint { Color = SKColors.White, IsAntialias = true };
        c.DrawRoundRect(new SKRoundRect(new SKRect(x, y, x + w, y + 16), 4, 4), bg);
        c.DrawText(text, x + 5, y + 11.5f, f, tx);
    }
}
