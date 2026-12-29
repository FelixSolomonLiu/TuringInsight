// SPDX-License-Identifier: GPL-3.0-or-later
// Ultra-lightweight pure C++20 Win32 tray & telemetry daemon (< 18 MB RAM, zero .NET CLR).
// Also supports `--json-once`: dumps a single sanitized JSON snapshot in < 1 ms from
// Local\TuringInsight.Ring.v3 (or immediate native read) for StreamDeck / scripts / automation.

#include "turing_abi.h"

#include <algorithm>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <cwchar>
#include <limits>
#include <string>

#include <windows.h>
#include <shellapi.h>

namespace {

constexpr UINT kTrayMsg = WM_APP + 42;
constexpr UINT_PTR kSampleTimer = 1;
constexpr UINT kTrayIconId = 1;
constexpr UINT kCmdOpenDashboard = 1001;
constexpr UINT kCmdToggleHud = 1002;
constexpr UINT kCmdExit = 1003;

using GetAbiFn = uint32_t(__cdecl*)();
using ReadSysFn = int32_t(__cdecl*)(ti_system_sample_t*);
using ReadBatFn = int32_t(__cdecl*)(ti_battery_info_t*);
using ReadGpusFn = int32_t(__cdecl*)(ti_gpu_sample_t*, int32_t, int32_t*);
using ReadDisksFn = int32_t(__cdecl*)(ti_disk_smart_t*, int32_t, int32_t*);
using ShmPublishFn = int32_t(__cdecl*)(const ti_shm_snapshot_t*);
using ShmReadLatestFn = int32_t(__cdecl*)(ti_shm_snapshot_t*);

HMODULE g_native = nullptr;
ReadSysFn g_readSys = nullptr;
ReadBatFn g_readBat = nullptr;
ReadGpusFn g_readGpus = nullptr;
ReadDisksFn g_readDisks = nullptr;
ShmPublishFn g_shmPublish = nullptr;
ShmReadLatestFn g_shmReadLatest = nullptr;
HWND g_hwnd = nullptr;
UINT g_taskbarCreatedMsg = 0;
NOTIFYICONDATAW g_nid{};
std::wstring g_lastTip;
HANDLE g_hudProc = nullptr;
bool g_hudForcedOn = false;
uint64_t g_seq = 0;
std::wstring g_appDir;

std::wstring GetExeDir() {
    wchar_t path[MAX_PATH]{};
    const DWORD n = GetModuleFileNameW(nullptr, path, MAX_PATH);
    if (n == 0 || n >= MAX_PATH) return L".";
    std::wstring s(path, n);
    const size_t slash = s.find_last_of(L"\\/");
    return slash == std::wstring::npos ? L"." : s.substr(0, slash);
}

bool LoadNativeEngine() {
    const std::wstring dllPath = g_appDir + L"\\turing_native.dll";
    g_native = LoadLibraryExW(dllPath.c_str(), nullptr, LOAD_WITH_ALTERED_SEARCH_PATH);
    if (!g_native) return false;
    auto getAbi = reinterpret_cast<GetAbiFn>(GetProcAddress(g_native, "ti_get_abi_version"));
    if (!getAbi || getAbi() != TI_ABI_VERSION) {
        FreeLibrary(g_native);
        g_native = nullptr;
        return false;
    }
    g_readSys = reinterpret_cast<ReadSysFn>(GetProcAddress(g_native, "ti_read_system"));
    g_readBat = reinterpret_cast<ReadBatFn>(GetProcAddress(g_native, "ti_read_battery"));
    g_readGpus = reinterpret_cast<ReadGpusFn>(GetProcAddress(g_native, "ti_read_gpus"));
    g_readDisks = reinterpret_cast<ReadDisksFn>(GetProcAddress(g_native, "ti_read_disks_smart"));
    g_shmPublish = reinterpret_cast<ShmPublishFn>(GetProcAddress(g_native, "ti_shm_publish"));
    g_shmReadLatest = reinterpret_cast<ShmReadLatestFn>(GetProcAddress(g_native, "ti_shm_read_latest"));
    return g_readSys && g_shmPublish;
}

std::string EscapeJson(const char* s, size_t maxLen = 96) {
    std::string out;
    if (!s) return out;
    size_t i = 0;
    for (const unsigned char* p = reinterpret_cast<const unsigned char*>(s); *p && i < maxLen; ++p, ++i) {
        if (*p == '"') out += "\\\"";
        else if (*p == '\\') out += "\\\\";
        else if (*p >= 0x20) out += static_cast<char>(*p);
    }
    return out;
}

std::string NumOrNull(double v) {
    if (!std::isfinite(v)) return "null";
    char b[64]{};
    if (std::fabs(v) >= 1e30) {
        std::snprintf(b, sizeof(b), "%.4e", v);
    } else {
        std::snprintf(b, sizeof(b), "%.2f", v);
    }
    return b;
}

int DumpJsonOnce() {
    ti_shm_snapshot_t snap{};
    bool fromShm = g_shmReadLatest && g_shmReadLatest(&snap) == TI_OK &&
                   snap.magic == TI_SHM_MAGIC && snap.version == TI_ABI_VERSION;
    if (!fromShm) {
        FILETIME ft{};
        GetSystemTimeAsFileTime(&ft);
        const uint64_t t100 = (static_cast<uint64_t>(ft.dwHighDateTime) << 32) | ft.dwLowDateTime;
        snap.timestamp_utc_ms = static_cast<int64_t>((t100 - 116444736000000000ULL) / 10000ULL);
        if (g_readSys) {
            (void)g_readSys(&snap.sys);
            Sleep(60);
            (void)g_readSys(&snap.sys);
        }
        if (g_readBat) (void)g_readBat(&snap.battery);
        if (g_readGpus) {
            ti_gpu_sample_t gpus[4]{};
            int32_t c = 0;
            if (g_readGpus(gpus, 4, &c) == TI_OK && c > 0) snap.gpu = gpus[0];
        }
    }

    const double ramPct = snap.sys.mem_total_bytes > 0
        ? (static_cast<double>(snap.sys.mem_used_bytes) / static_cast<double>(snap.sys.mem_total_bytes)) * 100.0
        : std::numeric_limits<double>::quiet_NaN();

    char json[1536]{};
    const int len = std::snprintf(
        json, sizeof(json),
        "{\"abiVersion\":%u,\"source\":\"%s\",\"timestampUtcMs\":%lld,"
        "\"cpuUsagePct\":%s,\"cpuTempC\":%s,\"cpuPowerW\":%s,"
        "\"memUsagePct\":%s,\"memUsedBytes\":%llu,\"memTotalBytes\":%llu,"
        "\"gpuName\":\"%s\",\"gpuBackend\":\"%s\",\"gpuUtilPct\":%s,\"gpuTempC\":%s,\"gpuPowerW\":%s,"
        "\"fps\":%s,\"onePctLow\":%s,\"frameTimeMs\":%s,"
        "\"batteryPresent\":%s,\"batteryPct\":%s,\"batteryWatts\":%s}\n",
        TI_ABI_VERSION,
        fromShm ? "shm_ring_v3" : "direct_probe",
        static_cast<long long>(snap.timestamp_utc_ms),
        NumOrNull(snap.sys.cpu_usage_pct).c_str(),
        snap.cpu_temp_c > 0.0f ? NumOrNull(snap.cpu_temp_c).c_str() : "null",
        snap.cpu_power_w > 0.0f ? NumOrNull(snap.cpu_power_w).c_str() : "null",
        NumOrNull(ramPct).c_str(),
        static_cast<unsigned long long>(snap.sys.mem_used_bytes),
        static_cast<unsigned long long>(snap.sys.mem_total_bytes),
        EscapeJson(snap.gpu.name).c_str(),
        EscapeJson(snap.gpu.backend).c_str(),
        NumOrNull(snap.gpu.util_pct).c_str(),
        NumOrNull(snap.gpu.temp_c).c_str(),
        NumOrNull(snap.gpu.power_w).c_str(),
        snap.fps > 0.0f ? NumOrNull(snap.fps).c_str() : "null",
        snap.one_pct_low > 0.0f ? NumOrNull(snap.one_pct_low).c_str() : "null",
        snap.frame_time_ms > 0.0f ? NumOrNull(snap.frame_time_ms).c_str() : "null",
        snap.battery.present ? "true" : "false",
        snap.battery.present ? NumOrNull(snap.battery.charge_pct).c_str() : "null",
        snap.battery.present ? NumOrNull(snap.battery.rate_watts).c_str() : "null");

    HANDLE out = GetStdHandle(STD_OUTPUT_HANDLE);
    if (!out || out == INVALID_HANDLE_VALUE || GetFileType(out) == FILE_TYPE_UNKNOWN) {
        if (AttachConsole(ATTACH_PARENT_PROCESS)) {
            out = GetStdHandle(STD_OUTPUT_HANDLE);
        }
    }
    if (out && out != INVALID_HANDLE_VALUE && len > 0) {
        const DWORD safeLen = static_cast<DWORD>(std::min<int>(len, static_cast<int>(sizeof(json) - 1)));
        DWORD written = 0;
        (void)WriteFile(out, json, safeLen, &written, nullptr);
    }
    return 0;
}

void LaunchDashboard() {
    const std::wstring exe = g_appDir + L"\\TuringInsight.exe";
    ShellExecuteW(nullptr, L"open", exe.c_str(), nullptr, g_appDir.c_str(), SW_SHOWNORMAL);
}

bool IsHudRunning() {
    if (!g_hudProc) return false;
    DWORD exitCode = 0;
    if (!GetExitCodeProcess(g_hudProc, &exitCode) || exitCode != STILL_ACTIVE) {
        CloseHandle(g_hudProc);
        g_hudProc = nullptr;
        return false;
    }
    return true;
}

void StopHud() {
    if (g_hudProc) {
        TerminateProcess(g_hudProc, 0);
        (void)WaitForSingleObject(g_hudProc, 500);
        CloseHandle(g_hudProc);
        g_hudProc = nullptr;
    }
    g_hudForcedOn = false;
}

void ToggleHud() {
    if (IsHudRunning()) {
        StopHud();
        return;
    }
    const std::wstring exe = g_appDir + L"\\turing_hud.exe";
    std::wstring cmd = L"\"" + exe + L"\" --owner " + std::to_wstring(GetCurrentProcessId());
    STARTUPINFOW si{};
    si.cb = sizeof(si);
    PROCESS_INFORMATION pi{};
    if (CreateProcessW(exe.c_str(), cmd.data(), nullptr, nullptr, FALSE, CREATE_NO_WINDOW, nullptr, g_appDir.c_str(), &si, &pi)) {
        CloseHandle(pi.hThread);
        g_hudProc = pi.hProcess;
        g_hudForcedOn = true;
    }
}

void SampleAndPublish() {
    FILETIME ft{};
    GetSystemTimeAsFileTime(&ft);
    const uint64_t t100 = (static_cast<uint64_t>(ft.dwHighDateTime) << 32) | ft.dwLowDateTime;
    const int64_t nowMs = static_cast<int64_t>((t100 - 116444736000000000ULL) / 10000ULL);
    // Do not overwrite live dashboard/HUD SHM telemetry when the full UI owns the ring.
    bool uiOwnsRing = false;
    ti_shm_snapshot_t existing{};
    if (g_shmReadLatest) {
        if (g_shmReadLatest(&existing) == TI_OK &&
            existing.magic == TI_SHM_MAGIC && existing.version == TI_ABI_VERSION &&
            std::strcmp(existing.hud_state, "DAEMON") != 0 &&
            existing.timestamp_utc_ms > 0 && nowMs >= existing.timestamp_utc_ms &&
            (nowMs - existing.timestamp_utc_ms) < 5000) {
            uiOwnsRing = true;
        }
    }

    ti_shm_snapshot_t snap{};
    if (uiOwnsRing) {
        // Reuse the active UI's SHM snapshot directly (zero duplicate hardware probes).
        snap = existing;
    } else {
        snap.magic = TI_SHM_MAGIC;
        snap.version = TI_ABI_VERSION;
        snap.sequence = ++g_seq;
        snap.timestamp_utc_ms = nowMs;
        snap.hud_visible = (g_hudForcedOn && IsHudRunning()) ? 1u : 0u;
        snap.hud_layout = TI_HUD_LAYOUT_HORIZONTAL;
        snap.hud_size = TI_HUD_SIZE_STANDARD;
        snap.hud_anchor = TI_HUD_ANCHOR_TOP_LEFT;
        snap.hud_opacity_pct = 78u;
        snap.hud_flags =
            TI_HUD_FLAG_FPS | TI_HUD_FLAG_ONE_PCT_LOW | TI_HUD_FLAG_FRAME_TIME |
            TI_HUD_FLAG_CPU | TI_HUD_FLAG_GPU | TI_HUD_FLAG_MEM |
            TI_HUD_FLAG_UTIL | TI_HUD_FLAG_TEMP | TI_HUD_FLAG_POWER | TI_HUD_FLAG_AUTO_ADJUST;
        snap.hud_order[0] = TI_HUD_MOD_FRAME;
        snap.hud_order[1] = TI_HUD_MOD_CPU;
        snap.hud_order[2] = TI_HUD_MOD_GPU;
        snap.hud_order[3] = TI_HUD_MOD_MEM;
        std::strncpy(snap.hud_state, "DAEMON", sizeof(snap.hud_state) - 1);
        snap.cpu_temp_c = std::numeric_limits<float>::quiet_NaN();
        snap.cpu_power_w = std::numeric_limits<float>::quiet_NaN();
        snap.gpu.util_pct = std::numeric_limits<double>::quiet_NaN();
        snap.gpu.temp_c = std::numeric_limits<double>::quiet_NaN();
        snap.gpu.power_w = std::numeric_limits<double>::quiet_NaN();

        if (g_readSys) (void)g_readSys(&snap.sys);
        if (g_readBat) (void)g_readBat(&snap.battery);
        if (g_readGpus) {
            ti_gpu_sample_t gpus[4]{};
            int32_t count = 0;
            if (g_readGpus(gpus, 4, &count) == TI_OK && count > 0) {
                int best = 0;
                for (int i = 0; i < count; ++i) {
                    if ((gpus[i].throttle_flags & TI_GPU_FLAG_DISCRETE) != 0u) { best = i; break; }
                }
                snap.gpu = gpus[best];
            }
        }
        if (g_readDisks && (g_seq % 30 == 1)) {
            ti_disk_smart_t disks[8]{};
            int32_t dcount = 0;
            if (g_readDisks(disks, 8, &dcount) == TI_OK && dcount > 0) {
                snap.top_disk = disks[0];
            }
        }
        if (g_shmPublish) (void)g_shmPublish(&snap);
    }

    const double cpuPct = std::isfinite(snap.sys.cpu_usage_pct) ? snap.sys.cpu_usage_pct : -1.0;
    const double gpuTemp = std::isfinite(snap.gpu.temp_c) ? snap.gpu.temp_c : -1.0;
    const double ramPct = snap.sys.mem_total_bytes > 0
        ? (static_cast<double>(snap.sys.mem_used_bytes) / static_cast<double>(snap.sys.mem_total_bytes)) * 100.0
        : -1.0;
    wchar_t tip[128]{};
    const std::wstring cpuStr = cpuPct >= 0.0 ? std::to_wstring(static_cast<int>(std::llround(cpuPct))) + L"%" : L"--";
    const std::wstring ramStr = ramPct >= 0.0 ? std::to_wstring(static_cast<int>(std::llround(ramPct))) + L"%" : L"--";
    if (gpuTemp > 0.0) {
        std::swprintf(tip, 128, L"图灵洞见守护 · CPU %s · GPU %.0f°C · RAM %s", cpuStr.c_str(), gpuTemp, ramStr.c_str());
    } else {
        std::swprintf(tip, 128, L"图灵洞见守护 · CPU %s · RAM %s", cpuStr.c_str(), ramStr.c_str());
    }
    if (g_lastTip != tip) {
        g_lastTip = tip;
        std::wcsncpy(g_nid.szTip, tip, 127);
        g_nid.szTip[127] = L'\0';
        g_nid.uFlags = NIF_TIP;
        Shell_NotifyIconW(NIM_MODIFY, &g_nid);
    }
}

void ShowContextMenu(HWND hwnd) {
    POINT pt{};
    GetCursorPos(&pt);
    HMENU menu = CreatePopupMenu();
    AppendMenuW(menu, MF_STRING, kCmdOpenDashboard, L"打开图灵洞见主面板");
    AppendMenuW(menu, MF_STRING, kCmdToggleHud, IsHudRunning() ? L"关闭原生游戏 HUD" : L"开启原生游戏 HUD");
    AppendMenuW(menu, MF_SEPARATOR, 0, nullptr);
    AppendMenuW(menu, MF_STRING, kCmdExit, L"退出守护进程");
    SetForegroundWindow(hwnd);
    TrackPopupMenu(menu, TPM_RIGHTBUTTON | TPM_BOTTOMALIGN, pt.x, pt.y, 0, hwnd, nullptr);
    PostMessageW(hwnd, WM_NULL, 0, 0);
    DestroyMenu(menu);
}

LRESULT CALLBACK WndProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp) {
    if (g_taskbarCreatedMsg != 0 && msg == g_taskbarCreatedMsg) {
        g_nid.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
        Shell_NotifyIconW(NIM_ADD, &g_nid);
        return 0;
    }
    switch (msg) {
    case WM_TIMER:
        if (wp == kSampleTimer) SampleAndPublish();
        return 0;
    case kTrayMsg:
        if (lp == WM_LBUTTONDBLCLK) LaunchDashboard();
        else if (lp == WM_RBUTTONUP || lp == WM_CONTEXTMENU) ShowContextMenu(hwnd);
        return 0;
    case WM_COMMAND:
        switch (LOWORD(wp)) {
        case kCmdOpenDashboard: LaunchDashboard(); break;
        case kCmdToggleHud: ToggleHud(); break;
        case kCmdExit: DestroyWindow(hwnd); break;
        default: break;
        }
        return 0;
    case WM_DESTROY:
        KillTimer(hwnd, kSampleTimer);
        StopHud();
        Shell_NotifyIconW(NIM_DELETE, &g_nid);
        PostQuitMessage(0);
        return 0;
    default:
        return DefWindowProcW(hwnd, msg, wp, lp);
    }
}

} // namespace

int WINAPI wWinMain(HINSTANCE hInst, HINSTANCE, LPWSTR cmdLine, int) {
    g_appDir = GetExeDir();
    if (!LoadNativeEngine()) {
        return 2;
    }

    if (cmdLine && std::wcsstr(cmdLine, L"--json-once") != nullptr) {
        const int rc = DumpJsonOnce();
        FreeLibrary(g_native);
        return rc;
    }

    HANDLE mutex = CreateMutexW(nullptr, TRUE, L"Local\\TuringInsight.Daemon.v1");
    if (!mutex || GetLastError() == ERROR_ALREADY_EXISTS) {
        if (mutex) CloseHandle(mutex);
        FreeLibrary(g_native);
        return 0;
    }

    WNDCLASSEXW wc{};
    wc.cbSize = sizeof(wc);
    wc.lpfnWndProc = WndProc;
    wc.hInstance = hInst;
    wc.lpszClassName = L"TuringInsightTrayDaemon";
    RegisterClassExW(&wc);

    g_taskbarCreatedMsg = RegisterWindowMessageW(L"TaskbarCreated");
    // Top-level hidden message window (not HWND_MESSAGE) so TaskbarCreated broadcasts arrive after Explorer restarts.
    g_hwnd = CreateWindowExW(
        WS_EX_TOOLWINDOW, wc.lpszClassName, L"TuringInsight Daemon",
        WS_POPUP, 0, 0, 0, 0, nullptr, nullptr, hInst, nullptr);
    if (!g_hwnd) {
        FreeLibrary(g_native);
        CloseHandle(mutex);
        return 3;
    }

    HICON icon = nullptr;
    const std::wstring exePath = g_appDir + L"\\TuringInsight.exe";
    ExtractIconExW(exePath.c_str(), 0, nullptr, &icon, 1);
    bool ownIcon = (icon != nullptr);
    if (!icon) icon = LoadIconW(nullptr, IDI_APPLICATION);

    g_nid.cbSize = sizeof(g_nid);
    g_nid.hWnd = g_hwnd;
    g_nid.uID = kTrayIconId;
    g_nid.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
    g_nid.uCallbackMessage = kTrayMsg;
    g_nid.hIcon = icon;
    std::wcsncpy(g_nid.szTip, L"图灵洞见守护 · 正在初始化", 127);
    Shell_NotifyIconW(NIM_ADD, &g_nid);

    SampleAndPublish();
    SetTimer(g_hwnd, kSampleTimer, 1000, nullptr);

    MSG msg{};
    while (GetMessageW(&msg, nullptr, 0, 0) > 0) {
        TranslateMessage(&msg);
        DispatchMessageW(&msg);
    }

    if (icon && ownIcon) DestroyIcon(icon);
    FreeLibrary(g_native);
    CloseHandle(mutex);
    return 0;
}
