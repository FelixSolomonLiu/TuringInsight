// SPDX-License-Identifier: GPL-3.0-or-later
#include "turing_abi.h"

#include <cmath>
#include <cstring>
#include <limits>
#include <mutex>
#include <string>
#include <vector>

#include <windows.h>

namespace {

// Minimal NVML & NVAPI C ABI declarations (loaded dynamically; zero hard DLL dependency).
using NvmlInitFn = int(*)();
using NvmlCountFn = int(*)(unsigned int*);
using NvmlHandleFn = int(*)(unsigned int, void**);
using NvmlNameFn = int(*)(void*, char*, unsigned int);
using NvmlTempFn = int(*)(void*, int, unsigned int*);
using NvmlUtilFn = int(*)(void*, void*);
using NvmlMemFn = int(*)(void*, void*);
using NvmlPowerFn = int(*)(void*, unsigned int*);
using NvmlClockFn = int(*)(void*, int, unsigned int*);
using NvmlFanFn = int(*)(void*, unsigned int*);
using NvmlPciFn = int(*)(void*, void*);
using NvmlThrottleFn = int(*)(void*, unsigned long long*);

struct NvmlUtil { unsigned int gpu; unsigned int memory; };
struct NvmlMem { unsigned long long total; unsigned long long free; unsigned long long used; };
struct NvmlPci {
    char busIdLegacy[16];
    unsigned int domain;
    unsigned int bus;
    unsigned int device;
    unsigned int pciDeviceId;
    unsigned int pciSubSystemId;
    char busId[32];
};

using NvapiQueryFn = void*(__cdecl*)(unsigned int);
using NvapiInitFn = int(__cdecl*)();
using NvapiEnumFn = int(__cdecl*)(void**, int*);
using NvapiBusFn = int(__cdecl*)(void*, unsigned int*);
using NvapiBufferFn = int(__cdecl*)(void*, void*);

std::mutex g_nvMutex;
HMODULE g_nvml = nullptr;
bool g_nvmlReady = false;
bool g_checkedNvml = false;
NvmlCountFn g_nvmlCount = nullptr;
NvmlHandleFn g_nvmlHandle = nullptr;
NvmlNameFn g_nvmlName = nullptr;
NvmlTempFn g_nvmlTemp = nullptr;
NvmlUtilFn g_nvmlUtil = nullptr;
NvmlMemFn g_nvmlMem = nullptr;
NvmlPowerFn g_nvmlPower = nullptr;
NvmlPowerFn g_nvmlLimit = nullptr;
NvmlClockFn g_nvmlClock = nullptr;
NvmlFanFn g_nvmlFan = nullptr;
NvmlPciFn g_nvmlPci = nullptr;
NvmlThrottleFn g_nvmlThrottle = nullptr;

HMODULE g_nvapi = nullptr;
NvapiBufferFn g_nvapiControlGet = nullptr;
NvapiBufferFn g_nvapiControlSet = nullptr;
NvapiEnumFn g_nvapiEnum = nullptr;
NvapiBusFn g_nvapiBus = nullptr;
bool g_nvapiReady = false;
bool g_checkedNvapi = false;

void EnsureNvml() {
    if (g_nvmlReady || g_checkedNvml) return;
    g_checkedNvml = true;
    if (!g_nvml) {
        g_nvml = LoadLibraryExW(L"nvml.dll", nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
        if (!g_nvml) {
            wchar_t progFiles[MAX_PATH]{};
            DWORD n = GetEnvironmentVariableW(L"ProgramFiles", progFiles, MAX_PATH);
            if (n > 0 && n < MAX_PATH) {
                std::wstring fallback = std::wstring(progFiles) + L"\\NVIDIA Corporation\\NVSMI\\nvml.dll";
                g_nvml = LoadLibraryW(fallback.c_str());
            }
        }
        if (!g_nvml) return;
    }
    auto init = reinterpret_cast<NvmlInitFn>(GetProcAddress(g_nvml, "nvmlInit_v2"));
    if (!init) init = reinterpret_cast<NvmlInitFn>(GetProcAddress(g_nvml, "nvmlInit"));
    if (init && init() == 0) {
        g_nvmlCount = reinterpret_cast<NvmlCountFn>(GetProcAddress(g_nvml, "nvmlDeviceGetCount_v2"));
        g_nvmlHandle = reinterpret_cast<NvmlHandleFn>(GetProcAddress(g_nvml, "nvmlDeviceGetHandleByIndex_v2"));
        g_nvmlName = reinterpret_cast<NvmlNameFn>(GetProcAddress(g_nvml, "nvmlDeviceGetName"));
        g_nvmlTemp = reinterpret_cast<NvmlTempFn>(GetProcAddress(g_nvml, "nvmlDeviceGetTemperature"));
        g_nvmlUtil = reinterpret_cast<NvmlUtilFn>(GetProcAddress(g_nvml, "nvmlDeviceGetUtilizationRates"));
        g_nvmlMem = reinterpret_cast<NvmlMemFn>(GetProcAddress(g_nvml, "nvmlDeviceGetMemoryInfo"));
        g_nvmlPower = reinterpret_cast<NvmlPowerFn>(GetProcAddress(g_nvml, "nvmlDeviceGetPowerUsage"));
        g_nvmlLimit = reinterpret_cast<NvmlPowerFn>(GetProcAddress(g_nvml, "nvmlDeviceGetEnforcedPowerLimit"));
        g_nvmlClock = reinterpret_cast<NvmlClockFn>(GetProcAddress(g_nvml, "nvmlDeviceGetClockInfo"));
        g_nvmlFan = reinterpret_cast<NvmlFanFn>(GetProcAddress(g_nvml, "nvmlDeviceGetFanSpeed"));
        g_nvmlPci = reinterpret_cast<NvmlPciFn>(GetProcAddress(g_nvml, "nvmlDeviceGetPciInfo_v3"));
        g_nvmlThrottle = reinterpret_cast<NvmlThrottleFn>(GetProcAddress(g_nvml, "nvmlDeviceGetCurrentClocksThrottleReasons"));
        g_nvmlReady = (g_nvmlCount != nullptr && g_nvmlHandle != nullptr);
    } else {
        FreeLibrary(g_nvml);
        g_nvml = nullptr;
    }
}

void EnsureNvapi() {
    if (g_nvapiReady || g_checkedNvapi) return;
    g_checkedNvapi = true;
    if (!g_nvapi) {
        g_nvapi = LoadLibraryExW(L"nvapi64.dll", nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
        if (!g_nvapi) return;
    }
    auto query = reinterpret_cast<NvapiQueryFn>(GetProcAddress(g_nvapi, "nvapi_QueryInterface"));
    if (!query) {
        FreeLibrary(g_nvapi);
        g_nvapi = nullptr;
        return;
    }
    auto init = reinterpret_cast<NvapiInitFn>(query(0x0150E828u));
    g_nvapiEnum = reinterpret_cast<NvapiEnumFn>(query(0xE5AC921Fu));
    g_nvapiBus = reinterpret_cast<NvapiBusFn>(query(0x1BE0B8E5u));
    g_nvapiControlGet = reinterpret_cast<NvapiBufferFn>(query(0x814B209Fu));
    g_nvapiControlSet = reinterpret_cast<NvapiBufferFn>(query(0xA58971A5u));
    if (init && g_nvapiEnum && g_nvapiBus && g_nvapiControlGet && g_nvapiControlSet && init() == 0) {
        g_nvapiReady = true;
    } else {
        FreeLibrary(g_nvapi);
        g_nvapi = nullptr;
    }
}

int32_t WriteNvapiFan(uint32_t bus_number, uint32_t cooler_id, uint32_t level, uint32_t mode) {
    std::lock_guard<std::mutex> lock(g_nvMutex);
    EnsureNvapi();
    if (!g_nvapiReady) return TI_ERR_UNAVAILABLE;

    void* handles[64]{};
    int count = 0;
    if (g_nvapiEnum(handles, &count) != 0) return TI_ERR_UNAVAILABLE;

    for (int i = 0; i < count && i < 64; ++i) {
        unsigned int bus = 0;
        if (g_nvapiBus(handles[i], &bus) != 0 || bus != bus_number) continue;
        std::vector<uint8_t> data(1452, 0);
        const uint32_t version = 1452u | (1u << 16);
        std::memcpy(data.data(), &version, 4);
        if (g_nvapiControlGet(handles[i], data.data()) != 0) return TI_ERR_ACCESS;

        int32_t ctrlCount = 0;
        std::memcpy(&ctrlCount, data.data() + 8, 4);
        for (int c = 0; c < ctrlCount && c < 32; ++c) {
            const size_t off = 44 + static_cast<size_t>(c) * 44;
            uint32_t cid = 0;
            std::memcpy(&cid, data.data() + off, 4);
            if (cid == cooler_id) {
                std::memcpy(data.data() + off + 4, &level, 4);
                std::memcpy(data.data() + off + 8, &mode, 4);
                return g_nvapiControlSet(handles[i], data.data()) == 0 ? TI_OK : TI_ERR_ACCESS;
            }
        }
        return TI_ERR_UNAVAILABLE;
    }
    return TI_ERR_UNAVAILABLE;
}

bool NvapiHasControllableCooler(uint32_t bus_number) {
    if (!g_nvapiReady) return false;
    void* handles[64]{};
    int count = 0;
    if (g_nvapiEnum(handles, &count) != 0) return false;
    for (int i = 0; i < count && i < 64; ++i) {
        unsigned int bus = 0;
        if (g_nvapiBus(handles[i], &bus) != 0 || bus != bus_number) continue;
        std::vector<uint8_t> data(1452, 0);
        const uint32_t version = 1452u | (1u << 16);
        std::memcpy(data.data(), &version, 4);
        if (g_nvapiControlGet(handles[i], data.data()) != 0) return false;
        int32_t ctrlCount = 0;
        std::memcpy(&ctrlCount, data.data() + 8, 4);
        return ctrlCount > 0 && ctrlCount <= 32;
    }
    return false;
}

} // namespace

namespace ti_internal {

int32_t ReadNvidiaGpus(ti_gpu_sample_t* out_gpus, int32_t capacity, int32_t* out_count) {
    if (!out_gpus || !out_count || capacity <= 0) return TI_ERR_INVALID_ARG;
    std::lock_guard<std::mutex> lock(g_nvMutex);
    EnsureNvml();
    if (!g_nvmlReady || !g_nvmlCount || !g_nvmlHandle) return TI_ERR_UNAVAILABLE;

    unsigned int count = 0;
    if (g_nvmlCount(&count) != 0) return TI_ERR_UNAVAILABLE;

    const double kNaN = std::numeric_limits<double>::quiet_NaN();
    int32_t written = *out_count;
    for (unsigned int i = 0; i < count && written < capacity; ++i) {
        void* dev = nullptr;
        if (g_nvmlHandle(i, &dev) != 0 || !dev) continue;

        ti_gpu_sample_t g{};
        g.vendor_id = 0x10DEu;
        g.util_pct = kNaN; g.temp_c = kNaN; g.hotspot_c = kNaN;
        g.power_w = kNaN; g.power_limit_w = kNaN;
        g.vram_used_mib = kNaN; g.vram_total_mib = kNaN;
        g.core_mhz = kNaN; g.mem_mhz = kNaN;
        g.fan_rpm = kNaN; g.fan_duty_pct = kNaN; g.voltage_v = kNaN;
        std::strncpy(g.backend, "NVML+NVAPI", sizeof(g.backend) - 1);

        if (g_nvmlName) g_nvmlName(dev, g.name, static_cast<unsigned int>(sizeof(g.name)));
        NvmlPci pci{};
        if (g_nvmlPci && g_nvmlPci(dev, &pci) == 0) g.bus_number = pci.bus;
        unsigned int v = 0;
        if (g_nvmlTemp && g_nvmlTemp(dev, 0, &v) == 0) g.temp_c = v;
        NvmlUtil u{};
        if (g_nvmlUtil && g_nvmlUtil(dev, &u) == 0) g.util_pct = u.gpu;
        NvmlMem m{};
        if (g_nvmlMem && g_nvmlMem(dev, &m) == 0) {
            g.vram_used_mib = static_cast<double>(m.used) / (1024.0 * 1024.0);
            g.vram_total_mib = static_cast<double>(m.total) / (1024.0 * 1024.0);
        }
        if (g_nvmlPower && g_nvmlPower(dev, &v) == 0) g.power_w = static_cast<double>(v) / 1000.0;
        if (g_nvmlLimit && g_nvmlLimit(dev, &v) == 0) g.power_limit_w = static_cast<double>(v) / 1000.0;
        if (g_nvmlClock && g_nvmlClock(dev, 0, &v) == 0) g.core_mhz = v;
        if (g_nvmlClock && g_nvmlClock(dev, 2, &v) == 0) g.mem_mhz = v;
        if (g_nvmlFan && g_nvmlFan(dev, &v) == 0) g.fan_duty_pct = v;

        // Read real NVML clock throttle bitmask (zero synthetic flags).
        g.throttle_flags = TI_GPU_FLAG_DISCRETE;
        if (g_nvmlThrottle) {
            unsigned long long reasons = 0;
            if (g_nvmlThrottle(dev, &reasons) == 0) {
                if (reasons & 0x0000000000000001ULL) g.throttle_flags |= TI_GPU_THROTTLE_IDLE;
                if (reasons & 0x0000000000000004ULL) g.throttle_flags |= TI_GPU_THROTTLE_POWER_CAP;
                if (reasons & 0x0000000000000008ULL) g.throttle_flags |= TI_GPU_THROTTLE_HW_SLOWDOWN;
                if (reasons & 0x0000000000000010ULL) g.throttle_flags |= TI_GPU_THROTTLE_SYNC_BOOST;
                if (reasons & 0x0000000000000020ULL) g.throttle_flags |= TI_GPU_THROTTLE_SW_THERMAL;
                if (reasons & 0x0000000000000040ULL) g.throttle_flags |= TI_GPU_THROTTLE_THERMAL;
                if (reasons & 0x0000000000000080ULL) g.throttle_flags |= TI_GPU_THROTTLE_HW_SLOWDOWN;
            }
        }
        if (g.vram_total_mib > 0.0 && std::isfinite(g.vram_used_mib) && (g.vram_used_mib / g.vram_total_mib) >= 0.95) {
            g.throttle_flags |= TI_GPU_THROTTLE_VRAM_HIGH;
        }

        EnsureNvapi();
        g.has_fan_control = NvapiHasControllableCooler(g.bus_number) ? 1u : 0u;
        out_gpus[written++] = g;
    }
    *out_count = written;
    return TI_OK;
}

int32_t SetNvidiaFanDuty(uint32_t bus_number, uint32_t cooler_id, uint32_t duty_pct) {
    if (duty_pct < 40 || duty_pct > 100) return TI_ERR_INVALID_ARG;
    return WriteNvapiFan(bus_number, cooler_id, duty_pct, 1u);
}

int32_t SetNvidiaFanAuto(uint32_t bus_number, uint32_t cooler_id) {
    return WriteNvapiFan(bus_number, cooler_id, 0u, 0u);
}

bool NvapiHasControllableCooler(uint32_t bus_number) {
    if (!g_nvapiReady) return false;
    void* handles[64]{};
    int count = 0;
    if (g_nvapiEnum(handles, &count) != 0) return false;
    for (int i = 0; i < count && i < 64; ++i) {
        unsigned int bus = 0;
        if (g_nvapiBus(handles[i], &bus) != 0 || bus != bus_number) continue;
        std::vector<uint8_t> data(1452, 0);
        const uint32_t version = 1452u | (1u << 16);
        std::memcpy(data.data(), &version, 4);
        if (g_nvapiControlGet(handles[i], data.data()) != 0) return false;
        int32_t ctrlCount = 0;
        std::memcpy(&ctrlCount, data.data() + 8, 4);
        return ctrlCount > 0 && ctrlCount <= 32;
    }
    return false;
}

} // namespace ti_internal
