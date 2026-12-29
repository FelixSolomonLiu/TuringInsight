// SPDX-License-Identifier: GPL-3.0-or-later
#include "turing_abi.h"

#include <algorithm>
#include <chrono>
#include <climits>
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <dirent.h>
#include <dlfcn.h>
#include <fstream>
#include <limits>
#include <mutex>
#include <sstream>
#include <string>
#include <unistd.h>
#include <unordered_map>
#include <vector>

namespace {

struct NetCounter {
    uint64_t rx = 0;
    uint64_t tx = 0;
};

struct DiskCounter {
    uint64_t rd = 0;
    uint64_t wr = 0;
};

std::mutex g_linuxMutex;
bool g_prevCpuValid = false;
uint64_t g_prevIdle = 0;
uint64_t g_prevTotal = 0;

bool g_prevIoValid = false;
std::unordered_map<std::string, NetCounter> g_prevNetByIface;
std::unordered_map<std::string, DiskCounter> g_prevDiskByDev;
std::chrono::steady_clock::time_point g_prevIoAt{};

std::string ReadTrimmed(const std::string& path) {
    std::ifstream in(path);
    if (!in.is_open()) return {};
    std::string line;
    std::getline(in, line);
    while (!line.empty() && (line.back() == '\r' || line.back() == '\n' || line.back() == ' ')) {
        line.pop_back();
    }
    return line;
}

void CopyStr(char* dst, size_t dst_size, const std::string& src) {
    if (!dst || dst_size == 0) return;
    const size_t n = std::min(dst_size - 1, src.size());
    std::memcpy(dst, src.data(), n);
    dst[n] = '\0';
}

bool IsWholeBlockDisk(const std::string& name) {
    if (name.rfind("nvme", 0) == 0) {
        // Match nvme0n1; exclude partitions (nvme0n1p1) and multipath controller nodes (nvme0c0n1).
        return name.find('c', 4) == std::string::npos &&
               name.find('n', 4) != std::string::npos &&
               name.find('p', 5) == std::string::npos;
    }
    if (name.rfind("mmcblk", 0) == 0) {
        // Match mmcblk0; exclude partitions (mmcblk0p1) and boot/rpmb pseudo-devices.
        return name.size() >= 7 &&
               name.find('p', 6) == std::string::npos &&
               name.find("boot", 6) == std::string::npos &&
               name.find("rpmb", 6) == std::string::npos;
    }
    if ((name.rfind("sd", 0) == 0 || name.rfind("vd", 0) == 0 || name.rfind("xvd", 0) == 0) && name.size() >= 3) {
        const char last = name.back();
        return last < '0' || last > '9';
    }
    return false;
}

// Dynamic Linux NVML loader (libnvidia-ml.so.1)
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
using NvmlThrottleFn = int(*)(void*, unsigned long long*);

struct LinuxNvmlUtil { unsigned int gpu; unsigned int memory; };
struct LinuxNvmlMem { unsigned long long total; unsigned long long free; unsigned long long used; };

void* g_nvmlLib = nullptr;
bool g_checkedNvml = false;
bool g_nvmlReady = false;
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
NvmlThrottleFn g_nvmlThrottle = nullptr;

void EnsureLinuxNvml() {
    if (g_checkedNvml) return;
    g_checkedNvml = true;
    g_nvmlLib = dlopen("libnvidia-ml.so.1", RTLD_LAZY | RTLD_LOCAL);
    if (!g_nvmlLib) return;
    auto init = reinterpret_cast<NvmlInitFn>(dlsym(g_nvmlLib, "nvmlInit_v2"));
    if (!init) init = reinterpret_cast<NvmlInitFn>(dlsym(g_nvmlLib, "nvmlInit"));
    if (init && init() == 0) {
        g_nvmlCount = reinterpret_cast<NvmlCountFn>(dlsym(g_nvmlLib, "nvmlDeviceGetCount_v2"));
        g_nvmlHandle = reinterpret_cast<NvmlHandleFn>(dlsym(g_nvmlLib, "nvmlDeviceGetHandleByIndex_v2"));
        g_nvmlName = reinterpret_cast<NvmlNameFn>(dlsym(g_nvmlLib, "nvmlDeviceGetName"));
        g_nvmlTemp = reinterpret_cast<NvmlTempFn>(dlsym(g_nvmlLib, "nvmlDeviceGetTemperature"));
        g_nvmlUtil = reinterpret_cast<NvmlUtilFn>(dlsym(g_nvmlLib, "nvmlDeviceGetUtilizationRates"));
        g_nvmlMem = reinterpret_cast<NvmlMemFn>(dlsym(g_nvmlLib, "nvmlDeviceGetMemoryInfo"));
        g_nvmlPower = reinterpret_cast<NvmlPowerFn>(dlsym(g_nvmlLib, "nvmlDeviceGetPowerUsage"));
        g_nvmlLimit = reinterpret_cast<NvmlPowerFn>(dlsym(g_nvmlLib, "nvmlDeviceGetEnforcedPowerLimit"));
        g_nvmlClock = reinterpret_cast<NvmlClockFn>(dlsym(g_nvmlLib, "nvmlDeviceGetClockInfo"));
        g_nvmlFan = reinterpret_cast<NvmlFanFn>(dlsym(g_nvmlLib, "nvmlDeviceGetFanSpeed"));
        g_nvmlThrottle = reinterpret_cast<NvmlThrottleFn>(dlsym(g_nvmlLib, "nvmlDeviceGetCurrentClocksThrottleReasons"));
        g_nvmlReady = (g_nvmlCount && g_nvmlHandle);
    } else {
        dlclose(g_nvmlLib);
        g_nvmlLib = nullptr;
    }
}

} // namespace

namespace ti_internal {

int32_t ReadSystem(ti_system_sample_t* out_sample) {
    if (!out_sample) return TI_ERR_INVALID_ARG;
    std::memset(out_sample, 0, sizeof(*out_sample));
    out_sample->cpu_usage_pct = std::numeric_limits<double>::quiet_NaN();

    std::lock_guard<std::mutex> lock(g_linuxMutex);

    // 1. CPU from /proc/stat
    {
        std::ifstream f("/proc/stat");
        std::string label;
        uint64_t user = 0, nice = 0, sys = 0, idle = 0, iowait = 0, irq = 0, softirq = 0, steal = 0;
        if (f >> label >> user >> nice >> sys >> idle >> iowait >> irq >> softirq >> steal) {
            const uint64_t idleAll = idle + iowait;
            const uint64_t totalFull = user + nice + sys + idleAll + irq + softirq + steal;
            if (g_prevCpuValid && totalFull > g_prevTotal) {
                const uint64_t dTotal = totalFull - g_prevTotal;
                const uint64_t dIdle = idleAll >= g_prevIdle ? (idleAll - g_prevIdle) : 0;
                out_sample->cpu_usage_pct = std::clamp(
                    (static_cast<double>(dTotal >= dIdle ? dTotal - dIdle : 0) / static_cast<double>(dTotal)) * 100.0,
                    0.0, 100.0);
            }
            g_prevCpuValid = true;
            g_prevIdle = idleAll;
            g_prevTotal = totalFull;
        }
    }

    // 2. Memory from /proc/meminfo
    {
        std::ifstream f("/proc/meminfo");
        std::string line;
        uint64_t swapTotal = 0, swapFree = 0;
        while (std::getline(f, line)) {
            std::istringstream iss(line);
            std::string key;
            uint64_t val = 0;
            if (!(iss >> key >> val)) continue;
            const uint64_t bytes = val * 1024ull;
            if (key == "MemTotal:") out_sample->mem_total_bytes = bytes;
            else if (key == "MemAvailable:") out_sample->mem_available_bytes = bytes;
            else if (key == "SwapTotal:") swapTotal = bytes;
            else if (key == "SwapFree:") swapFree = bytes;
        }
        if (out_sample->mem_total_bytes >= out_sample->mem_available_bytes) {
            out_sample->mem_used_bytes = out_sample->mem_total_bytes - out_sample->mem_available_bytes;
        }
        out_sample->commit_limit_bytes = out_sample->mem_total_bytes + swapTotal;
        out_sample->commit_total_bytes = out_sample->mem_used_bytes + (swapTotal >= swapFree ? swapTotal - swapFree : 0);
    }

    // 3. Uptime & open file descriptors
    {
        std::ifstream f("/proc/uptime");
        double up = 0.0;
        if (f >> up && up >= 0.0) out_sample->uptime_seconds = static_cast<uint64_t>(up);

        std::ifstream fnr("/proc/sys/fs/file-nr");
        uint64_t allocatedFds = 0;
        if (fnr >> allocatedFds) out_sample->handle_count = static_cast<uint32_t>(allocatedFds);
    }

    // 4. Process & thread count from /proc/<pid>/stat
    {
        if (DIR* dir = opendir("/proc")) {
            uint32_t procs = 0, threads = 0;
            while (auto* ent = readdir(dir)) {
                const char* p = ent->d_name;
                if (!p[0]) continue;
                bool allDigits = true;
                for (; *p; ++p) {
                    if (*p < '0' || *p > '9') { allDigits = false; break; }
                }
                if (!allDigits) continue;
                ++procs;
                const std::string statLine = ReadTrimmed(std::string("/proc/") + ent->d_name + "/stat");
                const auto rparen = statLine.rfind(')');
                if (rparen != std::string::npos && rparen + 2 < statLine.size()) {
                    std::istringstream iss(statLine.substr(rparen + 2));
                    std::string state;
                    long dummy = 0, numThreads = 1;
                    // Fields after "(comm) ": state(3) ppid(4) pgrp(5) session(6) tty(7) tpgid(8) flags(9)
                    // minflt(10) cminflt(11) majflt(12) cmajflt(13) utime(14) stime(15) cutime(16) cstime(17)
                    // priority(18) nice(19) num_threads(20)
                    iss >> state;
                    for (int idx = 4; idx <= 19; ++idx) iss >> dummy;
                    if (iss >> numThreads && numThreads > 0) threads += static_cast<uint32_t>(numThreads);
                    else ++threads;
                }
            }
            closedir(dir);
            out_sample->process_count = procs;
            out_sample->thread_count = threads;
        }
    }

    // 5. Per-interface network (/proc/net/dev) & per-disk (/proc/diskstats) deltas
    std::unordered_map<std::string, NetCounter> curNet;
    {
        std::ifstream netf("/proc/net/dev");
        std::string line;
        int lineIdx = 0;
        while (std::getline(netf, line)) {
            if (++lineIdx <= 2) continue;
            const auto colon = line.find(':');
            if (colon == std::string::npos) continue;
            std::string iface = line.substr(0, colon);
            const auto firstNonWs = iface.find_first_not_of(" \t");
            if (firstNonWs == std::string::npos) continue;
            iface.erase(0, firstNonWs);
            if (iface == "lo") continue;
            std::istringstream iss(line.substr(colon + 1));
            uint64_t rxBytes = 0, dummy = 0, txBytes = 0;
            if (!(iss >> rxBytes)) continue;
            for (int k = 0; k < 7; ++k) iss >> dummy;
            if (iss >> txBytes) {
                curNet[iface] = { rxBytes, txBytes };
            }
        }
    }

    std::unordered_map<std::string, DiskCounter> curDisk;
    {
        std::ifstream df("/proc/diskstats");
        std::string line;
        while (std::getline(df, line)) {
            std::istringstream iss(line);
            int major = 0, minor = 0;
            std::string dev;
            uint64_t rdIos = 0, rdMerges = 0, rdSectors = 0, rdTicks = 0;
            uint64_t wrIos = 0, wrMerges = 0, wrSectors = 0;
            if (!(iss >> major >> minor >> dev)) continue;
            if (!IsWholeBlockDisk(dev)) continue;
            if (iss >> rdIos >> rdMerges >> rdSectors >> rdTicks >> wrIos >> wrMerges >> wrSectors) {
                curDisk[dev] = { rdSectors * 512ull, wrSectors * 512ull };
            }
        }
    }

    const auto now = std::chrono::steady_clock::now();
    if (g_prevIoValid) {
        const double dt = std::chrono::duration<double>(now - g_prevIoAt).count();
        if (dt > 0.05) {
            uint64_t dRx = 0, dTx = 0;
            for (const auto& [iface, cur] : curNet) {
                const auto it = g_prevNetByIface.find(iface);
                if (it == g_prevNetByIface.end()) continue;
                if (cur.rx >= it->second.rx) dRx += (cur.rx - it->second.rx);
                if (cur.tx >= it->second.tx) dTx += (cur.tx - it->second.tx);
            }
            uint64_t dRd = 0, dWr = 0;
            for (const auto& [dev, cur] : curDisk) {
                const auto it = g_prevDiskByDev.find(dev);
                if (it == g_prevDiskByDev.end()) continue;
                if (cur.rd >= it->second.rd) dRd += (cur.rd - it->second.rd);
                if (cur.wr >= it->second.wr) dWr += (cur.wr - it->second.wr);
            }
            out_sample->net_rx_bytes_per_sec = static_cast<double>(dRx) / dt;
            out_sample->net_tx_bytes_per_sec = static_cast<double>(dTx) / dt;
            out_sample->disk_read_bytes_per_sec = static_cast<double>(dRd) / dt;
            out_sample->disk_write_bytes_per_sec = static_cast<double>(dWr) / dt;
        }
    }
    g_prevIoValid = true;
    g_prevNetByIface = std::move(curNet);
    g_prevDiskByDev = std::move(curDisk);
    g_prevIoAt = now;

    return TI_OK;
}

int32_t ReadTopProcessesEx(ti_process_entry_t* out_list, int32_t capacity, int32_t sort_mode, int32_t* out_count) {
    if (!out_list || !out_count || capacity <= 0) return TI_ERR_INVALID_ARG;
    *out_count = 0;

    DIR* dir = opendir("/proc");
    if (!dir) return TI_ERR_UNAVAILABLE;

    const long pageSize = sysconf(_SC_PAGESIZE);
    const long clkTck = sysconf(_SC_CLK_TCK);
    const uint64_t ns100PerTick = (clkTck > 0) ? static_cast<uint64_t>(10000000L / clkTck) : 100000ull;

    std::vector<ti_process_entry_t> items;
    items.reserve(256);

    while (auto* ent = readdir(dir)) {
        char* endPtr = nullptr;
        long pid = std::strtol(ent->d_name, &endPtr, 10);
        if (!endPtr || *endPtr != '\0' || pid <= 0) continue;

        const std::string base = std::string("/proc/") + ent->d_name;
        const std::string comm = ReadTrimmed(base + "/comm");
        if (comm.empty()) continue;

        uint64_t rssPages = 0, totalPages = 0, sharedPages = 0;
        std::ifstream statm(base + "/statm");
        if (!(statm >> totalPages >> rssPages)) continue;
        (void)(statm >> sharedPages);

        const uint64_t pgBytes = static_cast<uint64_t>(pageSize > 0 ? pageSize : 4096);
        ti_process_entry_t e{};
        e.pid = static_cast<uint32_t>(pid);
        e.working_set_bytes = rssPages * pgBytes;
        e.private_bytes = (rssPages >= sharedPages ? (rssPages - sharedPages) : rssPages) * pgBytes;
        CopyStr(e.name, sizeof(e.name), comm);

        const std::string statLine = ReadTrimmed(base + "/stat");
        const auto rparen = statLine.rfind(')');
        if (rparen != std::string::npos && rparen + 2 < statLine.size()) {
            std::istringstream iss(statLine.substr(rparen + 2));
            std::string state;
            uint64_t ppid = 0, dummy = 0, utime = 0, stime = 0;
            long numThreads = 1;
            if (iss >> state >> ppid) {
                e.parent_pid = static_cast<uint32_t>(ppid);
                for (int idx = 5; idx <= 13; ++idx) iss >> dummy;
                if (iss >> utime >> stime) {
                    e.cpu_time_100ns = (utime + stime) * ns100PerTick;
                    for (int idx = 16; idx <= 19; ++idx) iss >> dummy;
                    if (iss >> numThreads && numThreads > 0) e.thread_count = static_cast<uint32_t>(numThreads);
                }
            }
        }

        // Best-effort per-process disk I/O (readable for own UID or elevated)
        std::ifstream iof(base + "/io");
        if (iof.is_open()) {
            std::string key;
            uint64_t val = 0;
            while (iof >> key >> val) {
                if (key == "read_bytes:") e.io_read_bytes = val;
                else if (key == "write_bytes:") e.io_write_bytes = val;
            }
        }

        items.push_back(e);
    }
    closedir(dir);

    auto metricOf = [sort_mode](const ti_process_entry_t& e) -> uint64_t {
        switch (sort_mode) {
            case TI_PROC_SORT_PRIVATE_BYTES: return e.private_bytes;
            case TI_PROC_SORT_CPU_TIME:      return e.cpu_time_100ns;
            case TI_PROC_SORT_IO_BYTES:      return e.io_read_bytes + e.io_write_bytes;
            default:                         return e.working_set_bytes;
        }
    };

    const size_t limit = std::min<size_t>(items.size(), static_cast<size_t>(capacity));
    std::partial_sort(
        items.begin(),
        items.begin() + static_cast<std::ptrdiff_t>(limit),
        items.end(),
        [&metricOf](const ti_process_entry_t& a, const ti_process_entry_t& b) {
            return metricOf(a) > metricOf(b);
        });

    for (size_t i = 0; i < limit; ++i) out_list[i] = items[i];
    *out_count = static_cast<int32_t>(limit);
    return TI_OK;
}

int32_t ReadTopProcesses(ti_process_entry_t* out_list, int32_t capacity, int32_t* out_count) {
    return ReadTopProcessesEx(out_list, capacity, TI_PROC_SORT_WORKING_SET, out_count);
}

int32_t ReadBattery(ti_battery_info_t* out_battery) {
    if (!out_battery) return TI_ERR_INVALID_ARG;
    const double kNaN = std::numeric_limits<double>::quiet_NaN();
    std::memset(out_battery, 0, sizeof(*out_battery));
    out_battery->charge_pct = kNaN;
    out_battery->rate_watts = kNaN;
    out_battery->health_pct = kNaN;
    out_battery->remaining_minutes = -1;

    DIR* psDir = opendir("/sys/class/power_supply");
    if (!psDir) return TI_OK;

    std::string batRoot;
    std::string fallbackRoot;
    while (auto* ent = readdir(psDir)) {
        if (ent->d_name[0] == '.') continue;
        const std::string name = ent->d_name;
        const std::string p = "/sys/class/power_supply/" + name;
        if (ReadTrimmed(p + "/type") != "Battery") continue;
        const std::string scope = ReadTrimmed(p + "/scope");
        if (scope == "Device") continue;
        if (scope == "System" || name.rfind("BAT", 0) == 0) {
            batRoot = p;
            break;
        }
        if (fallbackRoot.empty()) fallbackRoot = p;
    }
    closedir(psDir);
    if (batRoot.empty()) batRoot = fallbackRoot;
    if (batRoot.empty()) return TI_OK;

    out_battery->present = 1u;
    const std::string status = ReadTrimmed(batRoot + "/status");
    out_battery->charging = (status == "Charging") ? 1u : ((status == "Discharging") ? 0u : 2u);

    const std::string cap = ReadTrimmed(batRoot + "/capacity");
    if (!cap.empty()) out_battery->charge_pct = std::clamp(std::strtod(cap.c_str(), nullptr), 0.0, 100.0);

    const std::string pwrUw = ReadTrimmed(batRoot + "/power_now");
    double watts = kNaN;
    if (!pwrUw.empty()) {
        watts = std::fabs(std::strtod(pwrUw.c_str(), nullptr)) / 1000000.0;
    } else {
        const std::string curUa = ReadTrimmed(batRoot + "/current_now");
        const std::string volUv = ReadTrimmed(batRoot + "/voltage_now");
        if (!curUa.empty() && !volUv.empty()) {
            watts = (std::fabs(std::strtod(curUa.c_str(), nullptr)) / 1000000.0) *
                    (std::fabs(std::strtod(volUv.c_str(), nullptr)) / 1000000.0);
        }
    }
    if (std::isfinite(watts) && watts > 0.05 && watts < 400.0) {
        out_battery->rate_watts = watts;
    }

    std::string fullStr = ReadTrimmed(batRoot + "/energy_full");
    std::string designStr = ReadTrimmed(batRoot + "/energy_full_design");
    std::string nowStr = ReadTrimmed(batRoot + "/energy_now");
    const bool isEnergyUwH = !fullStr.empty();
    if (fullStr.empty()) {
        fullStr = ReadTrimmed(batRoot + "/charge_full");
        designStr = ReadTrimmed(batRoot + "/charge_full_design");
        nowStr = ReadTrimmed(batRoot + "/charge_now");
    }
    if (!fullStr.empty() && !designStr.empty()) {
        const double fullV = std::strtod(fullStr.c_str(), nullptr);
        const double desV = std::strtod(designStr.c_str(), nullptr);
        if (fullV > 0.0 && desV > 0.0) {
            out_battery->health_pct = std::min(100.0, (fullV / desV) * 100.0);
        }
    }
    if (out_battery->charging == 0u && isEnergyUwH && !nowStr.empty() && std::isfinite(out_battery->rate_watts) && out_battery->rate_watts > 0.5) {
        const double energyWh = std::strtod(nowStr.c_str(), nullptr) / 1000000.0;
        if (energyWh > 0.0) {
            out_battery->remaining_minutes = static_cast<int32_t>((energyWh / out_battery->rate_watts) * 60.0);
        }
    }
    return TI_OK;
}

int32_t ReadSmbios(ti_smbios_info_t* out_info, ti_dimm_info_t* out_dimms, int32_t dimm_cap, int32_t* out_dimm_count) {
    (void)out_dimms; (void)dimm_cap;
    if (!out_info) return TI_ERR_INVALID_ARG;
    std::memset(out_info, 0, sizeof(*out_info));
    if (out_dimm_count) *out_dimm_count = 0;
    CopyStr(out_info->manufacturer, sizeof(out_info->manufacturer), ReadTrimmed("/sys/class/dmi/id/sys_vendor"));
    CopyStr(out_info->product, sizeof(out_info->product), ReadTrimmed("/sys/class/dmi/id/product_name"));
    CopyStr(out_info->family, sizeof(out_info->family), ReadTrimmed("/sys/class/dmi/id/product_family"));
    CopyStr(out_info->board_manufacturer, sizeof(out_info->board_manufacturer), ReadTrimmed("/sys/class/dmi/id/board_vendor"));
    CopyStr(out_info->board_product, sizeof(out_info->board_product), ReadTrimmed("/sys/class/dmi/id/board_name"));
    CopyStr(out_info->bios_vendor, sizeof(out_info->bios_vendor), ReadTrimmed("/sys/class/dmi/id/bios_vendor"));
    CopyStr(out_info->bios_version, sizeof(out_info->bios_version), ReadTrimmed("/sys/class/dmi/id/bios_version"));
    return TI_OK;
}

int32_t ReadDisksSmart(ti_disk_smart_t* out_disks, int32_t capacity, int32_t* out_count) {
    if (!out_disks || !out_count || capacity <= 0) return TI_ERR_INVALID_ARG;
    *out_count = 0;

    DIR* blockDir = opendir("/sys/block");
    if (!blockDir) return TI_ERR_UNAVAILABLE;

    int32_t count = 0;
    while (auto* ent = readdir(blockDir)) {
        if (count >= capacity) break;
        const std::string dev = ent->d_name;
        if (dev.rfind("loop", 0) == 0 || dev.rfind("ram", 0) == 0 || dev.rfind("zram", 0) == 0 || dev[0] == '.') {
            continue;
        }
        const std::string model = ReadTrimmed("/sys/block/" + dev + "/device/model");
        if (model.empty()) continue;

        ti_disk_smart_t d{};
        d.disk_index = static_cast<uint32_t>(count);
        d.temp_celsius = std::numeric_limits<int32_t>::min();
        d.health_pct = -1;
        d.is_nvme = dev.rfind("nvme", 0) == 0 ? 1u : 0u;
        CopyStr(d.model, sizeof(d.model), model);

        const std::string hwmonRoot = "/sys/block/" + dev + "/device/hwmon";
        if (DIR* hdir = opendir(hwmonRoot.c_str())) {
            while (auto* hent = readdir(hdir)) {
                if (hent->d_name[0] == '.') continue;
                const std::string tStr = ReadTrimmed(hwmonRoot + "/" + hent->d_name + "/temp1_input");
                if (!tStr.empty()) {
                    const long mC = std::strtol(tStr.c_str(), nullptr, 10);
                    if (mC > -40000 && mC < 200000) d.temp_celsius = static_cast<int32_t>(mC / 1000L);
                    break;
                }
            }
            closedir(hdir);
        }

        out_disks[count++] = d;
    }
    closedir(blockDir);
    *out_count = count;
    return count > 0 ? TI_OK : TI_ERR_UNAVAILABLE;
}

int32_t ReadGpus(ti_gpu_sample_t* out_gpus, int32_t capacity, int32_t* out_count) {
    if (!out_gpus || !out_count || capacity <= 0) return TI_ERR_INVALID_ARG;
    *out_count = 0;

    const double kNaN = std::numeric_limits<double>::quiet_NaN();
    int32_t count = 0;
    bool addedNvidiaFromNvml = false;

    // 1. NVIDIA via libnvidia-ml.so.1 when installed
    {
        std::lock_guard<std::mutex> lock(g_linuxMutex);
        EnsureLinuxNvml();
        unsigned int nvCount = 0;
        if (g_nvmlReady && g_nvmlCount(&nvCount) == 0 && nvCount > 0) {
            for (unsigned int i = 0; i < nvCount && count < capacity; ++i) {
                void* dev = nullptr;
                if (g_nvmlHandle(i, &dev) != 0 || !dev) continue;
                ti_gpu_sample_t g{};
                g.vendor_id = 0x10DEu;
                g.util_pct = kNaN; g.temp_c = kNaN; g.hotspot_c = kNaN;
                g.power_w = kNaN; g.power_limit_w = kNaN;
                g.vram_used_mib = kNaN; g.vram_total_mib = kNaN;
                g.core_mhz = kNaN; g.mem_mhz = kNaN;
                g.fan_rpm = kNaN; g.fan_duty_pct = kNaN; g.voltage_v = kNaN;
                CopyStr(g.backend, sizeof(g.backend), "Linux NVML");
                if (g_nvmlName) g_nvmlName(dev, g.name, static_cast<unsigned int>(sizeof(g.name)));
                unsigned int v = 0;
                if (g_nvmlTemp && g_nvmlTemp(dev, 0, &v) == 0) g.temp_c = v;
                LinuxNvmlUtil u{};
                if (g_nvmlUtil && g_nvmlUtil(dev, &u) == 0) g.util_pct = u.gpu;
                LinuxNvmlMem m{};
                if (g_nvmlMem && g_nvmlMem(dev, &m) == 0) {
                    g.vram_used_mib = static_cast<double>(m.used) / (1024.0 * 1024.0);
                    g.vram_total_mib = static_cast<double>(m.total) / (1024.0 * 1024.0);
                }
                if (g_nvmlPower && g_nvmlPower(dev, &v) == 0) g.power_w = static_cast<double>(v) / 1000.0;
                if (g_nvmlLimit && g_nvmlLimit(dev, &v) == 0) g.power_limit_w = static_cast<double>(v) / 1000.0;
                if (g_nvmlClock && g_nvmlClock(dev, 0, &v) == 0) g.core_mhz = v;
                if (g_nvmlClock && g_nvmlClock(dev, 2, &v) == 0) g.mem_mhz = v;
                if (g_nvmlFan && g_nvmlFan(dev, &v) == 0) g.fan_duty_pct = v;
                g.throttle_flags = TI_GPU_FLAG_DISCRETE;
                if (g_nvmlThrottle) {
                    unsigned long long reasons = 0;
                    if (g_nvmlThrottle(dev, &reasons) == 0) {
                        if (reasons & 0x01ULL) g.throttle_flags |= TI_GPU_THROTTLE_IDLE;
                        if (reasons & 0x04ULL) g.throttle_flags |= TI_GPU_THROTTLE_POWER_CAP;
                        if (reasons & 0x08ULL) g.throttle_flags |= TI_GPU_THROTTLE_HW_SLOWDOWN;
                        if (reasons & 0x10ULL) g.throttle_flags |= TI_GPU_THROTTLE_SYNC_BOOST;
                        if (reasons & 0x20ULL) g.throttle_flags |= TI_GPU_THROTTLE_SW_THERMAL;
                        if (reasons & 0x40ULL) g.throttle_flags |= TI_GPU_THROTTLE_THERMAL;
                        if (reasons & 0x80ULL) g.throttle_flags |= TI_GPU_THROTTLE_HW_SLOWDOWN;
                    }
                }
                if (g.vram_total_mib > 0.0 && std::isfinite(g.vram_used_mib) && (g.vram_used_mib / g.vram_total_mib) >= 0.95) {
                    g.throttle_flags |= TI_GPU_THROTTLE_VRAM_HIGH;
                }
                out_gpus[count++] = g;
                addedNvidiaFromNvml = true;
            }
        }
    }

    // 2. DRM / sysfs (AMD amdgpu, Intel i915/xe, or nouveau fallback)
    DIR* drmDir = opendir("/sys/class/drm");
    if (drmDir) {
        while (auto* ent = readdir(drmDir)) {
            if (count >= capacity) break;
            const std::string name = ent->d_name;
            if (name.rfind("card", 0) != 0 || name.find('-') != std::string::npos) continue;
            const std::string devDir = "/sys/class/drm/" + name + "/device";
            const std::string vendorHex = ReadTrimmed(devDir + "/vendor");
            if (vendorHex.empty()) continue;

            const uint32_t vendorId = static_cast<uint32_t>(std::strtoul(vendorHex.c_str(), nullptr, 16));
            if (vendorId == 0x10DEu && addedNvidiaFromNvml) continue;

            ti_gpu_sample_t g{};
            g.vendor_id = vendorId;
            g.util_pct = kNaN; g.temp_c = kNaN; g.hotspot_c = kNaN;
            g.power_w = kNaN; g.power_limit_w = kNaN;
            g.vram_used_mib = kNaN; g.vram_total_mib = kNaN;
            g.core_mhz = kNaN; g.mem_mhz = kNaN;
            g.fan_rpm = kNaN; g.fan_duty_pct = kNaN; g.voltage_v = kNaN;

            const std::string busy = ReadTrimmed(devDir + "/gpu_busy_percent");
            if (!busy.empty()) g.util_pct = std::strtod(busy.c_str(), nullptr);
            const std::string vramTotal = ReadTrimmed(devDir + "/mem_info_vram_total");
            if (!vramTotal.empty()) g.vram_total_mib = std::strtod(vramTotal.c_str(), nullptr) / (1024.0 * 1024.0);
            const std::string vramUsed = ReadTrimmed(devDir + "/mem_info_vram_used");
            if (!vramUsed.empty()) g.vram_used_mib = std::strtod(vramUsed.c_str(), nullptr) / (1024.0 * 1024.0);

            const std::string hwmonRoot = devDir + "/hwmon";
            if (DIR* hdir = opendir(hwmonRoot.c_str())) {
                while (auto* hent = readdir(hdir)) {
                    if (hent->d_name[0] == '.') continue;
                    const std::string hp = hwmonRoot + "/" + hent->d_name;
                    const std::string t1 = ReadTrimmed(hp + "/temp1_input");
                    if (!t1.empty()) g.temp_c = std::strtod(t1.c_str(), nullptr) / 1000.0;
                    const std::string t2 = ReadTrimmed(hp + "/temp2_input");
                    if (!t2.empty()) g.hotspot_c = std::strtod(t2.c_str(), nullptr) / 1000.0;
                    std::string p1 = ReadTrimmed(hp + "/power1_average");
                    if (p1.empty()) p1 = ReadTrimmed(hp + "/power1_input");
                    if (!p1.empty()) g.power_w = std::strtod(p1.c_str(), nullptr) / 1000000.0;
                    const std::string f1 = ReadTrimmed(hp + "/fan1_input");
                    if (!f1.empty()) g.fan_rpm = std::strtod(f1.c_str(), nullptr);
                    break;
                }
                closedir(hdir);
            }

            CopyStr(g.backend, sizeof(g.backend), "sysfs-drm");
            CopyStr(g.name, sizeof(g.name), name + " (" + vendorHex + ")");
            out_gpus[count++] = g;
        }
        closedir(drmDir);
    }

    *out_count = count;
    return count > 0 ? TI_OK : TI_ERR_UNAVAILABLE;
}

int32_t SetNvidiaFanDuty(uint32_t, uint32_t, uint32_t duty_pct) {
    return (duty_pct < 40u || duty_pct > 100u) ? TI_ERR_INVALID_ARG : TI_ERR_UNSUPPORTED;
}
int32_t SetNvidiaFanAuto(uint32_t, uint32_t) { return TI_ERR_UNSUPPORTED; }
int32_t SetAmdFanDuty(uint32_t, uint32_t duty_pct) {
    return (duty_pct < 40u || duty_pct > 100u) ? TI_ERR_INVALID_ARG : TI_ERR_UNSUPPORTED;
}
int32_t SetAmdFanAuto(uint32_t) { return TI_ERR_UNSUPPORTED; }
int32_t SetAmdFanAutoAdl2(uint32_t) { return TI_ERR_UNSUPPORTED; }
int32_t SetIntelFanDuty(uint32_t, uint32_t, uint32_t duty_pct) {
    return (duty_pct < 40u || duty_pct > 100u) ? TI_ERR_INVALID_ARG : TI_ERR_UNSUPPORTED;
}
int32_t SetIntelFanAuto(uint32_t, uint32_t) { return TI_ERR_UNSUPPORTED; }

int32_t GetPowerSchemeMode(int32_t* out_mode) {
    if (!out_mode) return TI_ERR_INVALID_ARG;
    const std::string p = ReadTrimmed("/sys/firmware/acpi/platform_profile");
    if (p.empty()) return TI_ERR_UNAVAILABLE;
    if (p == "quiet" || p == "low-power") *out_mode = TI_POWER_QUIET;
    else if (p == "performance") *out_mode = TI_POWER_PERFORMANCE;
    else *out_mode = TI_POWER_BALANCED;
    return TI_OK;
}

int32_t SetPowerSchemeMode(int32_t mode) {
    const std::string choices = ReadTrimmed("/sys/firmware/acpi/platform_profile_choices");
    const char* value = nullptr;
    switch (mode) {
        case TI_POWER_QUIET:
            value = choices.find("quiet") != std::string::npos ? "quiet" : "low-power";
            break;
        case TI_POWER_BALANCED:
            value = "balanced";
            break;
        case TI_POWER_PERFORMANCE:
            value = "performance";
            break;
        default:
            return TI_ERR_INVALID_ARG;
    }
    std::ofstream out("/sys/firmware/acpi/platform_profile");
    if (!out.is_open()) return TI_ERR_ACCESS;
    out << value;
    out.flush();
    out.close();
    return !out.fail() ? TI_OK : TI_ERR_ACCESS;
}

int32_t WmiQueryJson(const char*, const char*, char*, int32_t, int32_t*) { return TI_ERR_UNSUPPORTED; }
int32_t WmiClassExists(const char*, const char*, int32_t*) { return TI_ERR_UNSUPPORTED; }
int32_t LenovoReadSensors(double*, double*, double*, double*, int32_t*) { return TI_ERR_UNSUPPORTED; }
int32_t LenovoSmartFanMode(int32_t, int32_t*, int32_t*) { return TI_ERR_UNSUPPORTED; }

} // namespace ti_internal
