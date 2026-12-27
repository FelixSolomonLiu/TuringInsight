// SPDX-License-Identifier: GPL-3.0-or-later
#include "turing_abi.h"

#include <cstdio>
#include <cstdlib>
#include <cstring>

static void CheckImpl(bool ok, const char* expr, const char* file, int line) {
    if (!ok) {
        std::fprintf(stderr, "FAIL %s:%d: %s\n", file, line, expr);
        std::exit(1);
    }
}

#define CHECK(expr) CheckImpl(static_cast<bool>(expr), #expr, __FILE__, __LINE__)

int main() {
    static_assert(TI_ABI_VERSION == 3u, "Expected ABI v3");
    CHECK(ti_get_abi_version() == TI_ABI_VERSION);

    ti_system_sample_t sys{};
    CHECK(ti_read_system(&sys) == TI_OK);
    CHECK(sys.mem_total_bytes > 0);
    CHECK(sys.process_count > 0);

    ti_process_entry_t procs[16]{};
    int32_t procCount = 0;
    CHECK(ti_read_top_processes(procs, 16, &procCount) == TI_OK);
    CHECK(procCount > 0);
    if (procCount >= 2) {
        CHECK(procs[0].working_set_bytes >= procs[1].working_set_bytes);
    }

    ti_battery_info_t bat{};
    CHECK(ti_read_battery(&bat) == TI_OK);
    CHECK(bat.present == 0u || bat.present == 1u);

    ti_smbios_info_t smbios{};
    ti_dimm_info_t dimms[8]{};
    int32_t dimmCount = 0;
    CHECK(ti_read_smbios(&smbios, dimms, 8, &dimmCount) == TI_OK);
#ifdef _WIN32
    CHECK(std::strlen(smbios.manufacturer) > 0);
#endif

    ti_disk_smart_t disks[8]{};
    int32_t diskCount = 0;
    int32_t diskRc = ti_read_disks_smart(disks, 8, &diskCount);

    ti_gpu_sample_t gpus[4]{};
    int32_t gpuCount = 0;
    int32_t gpuRc = ti_read_gpus(gpus, 4, &gpuCount);

    int32_t pwrMode = -1;
    int32_t pwrRc = ti_get_power_scheme_mode(&pwrMode);

    // Invalid duty bounds must fail safely with TI_ERR_INVALID_ARG
    CHECK(ti_set_amd_fan_duty(0, 20) == TI_ERR_INVALID_ARG);
    CHECK(ti_set_intel_fan_duty(0, 0, 120) == TI_ERR_INVALID_ARG);

    ti_shm_snapshot_t snap{};
    snap.magic = TI_SHM_MAGIC;
    snap.version = TI_ABI_VERSION;
    snap.sequence = 42;
    snap.timestamp_utc_ms = 1798000000000LL;
    snap.sys = sys;
    snap.battery = bat;
    if (gpuCount > 0) snap.gpu = gpus[0];
    snap.hud_opacity_pct = 82;
    snap.hud_flags = TI_HUD_FLAG_FPS | TI_HUD_FLAG_CPU | TI_HUD_FLAG_GPU | TI_HUD_FLAG_MEM | TI_HUD_FLAG_FRAMETIME_GRAPH;
    snap.disk_pct = 12.5f;
    snap.cpu_temp_c = 54.0f;
    snap.frame_time_count = 3;
    snap.frame_time_ring[0] = 6.9f;
    snap.frame_time_ring[1] = 7.1f;
    snap.frame_time_ring[2] = 24.5f;
    snap.hud_order[0] = TI_HUD_MOD_FRAME;
    snap.hud_order[1] = TI_HUD_MOD_GPU;
    snap.hud_order[2] = TI_HUD_MOD_CPU;
    snap.hud_order[3] = TI_HUD_MOD_MEM;
    std::strncpy(snap.present_mode, "HW: Independent Flip", sizeof(snap.present_mode) - 1);
    CHECK(ti_shm_publish(&snap) == TI_OK);

    ti_shm_snapshot_t readBack{};
    CHECK(ti_shm_read_latest(&readBack) == TI_OK);
    CHECK(readBack.sequence == 42);
    CHECK(readBack.sys.mem_total_bytes == sys.mem_total_bytes);
    CHECK(readBack.hud_flags == snap.hud_flags);
    CHECK(readBack.frame_time_count == 3);
    CHECK(readBack.hud_order[1] == TI_HUD_MOD_GPU);

    ti_ring_point_t ring[16]{};
    int32_t ringCount = 0;
    CHECK(ti_shm_read_ring(ring, 16, &ringCount) == TI_OK);
    CHECK(ringCount >= 1);

#ifdef _WIN32
    char jsonBuf[4096]{};
    int32_t jsonLen = 0;
    CHECK(ti_wmi_query_json("root\\cimv2", "SELECT Caption FROM Win32_OperatingSystem", jsonBuf, sizeof(jsonBuf), &jsonLen) == TI_OK);
    CHECK(jsonLen > 5 && jsonBuf[0] == '[');
    int32_t hasOs = 0;
    CHECK(ti_wmi_class_exists("root\\cimv2", "Win32_OperatingSystem", &hasOs) == TI_OK);
    CHECK(hasOs == 1);
#endif

    std::printf(
        "native_abi_tests PASS: abi=%u procs=%d (top=%s ioR=%llu) bat=%u dimms=%d board=%s/%s mem=%lluMiB disks=%d(rc=%d) gpus=%d(rc=%d) pwr=%d(rc=%d) ring=%d\n",
        ti_get_abi_version(),
        procCount,
        procs[0].name,
        static_cast<unsigned long long>(procs[0].io_read_bytes),
        bat.present,
        dimmCount,
        smbios.board_manufacturer,
        smbios.board_product,
        static_cast<unsigned long long>(sys.mem_total_bytes / (1024ull * 1024ull)),
        diskCount, diskRc,
        gpuCount, gpuRc,
        pwrMode, pwrRc,
        ringCount);
    return 0;
}
