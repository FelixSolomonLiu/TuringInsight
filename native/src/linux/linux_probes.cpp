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
    if (!out_disks || !out_count || capacity <= 0) return TI_ERR_INVALID_ARG;
    *out_count = 0;

    // Non-privileged sysfs discovery of NVMe/block devices and hwmon drive temperatures.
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

    DIR* drmDir = opendir("/sys/class/drm");
    if (!drmDir) return TI_ERR_UNAVAILABLE;

    int32_t count = 0;
    while (auto* ent = readdir(drmDir)) {
        if (count >= capacity) break;
        const std::string name = ent->d_name;
        if (name.rfind("card", 0) != 0 || name.find('-') != std::string::npos) continue;
        const std::string devDir = "/sys/class/drm/" + name + "/device";
        const std::string vendorHex = ReadTrimmed(devDir + "/vendor");
        if (vendorHex.empty()) continue;

        ti_gpu_sample_t g{};
        g.vendor_id = static_cast<uint32_t>(std::strtoul(vendorHex.c_str(), nullptr, 16));
        g.util_pct = std::numeric_limits<double>::quiet_NaN();
        g.temp_c = std::numeric_limits<double>::quiet_NaN();
        g.hotspot_c = std::numeric_limits<double>::quiet_NaN();
        g.power_w = std::numeric_limits<double>::quiet_NaN();
        g.power_limit_w = std::numeric_limits<double>::quiet_NaN();
        g.vram_used_mib = std::numeric_limits<double>::quiet_NaN();
        g.vram_total_mib = std::numeric_limits<double>::quiet_NaN();
        g.core_mhz = std::numeric_limits<double>::quiet_NaN();
        g.mem_mhz = std::numeric_limits<double>::quiet_NaN();
        g.fan_rpm = std::numeric_limits<double>::quiet_NaN();
        g.fan_duty_pct = std::numeric_limits<double>::quiet_NaN();
        g.voltage_v = std::numeric_limits<double>::quiet_NaN();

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
                const std::string p1 = ReadTrimmed(hp + "/power1_average");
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
    *out_count = count;
    return count > 0 ? TI_OK : TI_ERR_UNAVAILABLE;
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

int32_t WmiQueryJson(const char*, const char*, char*, int32_t, int32_t*) { return TI_ERR_UNSUPPORTED; }
int32_t WmiClassExists(const char*, const char*, int32_t*) { return TI_ERR_UNSUPPORTED; }
int32_t LenovoReadSensors(double*, double*, double*, double*, int32_t*) { return TI_ERR_UNSUPPORTED; }
int32_t LenovoSmartFanMode(int32_t, int32_t*, int32_t*) { return TI_ERR_UNSUPPORTED; }

} // namespace ti_internal
