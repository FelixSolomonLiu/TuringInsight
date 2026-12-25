// SPDX-License-Identifier: GPL-3.0-or-later
#include "turing_abi.h"

#include <algorithm>
#include <chrono>
#include <climits>
#include <cmath>
#include <cstdio>
#include <cstring>
#include <dirent.h>
#include <fstream>
#include <limits>
#include <mutex>
#include <sstream>
#include <string>
#include <unistd.h>
#include <vector>

namespace {

std::mutex g_linuxMutex;
bool g_prevCpuValid = false;
uint64_t g_prevIdle = 0;
uint64_t g_prevTotal = 0;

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

} // namespace

namespace ti_internal {

int32_t ReadSystem(ti_system_sample_t* out_sample) {
    if (!out_sample) return TI_ERR_INVALID_ARG;
    std::memset(out_sample, 0, sizeof(*out_sample));
    out_sample->cpu_usage_pct = std::numeric_limits<double>::quiet_NaN();

    std::lock_guard<std::mutex> lock(g_linuxMutex);

    // CPU from /proc/stat
    {
        std::ifstream f("/proc/stat");
        std::string label;
        uint64_t user = 0, nice = 0, sys = 0, idle = 0, iowait = 0, irq = 0, softirq = 0, steal = 0;
        if (f >> label >> user >> nice >> sys >> idle >> iowait >> irq >> softirq >> steal) {
            const uint64_t idleAll = idle + iowait;
            const uint64_t total = user + nice + sys + idleAll + irq + softirq + steal;
            if (g_prevCpuValid && total > g_prevTotal) {
                const uint64_t dTotal = total - g_prevTotal;
                const uint64_t dIdle = idleAll >= g_prevIdle ? (idleAll - g_prevIdle) : 0;
                out_sample->cpu_usage_pct = std::clamp(
                    (static_cast<double>(dTotal >= dIdle ? dTotal - dIdle : 0) / static_cast<double>(dTotal)) * 100.0,
                    0.0, 100.0);
            }
            g_prevCpuValid = true;
            g_prevIdle = idleAll;
            g_prevTotal = total;
        }
    }

    // Memory from /proc/meminfo (line-by-line so unitless lines like HugePages_Total never desync)
    {
        std::ifstream f("/proc/meminfo");
        std::string line;
        uint64_t swapTotal = 0;
        uint64_t swapFree = 0;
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

    // Uptime from /proc/uptime
    {
        std::ifstream f("/proc/uptime");
        double up = 0.0;
        if (f >> up && up >= 0.0) out_sample->uptime_seconds = static_cast<uint64_t>(up);
    }

    // Active process count from numeric /proc/<pid> entries
    {
        if (DIR* dir = opendir("/proc")) {
            uint32_t procs = 0;
            while (auto* ent = readdir(dir)) {
                const char* p = ent->d_name;
                if (!p[0]) continue;
                bool allDigits = true;
                for (; *p; ++p) {
                    if (*p < '0' || *p > '9') { allDigits = false; break; }
                }
                if (allDigits) ++procs;
            }
            closedir(dir);
            out_sample->process_count = procs;
        }
    }

    return TI_OK;
}

int32_t ReadTopProcesses(ti_process_entry_t* out_list, int32_t capacity, int32_t* out_count) {
    if (!out_list || !out_count || capacity <= 0) return TI_ERR_INVALID_ARG;
    *out_count = 0;

    DIR* dir = opendir("/proc");
    if (!dir) return TI_ERR_UNAVAILABLE;

    const long pageSize = sysconf(_SC_PAGESIZE);
    std::vector<ti_process_entry_t> items;
    items.reserve(256);

    while (auto* ent = readdir(dir)) {
        char* endPtr = nullptr;
        long pid = std::strtol(ent->d_name, &endPtr, 10);
        if (!endPtr || *endPtr != '\0' || pid <= 0) continue;

        const std::string base = std::string("/proc/") + ent->d_name;
        const std::string comm = ReadTrimmed(base + "/comm");
        if (comm.empty()) continue;

        uint64_t rssPages = 0;
        {
            std::ifstream statm(base + "/statm");
            uint64_t size = 0;
            if (statm >> size >> rssPages) {
                ti_process_entry_t e{};
                e.pid = static_cast<uint32_t>(pid);
                e.working_set_bytes = rssPages * static_cast<uint64_t>(pageSize > 0 ? pageSize : 4096);
                CopyStr(e.name, sizeof(e.name), comm);
                items.push_back(e);
            }
        }
    }
    closedir(dir);

    std::partial_sort(
        items.begin(),
        items.begin() + std::min<size_t>(items.size(), static_cast<size_t>(capacity)),
        items.end(),
        [](const ti_process_entry_t& a, const ti_process_entry_t& b) {
            return a.working_set_bytes > b.working_set_bytes;
        });

    const int32_t count = static_cast<int32_t>(std::min<size_t>(items.size(), static_cast<size_t>(capacity)));
    for (int32_t i = 0; i < count; ++i) out_list[i] = items[static_cast<size_t>(i)];
    *out_count = count;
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
    (void)out_disks; (void)capacity;
    if (!out_count) return TI_ERR_INVALID_ARG;
    *out_count = 0;
    return TI_ERR_UNSUPPORTED;
}

int32_t ReadGpus(ti_gpu_sample_t* out_gpus, int32_t capacity, int32_t* out_count) {
    (void)out_gpus; (void)capacity;
    if (!out_count) return TI_ERR_INVALID_ARG;
    *out_count = 0;
    return TI_ERR_UNAVAILABLE;
}

int32_t SetNvidiaFanDuty(uint32_t, uint32_t, uint32_t) { return TI_ERR_UNSUPPORTED; }
int32_t SetNvidiaFanAuto(uint32_t, uint32_t) { return TI_ERR_UNSUPPORTED; }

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
    const char* value = "balanced";
    if (mode == TI_POWER_QUIET) {
        value = choices.find("quiet") != std::string::npos ? "quiet" : "low-power";
    } else if (mode == TI_POWER_PERFORMANCE) {
        value = "performance";
    }
    std::ofstream out("/sys/firmware/acpi/platform_profile");
    if (!out.is_open()) return TI_ERR_ACCESS;
    out << value;
    return out.good() ? TI_OK : TI_ERR_ACCESS;
}

} // namespace ti_internal
