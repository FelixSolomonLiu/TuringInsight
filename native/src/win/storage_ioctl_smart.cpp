// SPDX-License-Identifier: GPL-3.0-or-later
#include "turing_abi.h"

#include <climits>
#include <cstring>
#include <string>

#include <windows.h>
#include <winioctl.h>

namespace {

struct ScopedHandle {
    HANDLE h = INVALID_HANDLE_VALUE;
    ~ScopedHandle() { if (h != INVALID_HANDLE_VALUE && h != nullptr) CloseHandle(h); }
};

void CopyTrimmed(char* dst, size_t dst_size, const char* src, size_t max_len) {
    if (!dst || dst_size == 0) return;
    dst[0] = '\0';
    if (!src) return;
    std::string s(src, strnlen(src, max_len));
    while (!s.empty() && (s.back() == ' ' || s.back() == '\t')) s.pop_back();
    size_t start = 0;
    while (start < s.size() && (s[start] == ' ' || s[start] == '\t')) start++;
    if (start > 0) s.erase(0, start);
    const size_t n = s.size() < (dst_size - 1) ? s.size() : (dst_size - 1);
    std::memcpy(dst, s.data(), n);
    dst[n] = '\0';
}

bool TryReadNvmeHealth(HANDLE h, ti_disk_smart_t& disk) {
    alignas(8) uint8_t buf[sizeof(STORAGE_PROPERTY_QUERY) + sizeof(STORAGE_PROTOCOL_SPECIFIC_DATA) + 512]{};
    auto* query = reinterpret_cast<STORAGE_PROPERTY_QUERY*>(buf);
    auto* proto = reinterpret_cast<STORAGE_PROTOCOL_SPECIFIC_DATA*>(query->AdditionalParameters);
    query->PropertyId = StorageAdapterProtocolSpecificProperty;
    query->QueryType = PropertyStandardQuery;
    proto->ProtocolType = ProtocolTypeNvme;
    proto->DataType = NVMeDataTypeLogPage;
    proto->ProtocolDataRequestValue = 0x02; // NVME_LOG_PAGE_HEALTH_INFO
    proto->ProtocolDataRequestSubValue = 0;
    proto->ProtocolDataOffset = sizeof(STORAGE_PROTOCOL_SPECIFIC_DATA);
    proto->ProtocolDataLength = 512;

    DWORD bytesReturned = 0;
    if (!DeviceIoControl(h, IOCTL_STORAGE_QUERY_PROPERTY, buf, sizeof(buf), buf, sizeof(buf), &bytesReturned, nullptr) ||
        bytesReturned < sizeof(STORAGE_PROTOCOL_DATA_DESCRIPTOR)) {
        return false;
    }

    auto* outDesc = reinterpret_cast<STORAGE_PROTOCOL_DATA_DESCRIPTOR*>(buf);
    const size_t protoBase = static_cast<size_t>(reinterpret_cast<const uint8_t*>(&outDesc->ProtocolSpecificData) - buf);
    const size_t logOff = protoBase + outDesc->ProtocolSpecificData.ProtocolDataOffset;
    if (outDesc->ProtocolSpecificData.ProtocolDataOffset == 0 ||
        outDesc->ProtocolSpecificData.ProtocolDataLength < 144 ||
        logOff > bytesReturned || logOff > sizeof(buf) ||
        bytesReturned - logOff < 144 || sizeof(buf) - logOff < 144) {
        return false;
    }

    const uint8_t* log = buf + logOff;
    // Composite Temperature (bytes 1..2, Kelvin)
    const uint16_t tempK = static_cast<uint16_t>(log[1]) | (static_cast<uint16_t>(log[2]) << 8);
    if (tempK >= 233 && tempK <= 423) {
        disk.temp_celsius = static_cast<int32_t>(tempK) - 273;
    }
    // Percentage Used (byte 5) -> Health %
    if (log[5] <= 100) {
        disk.health_pct = 100 - static_cast<int32_t>(log[5]);
    }
    // Data Units Written (bytes 48..63, each unit = 512 * 1000 bytes ≈ 0.000512 GB)
    uint64_t duwLo = 0;
    std::memcpy(&duwLo, log + 48, sizeof(duwLo));
    disk.tbw_gb = (duwLo * 512ull) / (1000ull * 1000ull);
    // Power Cycles (bytes 112..127)
    uint64_t cyclesLo = 0;
    std::memcpy(&cyclesLo, log + 112, sizeof(cyclesLo));
    disk.power_cycles = cyclesLo;
    // Power On Hours (bytes 128..143)
    uint64_t pohLo = 0;
    std::memcpy(&pohLo, log + 128, sizeof(pohLo));
    disk.power_on_hours = pohLo;
    disk.is_nvme = 1;
    return true;
}

void QueryBasicDescriptor(HANDLE h, ti_disk_smart_t& disk) {
    STORAGE_PROPERTY_QUERY q{};
    q.PropertyId = StorageDeviceProperty;
    q.QueryType = PropertyStandardQuery;
    alignas(8) uint8_t buf[1024]{};
    DWORD returned = 0;
    if (!DeviceIoControl(h, IOCTL_STORAGE_QUERY_PROPERTY, &q, sizeof(q), buf, sizeof(buf), &returned, nullptr) ||
        returned < sizeof(STORAGE_DEVICE_DESCRIPTOR)) {
        return;
    }
    const auto* desc = reinterpret_cast<const STORAGE_DEVICE_DESCRIPTOR*>(buf);
    if (desc->ProductIdOffset > 0 && desc->ProductIdOffset < returned && desc->ProductIdOffset < sizeof(buf)) {
        CopyTrimmed(disk.model, sizeof(disk.model),
                    reinterpret_cast<const char*>(buf + desc->ProductIdOffset),
                    returned - desc->ProductIdOffset);
    }
    if (desc->BusType == BusTypeNvme) {
        disk.is_nvme = 1;
    }
}

bool TryReadAtaSmart(HANDLE h, uint32_t driveIdx, ti_disk_smart_t& disk) {
    // SENDCMDINPARAMS (32 bytes) + 512-byte sector output = SMART_RCV_DRIVE_DATA (0x0007C088)
    SENDCMDINPARAMS in{};
    in.cBufferSize = READ_ATTRIBUTE_BUFFER_SIZE;
    in.bDriveNumber = static_cast<BYTE>(driveIdx);
    in.irDriveRegs.bFeaturesReg = READ_ATTRIBUTES;
    in.irDriveRegs.bSectorCountReg = 1;
    in.irDriveRegs.bSectorNumberReg = 1;
    in.irDriveRegs.bCylLowReg = SMART_CYL_LOW;
    in.irDriveRegs.bCylHighReg = SMART_CYL_HI;
    in.irDriveRegs.bDriveHeadReg = static_cast<BYTE>(0xA0 | ((driveIdx & 1) << 4));
    in.irDriveRegs.bCommandReg = SMART_CMD;

    alignas(8) uint8_t outBuf[sizeof(SENDCMDOUTPARAMS) + READ_ATTRIBUTE_BUFFER_SIZE]{};
    DWORD returned = 0;
    if (!DeviceIoControl(h, SMART_RCV_DRIVE_DATA, &in, sizeof(in) - 1, outBuf, sizeof(outBuf), &returned, nullptr) ||
        returned < sizeof(SENDCMDOUTPARAMS) - 1 + 362) {
        return false;
    }

    const auto* out = reinterpret_cast<const SENDCMDOUTPARAMS*>(outBuf);
    const uint8_t* data = out->bBuffer;
    bool gotAny = false;
    for (size_t i = 0; i < 30; ++i) {
        const uint8_t* attr = data + 2 + i * 12;
        const uint8_t id = attr[0];
        if (id == 0) continue;
        const uint8_t normalized = attr[3];
        uint64_t raw = 0;
        for (int b = 0; b < 6; ++b) {
            raw |= static_cast<uint64_t>(attr[5 + b]) << (8 * b);
        }

        if ((id == 0xC2 || id == 0xBE) && disk.temp_celsius == INT32_MIN) {
            const int32_t tempC = static_cast<int32_t>(raw & 0xFF);
            if (tempC >= 5 && tempC <= 100) {
                disk.temp_celsius = tempC;
                gotAny = true;
            }
        } else if (id == 0x09 && disk.power_on_hours == 0) {
            disk.power_on_hours = raw & 0xFFFFFFFFull;
            gotAny = true;
        } else if (id == 0x0C && disk.power_cycles == 0) {
            disk.power_cycles = raw & 0xFFFFFFFFull;
            gotAny = true;
        } else if ((id == 0xE7 || id == 0xCA) && disk.health_pct < 0) {
            if (normalized >= 1 && normalized <= 100) {
                disk.health_pct = static_cast<int32_t>(normalized);
                gotAny = true;
            }
        } else if (id == 0xF1 && disk.tbw_gb == 0) {
            // Host Writes in 512-byte LBAs (common) -> rough GiB if plausible
            if (raw > 0) disk.tbw_gb = (raw * 512ull) / (1000ull * 1000ull * 1000ull);
        }
    }
    return gotAny;
}

} // namespace

namespace ti_internal {

int32_t ReadDisksSmart(ti_disk_smart_t* out_disks, int32_t capacity, int32_t* out_count) {
    if (!out_disks || !out_count || capacity <= 0) return TI_ERR_INVALID_ARG;
    *out_count = 0;

    int32_t found = 0;
    for (uint32_t idx = 0; idx < 16 && found < capacity; ++idx) {
        const std::wstring path = L"\\\\.\\PhysicalDrive" + std::to_wstring(idx);
        // Zero-access query works WITHOUT administrator rights for model/bus descriptor;
        // fallback to GENERIC_READ when elevated to read NVMe Health Log directly.
        ScopedHandle h{ CreateFileW(path.c_str(), GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
                                    nullptr, OPEN_EXISTING, 0, nullptr) };
        bool elevated = true;
        if (h.h == INVALID_HANDLE_VALUE) {
            h.h = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
                              nullptr, OPEN_EXISTING, 0, nullptr);
        }
        if (h.h == INVALID_HANDLE_VALUE) {
            elevated = false;
            h.h = CreateFileW(path.c_str(), 0, FILE_SHARE_READ | FILE_SHARE_WRITE,
                              nullptr, OPEN_EXISTING, 0, nullptr);
        }
        if (h.h == INVALID_HANDLE_VALUE) continue;

        ti_disk_smart_t disk{};
        disk.disk_index = idx;
        disk.temp_celsius = INT32_MIN;
        disk.health_pct = -1;
        QueryBasicDescriptor(h.h, disk);
        if (elevated) {
            if (!TryReadNvmeHealth(h.h, disk)) {
                (void)TryReadAtaSmart(h.h, idx, disk);
            }
        }
        out_disks[found++] = disk;
    }

    *out_count = found;
    return found > 0 ? TI_OK : TI_ERR_UNAVAILABLE;
}

} // namespace ti_internal
