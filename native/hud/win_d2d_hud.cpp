// SPDX-License-Identifier: GPL-3.0-or-later
// Ultra-lightweight native Win32 + Direct2D + DirectWrite transparent click-through game HUD.
// Full parity with Avalonia GameHudView: Horizontal / Vertical / Diagnostic layouts,
// Small / Standard / Large sizes, TopLeft / TopCenter / TopRight monitor anchors,
// DPI awareness, opacity, all TI_HUD_FLAG_* toggles, and zero-copy shared memory reads.

#include "turing_abi.h"

#include <algorithm>
#include <cmath>
#include <cstdio>
#include <cstring>
#include <cwchar>
#include <string>
#include <unordered_map>
#include <vector>

#include <windows.h>
#include <d2d1.h>
#include <dwrite.h>
#include <dwmapi.h>

namespace ti_internal {
int32_t ShmReadLatest(ti_shm_snapshot_t* out_snapshot);
}

namespace {

constexpr UINT_PTR kTickTimer = 1;
constexpr uint32_t kDefaultFlags =
    TI_HUD_FLAG_FPS | TI_HUD_FLAG_ONE_PCT_LOW | TI_HUD_FLAG_FRAME_TIME |
    TI_HUD_FLAG_CPU | TI_HUD_FLAG_GPU | TI_HUD_FLAG_MEM |
    TI_HUD_FLAG_UTIL | TI_HUD_FLAG_TEMP | TI_HUD_FLAG_FREQ |
    TI_HUD_FLAG_POWER | TI_HUD_FLAG_VRAM | TI_HUD_FLAG_AUTO_ADJUST;

struct RunSegment {
    std::wstring text;
    ID2D1SolidColorBrush* brush = nullptr;
    float gapAfter = 0.0f;
    bool isSparkline = false;
    float customWidth = 0.0f;
};

struct Brushes {
    ID2D1SolidColorBrush* bg = nullptr;
    ID2D1SolidColorBrush* border = nullptr;
    ID2D1SolidColorBrush* line = nullptr;
    ID2D1SolidColorBrush* text = nullptr;
    ID2D1SolidColorBrush* muted = nullptr;
    ID2D1SolidColorBrush* cpu = nullptr;
    ID2D1SolidColorBrush* gpu = nullptr;
    ID2D1SolidColorBrush* mem = nullptr;
    ID2D1SolidColorBrush* power = nullptr;
    ID2D1SolidColorBrush* fan = nullptr;
    ID2D1SolidColorBrush* warn = nullptr;
    ID2D1SolidColorBrush* hot = nullptr;
    float cachedOpacity = -1.0f;
};

ID2D1Factory* g_d2dFactory = nullptr;
IDWriteFactory* g_dwFactory = nullptr;
ID2D1HwndRenderTarget* g_rt = nullptr;
IDWriteTextFormat* g_fontValue = nullptr;
IDWriteTextFormat* g_fontLabel = nullptr;
Brushes g_br{};
ti_shm_snapshot_t g_last{};
bool g_hasData = false;
DWORD g_ownerPid = 0;
HANDLE g_ownerHandle = nullptr;
bool g_previewMode = false;
int g_lastVisible = -1;
int g_lastExcludeCapture = -1;
int g_winW = 620;
int g_winH = 42;
int g_lastX = -99999;
int g_lastY = -99999;
float g_dpiScale = 1.0f;
float g_lastFontScale = -1.0f;
uint64_t g_lastTopmostTick = 0;

void SafeRelease(IUnknown* p) {
    if (p) p->Release();
}

void ReleaseBrushes() {
    SafeRelease(g_br.bg); g_br.bg = nullptr;
    SafeRelease(g_br.border); g_br.border = nullptr;
    SafeRelease(g_br.line); g_br.line = nullptr;
    SafeRelease(g_br.text); g_br.text = nullptr;
    SafeRelease(g_br.muted); g_br.muted = nullptr;
    SafeRelease(g_br.cpu); g_br.cpu = nullptr;
    SafeRelease(g_br.gpu); g_br.gpu = nullptr;
    SafeRelease(g_br.mem); g_br.mem = nullptr;
    SafeRelease(g_br.power); g_br.power = nullptr;
    SafeRelease(g_br.fan); g_br.fan = nullptr;
    SafeRelease(g_br.warn); g_br.warn = nullptr;
    SafeRelease(g_br.hot); g_br.hot = nullptr;
    g_br.cachedOpacity = -1.0f;
}

D2D1_COLOR_F HexColor(uint32_t rgb, float alpha = 1.0f) {
    return D2D1::ColorF(
        static_cast<float>((rgb >> 16) & 0xFFu) / 255.0f,
        static_cast<float>((rgb >> 8) & 0xFFu) / 255.0f,
        static_cast<float>(rgb & 0xFFu) / 255.0f,
        alpha);
}

void EnsureFonts(float scale) {
    if (g_fontValue && g_fontLabel && std::fabs(scale - g_lastFontScale) < 0.02f) {
        return;
    }
    SafeRelease(g_fontValue); g_fontValue = nullptr;
    SafeRelease(g_fontLabel); g_fontLabel = nullptr;
    g_lastFontScale = scale;

    g_dwFactory->CreateTextFormat(
        L"Consolas", nullptr, DWRITE_FONT_WEIGHT_SEMI_BOLD,
        DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH_NORMAL,
        12.5f * scale, L"en-US", &g_fontValue);
    g_dwFactory->CreateTextFormat(
        L"Microsoft YaHei UI", nullptr, DWRITE_FONT_WEIGHT_SEMI_BOLD,
        DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH_NORMAL,
        11.0f * scale, L"zh-CN", &g_fontLabel);
    if (g_fontValue) g_fontValue->SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
    if (g_fontLabel) g_fontLabel->SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
}

void EnsureBrushes(float opacity) {
    if (!g_rt) return;
    if (!g_br.bg || std::fabs(opacity - g_br.cachedOpacity) > 0.005f) {
        SafeRelease(g_br.bg); g_br.bg = nullptr;
        g_rt->CreateSolidColorBrush(HexColor(0x080D11u, opacity), &g_br.bg);
        g_br.cachedOpacity = opacity;
    }
    if (!g_br.border) g_rt->CreateSolidColorBrush(HexColor(0x203E4Eu, 0.72f), &g_br.border);
    if (!g_br.line) g_rt->CreateSolidColorBrush(HexColor(0x344650u, 0.90f), &g_br.line);
    if (!g_br.text) g_rt->CreateSolidColorBrush(HexColor(0xF4F7FBu, 1.0f), &g_br.text);
    if (!g_br.muted) g_rt->CreateSolidColorBrush(HexColor(0x9EB4C0u, 1.0f), &g_br.muted);
    if (!g_br.cpu) g_rt->CreateSolidColorBrush(HexColor(0x00D9FFu, 1.0f), &g_br.cpu);
    if (!g_br.gpu) g_rt->CreateSolidColorBrush(HexColor(0xB66CFFu, 1.0f), &g_br.gpu);
    if (!g_br.mem) g_rt->CreateSolidColorBrush(HexColor(0x7CFF6Bu, 1.0f), &g_br.mem);
    if (!g_br.power) g_rt->CreateSolidColorBrush(HexColor(0xFFE066u, 1.0f), &g_br.power);
    if (!g_br.fan) g_rt->CreateSolidColorBrush(HexColor(0xFF4FA3u, 1.0f), &g_br.fan);
    if (!g_br.warn) g_rt->CreateSolidColorBrush(HexColor(0xFFB020u, 1.0f), &g_br.warn);
    if (!g_br.hot) g_rt->CreateSolidColorBrush(HexColor(0xFF5555u, 1.0f), &g_br.hot);
}

ID2D1SolidColorBrush* TempBrush(double tempC) {
    if (tempC >= 85.0) return g_br.hot;
    if (tempC >= 70.0) return g_br.warn;
    return g_br.text;
}

std::wstring Fmt(const wchar_t* fmt, ...) {
    wchar_t buf[160]{};
    va_list args;
    va_start(args, fmt);
    std::vswprintf(buf, 160, fmt, args);
    va_end(args);
    return buf;
}

std::wstring Utf8ToWide(const char* src) {
    if (!src || !src[0]) return {};
    const int n = MultiByteToWideChar(CP_UTF8, 0, src, -1, nullptr, 0);
    if (n <= 1) return {};
    std::wstring out(static_cast<size_t>(n - 1), L'\0');
    MultiByteToWideChar(CP_UTF8, 0, src, -1, out.data(), n);
    return out;
}

bool ValidPos(double v) { return std::isfinite(v) && v >= 0.0; }

void ApplyExcludeCapture(HWND hwnd, bool exclude) {
    const int flag = exclude ? 1 : 0;
    if (flag == g_lastExcludeCapture) return;
    g_lastExcludeCapture = flag;
    if (exclude) {
        // WDA_EXCLUDEFROMCAPTURE (0x11, Win10 2004+) hides HUD from OBS/recording while keeping it visible on screen.
        if (!SetWindowDisplayAffinity(hwnd, 0x00000011u)) {
            SetWindowDisplayAffinity(hwnd, 0x00000001u);
        }
    } else {
        SetWindowDisplayAffinity(hwnd, 0x00000000u);
    }
}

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
        if (!seen[m]) {
            outOrder[idx++] = m;
        }
    }
}

void DrawFrameTimeSparkline(float x, float y, float w, float h, float scale) {
    if (!g_rt || w <= 4.0f || h <= 4.0f) return;
    const D2D1_ROUNDED_RECT box = D2D1::RoundedRect(D2D1::RectF(x, y, x + w, y + h), 3.0f * scale, 3.0f * scale);
    if (g_br.line) g_rt->DrawRoundedRectangle(box, g_br.line, 0.85f);

    const uint32_t count = g_hasData ? (std::min)(g_last.frame_time_count, 60u) : 0u;
    float maxMs = 36.0f;
    for (uint32_t i = 0; i < count; ++i) {
        const float ft = g_last.frame_time_ring[i];
        if (std::isfinite(ft) && ft > maxMs) {
            maxMs = (std::min)(100.0f, ft);
        }
    }

    const float pad = 2.0f * scale;
    const float plotW = (std::max)(2.0f, w - pad * 2.0f);
    const float plotH = (std::max)(2.0f, h - pad * 2.0f);
    auto mapY = [&](float ms) -> float {
        const float norm = std::clamp(ms / maxMs, 0.0f, 1.0f);
        return y + h - pad - norm * plotH;
    };

    // 16.7ms (60 FPS) subtle reference line
    if (g_br.line) {
        const float y60 = mapY(16.67f);
        g_rt->DrawLine(D2D1::Point2F(x + pad, y60), D2D1::Point2F(x + w - pad, y60), g_br.line, 0.65f);
    }

    if (count < 2u) return;

    const float stepX = plotW / static_cast<float>(count - 1u);
    const float stroke = (std::max)(1.0f, 1.15f * scale);
    for (uint32_t i = 1u; i < count; ++i) {
        const float ft0 = std::isfinite(g_last.frame_time_ring[i - 1u]) ? g_last.frame_time_ring[i - 1u] : 0.0f;
        const float ft1 = std::isfinite(g_last.frame_time_ring[i]) ? g_last.frame_time_ring[i] : 0.0f;
        const float peak = (std::max)(ft0, ft1);
        ID2D1SolidColorBrush* br = peak >= 34.0f ? g_br.hot : (peak >= 22.0f ? g_br.warn : g_br.cpu);
        if (!br) continue;
        const float px0 = x + pad + static_cast<float>(i - 1u) * stepX;
        const float px1 = x + pad + static_cast<float>(i) * stepX;
        g_rt->DrawLine(D2D1::Point2F(px0, mapY(ft0)), D2D1::Point2F(px1, mapY(ft1)), br, stroke);
    }
}

void BuildCpuRuns(std::vector<RunSegment>& out, uint32_t flags, bool includeLabel) {
    if (includeLabel) out.push_back({ L"CPU ", g_br.cpu, 2.0f });
    bool any = false;
    if (flags & TI_HUD_FLAG_UTIL) {
        out.push_back({ ValidPos(g_last.sys.cpu_usage_pct) ? Fmt(L"%.0f%%", g_last.sys.cpu_usage_pct) : L"--%", g_br.text, 0.0f });
        any = true;
    }
    if (flags & TI_HUD_FLAG_TEMP) {
        if (any) out.push_back({ L"/", g_br.muted, 0.0f });
        const bool ok = g_last.cpu_temp_c > 0.0f && std::isfinite(g_last.cpu_temp_c);
        out.push_back({ ok ? Fmt(L"%.0f°C", g_last.cpu_temp_c) : L"--°C", ok ? TempBrush(g_last.cpu_temp_c) : g_br.text, 0.0f });
        any = true;
    }
    if (flags & TI_HUD_FLAG_FREQ) {
        if (any) out.push_back({ L"/", g_br.muted, 0.0f });
        const bool ok = g_last.cpu_clock_mhz > 0.0f && std::isfinite(g_last.cpu_clock_mhz);
        out.push_back({ ok ? Fmt(L"%.2fGHz", g_last.cpu_clock_mhz / 1000.0f) : L"--GHz", g_br.text, 0.0f });
        any = true;
    }
    if (flags & TI_HUD_FLAG_POWER) {
        if (any) out.push_back({ L"/", g_br.muted, 0.0f });
        const bool ok = g_last.cpu_power_w > 0.0f && std::isfinite(g_last.cpu_power_w);
        out.push_back({ ok ? Fmt(L"%.0fW", g_last.cpu_power_w) : L"--W", g_br.power, 0.0f });
        any = true;
    }
    if (flags & TI_HUD_FLAG_FANS) {
        if (any) out.push_back({ L"/", g_br.muted, 0.0f });
        const bool ok = g_last.cpu_fan_rpm > 0.0f && std::isfinite(g_last.cpu_fan_rpm);
        out.push_back({ ok ? Fmt(L"%.0fRPM", g_last.cpu_fan_rpm) : L"--RPM", g_br.fan, 0.0f });
    }
}

void BuildGpuRuns(std::vector<RunSegment>& out, uint32_t flags, bool includeLabel) {
    if (includeLabel) out.push_back({ L"GPU ", g_br.gpu, 2.0f });
    bool any = false;
    if (flags & TI_HUD_FLAG_UTIL) {
        out.push_back({ ValidPos(g_last.gpu.util_pct) ? Fmt(L"%.0f%%", g_last.gpu.util_pct) : L"--%", g_br.text, 0.0f });
        any = true;
    }
    if (flags & TI_HUD_FLAG_TEMP) {
        if (any) out.push_back({ L"/", g_br.muted, 0.0f });
        const bool ok = ValidPos(g_last.gpu.temp_c) && g_last.gpu.temp_c > 0.0;
        out.push_back({ ok ? Fmt(L"%.0f°C", g_last.gpu.temp_c) : L"--°C", ok ? TempBrush(g_last.gpu.temp_c) : g_br.text, 0.0f });
        any = true;
    }
    if (flags & TI_HUD_FLAG_FREQ) {
        if (any) out.push_back({ L"/", g_br.muted, 0.0f });
        const bool ok = g_last.gpu_clock_mhz > 0.0f && std::isfinite(g_last.gpu_clock_mhz);
        out.push_back({ ok ? Fmt(L"%.2fGHz", g_last.gpu_clock_mhz / 1000.0f) : L"--GHz", g_br.text, 0.0f });
        any = true;
    }
    if (flags & TI_HUD_FLAG_POWER) {
        if (any) out.push_back({ L"/", g_br.muted, 0.0f });
        const bool ok = ValidPos(g_last.gpu.power_w);
        out.push_back({ ok ? Fmt(L"%.0fW", g_last.gpu.power_w) : L"--W", g_br.power, 0.0f });
        any = true;
    }
    if (flags & TI_HUD_FLAG_FANS) {
        if (any) out.push_back({ L"/", g_br.muted, 0.0f });
        const bool ok = g_last.gpu_fan_rpm > 0.0f && std::isfinite(g_last.gpu_fan_rpm);
        out.push_back({ ok ? Fmt(L"%.0fRPM", g_last.gpu_fan_rpm) : L"--RPM", g_br.fan, 0.0f });
        any = true;
    }
    if (flags & TI_HUD_FLAG_VRAM) {
        if (any) out.push_back({ L"/", g_br.muted, 0.0f });
        const bool ok = ValidPos(g_last.gpu.vram_used_mib) && g_last.gpu.vram_total_mib > 0.0;
        out.push_back({ ok ? Fmt(L"%.1f/%.1fGB", g_last.gpu.vram_used_mib / 1024.0, g_last.gpu.vram_total_mib / 1024.0) : L"--GB", g_br.text, 0.0f });
    }
}

void BuildRamRuns(std::vector<RunSegment>& out, uint32_t flags, bool includeLabel) {
    if (includeLabel) out.push_back({ L"RAM ", g_br.mem, 2.0f });
    bool any = false;
    const bool hasCap = g_last.sys.mem_total_bytes > 0;
    if (flags & TI_HUD_FLAG_UTIL) {
        const double pct = hasCap
            ? (static_cast<double>(g_last.sys.mem_used_bytes) / static_cast<double>(g_last.sys.mem_total_bytes)) * 100.0
            : -1.0;
        out.push_back({ pct >= 0.0 ? Fmt(L"%.0f%%", pct) : L"--%", g_br.text, 0.0f });
        any = true;
    }
    if (flags & TI_HUD_FLAG_MEM_DETAILS) {
        if (any) out.push_back({ L"/", g_br.muted, 0.0f });
        out.push_back({
            hasCap ? Fmt(L"%.1f/%.1fGB", static_cast<double>(g_last.sys.mem_used_bytes) / 1073741824.0, static_cast<double>(g_last.sys.mem_total_bytes) / 1073741824.0) : L"--GB",
            g_br.text, 0.0f
        });
        any = true;
    }
    if (flags & TI_HUD_FLAG_MEM_RATE) {
        if (any) out.push_back({ L"/", g_br.muted, 0.0f });
        const bool ok = g_last.mem_data_rate_mts > 0.0f && std::isfinite(g_last.mem_data_rate_mts);
        out.push_back({ ok ? Fmt(L"%.1fGT/s", g_last.mem_data_rate_mts / 1000.0f) : L"--GT/s", g_br.text, 0.0f });
    }
}

std::unordered_map<std::wstring, float> g_textWidthCache;
IDWriteTextFormat* g_cachedFmtKey = nullptr;
int g_lastDesiredW = 0;
int g_lastDesiredH = 0;

float MeasureText(const std::wstring& text, IDWriteTextFormat* fmt) {
    if (text.empty() || !fmt) return 0.0f;
    if (fmt != g_cachedFmtKey || g_textWidthCache.size() > 256) {
        g_textWidthCache.clear();
        g_cachedFmtKey = fmt;
    }
    auto it = g_textWidthCache.find(text);
    if (it != g_textWidthCache.end()) return it->second;
    IDWriteTextLayout* layout = nullptr;
    float width = 0.0f;
    if (SUCCEEDED(g_dwFactory->CreateTextLayout(text.c_str(), static_cast<UINT32>(text.size()), fmt, 1600.0f, 80.0f, &layout)) && layout) {
        DWRITE_TEXT_METRICS m{};
        layout->GetMetrics(&m);
        width = m.widthIncludingTrailingWhitespace;
        layout->Release();
    }
    g_textWidthCache.emplace(text, width);
    return width;
}

float MeasureRuns(const std::vector<RunSegment>& runs, IDWriteTextFormat* fmt) {
    float w = 0.0f;
    for (const auto& r : runs) {
        if (r.isSparkline) {
            w += r.customWidth + r.gapAfter;
        } else {
            w += MeasureText(r.text, fmt) + r.gapAfter;
        }
    }
    return w;
}

void DrawRuns(const std::vector<RunSegment>& runs, float startX, float topY, float rowH, IDWriteTextFormat* fmt, float scale) {
    float x = startX;
    for (const auto& r : runs) {
        if (r.isSparkline) {
            const float sparkH = (std::max)(10.0f, (std::min)(rowH - 6.0f * scale, 18.0f * scale));
            DrawFrameTimeSparkline(x, topY + (rowH - sparkH) * 0.5f, r.customWidth, sparkH, scale);
            x += r.customWidth + r.gapAfter;
            continue;
        }
        if (r.text.empty() || !r.brush) continue;
        IDWriteTextLayout* layout = nullptr;
        if (SUCCEEDED(g_dwFactory->CreateTextLayout(r.text.c_str(), static_cast<UINT32>(r.text.size()), fmt, 1600.0f, rowH, &layout)) && layout) {
            DWRITE_TEXT_METRICS m{};
            layout->GetMetrics(&m);
            g_rt->DrawTextLayout(D2D1::Point2F(x, topY), layout, r.brush);
            x += m.widthIncludingTrailingWhitespace + r.gapAfter;
            layout->Release();
        }
    }
}

RECT ResolveMonitorBounds() {
    RECT target{};
    bool hasTarget = g_hasData && g_last.target_width > 0 && g_last.target_height > 0;
    if (hasTarget) {
        target.left = g_last.target_left;
        target.top = g_last.target_top;
        target.right = g_last.target_left + g_last.target_width;
        target.bottom = g_last.target_top + g_last.target_height;
    }
    HMONITOR mon = hasTarget
        ? MonitorFromRect(&target, MONITOR_DEFAULTTONEAREST)
        : MonitorFromPoint(POINT{ 0, 0 }, MONITOR_DEFAULTTOPRIMARY);
    MONITORINFO mi{};
    mi.cbSize = sizeof(mi);
    if (GetMonitorInfoW(mon, &mi)) {
        return mi.rcMonitor;
    }
    return RECT{ 0, 0, GetSystemMetrics(SM_CXSCREEN), GetSystemMetrics(SM_CYSCREEN) };
}

float ComputeScale(HWND hwnd, const RECT& monBounds, float baseWidth) {
    UINT dpi = 96;
    if (HMODULE u32 = GetModuleHandleW(L"user32.dll")) {
        using GetDpiFn = UINT(WINAPI*)(HWND);
        if (auto fn = reinterpret_cast<GetDpiFn>(GetProcAddress(u32, "GetDpiForWindow"))) {
            dpi = fn(hwnd);
        }
    }
    g_dpiScale = static_cast<float>(dpi) / 96.0f;
    float sizeMul = 1.0f;
    if (g_hasData) {
        if (g_last.hud_size == TI_HUD_SIZE_SMALL) sizeMul = 0.84f;
        else if (g_last.hud_size == TI_HUD_SIZE_LARGE) sizeMul = 1.18f;
    }
    float scale = sizeMul * g_dpiScale;
    const uint32_t flags = g_hasData ? (g_last.hud_flags ? g_last.hud_flags : kDefaultFlags) : kDefaultFlags;
    if (flags & TI_HUD_FLAG_AUTO_ADJUST) {
        const float maxW = (std::max)(320.0f, static_cast<float>(monBounds.right - monBounds.left) - 32.0f * g_dpiScale);
        if (baseWidth * scale > maxW) {
            scale = maxW / baseWidth;
        }
    }
    return (std::max)(0.6f, scale);
}

void EnsureRenderTarget(HWND hwnd) {
    if (g_rt) return;
    RECT rc{};
    GetClientRect(hwnd, &rc);
    D2D1_SIZE_U sz = D2D1::SizeU(
        static_cast<UINT32>((std::max)(1L, rc.right)),
        static_cast<UINT32>((std::max)(1L, rc.bottom)));
    auto props = D2D1::RenderTargetProperties(
        D2D1_RENDER_TARGET_TYPE_SOFTWARE,
        D2D1::PixelFormat(DXGI_FORMAT_B8G8R8A8_UNORM, D2D1_ALPHA_MODE_PREMULTIPLIED));
    g_d2dFactory->CreateHwndRenderTarget(props, D2D1::HwndRenderTargetProperties(hwnd, sz), &g_rt);
    ReleaseBrushes();
}

void UpdateBounds(HWND hwnd, int desiredW, int desiredH) {
    const RECT mon = ResolveMonitorBounds();
    const int margin = static_cast<int>(std::lround(16.0f * g_dpiScale));
    int x = mon.left + margin;
    int y = mon.top + margin;
    if (g_hasData) {
        if (g_last.hud_pos_x >= 0 && g_last.hud_pos_y >= 0) {
            x = g_last.hud_pos_x;
            y = g_last.hud_pos_y;
        } else if (g_last.hud_anchor == TI_HUD_ANCHOR_TOP_CENTER) {
            x = mon.left + ((mon.right - mon.left) - desiredW) / 2;
        } else if (g_last.hud_anchor == TI_HUD_ANCHOR_TOP_RIGHT) {
            x = mon.right - desiredW - margin;
        }
    }
    x = std::clamp(x, static_cast<int>(mon.left), (std::max)(static_cast<int>(mon.left), static_cast<int>(mon.right) - desiredW));
    y = std::clamp(y, static_cast<int>(mon.top), (std::max)(static_cast<int>(mon.top), static_cast<int>(mon.bottom) - desiredH));

    const uint64_t now = GetTickCount64();
    if (desiredW != g_winW || desiredH != g_winH || x != g_lastX || y != g_lastY || now - g_lastTopmostTick >= 2000) {
        g_winW = desiredW;
        g_winH = desiredH;
        g_lastX = x;
        g_lastY = y;
        g_lastTopmostTick = now;
        SetWindowPos(hwnd, HWND_TOPMOST, x, y, desiredW, desiredH, SWP_NOACTIVATE);
        if (g_rt) {
            g_rt->Resize(D2D1::SizeU(static_cast<UINT32>(desiredW), static_cast<UINT32>(desiredH)));
        }
    }
}

void DrawHud(HWND hwnd) {
    EnsureRenderTarget(hwnd);
    if (!g_rt) return;

    const RECT mon = ResolveMonitorBounds();
    const float rawScale = ComputeScale(hwnd, mon, 620.0f);
    EnsureFonts(rawScale);
    if (!g_fontValue || !g_fontLabel) return;

    const float opacity = g_hasData && g_last.hud_opacity_pct > 0
        ? std::clamp(static_cast<float>(g_last.hud_opacity_pct) / 100.0f, 0.25f, 0.96f)
        : 0.78f;
    EnsureBrushes(opacity);

    const uint32_t flags = g_hasData ? (g_last.hud_flags ? g_last.hud_flags : kDefaultFlags) : kDefaultFlags;
    const uint32_t layout = g_hasData ? g_last.hud_layout : TI_HUD_LAYOUT_HORIZONTAL;

    std::wstring clockStr;
    if (flags & TI_HUD_FLAG_CLOCK) {
        SYSTEMTIME st{};
        GetLocalTime(&st);
        clockStr = Fmt(L"%02u:%02u", st.wHour, st.wMinute);
    }

    const std::wstring fpsStr = (g_hasData && g_last.fps > 0.0f) ? Fmt(L"%.0f", g_last.fps) : L"--";
    const std::wstring lowStr = (g_hasData && g_last.one_pct_low > 0.0f) ? Fmt(L"%.0f", g_last.one_pct_low) : L"--";
    const std::wstring ftStr = (g_hasData && g_last.frame_time_ms > 0.0f) ? Fmt(L"%.1fms", g_last.frame_time_ms) : L"--ms";

    const float padX = 12.0f * rawScale;
    const float padY = 9.0f * rawScale;
    const float segGap = 16.0f * rawScale;
    int desiredW = 460;
    int desiredH = static_cast<int>(std::ceil(38.0f * rawScale));

    std::vector<RunSegment> hRuns;
    std::vector<RunSegment> frameRuns, cpuRuns, gpuRuns, ramRuns;
    uint8_t modOrder[4]{ TI_HUD_MOD_FRAME, TI_HUD_MOD_CPU, TI_HUD_MOD_GPU, TI_HUD_MOD_MEM };
    if (g_hasData) ResolveModuleOrder(g_last, modOrder);

    struct HudRow {
        const wchar_t* label;
        UINT32 labelLen;
        ID2D1SolidColorBrush* labelBrush;
        std::vector<RunSegment>* runs;
    };
    std::vector<HudRow> orderedRows;

    if (!g_hasData) {
        hRuns.push_back({ L"TuringInsight Native HUD · waiting for telemetry", g_br.muted, 0.0f });
        desiredW = static_cast<int>(std::ceil(MeasureRuns(hRuns, g_fontValue) + padX * 2.0f));
    } else if (layout == TI_HUD_LAYOUT_HORIZONTAL) {
        if (flags & TI_HUD_FLAG_CLOCK) {
            hRuns.push_back({ clockStr, g_br.text, segGap });
        }
        for (int mi = 0; mi < 4; ++mi) {
            const size_t before = hRuns.size();
            switch (modOrder[mi]) {
                case TI_HUD_MOD_FRAME:
                    if (flags & TI_HUD_FLAG_FPS) {
                        hRuns.push_back({ L"FPS ", g_br.muted, 2.0f });
                        hRuns.push_back({ fpsStr, g_br.text, segGap });
                    }
                    if (flags & TI_HUD_FLAG_ONE_PCT_LOW) {
                        hRuns.push_back({ L"1%L ", g_br.muted, 2.0f });
                        hRuns.push_back({ lowStr, g_br.text, segGap });
                    }
                    if (flags & TI_HUD_FLAG_FRAME_TIME) {
                        hRuns.push_back({ L"FT ", g_br.muted, 2.0f });
                        hRuns.push_back({ ftStr, g_br.text, (flags & TI_HUD_FLAG_FRAMETIME_GRAPH) ? (8.0f * rawScale) : segGap });
                    }
                    if (flags & TI_HUD_FLAG_FRAMETIME_GRAPH) {
                        hRuns.push_back({ L"", nullptr, segGap, true, 92.0f * rawScale });
                    }
                    break;
                case TI_HUD_MOD_CPU:
                    if (flags & TI_HUD_FLAG_CPU) {
                        BuildCpuRuns(hRuns, flags, true);
                        if (hRuns.size() > before) hRuns.back().gapAfter = segGap;
                    }
                    break;
                case TI_HUD_MOD_GPU:
                    if (flags & TI_HUD_FLAG_GPU) {
                        BuildGpuRuns(hRuns, flags, true);
                        if (hRuns.size() > before) hRuns.back().gapAfter = segGap;
                    }
                    break;
                case TI_HUD_MOD_MEM:
                    if (flags & TI_HUD_FLAG_MEM) {
                        BuildRamRuns(hRuns, flags, true);
                        if (hRuns.size() > before) hRuns.back().gapAfter = segGap;
                    }
                    break;
                default:
                    break;
            }
        }
        if (!hRuns.empty()) hRuns.back().gapAfter = 0.0f;
        desiredW = static_cast<int>(std::ceil((std::max)(260.0f * rawScale, MeasureRuns(hRuns, g_fontValue) + padX * 2.0f)));
        desiredH = static_cast<int>(std::ceil(38.0f * rawScale));
    } else {
        frameRuns.push_back({ L"FPS ", g_br.muted, 1.0f });
        frameRuns.push_back({ fpsStr, g_br.text, 10.0f * rawScale });
        frameRuns.push_back({ L"1%L ", g_br.muted, 1.0f });
        frameRuns.push_back({ lowStr, g_br.text, 10.0f * rawScale });
        frameRuns.push_back({ ftStr, g_br.text, (flags & TI_HUD_FLAG_FRAMETIME_GRAPH) ? (8.0f * rawScale) : 0.0f });
        if (flags & TI_HUD_FLAG_FRAMETIME_GRAPH) {
            frameRuns.push_back({ L"", nullptr, 0.0f, true, 86.0f * rawScale });
        }
        BuildCpuRuns(cpuRuns, flags, layout == TI_HUD_LAYOUT_DIAGNOSTIC);
        BuildGpuRuns(gpuRuns, flags, layout == TI_HUD_LAYOUT_DIAGNOSTIC);
        BuildRamRuns(ramRuns, flags, layout == TI_HUD_LAYOUT_DIAGNOSTIC);

        const bool hasFrameMod = (flags & (TI_HUD_FLAG_FPS | TI_HUD_FLAG_ONE_PCT_LOW | TI_HUD_FLAG_FRAME_TIME | TI_HUD_FLAG_FRAMETIME_GRAPH)) != 0u;
        for (int mi = 0; mi < 4; ++mi) {
            switch (modOrder[mi]) {
                case TI_HUD_MOD_FRAME:
                    if (hasFrameMod) orderedRows.push_back({ L"FPS / FRAME", 11u, g_br.muted, &frameRuns });
                    break;
                case TI_HUD_MOD_CPU:
                    if ((flags & TI_HUD_FLAG_CPU) && !cpuRuns.empty()) orderedRows.push_back({ L"CPU", 3u, g_br.cpu, &cpuRuns });
                    break;
                case TI_HUD_MOD_GPU:
                    if ((flags & TI_HUD_FLAG_GPU) && !gpuRuns.empty()) orderedRows.push_back({ L"GPU", 3u, g_br.gpu, &gpuRuns });
                    break;
                case TI_HUD_MOD_MEM:
                    if ((flags & TI_HUD_FLAG_MEM) && !ramRuns.empty()) orderedRows.push_back({ L"RAM", 3u, g_br.mem, &ramRuns });
                    break;
                default:
                    break;
            }
        }
        if (orderedRows.empty()) {
            orderedRows.push_back({ L"FPS / FRAME", 11u, g_br.muted, &frameRuns });
        }

        const float labelColW = layout == TI_HUD_LAYOUT_VERTICAL ? (MeasureText(L"FPS / FRAME", g_fontLabel) + 16.0f * rawScale) : 0.0f;
        float maxRowW = layout == TI_HUD_LAYOUT_DIAGNOSTIC ? 350.0f * rawScale : 240.0f * rawScale;
        for (const auto& row : orderedRows) {
            maxRowW = (std::max)(maxRowW, MeasureRuns(*row.runs, g_fontValue));
        }
        const float rowCount = static_cast<float>(orderedRows.size());
        desiredW = static_cast<int>(std::ceil(labelColW + maxRowW + padX * 2.0f + 8.0f * rawScale));
        if (layout == TI_HUD_LAYOUT_VERTICAL) {
            desiredH = static_cast<int>(std::ceil((padY * 2.0f) + rowCount * 22.0f * rawScale + (rowCount - 1.0f) * 4.0f * rawScale + 4.0f * rawScale));
        } else {
            desiredH = static_cast<int>(std::ceil((80.0f + rowCount * 25.0f) * rawScale));
        }
    }

    g_lastDesiredW = desiredW;
    g_lastDesiredH = desiredH;
    // UpdateBounds (SetWindowPos) is intentionally executed from WM_TIMER, never re-entrantly inside WM_PAINT.
    const float w = static_cast<float>(g_winW > 0 ? g_winW : desiredW);
    const float h = static_cast<float>(g_winH > 0 ? g_winH : desiredH);

    g_rt->BeginDraw();
    g_rt->Clear(D2D1::ColorF(0.0f, 0.0f, 0.0f, 0.0f));

    D2D1_ROUNDED_RECT pill = D2D1::RoundedRect(D2D1::RectF(0.75f, 0.75f, w - 0.75f, h - 0.75f), 6.0f * rawScale, 6.0f * rawScale);
    if (g_br.bg) g_rt->FillRoundedRectangle(pill, g_br.bg);
    if (g_br.border) g_rt->DrawRoundedRectangle(pill, g_br.border, 1.0f);

    if (!g_hasData || layout == TI_HUD_LAYOUT_HORIZONTAL) {
        DrawRuns(hRuns, padX, 0.0f, h, g_fontValue, rawScale);
    } else if (layout == TI_HUD_LAYOUT_VERTICAL) {
        const float rowH = 22.0f * rawScale;
        const float labelW = MeasureText(L"FPS / FRAME", g_fontLabel) + 16.0f * rawScale;
        const float valX = padX + labelW;
        float y = padY;
        for (const auto& row : orderedRows) {
            g_rt->DrawText(row.label, row.labelLen, g_fontLabel, D2D1::RectF(padX, y, valX, y + rowH), row.labelBrush);
            DrawRuns(*row.runs, valX, y, rowH, g_fontValue, rawScale);
            y += rowH + 4.0f * rawScale;
        }
    } else {
        const float rowH = 22.0f * rawScale;
        float y = padY;
        std::wstring proc = g_last.hud_game_name[0] ? Utf8ToWide(g_last.hud_game_name) : L"TuringInsight";
        if ((flags & TI_HUD_FLAG_PRESENT_MODE) && g_last.present_mode[0] != '\0') {
            proc += L" · " + Utf8ToWide(g_last.present_mode);
        }
        const std::wstring state = g_last.hud_state[0] ? Utf8ToWide(g_last.hud_state) : L"LIVE";
        g_rt->DrawText(proc.c_str(), static_cast<UINT32>(proc.size()), g_fontLabel, D2D1::RectF(padX, y, (std::max)(padX + 20.0f, w - 132.0f * rawScale), y + rowH), g_br.muted);
        if (g_fontLabel) {
            DWRITE_TEXT_ALIGNMENT prev = g_fontLabel->GetTextAlignment();
            g_fontLabel->SetTextAlignment(DWRITE_TEXT_ALIGNMENT_TRAILING);
            g_rt->DrawText(state.c_str(), static_cast<UINT32>(state.size()), g_fontLabel, D2D1::RectF((std::max)(padX, w - 124.0f * rawScale), y, w - padX, y + rowH), g_br.warn);
            g_fontLabel->SetTextAlignment(prev);
        }
        y += rowH + 4.0f * rawScale;
        g_rt->DrawLine(D2D1::Point2F(padX, y), D2D1::Point2F(w - padX, y), g_br.line, 1.0f);
        y += 6.0f * rawScale;
        for (size_t ri = 0; ri < orderedRows.size(); ++ri) {
            DrawRuns(*orderedRows[ri].runs, padX, y, rowH, g_fontValue, rawScale);
            y += rowH + (ri + 1 < orderedRows.size() ? 3.0f * rawScale : 6.0f * rawScale);
        }
        g_rt->DrawLine(D2D1::Point2F(padX, y), D2D1::Point2F(w - padX, y), g_br.line, 1.0f);
        y += 5.0f * rawScale;
        const std::wstring p01 = g_last.point_one_pct_low > 0.0f ? Fmt(L"%.0f", g_last.point_one_pct_low) : L"--";
        const std::wstring p99 = g_last.p99_frame_time_ms > 0.0f ? Fmt(L"%.1fms", g_last.p99_frame_time_ms) : L"--ms";
        const std::wstring diskStr = std::isfinite(g_last.disk_pct) && g_last.disk_pct >= 0.0f ? Fmt(L"%.0f%%", g_last.disk_pct) : L"--";
        std::wstring extra = Fmt(L"0.1%%L %s   P99 FT %s   DISK %s", p01.c_str(), p99.c_str(), diskStr.c_str());
        if (g_last.gpu_busy_ms > 0.0f && std::isfinite(g_last.gpu_busy_ms)) {
            extra += Fmt(L"   GPU Busy %.1fms", g_last.gpu_busy_ms);
        }
        if ((g_last.gpu.throttle_flags & TI_GPU_THROTTLE_THERMAL) != 0u) extra += L"   [THM]";
        else if ((g_last.gpu.throttle_flags & TI_GPU_THROTTLE_SW_THERMAL) != 0u) extra += L"   [SWT]";
        if ((g_last.gpu.throttle_flags & TI_GPU_THROTTLE_POWER_CAP) != 0u) extra += L"   [PWR]";
        if ((g_last.gpu.throttle_flags & TI_GPU_THROTTLE_VRAM_HIGH) != 0u) extra += L"   [VRAM]";
        g_rt->DrawText(extra.c_str(), static_cast<UINT32>(extra.size()), g_fontLabel, D2D1::RectF(padX, y, w - padX, y + rowH), g_br.text);
    }

    if (g_rt->EndDraw() == D2DERR_RECREATE_TARGET) {
        ReleaseBrushes();
        SafeRelease(g_rt);
        g_rt = nullptr;
    }
}

LRESULT CALLBACK WndProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp) {
    switch (msg) {
        case WM_TIMER: {
            if (g_ownerHandle && WaitForSingleObject(g_ownerHandle, 0) == WAIT_OBJECT_0) {
                PostQuitMessage(0);
                return 0;
            }
            ti_shm_snapshot_t snap{};
            if (ti_internal::ShmReadLatest(&snap) == TI_OK && snap.magic == TI_SHM_MAGIC && snap.version == TI_ABI_VERSION) {
                const bool changed = !g_hasData || snap.sequence != g_last.sequence ||
                    snap.hud_layout != g_last.hud_layout || snap.hud_flags != g_last.hud_flags ||
                    snap.hud_size != g_last.hud_size || snap.hud_anchor != g_last.hud_anchor ||
                    snap.hud_opacity_pct != g_last.hud_opacity_pct ||
                    snap.hud_pos_x != g_last.hud_pos_x || snap.hud_pos_y != g_last.hud_pos_y ||
                    snap.target_left != g_last.target_left || snap.target_top != g_last.target_top ||
                    snap.target_width != g_last.target_width || snap.target_height != g_last.target_height ||
                    std::memcmp(snap.hud_order, g_last.hud_order, 4) != 0 ||
                    std::strncmp(snap.hud_game_name, g_last.hud_game_name, sizeof(snap.hud_game_name)) != 0 ||
                    std::strncmp(snap.present_mode, g_last.present_mode, sizeof(snap.present_mode)) != 0 ||
                    std::strncmp(snap.hud_state, g_last.hud_state, sizeof(snap.hud_state)) != 0;
                g_last = snap;
                g_hasData = true;
                ApplyExcludeCapture(hwnd, (snap.hud_flags & TI_HUD_FLAG_EXCLUDE_CAPTURE) != 0u);
                if (!g_previewMode) {
                    const int vis = snap.hud_visible ? 1 : 0;
                    if (vis != g_lastVisible) {
                        g_lastVisible = vis;
                        ShowWindow(hwnd, vis ? SW_SHOWNOACTIVATE : SW_HIDE);
                    }
                }
                if (changed && (g_previewMode || snap.hud_visible)) {
                    if (g_lastDesiredW > 0 && g_lastDesiredH > 0) {
                        UpdateBounds(hwnd, g_lastDesiredW, g_lastDesiredH);
                    }
                    InvalidateRect(hwnd, nullptr, FALSE);
                } else if (g_previewMode || snap.hud_visible) {
                    if (g_lastDesiredW > 0 && g_lastDesiredH > 0 &&
                        (g_lastDesiredW != g_winW || g_lastDesiredH != g_winH)) {
                        UpdateBounds(hwnd, g_lastDesiredW, g_lastDesiredH);
                        InvalidateRect(hwnd, nullptr, FALSE);
                    }
                }
            }
            return 0;
        }
        case WM_PAINT: {
            PAINTSTRUCT ps{};
            BeginPaint(hwnd, &ps);
            DrawHud(hwnd);
            EndPaint(hwnd, &ps);
            return 0;
        }
        case WM_DESTROY:
            PostQuitMessage(0);
            return 0;
        default:
            return DefWindowProcW(hwnd, msg, wp, lp);
    }
}

} // namespace

int WINAPI wWinMain(HINSTANCE hInst, HINSTANCE, PWSTR cmdLine, int) {
    SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
    if (cmdLine) {
        if (std::wcsstr(cmdLine, L"--preview")) g_previewMode = true;
        if (const wchar_t* p = std::wcsstr(cmdLine, L"--owner ")) {
            g_ownerPid = std::wcstoul(p + 8, nullptr, 10);
        }
    }
    if (g_ownerPid != 0) {
        g_ownerHandle = OpenProcess(SYNCHRONIZE, FALSE, g_ownerPid);
        if (!g_ownerHandle) return 3;
    }

    D2D1CreateFactory(D2D1_FACTORY_TYPE_SINGLE_THREADED, &g_d2dFactory);
    DWriteCreateFactory(DWRITE_FACTORY_TYPE_SHARED, __uuidof(IDWriteFactory), reinterpret_cast<IUnknown**>(&g_dwFactory));
    if (!g_d2dFactory || !g_dwFactory) {
        SafeRelease(g_dwFactory);
        SafeRelease(g_d2dFactory);
        if (g_ownerHandle) CloseHandle(g_ownerHandle);
        return 1;
    }

    WNDCLASSEXW wc{};
    wc.cbSize = sizeof(wc);
    wc.lpfnWndProc = WndProc;
    wc.hInstance = hInst;
    wc.lpszClassName = L"TuringInsightNativeHud";
    RegisterClassExW(&wc);

    HWND hwnd = CreateWindowExW(
        WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
        wc.lpszClassName, L"TuringInsight HUD",
        WS_POPUP, 16, 16, g_winW, g_winH,
        nullptr, nullptr, hInst, nullptr);
    if (!hwnd) {
        SafeRelease(g_dwFactory);
        SafeRelease(g_d2dFactory);
        if (g_ownerHandle) CloseHandle(g_ownerHandle);
        return 2;
    }

    SetLayeredWindowAttributes(hwnd, 0, 255, LWA_ALPHA);
    MARGINS m = { -1, -1, -1, -1 };
    DwmExtendFrameIntoClientArea(hwnd, &m);

    g_lastVisible = g_previewMode ? 1 : 0;
    ShowWindow(hwnd, g_previewMode ? SW_SHOWNOACTIVATE : SW_HIDE);
    SetTimer(hwnd, kTickTimer, 250, nullptr);

    MSG msg{};
    while (GetMessageW(&msg, nullptr, 0, 0) > 0) {
        TranslateMessage(&msg);
        DispatchMessageW(&msg);
    }

    ReleaseBrushes();
    SafeRelease(g_rt);
    SafeRelease(g_fontValue);
    SafeRelease(g_fontLabel);
    SafeRelease(g_dwFactory);
    SafeRelease(g_d2dFactory);
    if (g_ownerHandle) CloseHandle(g_ownerHandle);
    return 0;
}
