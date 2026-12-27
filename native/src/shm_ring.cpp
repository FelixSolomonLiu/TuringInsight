// SPDX-License-Identifier: GPL-3.0-or-later
#include "turing_abi.h"

#include <atomic>
#include <cstring>
#include <mutex>

#ifdef _WIN32
  #include <windows.h>
#else
  #include <fcntl.h>
  #include <sys/file.h>
  #include <sys/mman.h>
  #include <sys/stat.h>
  #include <unistd.h>
#endif

namespace {

#ifdef _WIN32
constexpr const wchar_t* kShmName = L"Local\\TuringInsight.Ring.v3";
constexpr const wchar_t* kShmLockName = L"Local\\TuringInsight.Ring.v3.WriteLock";
HANDLE g_mapHandle = nullptr;
HANDLE g_writeMutex = nullptr;
bool g_writable = false;
#else
constexpr const char* kShmName = "/turing_insight_ring_v3";
int g_shmFd = -1;
bool g_writable = false;
#endif

ti_shm_ring_t* g_ring = nullptr;
std::mutex g_shmMutex;

struct CrossProcessWriteGuard {
    bool locked = false;
    CrossProcessWriteGuard() {
#ifdef _WIN32
        if (!g_writeMutex) {
            g_writeMutex = CreateMutexW(nullptr, FALSE, kShmLockName);
        }
        if (g_writeMutex) {
            const DWORD rc = WaitForSingleObject(g_writeMutex, 500);
            locked = (rc == WAIT_OBJECT_0 || rc == WAIT_ABANDONED);
        }
#else
        if (g_shmFd >= 0) {
            locked = (flock(g_shmFd, LOCK_EX) == 0);
        }
#endif
    }
    ~CrossProcessWriteGuard() {
        if (!locked) return;
#ifdef _WIN32
        if (g_writeMutex) ReleaseMutex(g_writeMutex);
#else
        if (g_shmFd >= 0) flock(g_shmFd, LOCK_UN);
#endif
    }
};

bool EnsureMapped(bool need_write) {
    if (g_ring != nullptr && (!need_write || g_writable)) {
        return true;
    }

#ifdef _WIN32
    const DWORD size = static_cast<DWORD>(sizeof(ti_shm_ring_t));
    const DWORD mapAccess = need_write ? FILE_MAP_ALL_ACCESS : FILE_MAP_READ;
    HANDLE h = OpenFileMappingW(mapAccess, FALSE, kShmName);
    bool created = false;
    if (!h && need_write) {
        h = CreateFileMappingW(INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, size, kShmName);
        created = (h != nullptr && GetLastError() != ERROR_ALREADY_EXISTS);
    }
    if (!h) {
        return false;
    }
    void* view = MapViewOfFile(h, mapAccess, 0, 0, size);
    if (!view) {
        CloseHandle(h);
        return false;
    }
    if (g_ring != nullptr) {
        UnmapViewOfFile(g_ring);
        if (g_mapHandle) CloseHandle(g_mapHandle);
    }
    g_mapHandle = h;
    g_ring = static_cast<ti_shm_ring_t*>(view);
    g_writable = need_write;
#else
    const int flags = need_write ? (O_CREAT | O_RDWR) : O_RDONLY;
    bool created = false;
    int fd = need_write ? shm_open(kShmName, O_CREAT | O_EXCL | O_RDWR, 0600) : -1;
    if (fd >= 0) {
        created = true;
    } else {
        fd = shm_open(kShmName, flags, 0600);
    }
    if (fd < 0) {
        return false;
    }
    struct stat st{};
    if (fstat(fd, &st) != 0) {
        close(fd);
        return false;
    }
    const off_t minSize = static_cast<off_t>(sizeof(ti_shm_ring_t));
    if (st.st_size < minSize) {
        if (!need_write) {
            close(fd);
            return false;
        }
        if (flock(fd, LOCK_EX) == 0) {
            struct stat st2{};
            const bool stillSmall = (fstat(fd, &st2) == 0 && st2.st_size < minSize);
            const bool ok = !stillSmall || (ftruncate(fd, minSize) == 0);
            flock(fd, LOCK_UN);
            if (!ok) {
                close(fd);
                return false;
            }
        } else {
            close(fd);
            return false;
        }
    }
    void* view = mmap(nullptr, sizeof(ti_shm_ring_t), need_write ? (PROT_READ | PROT_WRITE) : PROT_READ, MAP_SHARED, fd, 0);
    if (view == MAP_FAILED) {
        close(fd);
        return false;
    }
    if (g_ring != nullptr) {
        munmap(g_ring, sizeof(ti_shm_ring_t));
        if (g_shmFd >= 0) close(g_shmFd);
    }
    g_shmFd = fd;
    g_ring = static_cast<ti_shm_ring_t*>(view);
    g_writable = need_write;
#endif

    if (need_write && (created || g_ring->magic != TI_SHM_MAGIC || g_ring->version != TI_ABI_VERSION)) {
        CrossProcessWriteGuard writeLock;
        if (writeLock.locked && (created || g_ring->magic != TI_SHM_MAGIC || g_ring->version != TI_ABI_VERSION)) {
            std::atomic_ref<uint64_t> seq(g_ring->seqlock);
            const uint64_t cur = seq.load(std::memory_order_relaxed);
            seq.store(cur | 1ull, std::memory_order_release);
            std::atomic_thread_fence(std::memory_order_acq_rel);
            g_ring->write_index = 0;
            g_ring->capacity = TI_RING_CAPACITY;
            g_ring->version = TI_ABI_VERSION;
            g_ring->magic = TI_SHM_MAGIC;
            std::atomic_thread_fence(std::memory_order_release);
            seq.store((cur & ~1ull) + 2ull, std::memory_order_release);
        }
    }
    return true;
}

} // namespace

namespace ti_internal {

int32_t ShmPublish(const ti_shm_snapshot_t* snapshot) {
    if (!snapshot) return TI_ERR_INVALID_ARG;
    std::lock_guard<std::mutex> lock(g_shmMutex);
    if (!EnsureMapped(true)) return TI_ERR_UNAVAILABLE;

    CrossProcessWriteGuard writeLock;
    if (!writeLock.locked) return TI_ERR_UNAVAILABLE;

    std::atomic_ref<uint64_t> seq(g_ring->seqlock);
    // Odd seqlock marks writer active so concurrent cross-process readers retry instead of tearing.
    const uint64_t s = seq.load(std::memory_order_relaxed);
    seq.store(s | 1ull, std::memory_order_release);
    std::atomic_thread_fence(std::memory_order_acq_rel);

    g_ring->latest = *snapshot;
    g_ring->latest.magic = TI_SHM_MAGIC;
    g_ring->latest.version = TI_ABI_VERSION;

    const uint32_t idx = g_ring->write_index % TI_RING_CAPACITY;
    ti_ring_point_t pt{};
    pt.timestamp_utc_ms = snapshot->timestamp_utc_ms;
    pt.cpu_pct = static_cast<float>(snapshot->sys.cpu_usage_pct);
    pt.gpu_pct = static_cast<float>(snapshot->gpu.util_pct);
    pt.mem_pct = snapshot->sys.mem_total_bytes > 0
        ? static_cast<float>((static_cast<double>(snapshot->sys.mem_used_bytes) /
                              static_cast<double>(snapshot->sys.mem_total_bytes)) * 100.0)
        : 0.0f;
    pt.disk_pct = snapshot->disk_pct;
    pt.cpu_temp_c = snapshot->cpu_temp_c;
    pt.gpu_temp_c = static_cast<float>(snapshot->gpu.temp_c);
    g_ring->points[idx] = pt;
    g_ring->write_index = g_ring->write_index + 1u;

    std::atomic_thread_fence(std::memory_order_release);
    seq.store((s & ~1ull) + 2ull, std::memory_order_release);
    return TI_OK;
}

int32_t ShmReadLatest(ti_shm_snapshot_t* out_snapshot) {
    if (!out_snapshot) return TI_ERR_INVALID_ARG;
    std::lock_guard<std::mutex> lock(g_shmMutex);
    if (!EnsureMapped(false)) return TI_ERR_UNAVAILABLE;

    std::atomic_ref<uint64_t> seq(g_ring->seqlock);
    for (int attempt = 0; attempt < 8; ++attempt) {
        const uint64_t s1 = seq.load(std::memory_order_acquire);
        if (s1 & 1ull) continue;
        if (g_ring->magic != TI_SHM_MAGIC || g_ring->version != TI_ABI_VERSION) return TI_ERR_UNAVAILABLE;
        ti_shm_snapshot_t copy = g_ring->latest;
        std::atomic_thread_fence(std::memory_order_acquire);
        const uint64_t s2 = seq.load(std::memory_order_acquire);
        if (s1 == s2) {
            *out_snapshot = copy;
            return TI_OK;
        }
    }
    return TI_ERR_UNAVAILABLE;
}

int32_t ShmReadRing(ti_ring_point_t* out_points, int32_t capacity, int32_t* out_count) {
    if (!out_points || !out_count || capacity <= 0) return TI_ERR_INVALID_ARG;
    std::lock_guard<std::mutex> lock(g_shmMutex);
    if (!EnsureMapped(false)) return TI_ERR_UNAVAILABLE;

    std::atomic_ref<uint64_t> seq(g_ring->seqlock);
    for (int attempt = 0; attempt < 8; ++attempt) {
        const uint64_t s1 = seq.load(std::memory_order_acquire);
        if (s1 & 1ull) continue;
        if (g_ring->magic != TI_SHM_MAGIC || g_ring->version != TI_ABI_VERSION) return TI_ERR_UNAVAILABLE;
        const uint32_t total = g_ring->write_index;
        const uint32_t available = total < TI_RING_CAPACITY ? total : TI_RING_CAPACITY;
        const uint32_t to_copy = available < static_cast<uint32_t>(capacity) ? available : static_cast<uint32_t>(capacity);
        const uint32_t start = total - to_copy;
        for (uint32_t i = 0; i < to_copy; ++i) {
            out_points[i] = g_ring->points[(start + i) % TI_RING_CAPACITY];
        }
        std::atomic_thread_fence(std::memory_order_acquire);
        if (s1 == seq.load(std::memory_order_acquire)) {
            *out_count = static_cast<int32_t>(to_copy);
            return TI_OK;
        }
    }
    return TI_ERR_UNAVAILABLE;
}

} // namespace ti_internal
