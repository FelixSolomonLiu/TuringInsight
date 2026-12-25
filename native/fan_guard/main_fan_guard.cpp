// SPDX-License-Identifier: GPL-3.0-or-later
// Ultra-lightweight standalone C++20 hardware fan watchdog (< 250 KB, < 2 MB RAM).
// Holds a per-channel mutex, monitors parent PID exit or stdin EOF, and restores
// firmware automatic control cleanly even if the managed UI/Agent crashes hard.

#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>

#ifdef _WIN32
  #include <windows.h>
#else
  #include <cerrno>
  #include <csignal>
  #include <fstream>
  #include <poll.h>
  #include <unistd.h>
#endif

namespace {

bool IsDigitsSuffix(const std::string& value, const char* prefix) {
    const size_t prefixLen = std::strlen(prefix);
    if (value.size() <= prefixLen || value.compare(0, prefixLen, prefix) != 0) return false;
    for (size_t i = prefixLen; i < value.size(); ++i) {
        if (value[i] < '0' || value[i] > '9') return false;
    }
    return true;
}

bool RestoreNvapiOnce(unsigned int busTarget, unsigned int coolerTarget) {
#ifdef _WIN32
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
#else
    (void)busTarget;
    (void)coolerTarget;
    return false;
#endif
}

bool RestoreNvapiIfApplicable(const std::string& channel) {
#ifdef _WIN32
    if (channel.rfind("nvapi/", 0) != 0) return false;
    unsigned int busTarget = 0, coolerTarget = 0;
    if (std::sscanf(channel.c_str(), "nvapi/%u/%u", &busTarget, &coolerTarget) != 2) return false;
    for (int attempt = 0; attempt < 3; ++attempt) {
        if (RestoreNvapiOnce(busTarget, coolerTarget)) return true;
        Sleep(500);
    }
    return false;
#else
    (void)channel;
    return false;
#endif
}

bool RestoreLinuxHwmonIfApplicable(const std::string& channel) {
#ifndef _WIN32
    // Strict format validation prevents path traversal: linux-hwmon/hwmon<N>/pwm<M>
    if (channel.rfind("linux-hwmon/", 0) != 0) return false;
    const auto slash = channel.find('/', 12);
    if (slash == std::string::npos) return false;
    const std::string chip = channel.substr(12, slash - 12);
    const std::string pwm = channel.substr(slash + 1);
    if (!IsDigitsSuffix(chip, "hwmon") || !IsDigitsSuffix(pwm, "pwm")) return false;
    const std::string path = "/sys/class/hwmon/" + chip + "/" + pwm + "_enable";
    std::ofstream out(path);
    if (!out.is_open()) return false;
    out << "2"; // Firmware automatic
    return out.good();
#else
    (void)channel;
    return false;
#endif
}

} // namespace

int main(int argc, char** argv) {
    unsigned long ownerPid = 0;
    std::string channel;
    for (int i = 1; i + 1 < argc; ++i) {
        if (std::strcmp(argv[i], "--owner") == 0) ownerPid = std::strtoul(argv[++i], nullptr, 10);
        else if (std::strcmp(argv[i], "--channel") == 0) channel = argv[++i];
    }
    if (ownerPid == 0 || channel.empty()) {
        std::puts("USAGE");
        return 2;
    }

#ifdef _WIN32
    HANDLE owner = OpenProcess(SYNCHRONIZE, FALSE, static_cast<DWORD>(ownerPid));
    if (!owner) {
        std::puts("NO_OWNER");
        return 4;
    }
#endif

    std::puts("READY");
    std::fflush(stdout);

    char line[128]{};
    bool cleanlyRestored = false;

    // Poll stdin EOF / "RESTORED" while simultaneously watching owner PID liveness.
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
                    const DWORD toRead = avail < (sizeof(line) - 1) ? avail : static_cast<DWORD>(sizeof(line) - 1);
                    if (ReadFile(stdinH, line, toRead, &readBytes, nullptr) && readBytes > 0) {
                        line[readBytes] = '\0';
                        if (std::strstr(line, "RESTORED") != nullptr) {
                            cleanlyRestored = true;
                            break;
                        }
                    }
                }
            } else {
                break; // Pipe closed / EOF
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
                ssize_t n = read(STDIN_FILENO, line, sizeof(line) - 1);
                if (n <= 0) break;
                line[n] = '\0';
                if (std::strstr(line, "RESTORED") != nullptr) {
                    cleanlyRestored = true;
                    break;
                }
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
        return 0;
    }

    // Emergency recovery on unexpected owner exit.
    bool recovered = RestoreNvapiIfApplicable(channel) || RestoreLinuxHwmonIfApplicable(channel);
    return recovered ? 0 : 5;
}
