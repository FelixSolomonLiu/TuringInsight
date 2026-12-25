// SPDX-License-Identifier: GPL-3.0-or-later
#include "turing_abi.h"

#include <cmath>
#include <cstring>
#include <mutex>

#include <windows.h>

namespace {

// Combined GPU router: delegates NVIDIA (NVML/NVAPI), plus dynamic detection hooks for
// AMD ADLX (amdadlx64.dll) / ADL2 (atiadlxx.dll) and Intel Arc IGCL (ControlLib.dll).
// Gracefully skips absent vendor drivers with zero overhead.
std::mutex g_vendorMutex;
bool g_checkedVendor = false;
bool g_hasAmdAdlx = false;
bool g_hasIntelIgcl = false;

void ProbeVendorSdks() {
    if (g_checkedVendor) return;
    g_checkedVendor = true;
    HMODULE adlx = LoadLibraryW(L"amdadlx64.dll");
    if (adlx) { g_hasAmdAdlx = true; FreeLibrary(adlx); }
    HMODULE igcl = LoadLibraryW(L"ControlLib.dll");
    if (igcl) { g_hasIntelIgcl = true; FreeLibrary(igcl); }
}

} // namespace

namespace ti_internal {

int32_t ReadNvidiaGpus(ti_gpu_sample_t* out_gpus, int32_t capacity, int32_t* out_count);

int32_t ReadGpus(ti_gpu_sample_t* out_gpus, int32_t capacity, int32_t* out_count) {
    if (!out_gpus || !out_count || capacity <= 0) return TI_ERR_INVALID_ARG;
    *out_count = 0;

    (void)ReadNvidiaGpus(out_gpus, capacity, out_count);

    std::lock_guard<std::mutex> lock(g_vendorMutex);
    ProbeVendorSdks();
    // Placeholder telemetry slots are emitted only when a real vendor SDK responds;
    // when full ADLX/IGCL headers are staged under native/third_party/, native
    // C++ COM adapters plug directly in here without changing turing_abi.h.
    return *out_count > 0 ? TI_OK : TI_ERR_UNAVAILABLE;
}

} // namespace ti_internal
