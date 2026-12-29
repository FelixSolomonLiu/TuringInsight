// SPDX-License-Identifier: GPL-3.0-or-later
#include "turing_abi.h"

#include <algorithm>
#include <chrono>
#include <cmath>
#include <cstring>
#include <limits>
#include <mutex>
#include <unordered_map>
#include <vector>

#include <winsock2.h>
#include <ws2tcpip.h>
#include <windows.h>
#include <winternl.h>
#include <iphlpapi.h>
#include <netioapi.h>

namespace {

using NtQuerySystemInformationFn = NTSTATUS(NTAPI*)(SYSTEM_INFORMATION_CLASS, PVOID, ULONG, PULONG);

struct PrevCpu {
    bool valid = false;
    uint64_t idle = 0;
    uint64_t kernel = 0;
    uint64_t user = 0;
};

struct NetCounter {
    uint64_t rx = 0;
    uint64_t tx = 0;
};

std::mutex g_sysMutex;
PrevCpu g_prevCpu;
bool g_prevNetValid = false;
std::chrono::steady_clock::time_point g_prevNetAt{};
std::unordered_map<uint64_t, NetCounter> g_prevNetByLuid;

uint64_t FileTimeToU64(const FILETIME& ft) {
    return (static_cast<uint64_t>(ft.dwHighDateTime) << 32) | static_cast<uint64_t>(ft.dwLowDateTime);
}

void CopyUtf8Truncated(char* dst, size_t dst_size, const wchar_t* src, size_t src_chars) {
    if (!dst || dst_size == 0) return;
    dst[0] = '\0';
    if (!src || src_chars == 0) return;
    int written = WideCharToMultiByte(CP_UTF8, 0, src, static_cast<int>(src_chars),
                                      dst, static_cast<int>(dst_size - 1), nullptr, nullptr);
    if (written > 0) {
        dst[written] = '\0';
        return;
    }
    if (GetLastError() == ERROR_INSUFFICIENT_BUFFER) {
        // Retry with a bounded prefix that respects UTF-16 surrogate pairs.
        size_t chars = std::min(src_chars, dst_size - 1);
        while (chars > 0) {
            if (chars < src_chars && src[chars - 1] >= 0xD800 && src[chars - 1] <= 0xDBFF) {
                --chars;
            }
            written = WideCharToMultiByte(CP_UTF8, 0, src, static_cast<int>(chars),
                                          dst, static_cast<int>(dst_size - 1), nullptr, nullptr);
            if (written > 0) {
                dst[written] = '\0';
                return;
            }
            if (chars <= 1) break;
            chars /= 2;
        }
    }
}

struct HandleStats {
    uint32_t process_count = 0;
    uint32_t thread_count = 0;
    uint32_t handle_count = 0;
};

bool QueryProcessesBuffer(std::vector<uint8_t>& buffer) {
    static NtQuerySystemInformationFn fn = []() {
        HMODULE ntdll = GetModuleHandleW(L"ntdll.dll");
        return ntdll ? reinterpret_cast<NtQuerySystemInformationFn>(GetProcAddress(ntdll, "NtQuerySystemInformation")) : nullptr;
    }();
    if (!fn) return false;

    if (buffer.size() < 256 * 1024) buffer.resize(256 * 1024);
    for (int attempt = 0; attempt < 6; ++attempt) {
        ULONG needed = 0;
        NTSTATUS st = fn(SystemProcessInformation, buffer.data(), static_cast<ULONG>(buffer.size()), &needed);
        if (st == 0) return true;
        if (static_cast<uint32_t>(st) == 0xC0000004u) { // STATUS_INFO_LENGTH_MISMATCH
            const size_t next = std::max(buffer.size() * 2, static_cast<size_t>(needed) + 64 * 1024);
            buffer.resize(std::min<size_t>(next, 64u * 1024u * 1024u));
            continue;
        }
        return false;
    }
    return false;
}

} // namespace

namespace ti_internal {

int32_t ReadSystem(ti_system_sample_t* out_sample) {
    if (!out_sample) return TI_ERR_INVALID_ARG;
    std::memset(out_sample, 0, sizeof(*out_sample));
    out_sample->cpu_usage_pct = std::numeric_limits<double>::quiet_NaN();

    std::lock_guard<std::mutex> lock(g_sysMutex);

    // 1. CPU usage via GetSystemTimes delta
    FILETIME idleFt{}, kernelFt{}, userFt{};
    if (GetSystemTimes(&idleFt, &kernelFt, &userFt)) {
        const uint64_t idle = FileTimeToU64(idleFt);
        const uint64_t kernel = FileTimeToU64(kernelFt);
        const uint64_t user = FileTimeToU64(userFt);
        if (g_prevCpu.valid) {
            const uint64_t dIdle = idle >= g_prevCpu.idle ? (idle - g_prevCpu.idle) : 0;
            const uint64_t dKernel = kernel >= g_prevCpu.kernel ? (kernel - g_prevCpu.kernel) : 0;
            const uint64_t dUser = user >= g_prevCpu.user ? (user - g_prevCpu.user) : 0;
            const uint64_t dTotal = dKernel + dUser;
            if (dTotal > 0) {
                const double busy = static_cast<double>(dTotal >= dIdle ? dTotal - dIdle : 0);
                out_sample->cpu_usage_pct = std::clamp((busy / static_cast<double>(dTotal)) * 100.0, 0.0, 100.0);
            }
        }
        g_prevCpu = { true, idle, kernel, user };
    }

    // 2. Physical & commit memory via GlobalMemoryStatusEx
    MEMORYSTATUSEX mem{};
    mem.dwLength = sizeof(mem);
    if (GlobalMemoryStatusEx(&mem)) {
        out_sample->mem_total_bytes = mem.ullTotalPhys;
        out_sample->mem_available_bytes = mem.ullAvailPhys;
        out_sample->mem_used_bytes = mem.ullTotalPhys >= mem.ullAvailPhys ? (mem.ullTotalPhys - mem.ullAvailPhys) : 0;
        out_sample->commit_limit_bytes = mem.ullTotalPageFile;
        out_sample->commit_total_bytes = mem.ullTotalPageFile >= mem.ullAvailPageFile ? (mem.ullTotalPageFile - mem.ullAvailPageFile) : 0;
    }

    // 3. OS uptime
    out_sample->uptime_seconds = GetTickCount64() / 1000ull;

    // 4. Process / thread / handle totals via NtQuerySystemInformation
    thread_local std::vector<uint8_t> procBuf;
    if (QueryProcessesBuffer(procBuf)) {
        HandleStats stats{};
        size_t offset = 0;
        while (offset + sizeof(SYSTEM_PROCESS_INFORMATION) <= procBuf.size()) {
            const auto* spi = reinterpret_cast<const SYSTEM_PROCESS_INFORMATION*>(procBuf.data() + offset);
            stats.process_count++;
            stats.thread_count += spi->NumberOfThreads;
            stats.handle_count += spi->HandleCount;
            if (spi->NextEntryOffset == 0) break;
            offset += spi->NextEntryOffset;
        }
        out_sample->process_count = stats.process_count;
        out_sample->thread_count = stats.thread_count;
        out_sample->handle_count = stats.handle_count;
    }

    // 5. Active non-loopback network throughput via per-InterfaceLuid delta
    // (eliminates GB/s spikes when VPN/Wi-Fi connects or zero drops when one NIC disconnects).
    PMIB_IF_TABLE2 table = nullptr;
    if (GetIfTable2(&table) == NO_ERROR && table != nullptr) {
        std::unordered_map<uint64_t, NetCounter> currentNet;
        currentNet.reserve(table->NumEntries);
        for (ULONG i = 0; i < table->NumEntries; ++i) {
            const auto& row = table->Table[i];
            if (row.Type == IF_TYPE_SOFTWARE_LOOPBACK) continue;
            if (row.OperStatus != IfOperStatusUp) continue;
            if (row.InterfaceAndOperStatusFlags.FilterInterface) continue;
            currentNet[row.InterfaceLuid.Value] = { row.InOctets, row.OutOctets };
        }
        FreeMibTable(table);

        const auto now = std::chrono::steady_clock::now();
        if (g_prevNetValid) {
            const double dt = std::chrono::duration<double>(now - g_prevNetAt).count();
            if (dt > 0.05) {
                uint64_t dRx = 0, dTx = 0;
                for (const auto& [luid, cur] : currentNet) {
                    const auto it = g_prevNetByLuid.find(luid);
                    if (it == g_prevNetByLuid.end()) continue; // Ignore brand-new NIC's lifetime counter
                    if (cur.rx >= it->second.rx) dRx += (cur.rx - it->second.rx);
                    if (cur.tx >= it->second.tx) dTx += (cur.tx - it->second.tx);
                }
                out_sample->net_rx_bytes_per_sec = static_cast<double>(dRx) / dt;
                out_sample->net_tx_bytes_per_sec = static_cast<double>(dTx) / dt;
            }
        }
        g_prevNetByLuid = std::move(currentNet);
        g_prevNetAt = now;
        g_prevNetValid = true;
    }

    return TI_OK;
}

int32_t ReadTopProcessesEx(ti_process_entry_t* out_list, int32_t capacity, int32_t sort_mode, int32_t* out_count) {
    if (!out_list || !out_count || capacity <= 0) return TI_ERR_INVALID_ARG;
    *out_count = 0;

    thread_local std::vector<uint8_t> procBuf;
    if (!QueryProcessesBuffer(procBuf)) return TI_ERR_UNAVAILABLE;

    std::vector<ti_process_entry_t> entries;
    entries.reserve(256);

    size_t offset = 0;
    while (offset + sizeof(SYSTEM_PROCESS_INFORMATION) <= procBuf.size()) {
        const auto* spi = reinterpret_cast<const SYSTEM_PROCESS_INFORMATION*>(procBuf.data() + offset);
        const auto pid = static_cast<uint32_t>(reinterpret_cast<uintptr_t>(spi->UniqueProcessId));
        if (pid != 0) {
            ti_process_entry_t e{};
            e.pid = pid;
            e.parent_pid = static_cast<uint32_t>(reinterpret_cast<uintptr_t>(spi->Reserved2));
            e.thread_count = spi->NumberOfThreads;
            e.handle_count = spi->HandleCount;
            e.working_set_bytes = static_cast<uint64_t>(spi->WorkingSetSize);
            e.private_bytes = static_cast<uint64_t>(spi->PrivatePageCount);
            LARGE_INTEGER userTime{}, kernelTime{};
            std::memcpy(&userTime, spi->Reserved1 + 32, sizeof(userTime));
            std::memcpy(&kernelTime, spi->Reserved1 + 40, sizeof(kernelTime));
            e.cpu_time_100ns = static_cast<uint64_t>(kernelTime.QuadPart + userTime.QuadPart);
            e.io_read_bytes = spi->Reserved7[3].QuadPart >= 0 ? static_cast<uint64_t>(spi->Reserved7[3].QuadPart) : 0ull;
            e.io_write_bytes = spi->Reserved7[4].QuadPart >= 0 ? static_cast<uint64_t>(spi->Reserved7[4].QuadPart) : 0ull;
            if (spi->ImageName.Buffer && spi->ImageName.Length > 0) {
                CopyUtf8Truncated(e.name, sizeof(e.name), spi->ImageName.Buffer, spi->ImageName.Length / sizeof(wchar_t));
            } else {
                std::strncpy(e.name, "System", sizeof(e.name) - 1);
            }
            entries.push_back(e);
        }
        if (spi->NextEntryOffset == 0) break;
        offset += spi->NextEntryOffset;
    }

    auto metricOf = [sort_mode](const ti_process_entry_t& e) -> uint64_t {
        switch (sort_mode) {
            case TI_PROC_SORT_PRIVATE_BYTES: return e.private_bytes;
            case TI_PROC_SORT_CPU_TIME:      return e.cpu_time_100ns;
            case TI_PROC_SORT_IO_BYTES:      return e.io_read_bytes + e.io_write_bytes;
            default:                         return e.working_set_bytes;
        }
    };

    const size_t limit = std::min<size_t>(entries.size(), static_cast<size_t>(capacity));
    std::partial_sort(
        entries.begin(),
        entries.begin() + static_cast<std::ptrdiff_t>(limit),
        entries.end(),
        [&metricOf](const ti_process_entry_t& a, const ti_process_entry_t& b) {
            return metricOf(a) > metricOf(b);
        });

    for (size_t i = 0; i < limit; ++i) {
        out_list[i] = entries[i];
    }
    *out_count = static_cast<int32_t>(limit);
    return TI_OK;
}

int32_t ReadTopProcesses(ti_process_entry_t* out_list, int32_t capacity, int32_t* out_count) {
    return ReadTopProcessesEx(out_list, capacity, TI_PROC_SORT_WORKING_SET, out_count);
}

} // namespace ti_internal
