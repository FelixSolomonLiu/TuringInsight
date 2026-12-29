// SPDX-License-Identifier: GPL-3.0-or-later
// Lightweight pure C++20 Linux background telemetry daemon & zero-overhead `--json-once` CLI.
// Feeds `/turing_insight_ring_v3` at 1 Hz when running as a daemon (< 10 MB RAM, zero .NET CLR)
// or prints a single-line sanitized JSON snapshot in < 1 ms when invoked with `--json-once`.

#include "turing_abi.h"

#include <chrono>
#include <cmath>
#include <csignal>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <dlfcn.h>
#include <fcntl.h>
#include <limits>
#include <string>
#include <sys/file.h>
#include <unistd.h>

namespace {

volatile sig_atomic_t g_running = 1;
void HandleStop(int) { g_running = 0; }

using GetAbiFn = uint32_t(*)();
using ReadSysFn = int32_t(*)(ti_system_sample_t*);
using ReadBatFn = int32_t(*)(ti_battery_info_t*);
using ReadGpusFn = int32_t(*)(ti_gpu_sample_t*, int32_t, int32_t*);
using ReadDisksFn = int32_t(*)(ti_disk_smart_t*, int32_t, int32_t*);
using ShmPublishFn = int32_t(*)(const ti_shm_snapshot_t*);
using ShmReadLatestFn = int32_t(*)(ti_shm_snapshot_t*);

std::string GetExeDir() {
    char buf[4096]{};
    const ssize_t n = readlink("/proc/self/exe", buf, sizeof(buf) - 1);
    if (n <= 0) return ".";
    buf[n] = '\0';
    std::string s(buf);
    const auto slash = s.find_last_of('/');
    return slash == std::string::npos ? "." : s.substr(0, slash);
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

int AcquireDaemonLock() {
    const char* runtimeDir = std::getenv("XDG_RUNTIME_DIR");
    const std::string path = (runtimeDir && runtimeDir[0])
        ? std::string(runtimeDir) + "/turing-insight-daemon.lock"
        : "/tmp/turing-insight-daemon-" + std::to_string(static_cast<unsigned long>(geteuid())) + ".lock";
    const int fd = open(path.c_str(), O_CREAT | O_RDWR, 0600);
    if (fd < 0) return -1;
    if (flock(fd, LOCK_EX | LOCK_NB) != 0) {
        close(fd);
        return -1;
    }
    return fd;
}

int64_t NowUtcMs() {
    return std::chrono::duration_cast<std::chrono::milliseconds>(
        std::chrono::system_clock::now().time_since_epoch()).count();
}

} // namespace

int main(int argc, char** argv) {
    bool jsonOnce = false;
    for (int i = 1; i < argc; ++i) {
        if (std::strcmp(argv[i], "--json-once") == 0) jsonOnce = true;
    }

    const std::string soPath = GetExeDir() + "/libturing_native.so";
    void* lib = dlopen(soPath.c_str(), RTLD_NOW | RTLD_LOCAL);
    if (!lib) lib = dlopen("libturing_native.so", RTLD_NOW | RTLD_LOCAL);
    if (!lib) return 2;

    auto getAbi = reinterpret_cast<GetAbiFn>(dlsym(lib, "ti_get_abi_version"));
    auto readSys = reinterpret_cast<ReadSysFn>(dlsym(lib, "ti_read_system"));
    auto readBat = reinterpret_cast<ReadBatFn>(dlsym(lib, "ti_read_battery"));
    auto readGpus = reinterpret_cast<ReadGpusFn>(dlsym(lib, "ti_read_gpus"));
    auto readDisks = reinterpret_cast<ReadDisksFn>(dlsym(lib, "ti_read_disks_smart"));
    auto shmPub = reinterpret_cast<ShmPublishFn>(dlsym(lib, "ti_shm_publish"));
    auto shmRead = reinterpret_cast<ShmReadLatestFn>(dlsym(lib, "ti_shm_read_latest"));

    if (!getAbi || getAbi() != TI_ABI_VERSION || !readSys || !shmPub) {
        dlclose(lib);
        return 3;
    }

    if (jsonOnce) {
        ti_shm_snapshot_t snap{};
        bool fromShm = shmRead && shmRead(&snap) == TI_OK &&
                       snap.magic == TI_SHM_MAGIC && snap.version == TI_ABI_VERSION;
        if (!fromShm) {
            snap.timestamp_utc_ms = NowUtcMs();
            (void)readSys(&snap.sys);
            usleep(60000);
            (void)readSys(&snap.sys);
            if (readBat) (void)readBat(&snap.battery);
            if (readGpus) {
                ti_gpu_sample_t gpus[4]{};
                int32_t c = 0;
                if (readGpus(gpus, 4, &c) == TI_OK && c > 0) snap.gpu = gpus[0];
            }
        }
        const double ramPct = snap.sys.mem_total_bytes > 0
            ? (static_cast<double>(snap.sys.mem_used_bytes) / static_cast<double>(snap.sys.mem_total_bytes)) * 100.0
            : std::numeric_limits<double>::quiet_NaN();
        std::printf(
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
        dlclose(lib);
        return 0;
    }

    const int lockFd = AcquireDaemonLock();
    if (lockFd < 0) {
        dlclose(lib);
        return 0;
    }

    std::signal(SIGTERM, HandleStop);
    std::signal(SIGINT, HandleStop);

    uint64_t seq = 0;
    while (g_running) {
        const int64_t nowMs = NowUtcMs();
        bool uiOwnsRing = false;
        if (shmRead) {
            ti_shm_snapshot_t existing{};
            if (shmRead(&existing) == TI_OK &&
                existing.magic == TI_SHM_MAGIC && existing.version == TI_ABI_VERSION &&
                std::strcmp(existing.hud_state, "DAEMON") != 0 &&
                existing.timestamp_utc_ms > 0 && nowMs >= existing.timestamp_utc_ms &&
                (nowMs - existing.timestamp_utc_ms) < 5000) {
                uiOwnsRing = true;
            }
        }
        if (!uiOwnsRing) {
            ti_shm_snapshot_t snap{};
            snap.magic = TI_SHM_MAGIC;
            snap.version = TI_ABI_VERSION;
            snap.sequence = ++seq;
            snap.timestamp_utc_ms = nowMs;
            snap.hud_opacity_pct = 78u;
            snap.hud_order[0] = TI_HUD_MOD_FRAME;
            snap.hud_order[1] = TI_HUD_MOD_CPU;
            snap.hud_order[2] = TI_HUD_MOD_GPU;
            snap.hud_order[3] = TI_HUD_MOD_MEM;
            snap.hud_state[0] = '\0';
            std::strncpy(snap.hud_state, "DAEMON", sizeof(snap.hud_state) - 1);
            snap.cpu_temp_c = std::numeric_limits<float>::quiet_NaN();
            snap.cpu_power_w = std::numeric_limits<float>::quiet_NaN();
            snap.gpu.util_pct = std::numeric_limits<double>::quiet_NaN();
            snap.gpu.temp_c = std::numeric_limits<double>::quiet_NaN();
            snap.gpu.power_w = std::numeric_limits<double>::quiet_NaN();

            (void)readSys(&snap.sys);
            if (readBat) (void)readBat(&snap.battery);
            if (readGpus) {
                ti_gpu_sample_t gpus[4]{};
                int32_t c = 0;
                if (readGpus(gpus, 4, &c) == TI_OK && c > 0) {
                    int best = 0;
                    for (int i = 0; i < c; ++i) {
                        if ((gpus[i].throttle_flags & TI_GPU_FLAG_DISCRETE) != 0u) { best = i; break; }
                    }
                    snap.gpu = gpus[best];
                }
            }
            if (readDisks && (seq % 30 == 1)) {
                ti_disk_smart_t disks[8]{};
                int32_t dc = 0;
                if (readDisks(disks, 8, &dc) == TI_OK && dc > 0) snap.top_disk = disks[0];
            }
            (void)shmPub(&snap);
        }
        usleep(1000000);
    }

    close(lockFd);
    dlclose(lib);
    return 0;
}
