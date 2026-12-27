// SPDX-License-Identifier: GPL-3.0-or-later
#include "turing_abi.h"

#include <chrono>
#include <cmath>
#include <cstdlib>
#include <cstring>
#include <limits>
#include <mutex>
#include <string>

#include <windows.h>
#include <powrprof.h>

namespace ti_internal {
int32_t WmiQueryJson(const char* ns_utf8, const char* wql_utf8, char* out_json, int32_t capacity, int32_t* out_len);
}

namespace {

// Standard Windows power-scheme GUIDs (zero powercfg.exe subprocess spawn!)
const GUID kQuietGuid = { 0xa1841308, 0x3541, 0x4fab, { 0xbc, 0x81, 0xf7, 0x15, 0x56, 0xf2, 0x0b, 0x4a } };
const GUID kBalancedGuid = { 0x381b4222, 0xf694, 0x41f0, { 0x96, 0x85, 0xff, 0x5b, 0xb2, 0x60, 0xdf, 0x2e } };
const GUID kPerformanceGuid = { 0x8c5e7fda, 0xe8bf, 0x4a96, { 0x9a, 0x85, 0xa6, 0xe2, 0x3a, 0x8c, 0x63, 0x5c } };
const GUID kUltimateGuid = { 0xe9a42b02, 0xd5df, 0x448d, { 0xaa, 0x00, 0x03, 0xf1, 0x47, 0x49, 0xeb, 0x61 } };

bool GuidEq(const GUID& a, const GUID& b) {
    return IsEqualGUID(a, b) != 0;
}

std::mutex g_batMutex;
double g_cachedBatteryHealthPct = std::numeric_limits<double>::quiet_NaN();
std::chrono::steady_clock::time_point g_lastHealthQuery{};
bool g_healthQueriedOnce = false;
bool g_healthQuerySucceeded = false;

uint64_t ParseJsonUintField(const char* json, const char* fieldName) {
    if (!json || !fieldName) return 0;
    const std::string key = std::string("\"") + fieldName + "\":";
    const char* pos = std::strstr(json, key.c_str());
    if (!pos) return 0;
    pos += key.size();
    while (*pos == ' ' || *pos == '"') ++pos;
    return std::strtoull(pos, nullptr, 10);
}

double QueryBatteryHealthPctCached() {
    {
        std::lock_guard<std::mutex> lock(g_batMutex);
        const auto now = std::chrono::steady_clock::now();
        const auto cooldownSec = g_healthQuerySucceeded ? 600 : 30;
        if (g_healthQueriedOnce && std::chrono::duration_cast<std::chrono::seconds>(now - g_lastHealthQuery).count() < cooldownSec) {
            return g_cachedBatteryHealthPct;
        }
        g_healthQueriedOnce = true;
        g_lastHealthQuery = now;
    }

    double result = std::numeric_limits<double>::quiet_NaN();
    bool ok = false;
    char buf1[2048]{};
    char buf2[2048]{};
    int32_t len1 = 0, len2 = 0;
    if (ti_internal::WmiQueryJson("root\\WMI", "SELECT DesignedCapacity FROM BatteryStaticData", buf1, sizeof(buf1), &len1) == TI_OK &&
        ti_internal::WmiQueryJson("root\\WMI", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity", buf2, sizeof(buf2), &len2) == TI_OK) {
        const uint64_t designed = ParseJsonUintField(buf1, "DesignedCapacity");
        const uint64_t full = ParseJsonUintField(buf2, "FullChargedCapacity");
        if (designed > 0 && full > 0) {
            const double pct = (static_cast<double>(full) / static_cast<double>(designed)) * 100.0;
            if (std::isfinite(pct) && pct > 1.0 && pct <= 120.0) {
                result = pct > 100.0 ? 100.0 : pct;
                ok = true;
            }
        }
    }

    std::lock_guard<std::mutex> lock(g_batMutex);
    g_lastHealthQuery = std::chrono::steady_clock::now();
    if (ok) {
        g_cachedBatteryHealthPct = result;
        g_healthQuerySucceeded = true;
    }
    return g_cachedBatteryHealthPct;
}

} // namespace

namespace ti_internal {

int32_t GetPowerSchemeMode(int32_t* out_mode) {
    if (!out_mode) return TI_ERR_INVALID_ARG;
    GUID* active = nullptr;
    if (PowerGetActiveScheme(nullptr, &active) != ERROR_SUCCESS || !active) {
        return TI_ERR_UNAVAILABLE;
    }
    int32_t mode = TI_POWER_BALANCED;
    if (GuidEq(*active, kQuietGuid)) mode = TI_POWER_QUIET;
    else if (GuidEq(*active, kPerformanceGuid) || GuidEq(*active, kUltimateGuid)) mode = TI_POWER_PERFORMANCE;
    LocalFree(active);
    *out_mode = mode;
    return TI_OK;
}

int32_t SetPowerSchemeMode(int32_t mode) {
    const GUID* target = nullptr;
    switch (mode) {
        case TI_POWER_QUIET: target = &kQuietGuid; break;
        case TI_POWER_BALANCED: target = &kBalancedGuid; break;
        case TI_POWER_PERFORMANCE: target = &kPerformanceGuid; break;
        default: return TI_ERR_INVALID_ARG;
    }
    const DWORD rc = PowerSetActiveScheme(nullptr, target);
    if (rc == ERROR_SUCCESS) return TI_OK;
    return rc == ERROR_ACCESS_DENIED ? TI_ERR_ACCESS : TI_ERR_UNAVAILABLE;
}

int32_t ReadBattery(ti_battery_info_t* out_battery) {
    if (!out_battery) return TI_ERR_INVALID_ARG;
    const double kNaN = std::numeric_limits<double>::quiet_NaN();
    std::memset(out_battery, 0, sizeof(*out_battery));
    out_battery->charge_pct = kNaN;
    out_battery->rate_watts = kNaN;
    out_battery->health_pct = kNaN;
    out_battery->remaining_minutes = -1;

    SYSTEM_POWER_STATUS sps{};
    if (!GetSystemPowerStatus(&sps)) return TI_ERR_UNAVAILABLE;
    // Flag 128 = No system battery; 255 = Unknown status
    if ((sps.BatteryFlag & 128) != 0 || sps.BatteryFlag == 255) {
        out_battery->present = 0u;
        return TI_OK;
    }

    SYSTEM_BATTERY_STATE sbs{};
    const LONG st = CallNtPowerInformation(SystemBatteryState, nullptr, 0, &sbs, sizeof(sbs));
    if (st == 0 && !sbs.BatteryPresent) {
        out_battery->present = 0u;
        return TI_OK;
    }

    out_battery->present = 1u;
    if (sps.BatteryLifePercent <= 100) {
        out_battery->charge_pct = static_cast<double>(sps.BatteryLifePercent);
    } else if (st == 0 && sbs.MaxCapacity > 0) {
        out_battery->charge_pct = (static_cast<double>(sbs.RemainingCapacity) / static_cast<double>(sbs.MaxCapacity)) * 100.0;
    }

    if (st == 0) {
        out_battery->charging = sbs.Charging ? 1u : (sbs.Discharging ? 0u : 2u);
        // Rate is signed milliwatts (negative when discharging, positive when charging; 0x80000000 = unknown).
        const LONG rawRateMw = static_cast<LONG>(sbs.Rate);
        if (rawRateMw != static_cast<LONG>(0x80000000u) && rawRateMw != 0) {
            const double watts = std::fabs(static_cast<double>(rawRateMw)) / 1000.0;
            if (watts > 0.05 && watts < 400.0) {
                out_battery->rate_watts = watts;
            }
        }
        if (sbs.Discharging && sbs.EstimatedTime > 0 && sbs.EstimatedTime < 86400 * 3) {
            out_battery->remaining_minutes = static_cast<int32_t>(sbs.EstimatedTime / 60u);
        }
    } else {
        out_battery->charging = (sps.ACLineStatus == 1) ? ((sps.BatteryFlag & 8) ? 1u : 2u) : 0u;
    }

    if (out_battery->remaining_minutes < 0 && sps.BatteryLifeTime != static_cast<DWORD>(-1) && sps.BatteryLifeTime > 0) {
        out_battery->remaining_minutes = static_cast<int32_t>(sps.BatteryLifeTime / 60u);
    }

    out_battery->health_pct = QueryBatteryHealthPctCached();
    return TI_OK;
}

} // namespace ti_internal
