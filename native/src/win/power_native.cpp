// SPDX-License-Identifier: GPL-3.0-or-later
#include "turing_abi.h"

#include <windows.h>
#include <powrprof.h>

namespace {

// Standard Windows power-scheme GUIDs (zero powercfg.exe subprocess spawn!)
const GUID kQuietGuid = { 0xa1841308, 0x3541, 0x4fab, { 0xbc, 0x81, 0xf7, 0x15, 0x56, 0xf2, 0x0b, 0x4a } };
const GUID kBalancedGuid = { 0x381b4222, 0xf694, 0x41f0, { 0x96, 0x85, 0xff, 0x5b, 0xb2, 0x60, 0xdf, 0x2e } };
const GUID kPerformanceGuid = { 0x8c5e7fda, 0xe8bf, 0x4a96, { 0x9a, 0x85, 0xa6, 0xe2, 0x3a, 0x8c, 0x63, 0x5c } };
const GUID kUltimateGuid = { 0xe9a42b02, 0xd5df, 0x448d, { 0xaa, 0x00, 0x03, 0xf1, 0x47, 0x49, 0xeb, 0x61 } };

bool GuidEq(const GUID& a, const GUID& b) {
    return IsEqualGUID(a, b) != 0;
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

} // namespace ti_internal
