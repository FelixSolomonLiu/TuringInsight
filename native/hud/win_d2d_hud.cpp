// SPDX-License-Identifier: GPL-3.0-or-later
// Ultra-lightweight native Win32 + Direct2D + DirectWrite transparent click-through game HUD.
// Reads zero-copy telemetry straight from Local\TuringInsight.Ring.v1 shared memory (~4-8 MB RAM).

#include "turing_abi.h"

#include <cmath>
#include <cstdio>
#include <cwchar>
#include <string>

#include <windows.h>
#include <d2d1.h>
#include <dwrite.h>
#include <dwmapi.h>

namespace ti_internal {
int32_t ShmReadLatest(ti_shm_snapshot_t* out_snapshot);
}

namespace {

constexpr UINT_PTR kTickTimer = 1;
ID2D1Factory* g_d2dFactory = nullptr;
IDWriteFactory* g_dwFactory = nullptr;
ID2D1HwndRenderTarget* g_rt = nullptr;
IDWriteTextFormat* g_fontMain = nullptr;
ID2D1SolidColorBrush* g_bgBrush = nullptr;
ID2D1SolidColorBrush* g_borderBrush = nullptr;
ID2D1SolidColorBrush* g_textBrush = nullptr;
float g_cachedBgOpacity = -1.0f;
ti_shm_snapshot_t g_last{};
bool g_hasData = false;
DWORD g_ownerPid = 0;
HANDLE g_ownerHandle = nullptr;
bool g_previewMode = false;
int g_lastVisible = -1;
int g_lastPosX = -99999;
int g_lastPosY = -99999;

void SafeRelease(IUnknown* p) {
    if (p) p->Release();
}

void ReleaseBrushes() {
    SafeRelease(g_bgBrush); g_bgBrush = nullptr;
    SafeRelease(g_borderBrush); g_borderBrush = nullptr;
    SafeRelease(g_textBrush); g_textBrush = nullptr;
    g_cachedBgOpacity = -1.0f;
}

void EnsureRenderTarget(HWND hwnd) {
    if (g_rt) return;
    RECT rc{};
    GetClientRect(hwnd, &rc);
    D2D1_SIZE_U size = D2D1::SizeU(
        static_cast<UINT32>(rc.right > 0 ? rc.right : 460),
        static_cast<UINT32>(rc.bottom > 0 ? rc.bottom : 42));
    auto props = D2D1::RenderTargetProperties(
        D2D1_RENDER_TARGET_TYPE_DEFAULT,
        D2D1::PixelFormat(DXGI_FORMAT_B8G8R8A8_UNORM, D2D1_ALPHA_MODE_PREMULTIPLIED));
    g_d2dFactory->CreateHwndRenderTarget(props, D2D1::HwndRenderTargetProperties(hwnd, size), &g_rt);
    ReleaseBrushes();
}

void DrawHud(HWND hwnd) {
    EnsureRenderTarget(hwnd);
    if (!g_rt || !g_fontMain) return;

    RECT rc{};
    GetClientRect(hwnd, &rc);
    const float w = static_cast<float>(rc.right);
    const float h = static_cast<float>(rc.bottom);

    g_rt->BeginDraw();
    g_rt->Clear(D2D1::ColorF(0.0f, 0.0f, 0.0f, 0.0f));

    const float opacity = g_hasData && g_last.hud_opacity_pct > 0
        ? static_cast<float>(g_last.hud_opacity_pct) / 100.0f
        : 0.82f;
    if (!g_bgBrush || std::fabs(opacity - g_cachedBgOpacity) > 0.005f) {
        SafeRelease(g_bgBrush);
        g_bgBrush = nullptr;
        g_rt->CreateSolidColorBrush(D2D1::ColorF(0.04f, 0.08f, 0.11f, opacity), &g_bgBrush);
        g_cachedBgOpacity = opacity;
    }
    if (!g_borderBrush) g_rt->CreateSolidColorBrush(D2D1::ColorF(0.12f, 0.25f, 0.32f, 0.85f), &g_borderBrush);
    if (!g_textBrush) g_rt->CreateSolidColorBrush(D2D1::ColorF(0.91f, 0.96f, 0.97f, 1.0f), &g_textBrush);

    D2D1_ROUNDED_RECT pill = D2D1::RoundedRect(D2D1::RectF(1.0f, 1.0f, w - 1.0f, h - 1.0f), 8.0f, 8.0f);
    if (g_bgBrush) g_rt->FillRoundedRectangle(pill, g_bgBrush);
    if (g_borderBrush) g_rt->DrawRoundedRectangle(pill, g_borderBrush, 1.0f);

    wchar_t buf[256]{};
    if (g_hasData) {
        const double cpuPct = std::isnan(g_last.sys.cpu_usage_pct) ? 0.0 : g_last.sys.cpu_usage_pct;
        const double gpuPct = std::isnan(g_last.gpu.util_pct) ? 0.0 : g_last.gpu.util_pct;
        const double gpuTemp = std::isnan(g_last.gpu.temp_c) ? 0.0 : g_last.gpu.temp_c;
        const double gpuPower = std::isnan(g_last.gpu.power_w) ? 0.0 : g_last.gpu.power_w;
        const float ramPct = g_last.sys.mem_total_bytes > 0
            ? static_cast<float>((static_cast<double>(g_last.sys.mem_used_bytes) /
                                  static_cast<double>(g_last.sys.mem_total_bytes)) * 100.0)
            : 0.0f;
        if (g_last.fps > 0.0f) {
            std::swprintf(buf, 256, L"FPS %.0f  ·  1%%L %.0f  ·  CPU %.0f%%  ·  GPU %.0f%% %.0f°C  ·  RAM %.0f%%",
                g_last.fps, g_last.one_pct_low, cpuPct, gpuPct, gpuTemp, ramPct);
        } else {
            std::swprintf(buf, 256, L"CPU %.0f%%  ·  GPU %.0f%% %.0f°C  ·  %.0f W  ·  RAM %.0f%%",
                cpuPct, gpuPct, gpuTemp, gpuPower, ramPct);
        }
    } else {
        std::swprintf(buf, 256, L"TuringInsight Native HUD · waiting for shared memory");
    }

    if (g_textBrush) {
        D2D1_RECT_F tr = D2D1::RectF(14.0f, 0.0f, w - 14.0f, h);
        g_rt->DrawTextW(buf, static_cast<UINT32>(std::wcslen(buf)), g_fontMain, tr, g_textBrush);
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
            if (ti_internal::ShmReadLatest(&snap) == TI_OK && snap.magic == TI_SHM_MAGIC) {
                const bool changed = !g_hasData || snap.sequence != g_last.sequence;
                g_last = snap;
                g_hasData = true;
                if (!g_previewMode) {
                    const int vis = snap.hud_visible ? 1 : 0;
                    if (vis != g_lastVisible) {
                        g_lastVisible = vis;
                        ShowWindow(hwnd, vis ? SW_SHOWNOACTIVATE : SW_HIDE);
                    }
                    if (snap.hud_pos_x >= 0 && snap.hud_pos_y >= 0 &&
                        (snap.hud_pos_x != g_lastPosX || snap.hud_pos_y != g_lastPosY)) {
                        g_lastPosX = snap.hud_pos_x;
                        g_lastPosY = snap.hud_pos_y;
                        SetWindowPos(hwnd, HWND_TOPMOST, snap.hud_pos_x, snap.hud_pos_y, 0, 0,
                                     SWP_NOSIZE | SWP_NOACTIVATE);
                    }
                }
                if (changed && (g_previewMode || snap.hud_visible)) {
                    InvalidateRect(hwnd, nullptr, FALSE);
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
        if (g_ownerHandle) CloseHandle(g_ownerHandle);
        return 1;
    }

    g_dwFactory->CreateTextFormat(L"Microsoft YaHei UI", nullptr, DWRITE_FONT_WEIGHT_SEMI_BOLD,
        DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH_NORMAL, 13.0f, L"zh-CN", &g_fontMain);
    if (g_fontMain) {
        g_fontMain->SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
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
        WS_POPUP, 24, 24, 480, 38,
        nullptr, nullptr, hInst, nullptr);
    if (!hwnd) {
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
    SafeRelease(g_fontMain);
    SafeRelease(g_dwFactory);
    SafeRelease(g_d2dFactory);
    if (g_ownerHandle) CloseHandle(g_ownerHandle);
    return 0;
}
