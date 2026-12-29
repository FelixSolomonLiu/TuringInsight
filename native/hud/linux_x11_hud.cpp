// SPDX-License-Identifier: GPL-3.0-or-later
// Lightweight Linux X11 + XShape click-through game HUD reading TuringInsight shared memory ring.
// Uses Cairo + Pango when available (anti-aliased rounded pill, semantic colors, UTF-8/CJK),
// falling back cleanly to X11 core text on minimal environments.
#include "turing_abi.h"

#include <algorithm>
#include <cerrno>
#include <cmath>
#include <cstdarg>
#include <csignal>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <limits>
#include <string>
#include <vector>
#include <unistd.h>
#include <X11/Xlib.h>
#include <X11/Xutil.h>
#include <X11/extensions/shape.h>

#ifdef TI_HAVE_CAIRO_PANGO
#include <cairo/cairo.h>
#include <cairo/cairo-xlib.h>
#include <pango/pangocairo.h>
#endif

namespace ti_internal {
int32_t ShmReadLatest(ti_shm_snapshot_t* out_snapshot);
}

namespace {

volatile sig_atomic_t g_running = 1;
void HandleStop(int) { g_running = 0; }

constexpr uint32_t kDefaultFlags =
    TI_HUD_FLAG_FPS | TI_HUD_FLAG_ONE_PCT_LOW | TI_HUD_FLAG_FRAME_TIME |
    TI_HUD_FLAG_CPU | TI_HUD_FLAG_GPU | TI_HUD_FLAG_MEM |
    TI_HUD_FLAG_UTIL | TI_HUD_FLAG_TEMP | TI_HUD_FLAG_FREQ |
    TI_HUD_FLAG_POWER | TI_HUD_FLAG_VRAM | TI_HUD_FLAG_AUTO_ADJUST;

struct Segment {
    std::string text;
    uint32_t rgb;
};

bool ValidPos(double v) { return std::isfinite(v) && v >= 0.0; }

void ResolveModuleOrder(const ti_shm_snapshot_t& snap, uint8_t outOrder[4]) {
    bool seen[4]{};
    int idx = 0;
    for (int i = 0; i < 4; ++i) {
        const uint8_t m = snap.hud_order[i];
        if (m < 4u && !seen[m]) {
            seen[m] = true;
            outOrder[idx++] = m;
        }
    }
    for (uint8_t m = 0; m < 4u; ++m) {
        if (!seen[m]) outOrder[idx++] = m;
    }
}

uint32_t TempColor(double c) {
    if (c >= 85.0) return 0xFF5555u;
    if (c >= 70.0) return 0xFFB020u;
    return 0xF4F7FBu;
}

std::string Fmt(const char* fmt, ...) {
    char buf[160]{};
    va_list args;
    va_start(args, fmt);
    std::vsnprintf(buf, sizeof(buf), fmt, args);
    va_end(args);
    return buf;
}

std::string BuildHorizontalMarkup(const ti_shm_snapshot_t& snap, bool hasData, std::string& outPlain) {
    if (!hasData) {
        outPlain = "图灵洞见 HUD · 等待遥测";
        return "<span foreground='#00D9FF'>图灵洞见 HUD</span> <span foreground='#9EB4C0'>· 等待遥测</span>";
    }
    const uint32_t flags = snap.hud_flags != 0 ? snap.hud_flags : kDefaultFlags;
    uint8_t modOrder[4]{ TI_HUD_MOD_FRAME, TI_HUD_MOD_CPU, TI_HUD_MOD_GPU, TI_HUD_MOD_MEM };
    ResolveModuleOrder(snap, modOrder);
    std::vector<Segment> segs;
    auto push = [&](std::string s, uint32_t rgb) {
        if (!s.empty()) segs.push_back({ std::move(s), rgb });
    };

    for (int mi = 0; mi < 4; ++mi) {
        switch (modOrder[mi]) {
            case TI_HUD_MOD_FRAME:
                if (flags & TI_HUD_FLAG_FPS) {
                    push("FPS ", 0x9EB4C0u);
                    push(snap.fps > 0.0f ? Fmt("%.0f", snap.fps) : "--", 0xF4F7FBu);
                    push("  ", 0x9EB4C0u);
                }
                if (flags & TI_HUD_FLAG_ONE_PCT_LOW) {
                    push("1%L ", 0x9EB4C0u);
                    push(snap.one_pct_low > 0.0f ? Fmt("%.0f", snap.one_pct_low) : "--", 0xF4F7FBu);
                    push("  ", 0x9EB4C0u);
                }
                if (flags & TI_HUD_FLAG_FRAME_TIME) {
                    push("FT ", 0x9EB4C0u);
                    push(snap.frame_time_ms > 0.0f ? Fmt("%.1fms", snap.frame_time_ms) : "--ms", 0xF4F7FBu);
                    push("   ", 0x9EB4C0u);
                }
                break;
            case TI_HUD_MOD_CPU:
                if (flags & TI_HUD_FLAG_CPU) {
                    push("CPU ", 0x00D9FFu);
                    bool any = false;
                    if (flags & TI_HUD_FLAG_UTIL) {
                        push(ValidPos(snap.sys.cpu_usage_pct) ? Fmt("%.0f%%", snap.sys.cpu_usage_pct) : "--%", 0xF4F7FBu);
                        any = true;
                    }
                    if (flags & TI_HUD_FLAG_TEMP) {
                        if (any) push("/", 0x9EB4C0u);
                        const bool ok = snap.cpu_temp_c > 0.0f && std::isfinite(snap.cpu_temp_c);
                        push(ok ? Fmt("%.0f°C", snap.cpu_temp_c) : "--°C", ok ? TempColor(snap.cpu_temp_c) : 0xF4F7FBu);
                        any = true;
                    }
                    if ((flags & TI_HUD_FLAG_FREQ) && std::isfinite(snap.cpu_clock_mhz) && snap.cpu_clock_mhz > 0.0f) {
                        if (any) push("/", 0x9EB4C0u);
                        push(Fmt("%.2fGHz", snap.cpu_clock_mhz / 1000.0f), 0xF4F7FBu);
                        any = true;
                    }
                    if ((flags & TI_HUD_FLAG_POWER) && std::isfinite(snap.cpu_power_w) && snap.cpu_power_w > 0.0f) {
                        if (any) push("/", 0x9EB4C0u);
                        push(Fmt("%.0fW", snap.cpu_power_w), 0xFFE066u);
                    }
                    push("   ", 0x9EB4C0u);
                }
                break;
            case TI_HUD_MOD_GPU:
                if (flags & TI_HUD_FLAG_GPU) {
                    push("GPU ", 0xB66CFFu);
                    bool any = false;
                    if (flags & TI_HUD_FLAG_UTIL) {
                        push(ValidPos(snap.gpu.util_pct) ? Fmt("%.0f%%", snap.gpu.util_pct) : "--%", 0xF4F7FBu);
                        any = true;
                    }
                    if (flags & TI_HUD_FLAG_TEMP) {
                        if (any) push("/", 0x9EB4C0u);
                        const bool ok = std::isfinite(snap.gpu.temp_c) && snap.gpu.temp_c > 0.0;
                        push(ok ? Fmt("%.0f°C", snap.gpu.temp_c) : "--°C", ok ? TempColor(snap.gpu.temp_c) : 0xF4F7FBu);
                        any = true;
                    }
                    if ((flags & TI_HUD_FLAG_POWER) && std::isfinite(snap.gpu.power_w) && snap.gpu.power_w >= 0.0) {
                        if (any) push("/", 0x9EB4C0u);
                        push(Fmt("%.0fW", snap.gpu.power_w), 0xFFE066u);
                        any = true;
                    }
                    if ((flags & TI_HUD_FLAG_VRAM) && std::isfinite(snap.gpu.vram_used_mib) && std::isfinite(snap.gpu.vram_total_mib) && snap.gpu.vram_total_mib > 0.0) {
                        if (any) push("/", 0x9EB4C0u);
                        push(Fmt("%.1fG", snap.gpu.vram_used_mib / 1024.0), 0xF4F7FBu);
                    }
                    push("   ", 0x9EB4C0u);
                }
                break;
            case TI_HUD_MOD_MEM:
                if (flags & TI_HUD_FLAG_MEM) {
                    push("RAM ", 0x7CFF6Bu);
                    const double pct = snap.sys.mem_total_bytes > 0
                        ? (static_cast<double>(snap.sys.mem_used_bytes) / static_cast<double>(snap.sys.mem_total_bytes)) * 100.0
                        : -1.0;
                    push(pct >= 0.0 ? Fmt("%.0f%%", pct) : "--%", 0xF4F7FBu);
                    push("   ", 0x9EB4C0u);
                }
                break;
            default:
                break;
        }
    }
    if (!segs.empty() && segs.back().text == "   ") {
        segs.pop_back();
    }

    std::string markup;
    outPlain.clear();
    for (const auto& s : segs) {
        outPlain += s.text;
        std::string escaped;
        escaped.reserve(s.text.size());
        for (char ch : s.text) {
            if (ch == '&') escaped += "&amp;";
            else if (ch == '<') escaped += "&lt;";
            else if (ch == '>') escaped += "&gt;";
            else escaped += ch;
        }
        markup += Fmt("<span foreground='#%06X'>%s</span>", s.rgb, escaped.c_str());
    }
    return markup;
}

std::string BuildMultilineMarkup(const ti_shm_snapshot_t& snap, bool hasData, bool diagnostic, std::string& outPlain) {
    if (!hasData) {
        return BuildHorizontalMarkup(snap, false, outPlain);
    }
    const double ramPct = snap.sys.mem_total_bytes > 0
        ? (static_cast<double>(snap.sys.mem_used_bytes) / static_cast<double>(snap.sys.mem_total_bytes)) * 100.0
        : -1.0;
    const double cpuPct = ValidPos(snap.sys.cpu_usage_pct) ? snap.sys.cpu_usage_pct : 0.0;
    const double gpuPct = ValidPos(snap.gpu.util_pct) ? snap.gpu.util_pct : 0.0;
    const bool cpuTempOk = std::isfinite(snap.cpu_temp_c) && snap.cpu_temp_c > 0.0f;
    const bool gpuTempOk = std::isfinite(snap.gpu.temp_c) && snap.gpu.temp_c > 0.0;
    const bool cpuPowerOk = std::isfinite(snap.cpu_power_w) && snap.cpu_power_w > 0.0f;
    const bool fpsOk = std::isfinite(snap.fps) && snap.fps > 0.0f;
    const bool lowOk = std::isfinite(snap.one_pct_low) && snap.one_pct_low > 0.0f;
    const bool ftOk = std::isfinite(snap.frame_time_ms) && snap.frame_time_ms > 0.0f;
    const char* cpuTempCol = cpuTempOk ? (snap.cpu_temp_c >= 85.0f ? "#FF5555" : (snap.cpu_temp_c >= 70.0f ? "#FFB020" : "#F4F7FB")) : "#F4F7FB";
    const char* gpuTempCol = gpuTempOk ? (snap.gpu.temp_c >= 85.0 ? "#FF5555" : (snap.gpu.temp_c >= 70.0 ? "#FFB020" : "#F4F7FB")) : "#F4F7FB";

    outPlain = Fmt("FPS %s  1%%L %s  FT %s | CPU %.0f%% %s | GPU %.0f%% %s | RAM %s",
        fpsOk ? Fmt("%.0f", snap.fps).c_str() : "--",
        lowOk ? Fmt("%.0f", snap.one_pct_low).c_str() : "--",
        ftOk ? Fmt("%.1fms", snap.frame_time_ms).c_str() : "--",
        cpuPct,
        cpuTempOk ? Fmt("%.0fC", snap.cpu_temp_c).c_str() : "--C",
        gpuPct,
        gpuTempOk ? Fmt("%.0fC", snap.gpu.temp_c).c_str() : "--C",
        ramPct >= 0.0 ? Fmt("%.0f%%", ramPct).c_str() : "--%");

    std::string m;
    if (diagnostic) {
        m += "<span foreground='#00D9FF'>图灵洞见 详细诊断</span>\n";
    }
    m += Fmt("<span foreground='#9EB4C0'>FPS</span> <span foreground='#F4F7FB'>%s</span>  <span foreground='#9EB4C0'>1%%L</span> <span foreground='#F4F7FB'>%s</span>  <span foreground='#9EB4C0'>FT</span> <span foreground='#F4F7FB'>%s</span>\n",
        fpsOk ? Fmt("%.0f", snap.fps).c_str() : "--",
        lowOk ? Fmt("%.0f", snap.one_pct_low).c_str() : "--",
        ftOk ? Fmt("%.1fms", snap.frame_time_ms).c_str() : "--");
    m += Fmt("<span foreground='#00D9FF'>CPU</span> <span foreground='#F4F7FB'>%.0f%%</span>  <span foreground='%s'>%s</span>  <span foreground='#FFE066'>%s</span>\n",
        cpuPct, cpuTempCol,
        cpuTempOk ? Fmt("%.0f°C", snap.cpu_temp_c).c_str() : "--°C",
        cpuPowerOk ? Fmt("%.0fW", snap.cpu_power_w).c_str() : "--W");
    m += Fmt("<span foreground='#B66CFF'>GPU</span> <span foreground='#F4F7FB'>%.0f%%</span>  <span foreground='%s'>%s</span>  <span foreground='#FFE066'>%s</span>\n",
        gpuPct, gpuTempCol,
        gpuTempOk ? Fmt("%.0f°C", snap.gpu.temp_c).c_str() : "--°C",
        (std::isfinite(snap.gpu.power_w) && snap.gpu.power_w >= 0.0) ? Fmt("%.0fW", snap.gpu.power_w).c_str() : "--W");
    m += Fmt("<span foreground='#7CFF6B'>RAM</span> <span foreground='#F4F7FB'>%s</span>",
        ramPct >= 0.0 ? Fmt("%.0f%%  %.1f/%.1f GiB", ramPct,
            static_cast<double>(snap.sys.mem_used_bytes) / (1024.0 * 1024.0 * 1024.0),
            static_cast<double>(snap.sys.mem_total_bytes) / (1024.0 * 1024.0 * 1024.0)).c_str() : "--%");
    return m;
}

#ifdef TI_HAVE_CAIRO_PANGO
void DrawRoundedRect(cairo_t* cr, double x, double y, double w, double h, double r) {
    constexpr double kPi = 3.14159265358979323846;
    cairo_new_sub_path(cr);
    cairo_arc(cr, x + w - r, y + r, r, -kPi / 2.0, 0.0);
    cairo_arc(cr, x + w - r, y + h - r, r, 0.0, kPi / 2.0);
    cairo_arc(cr, x + r, y + h - r, r, kPi / 2.0, kPi);
    cairo_arc(cr, x + r, y + r, r, kPi, 3.0 * kPi / 2.0);
    cairo_close_path(cr);
}

void DrawCairoSparkline(cairo_t* cr, const ti_shm_snapshot_t& snap, double x, double y, double w, double h) {
    DrawRoundedRect(cr, x, y, w, h, 3.0);
    cairo_set_source_rgba(cr, 52.0 / 255.0, 70.0 / 255.0, 80.0 / 255.0, 0.85);
    cairo_set_line_width(cr, 0.85);
    cairo_stroke(cr);

    const uint32_t count = std::min<uint32_t>(snap.frame_time_count, 60u);
    double maxMs = 36.0;
    for (uint32_t i = 0; i < count; ++i) {
        if (std::isfinite(snap.frame_time_ring[i]) && snap.frame_time_ring[i] > maxMs) {
            maxMs = std::min(100.0, static_cast<double>(snap.frame_time_ring[i]));
        }
    }
    const double pad = 2.0;
    const double plotW = std::max(2.0, w - pad * 2.0);
    const double plotH = std::max(2.0, h - pad * 2.0);
    auto mapY = [&](double ms) {
        return y + h - pad - std::clamp(ms / maxMs, 0.0, 1.0) * plotH;
    };
    const double y60 = mapY(16.67);
    cairo_move_to(cr, x + pad, y60);
    cairo_line_to(cr, x + w - pad, y60);
    cairo_set_source_rgba(cr, 52.0 / 255.0, 70.0 / 255.0, 80.0 / 255.0, 0.65);
    cairo_set_line_width(cr, 0.65);
    cairo_stroke(cr);

    if (count < 2u) return;
    const double stepX = plotW / static_cast<double>(count - 1u);
    cairo_set_line_width(cr, 1.15);
    for (uint32_t i = 1u; i < count; ++i) {
        const double ft0 = std::isfinite(snap.frame_time_ring[i - 1u]) ? snap.frame_time_ring[i - 1u] : 0.0;
        const double ft1 = std::isfinite(snap.frame_time_ring[i]) ? snap.frame_time_ring[i] : 0.0;
        const double peak = std::max(ft0, ft1);
        if (peak >= 34.0) cairo_set_source_rgba(cr, 1.0, 85.0 / 255.0, 85.0 / 255.0, 1.0);
        else if (peak >= 22.0) cairo_set_source_rgba(cr, 1.0, 176.0 / 255.0, 32.0 / 255.0, 1.0);
        else cairo_set_source_rgba(cr, 0.0, 217.0 / 255.0, 1.0, 1.0);
        cairo_move_to(cr, x + pad + static_cast<double>(i - 1u) * stepX, mapY(ft0));
        cairo_line_to(cr, x + pad + static_cast<double>(i) * stepX, mapY(ft1));
        cairo_stroke(cr);
    }
}

void ApplyRoundedWindowShape(Display* dpy, Window win, int w, int h, int radius) {
    int evt = 0, err = 0;
    if (!XShapeQueryExtension(dpy, &evt, &err)) return;
    Pixmap mask = XCreatePixmap(dpy, win, static_cast<unsigned int>(w), static_cast<unsigned int>(h), 1);
    cairo_surface_t* s = cairo_xlib_surface_create_for_bitmap(dpy, mask, DefaultScreenOfDisplay(dpy), w, h);
    cairo_t* cr = cairo_create(s);
    cairo_set_operator(cr, CAIRO_OPERATOR_SOURCE);
    cairo_set_source_rgba(cr, 0, 0, 0, 0);
    cairo_paint(cr);
    cairo_set_source_rgba(cr, 1, 1, 1, 1);
    DrawRoundedRect(cr, 0, 0, w, h, radius);
    cairo_fill(cr);
    cairo_destroy(cr);
    cairo_surface_destroy(s);
    XShapeCombineMask(dpy, win, ShapeBounding, 0, 0, mask, ShapeSet);
    XShapeCombineRectangles(dpy, win, ShapeInput, 0, 0, nullptr, 0, ShapeSet, Unsorted);
    XFreePixmap(dpy, mask);
}
#endif

} // namespace

int main(int argc, char** argv) {
    pid_t ownerPid = 0;
    bool preview = false;
    for (int i = 1; i < argc; ++i) {
        if (std::strcmp(argv[i], "--preview") == 0) preview = true;
        else if (std::strcmp(argv[i], "--owner") == 0 && i + 1 < argc) {
            const char* raw = argv[++i];
            if (raw[0] != '\0' && raw[0] != '-' && raw[0] != '+') {
                errno = 0;
                char* endPtr = nullptr;
                const unsigned long long parsed = std::strtoull(raw, &endPtr, 10);
                if (errno != ERANGE && endPtr != raw && *endPtr == '\0' &&
                    parsed > 0 && parsed <= static_cast<unsigned long long>(std::numeric_limits<int32_t>::max())) {
                    ownerPid = static_cast<pid_t>(parsed);
                }
            }
        }
    }

    std::signal(SIGTERM, HandleStop);
    std::signal(SIGINT, HandleStop);

    Display* dpy = XOpenDisplay(nullptr);
    if (!dpy) return 1;
    int screen = DefaultScreen(dpy);
    int screenW = DisplayWidth(dpy, screen);
    int winW = 540;
    int winH = 34;

    bool hasArgb = false;
    bool exposeDirty = false;
    int tickCount = 0;
    Visual* visual = DefaultVisual(dpy, screen);
    int depth = DefaultDepth(dpy, screen);
    Colormap colormap = CopyFromParent;
    XSetWindowAttributes attrs{};
    attrs.override_redirect = True;
    attrs.background_pixel = 0x080D11ul;
    attrs.border_pixel = 0x203E4Eul;
    unsigned long attrMask = CWOverrideRedirect | CWBackPixel | CWBorderPixel;

#ifdef TI_HAVE_CAIRO_PANGO
    XVisualInfo vinfo{};
    if (XMatchVisualInfo(dpy, screen, 32, TrueColor, &vinfo)) {
        visual = vinfo.visual;
        depth = vinfo.depth;
        colormap = XCreateColormap(dpy, RootWindow(dpy, screen), visual, AllocNone);
        attrs.colormap = colormap;
        attrs.background_pixel = 0;
        attrs.border_pixel = 0;
        attrMask = CWOverrideRedirect | CWBackPixel | CWBorderPixel | CWColormap;
        hasArgb = true;
    }
#endif

    Window win = XCreateWindow(
        dpy, RootWindow(dpy, screen), 16, 16,
        static_cast<unsigned int>(winW), static_cast<unsigned int>(winH), 0,
        depth, InputOutput, visual, attrMask, &attrs);
    XStoreName(dpy, win, "TuringInsight HUD");
    XSelectInput(dpy, win, ExposureMask);

    int shapeEvt = 0, shapeErr = 0;
    if (XShapeQueryExtension(dpy, &shapeEvt, &shapeErr)) {
        XShapeCombineRectangles(dpy, win, ShapeInput, 0, 0, nullptr, 0, ShapeSet, Unsorted);
    }

    GC gc = XCreateGC(dpy, win, 0, nullptr);
    bool mapped = false;
    bool haveSnap = false;
    ti_shm_snapshot_t lastSnap{};
    int lastW = -1, lastH = -1, lastX = -99999, lastY = -99999;

    while (g_running) {
        if (ownerPid > 0 && kill(ownerPid, 0) != 0 && errno != EPERM) break;

        exposeDirty = false;
        while (XPending(dpy) > 0) {
            XEvent ev{};
            XNextEvent(dpy, &ev);
            if (ev.type == Expose) exposeDirty = true;
        }
        ++tickCount;

        ti_shm_snapshot_t snap{};
        bool hasData = ti_internal::ShmReadLatest(&snap) == TI_OK &&
                       snap.magic == TI_SHM_MAGIC &&
                       snap.version == TI_ABI_VERSION;
        bool shouldShow = preview || (hasData && snap.hud_visible != 0);

        if (!shouldShow) {
            if (mapped) {
                XUnmapWindow(dpy, win);
                XFlush(dpy);
                mapped = false;
            }
            usleep(250000);
            continue;
        }

        if (!mapped) {
            XMapRaised(dpy, win);
            mapped = true;
        }

        const bool changed = !haveSnap || (hasData && (
            snap.sequence != lastSnap.sequence ||
            snap.hud_layout != lastSnap.hud_layout ||
            snap.hud_size != lastSnap.hud_size ||
            snap.hud_anchor != lastSnap.hud_anchor ||
            snap.hud_flags != lastSnap.hud_flags ||
            snap.hud_opacity_pct != lastSnap.hud_opacity_pct ||
            snap.hud_pos_x != lastSnap.hud_pos_x ||
            snap.hud_pos_y != lastSnap.hud_pos_y ||
            snap.target_left != lastSnap.target_left ||
            snap.target_top != lastSnap.target_top ||
            snap.target_width != lastSnap.target_width ||
            snap.target_height != lastSnap.target_height ||
            std::memcmp(snap.hud_order, lastSnap.hud_order, 4) != 0));

        if (!hasData || changed || exposeDirty) {
            if (hasData) {
                lastSnap = snap;
                haveSnap = true;
            }
            const uint32_t layout = hasData ? snap.hud_layout : TI_HUD_LAYOUT_HORIZONTAL;
            const uint32_t sizeMode = hasData ? snap.hud_size : TI_HUD_SIZE_STANDARD;
            const uint32_t anchor = hasData ? snap.hud_anchor : TI_HUD_ANCHOR_TOP_LEFT;
            const int fontPt = (sizeMode == TI_HUD_SIZE_SMALL) ? 10 : ((sizeMode == TI_HUD_SIZE_LARGE) ? 13 : 11);

            std::string plain;
            std::string markup = (layout == TI_HUD_LAYOUT_HORIZONTAL)
                ? BuildHorizontalMarkup(snap, hasData, plain)
                : BuildMultilineMarkup(snap, hasData, layout == TI_HUD_LAYOUT_DIAGNOSTIC, plain);

#ifdef TI_HAVE_CAIRO_PANGO
            const uint32_t rawOpacity = (hasData && snap.hud_opacity_pct > 0u) ? snap.hud_opacity_pct : 78u;
            const double bgAlpha = hasArgb
                ? std::clamp(static_cast<double>(rawOpacity) / 100.0, 0.45, 0.96)
                : 1.0;
            cairo_surface_t* surface = cairo_xlib_surface_create(dpy, win, visual, winW, winH);
            cairo_t* cr = cairo_create(surface);
            PangoLayout* pango = pango_cairo_create_layout(cr);
            PangoFontDescription* desc = pango_font_description_from_string(
                Fmt("Sans Semi-Bold %d", fontPt).c_str());
            pango_layout_set_font_description(pango, desc);
            pango_layout_set_markup(pango, markup.c_str(), -1);
            pango_layout_set_spacing(pango, 3 * PANGO_SCALE);
            int tw = 0, th = 0;
            pango_layout_get_pixel_size(pango, &tw, &th);
            const bool showSpark = hasData && ((snap.hud_flags != 0 ? snap.hud_flags : kDefaultFlags) & TI_HUD_FLAG_FRAMETIME_GRAPH) != 0u;
            const int sparkExtraW = (showSpark && layout == TI_HUD_LAYOUT_HORIZONTAL) ? 98 : 0;
            const int sparkExtraH = (showSpark && layout != TI_HUD_LAYOUT_HORIZONTAL) ? 24 : 0;
            const int padX = 14, padY = 8;
            const int needW = std::max(180, tw + padX * 2 + sparkExtraW);
            const int needH = std::max(30, th + padY * 2 + sparkExtraH);
            const int monLeft = (hasData && snap.target_width > 0) ? snap.target_left : 0;
            const int monTop = (hasData && snap.target_height > 0) ? snap.target_top : 0;
            const int monW = (hasData && snap.target_width > 0) ? snap.target_width : screenW;
            const int targetX = (hasData && snap.hud_pos_x >= 0) ? snap.hud_pos_x
                              : (anchor == TI_HUD_ANCHOR_TOP_CENTER) ? (monLeft + std::max(0, (monW - needW) / 2))
                              : (anchor == TI_HUD_ANCHOR_TOP_RIGHT) ? (monLeft + std::max(0, monW - needW - 16))
                              : (monLeft + 16);
            const int targetY = (hasData && snap.hud_pos_y >= 0) ? snap.hud_pos_y : (monTop + 16);

            if (needW != lastW || needH != lastH || targetX != lastX || targetY != lastY) {
                winW = needW;
                winH = needH;
                XMoveResizeWindow(dpy, win, targetX, targetY,
                    static_cast<unsigned int>(winW), static_cast<unsigned int>(winH));
                cairo_xlib_surface_set_size(surface, winW, winH);
                if (!hasArgb) {
                    ApplyRoundedWindowShape(dpy, win, winW, winH, 8);
                }
                lastW = winW; lastH = winH; lastX = targetX; lastY = targetY;
            }

            if (hasArgb) {
                cairo_set_operator(cr, CAIRO_OPERATOR_SOURCE);
                cairo_set_source_rgba(cr, 0, 0, 0, 0);
                cairo_paint(cr);
                cairo_set_operator(cr, CAIRO_OPERATOR_OVER);
            }
            // Fill semi-transparent rounded pill background + subtle cyan border
            DrawRoundedRect(cr, 0.5, 0.5, winW - 1.0, winH - 1.0, 7.5);
            cairo_set_source_rgba(cr, 8.0 / 255.0, 13.0 / 255.0, 17.0 / 255.0, bgAlpha);
            cairo_fill_preserve(cr);
            cairo_set_source_rgba(cr, 32.0 / 255.0, 62.0 / 255.0, 78.0 / 255.0, 0.85);
            cairo_set_line_width(cr, 1.0);
            cairo_stroke(cr);

            cairo_move_to(cr, padX, padY);
            pango_cairo_show_layout(cr, pango);
            if (showSpark) {
                if (layout == TI_HUD_LAYOUT_HORIZONTAL) {
                    DrawCairoSparkline(cr, snap, padX + tw + 10.0, (winH - 16.0) * 0.5, 88.0, 16.0);
                } else {
                    DrawCairoSparkline(cr, snap, padX, padY + th + 6.0, std::max(96.0, static_cast<double>(winW - padX * 2)), 18.0);
                }
            }

            pango_font_description_free(desc);
            g_object_unref(pango);
            cairo_destroy(cr);
            cairo_surface_destroy(surface);
#else
            (void)hasArgb; (void)fontPt; (void)markup; (void)anchor; (void)screenW; (void)lastW; (void)lastH; (void)lastX; (void)lastY;
            XClearWindow(dpy, win);
            XSetForeground(dpy, gc, 0xF4F7FBul);
            std::string ascii;
            ascii.reserve(plain.size());
            for (unsigned char ch : plain) {
                ascii.push_back(ch == '\n' ? ' ' : (ch >= 0x20 && ch <= 0x7E ? static_cast<char>(ch) : ' '));
            }
            if (ascii.empty()) ascii = "TuringInsight HUD";
            XDrawString(dpy, win, gc, 12, 21, ascii.c_str(), static_cast<int>(ascii.size()));
#endif
            XFlush(dpy);
        }
        if (mapped && (tickCount % 8 == 0)) {
            XRaiseWindow(dpy, win);
            XFlush(dpy);
        }

        usleep(250000);
    }

    XFreeGC(dpy, gc);
    XDestroyWindow(dpy, win);
    if (colormap != CopyFromParent) XFreeColormap(dpy, colormap);
    XCloseDisplay(dpy);
    return 0;
}
