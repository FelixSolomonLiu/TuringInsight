// SPDX-License-Identifier: GPL-3.0-or-later
// Ultra-lightweight standalone C++20 hardware fan watchdog (< 250 KB, < 2 MB RAM).
// Monitors parent PID exit or stdin EOF, and restores firmware automatic control cleanly
// across NVIDIA NVAPI, AMD ADLX/ADL2, Intel IGCL, Windows power schemes, Lenovo/ASUS OEM,
// and Linux hwmon / ACPI platform_profile even if the managed UI/Agent crashes hard.

#include "turing_abi.h"

#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <limits>
#include <string>

#ifdef _WIN32
  #include <windows.h>
  #include <powrprof.h>
  #include <tlhelp32.h>
#else
  #include <cerrno>
  #include <csignal>
  #include <fcntl.h>
  #include <fstream>
  #include <poll.h>
  #include <sys/file.h>
  #include <unistd.h>
#endif

namespace {

#ifndef _WIN32
bool IsDigitsSuffix(const std::string& value, const char* prefix) {
    const size_t prefixLen = std::strlen(prefix);
    if (value.size() <= prefixLen || value.compare(0, prefixLen, prefix) != 0) return false;
    for (size_t i = prefixLen; i < value.size(); ++i) {
        if (value[i] < '0' || value[i] > '9') return false;
    }
    return true;
}
#endif

#ifdef _WIN32
HMODULE LoadSiblingNativeDll() {
    wchar_t exePath[MAX_PATH]{};
    const DWORD n = GetModuleFileNameW(nullptr, exePath, MAX_PATH);
    if (n == 0 || n >= MAX_PATH) return nullptr;
    std::wstring dir(exePath, n);
    const size_t slash = dir.find_last_of(L"\\/");
    const std::wstring dll = (slash == std::wstring::npos ? L"turing_native.dll" : dir.substr(0, slash + 1) + L"turing_native.dll");
    return LoadLibraryExW(dll.c_str(), nullptr, LOAD_WITH_ALTERED_SEARCH_PATH);
}

bool ParseGuidString(const std::string& s, GUID& outGuid) {
    unsigned int d1 = 0, d2 = 0, d3 = 0, b0 = 0, b1 = 0, b2 = 0, b3 = 0, b4 = 0, b5 = 0, b6 = 0, b7 = 0;
    const char* p = s.c_str();
    if (*p == '{') ++p;
    if (std::sscanf(p, "%8x-%4x-%4x-%2x%2x-%2x%2x%2x%2x%2x%2x",
                    &d1, &d2, &d3, &b0, &b1, &b2, &b3, &b4, &b5, &b6, &b7) != 11) {
        return false;
    }
    outGuid.Data1 = d1;
    outGuid.Data2 = static_cast<unsigned short>(d2);
    outGuid.Data3 = static_cast<unsigned short>(d3);
    outGuid.Data4[0] = static_cast<unsigned char>(b0);
    outGuid.Data4[1] = static_cast<unsigned char>(b1);
    outGuid.Data4[2] = static_cast<unsigned char>(b2);
    outGuid.Data4[3] = static_cast<unsigned char>(b3);
    outGuid.Data4[4] = static_cast<unsigned char>(b4);
    outGuid.Data4[5] = static_cast<unsigned char>(b5);
    outGuid.Data4[6] = static_cast<unsigned char>(b6);
    outGuid.Data4[7] = static_cast<unsigned char>(b7);
    return true;
}

bool RestoreNvapiOnce(unsigned int busTarget, unsigned int coolerTarget) {
    HMODULE lib = LoadLibraryExW(L"nvapi64.dll", nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (!lib) return false;
    using QueryFn = void*(__cdecl*)(unsigned int);
    using InitFn = int(__cdecl*)();
    using EnumFn = int(__cdecl*)(void**, int*);
    using BusFn = int(__cdecl*)(void*, unsigned int*);
    using BufFn = int(__cdecl*)(void*, void*);

    auto query = reinterpret_cast<QueryFn>(GetProcAddress(lib, "nvapi_QueryInterface"));
    if (!query) { FreeLibrary(lib); return false; }
    auto init = reinterpret_cast<InitFn>(query(0x0150E828u));
    auto enumGpus = reinterpret_cast<EnumFn>(query(0xE5AC921Fu));
    auto readBus = reinterpret_cast<BusFn>(query(0x1BE0B8E5u));
    auto getCtrl = reinterpret_cast<BufFn>(query(0x814B209Fu));
    auto setCtrl = reinterpret_cast<BufFn>(query(0xA58971A5u));
    if (!init || !enumGpus || !readBus || !getCtrl || !setCtrl || init() != 0) {
        FreeLibrary(lib);
        return false;
    }

    bool ok = false;
    void* handles[64]{};
    int count = 0;
    if (enumGpus(handles, &count) == 0) {
        for (int i = 0; i < count && i < 64; ++i) {
            unsigned int bus = 0;
            if (readBus(handles[i], &bus) != 0 || bus != busTarget) continue;
            unsigned char buf[1452]{};
            unsigned int ver = 1452u | (1u << 16);
            std::memcpy(buf, &ver, 4);
            if (getCtrl(handles[i], buf) != 0) break;
            int n = 0;
            std::memcpy(&n, buf + 8, 4);
            for (int c = 0; c < n && c < 32; ++c) {
                unsigned int cid = 0;
                const size_t off = 44 + static_cast<size_t>(c) * 44;
                std::memcpy(&cid, buf + off, 4);
                if (cid == coolerTarget) {
                    unsigned int zero = 0;
                    std::memcpy(buf + off + 4, &zero, 4);
                    std::memcpy(buf + off + 8, &zero, 4);
                    ok = setCtrl(handles[i], buf) == 0;
                    break;
                }
            }
            break;
        }
    }
    FreeLibrary(lib);
    return ok;
}

bool HasConflictingFanControllerWin32() {
    HANDLE snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    if (snap == INVALID_HANDLE_VALUE) return false;
    PROCESSENTRY32W pe{};
    pe.dwSize = sizeof(pe);
    bool conflict = false;
    if (Process32FirstW(snap, &pe)) {
        do {
            if (_wcsicmp(pe.szExeFile, L"FanControl.exe") == 0 ||
                _wcsicmp(pe.szExeFile, L"MSIAfterburner.exe") == 0 ||
                _wcsicmp(pe.szExeFile, L"SIV.exe") == 0) {
                conflict = true;
                break;
            }
        } while (Process32NextW(snap, &pe));
    }
    CloseHandle(snap);
    return conflict;
}

bool IsProfileChannel(const std::string& channel) {
    return channel.rfind("os-power/", 0) == 0 ||
           channel.rfind("os-acpi/", 0) == 0 ||
           channel.rfind("oem/", 0) == 0;
}

std::wstring Utf8ToWideLocal(const std::string& s) {
    if (s.empty()) return {};
    const int n = MultiByteToWideChar(CP_UTF8, 0, s.c_str(), -1, nullptr, 0);
    if (n <= 1) return {};
    std::wstring out(static_cast<size_t>(n - 1), L'\0');
    MultiByteToWideChar(CP_UTF8, 0, s.c_str(), -1, out.data(), n);
    return out;
}

bool RestoreWindowsChannel(const std::string& channel, const std::string& restoreArg) {
    // 1. NVIDIA NVAPI: nvapi/<bus>/<cooler>
    if (channel.rfind("nvapi/", 0) == 0) {
        unsigned int busTarget = 0, coolerTarget = 0;
        if (std::sscanf(channel.c_str(), "nvapi/%u/%u", &busTarget, &coolerTarget) != 2) return false;
        for (int attempt = 0; attempt < 3; ++attempt) {
            if (RestoreNvapiOnce(busTarget, coolerTarget)) return true;
            Sleep(350);
        }
        return false;
    }

    // 2a. AMD ADLX: adlx/<uid>/0 (never cross-fallback to ADL2 bus ID space)
    if (channel.rfind("adlx/", 0) == 0) {
        unsigned int uid = 0;
        if (std::sscanf(channel.c_str() + 5, "%u", &uid) != 1) return false;
        HMODULE nat = LoadSiblingNativeDll();
        if (!nat) return false;
        using SetAmdAutoFn = int32_t(__cdecl*)(uint32_t);
        auto fn = reinterpret_cast<SetAmdAutoFn>(GetProcAddress(nat, "ti_set_amd_fan_auto"));
        bool ok = false;
        if (fn) {
            for (int attempt = 0; attempt < 3 && !ok; ++attempt) {
                ok = (fn(uid) == TI_OK);
                if (!ok) Sleep(350);
            }
        }
        FreeLibrary(nat);
        return ok;
    }

    // 2b. AMD ADL2: adl2/<bus> or amd-adl/<bus>/0 (explicitly route to ADL2 export)
    if (channel.rfind("adl2/", 0) == 0 || channel.rfind("amd-adl/", 0) == 0) {
        unsigned int bus = 0;
        const size_t prefixLen = channel.rfind("amd-adl/", 0) == 0 ? 8u : 5u;
        if (std::sscanf(channel.c_str() + prefixLen, "%u", &bus) != 1) return false;
        HMODULE nat = LoadSiblingNativeDll();
        if (!nat) return false;
        using SetAmdAutoFn = int32_t(__cdecl*)(uint32_t);
        auto fn = reinterpret_cast<SetAmdAutoFn>(GetProcAddress(nat, "ti_set_amd_fan_auto_adl2"));
        if (!fn) fn = reinterpret_cast<SetAmdAutoFn>(GetProcAddress(nat, "ti_set_amd_fan_auto"));
        bool ok = false;
        if (fn) {
            for (int attempt = 0; attempt < 3 && !ok; ++attempt) {
                ok = (fn(bus) == TI_OK);
                if (!ok) Sleep(350);
            }
        }
        FreeLibrary(nat);
        return ok;
    }

    // 3. Intel Arc IGCL: igcl/<bus>/<fan>
    if (channel.rfind("igcl/", 0) == 0) {
        unsigned int bus = 0, fan = 0;
        if (std::sscanf(channel.c_str(), "igcl/%u/%u", &bus, &fan) != 2) return false;
        HMODULE nat = LoadSiblingNativeDll();
        if (!nat) return false;
        using SetIntelAutoFn = int32_t(__cdecl*)(uint32_t, uint32_t);
        auto fn = reinterpret_cast<SetIntelAutoFn>(GetProcAddress(nat, "ti_set_intel_fan_auto"));
        bool ok = false;
        if (fn) {
            for (int attempt = 0; attempt < 3 && !ok; ++attempt) {
                ok = (fn(bus, fan) == TI_OK);
                if (!ok) Sleep(350);
            }
        }
        FreeLibrary(nat);
        return ok;
    }

    // 4. Windows OS Power & Thermal Mode: os-power/windows/scheme
    if (channel.rfind("os-power/windows", 0) == 0) {
        GUID targetGuid = { 0x381b4222, 0xf694, 0x41f0, { 0x96, 0x85, 0xff, 0x5b, 0xb2, 0x60, 0xdf, 0x2e } }; // Balanced
        if (!restoreArg.empty()) {
            (void)ParseGuidString(restoreArg, targetGuid);
        }
        return PowerSetActiveScheme(nullptr, &targetGuid) == ERROR_SUCCESS;
    }

    // 5. Lenovo OEM Thermal Mode: oem/lenovo*
    if (channel.rfind("oem/lenovo", 0) == 0) {
        int32_t targetMode = 2; // Lenovo Balanced = 2
        if (!restoreArg.empty()) {
            const long parsed = std::strtol(restoreArg.c_str(), nullptr, 10);
            if (parsed >= 1 && parsed <= 3) targetMode = static_cast<int32_t>(parsed);
        }
        HMODULE nat = LoadSiblingNativeDll();
        if (!nat) return false;
        using LenovoFn = int32_t(__cdecl*)(int32_t, int32_t*, int32_t*);
        auto fn = reinterpret_cast<LenovoFn>(GetProcAddress(nat, "ti_lenovo_smart_fan_mode"));
        int32_t cur = 0, sup = 0;
        const bool ok = fn && fn(targetMode, &cur, &sup) == TI_OK;
        FreeLibrary(nat);
        return ok;
    }

    return false;
}
#endif

#ifndef _WIN32
bool WriteSysfsValue(const std::string& path, const std::string& value) {
    std::ofstream out(path);
    if (!out.is_open()) return false;
    out << value;
    out.flush();
    out.close();
    return !out.fail();
}
#endif

bool RestoreLinuxChannel(const std::string& channel, const std::string& restoreArg) {
#ifndef _WIN32
    // 1. Linux hwmon PWM: linux-hwmon/hwmon<N>/pwm<M>
    if (channel.rfind("linux-hwmon/", 0) == 0) {
        const auto slash = channel.find('/', 12);
        if (slash == std::string::npos) return false;
        const std::string chip = channel.substr(12, slash - 12);
        const std::string pwm = channel.substr(slash + 1);
        if (!IsDigitsSuffix(chip, "hwmon") || !IsDigitsSuffix(pwm, "pwm")) return false;
        // Restore the exact original pwm*_enable mode (e.g. 5 for Nuvoton SmartFan IV), defaulting to 2 (auto).
        std::string target = "2";
        if (restoreArg.size() == 1 && restoreArg[0] >= '0' && restoreArg[0] <= '5') {
            target = restoreArg;
        }
        return WriteSysfsValue("/sys/class/hwmon/" + chip + "/" + pwm + "_enable", target);
    }

    // 2. Linux ACPI platform_profile: os-acpi/linux*, os-power/linux*, or linux-acpi/*
    if (channel.rfind("os-acpi/linux", 0) == 0 || channel.rfind("os-power/linux", 0) == 0 || channel.rfind("linux-acpi/", 0) == 0) {
        const std::string target = (!restoreArg.empty() && (restoreArg == "quiet" || restoreArg == "low-power" || restoreArg == "balanced" || restoreArg == "performance"))
            ? restoreArg : "balanced";
        return WriteSysfsValue("/sys/firmware/acpi/platform_profile", target);
    }

    // 3. Linux ASUS ROG/TUF throttle_thermal_policy: oem/asus*
    if (channel.rfind("oem/asus", 0) == 0) {
        return WriteSysfsValue("/sys/devices/platform/asus-nb-wmi/throttle_thermal_policy", "0");
    }

    return false;
#else
    (void)channel;
    (void)restoreArg;
    return false;
#endif
}

bool ParsePositiveOwnerPid(const char* text, uint64_t& outPid) {
    if (!text || text[0] == '\0' || text[0] == '-' || text[0] == '+') return false;
    errno = 0;
    char* endPtr = nullptr;
    const unsigned long long val = std::strtoull(text, &endPtr, 10);
    if (errno == ERANGE || endPtr == text || *endPtr != '\0' || val == 0) return false;
#ifdef _WIN32
    if (val > static_cast<unsigned long long>(std::numeric_limits<DWORD>::max())) return false;
#else
    if (val > static_cast<unsigned long long>(std::numeric_limits<int32_t>::max())) return false;
#endif
    outPid = static_cast<uint64_t>(val);
    return true;
}

} // namespace

int main(int argc, char** argv) {
    uint64_t ownerPid = 0;
    std::string channel;
    std::string restoreArg;
    std::string lockName;
    for (int i = 1; i + 1 < argc; ++i) {
        if (std::strcmp(argv[i], "--owner") == 0) {
            if (!ParsePositiveOwnerPid(argv[++i], ownerPid)) {
                std::puts("USAGE");
                return 2;
            }
        }
        else if (std::strcmp(argv[i], "--channel") == 0) channel = argv[++i];
        else if (std::strcmp(argv[i], "--restore-arg") == 0) restoreArg = argv[++i];
        else if (std::strcmp(argv[i], "--lock-name") == 0) lockName = argv[++i];
    }
    if (ownerPid == 0 || channel.empty()) {
        std::puts("USAGE");
        return 2;
    }

#ifdef _WIN32
    HANDLE leaseMutex = nullptr;
    if (!lockName.empty()) {
        const std::wstring wlock = Utf8ToWideLocal(lockName);
        if (!wlock.empty()) {
            leaseMutex = CreateMutexW(nullptr, TRUE, wlock.c_str());
            if (!leaseMutex || GetLastError() == ERROR_ALREADY_EXISTS) {
                if (leaseMutex) CloseHandle(leaseMutex);
                std::puts("BUSY");
                std::fflush(stdout);
                return 3;
            }
        }
    }
    if (!IsProfileChannel(channel) && HasConflictingFanControllerWin32()) {
        if (leaseMutex) { ReleaseMutex(leaseMutex); CloseHandle(leaseMutex); }
        std::puts("BUSY");
        std::fflush(stdout);
        return 3;
    }
    HANDLE owner = OpenProcess(SYNCHRONIZE, FALSE, static_cast<DWORD>(ownerPid));
    if (!owner) {
        if (leaseMutex) { ReleaseMutex(leaseMutex); CloseHandle(leaseMutex); }
        std::puts("NO_OWNER");
        return 4;
    }
#else
    int lockFd = -1;
    if (!lockName.empty()) {
        std::string safe;
        for (char ch : lockName) {
            safe.push_back((ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z') ||
                           (ch >= '0' && ch <= '9') || ch == '.' || ch == '-' || ch == '_' ? ch : '_');
        }
        const char* rt = std::getenv("XDG_RUNTIME_DIR");
        const std::string path = (rt && rt[0])
            ? std::string(rt) + "/" + safe + ".lock"
            : "/tmp/" + safe + ".lock";
        lockFd = open(path.c_str(), O_CREAT | O_RDWR, 0600);
        if (lockFd < 0 || flock(lockFd, LOCK_EX | LOCK_NB) != 0) {
            if (lockFd >= 0) close(lockFd);
            std::puts("BUSY");
            std::fflush(stdout);
            return 3;
        }
    }
#endif

    std::puts("READY");
    std::fflush(stdout);

    char chunk[128]{};
    std::string stdinAccum;
    bool cleanlyRestored = false;

    while (true) {
#ifdef _WIN32
        DWORD wait = WaitForSingleObject(owner, 250);
        if (wait == WAIT_OBJECT_0) break;
        DWORD avail = 0;
        HANDLE stdinH = GetStdHandle(STD_INPUT_HANDLE);
        if (GetFileType(stdinH) == FILE_TYPE_PIPE) {
            if (PeekNamedPipe(stdinH, nullptr, 0, nullptr, &avail, nullptr)) {
                if (avail > 0) {
                    DWORD readBytes = 0;
                    const DWORD toRead = avail < sizeof(chunk) ? avail : static_cast<DWORD>(sizeof(chunk));
                    if (ReadFile(stdinH, chunk, toRead, &readBytes, nullptr) && readBytes > 0) {
                        stdinAccum.append(chunk, readBytes);
                        if (stdinAccum.find("RESTORED") != std::string::npos) {
                            cleanlyRestored = true;
                            break;
                        }
                        if (stdinAccum.size() > 64) stdinAccum.erase(0, stdinAccum.size() - 32);
                    }
                }
            } else {
                break;
            }
        }
#else
        if (kill(static_cast<pid_t>(ownerPid), 0) != 0 && errno != EPERM) break;
        struct pollfd pfd{};
        pfd.fd = STDIN_FILENO;
        pfd.events = POLLIN | POLLHUP | POLLERR;
        int pr = poll(&pfd, 1, 250);
        if (pr > 0) {
            if (pfd.revents & POLLIN) {
                ssize_t n = read(STDIN_FILENO, chunk, sizeof(chunk));
                if (n < 0 && errno == EINTR) continue;
                if (n <= 0) break;
                stdinAccum.append(chunk, static_cast<size_t>(n));
                if (stdinAccum.find("RESTORED") != std::string::npos) {
                    cleanlyRestored = true;
                    break;
                }
                if (stdinAccum.size() > 64) stdinAccum.erase(0, stdinAccum.size() - 32);
            } else if (pfd.revents & (POLLHUP | POLLERR)) {
                break;
            }
        }
#endif
    }

#ifdef _WIN32
    CloseHandle(owner);
#endif

    if (cleanlyRestored) {
#ifdef _WIN32
        if (leaseMutex) { ReleaseMutex(leaseMutex); CloseHandle(leaseMutex); }
#else
        if (lockFd >= 0) close(lockFd);
#endif
        return 0;
    }

#ifdef _WIN32
    bool recovered = RestoreWindowsChannel(channel, restoreArg);
    if (leaseMutex) { ReleaseMutex(leaseMutex); CloseHandle(leaseMutex); }
#else
    bool recovered = RestoreLinuxChannel(channel, restoreArg);
    if (lockFd >= 0) close(lockFd);
#endif
    return recovered ? 0 : 5;
}
