// SPDX-License-Identifier: GPL-3.0-or-later
#include "turing_abi.h"

#include <algorithm>
#include <cstring>
#include <string>
#include <vector>

#include <windows.h>

namespace {

#pragma pack(push, 1)
struct RawSmbiosHeader {
    uint8_t used_20_calling_method;
    uint8_t major_version;
    uint8_t minor_version;
    uint8_t dmi_revision;
    uint32_t length;
};

struct SmbiosStructHeader {
    uint8_t type;
    uint8_t length;
    uint16_t handle;
};
#pragma pack(pop)

std::string GetSmbiosString(const uint8_t* str_start, const uint8_t* end, uint8_t index) {
    if (index == 0) return {};
    const uint8_t* p = str_start;
    uint8_t cur = 1;
    while (p < end && *p != 0) {
        const size_t remaining = static_cast<size_t>(end - p);
        const size_t len = strnlen(reinterpret_cast<const char*>(p), remaining);
        if (cur == index) {
            return std::string(reinterpret_cast<const char*>(p), len);
        }
        if (len >= remaining) break;
        p += len + 1;
        cur++;
    }
    return {};
}

void CopyStr(char* dst, size_t dst_size, const std::string& src) {
    if (!dst || dst_size == 0) return;
    const size_t n = src.size() < (dst_size - 1) ? src.size() : (dst_size - 1);
    std::memcpy(dst, src.data(), n);
    dst[n] = '\0';
}

uint16_t ReadU16(const uint8_t* p) {
    return static_cast<uint16_t>(p[0]) | (static_cast<uint16_t>(p[1]) << 8);
}

uint32_t ReadU32(const uint8_t* p) {
    return static_cast<uint32_t>(p[0]) |
           (static_cast<uint32_t>(p[1]) << 8) |
           (static_cast<uint32_t>(p[2]) << 16) |
           (static_cast<uint32_t>(p[3]) << 24);
}

} // namespace

namespace ti_internal {

int32_t ReadSmbios(ti_smbios_info_t* out_info, ti_dimm_info_t* out_dimms, int32_t dimm_cap, int32_t* out_dimm_count) {
    if (!out_info) return TI_ERR_INVALID_ARG;
    std::memset(out_info, 0, sizeof(*out_info));
    if (out_dimm_count) *out_dimm_count = 0;

    constexpr DWORD kRsmb = 0x52534D42u; // 'RSMB'
    const UINT size = GetSystemFirmwareTable(kRsmb, 0, nullptr, 0);
    if (size < sizeof(RawSmbiosHeader)) return TI_ERR_UNAVAILABLE;

    std::vector<uint8_t> raw(size);
    if (GetSystemFirmwareTable(kRsmb, 0, raw.data(), size) != size) return TI_ERR_UNAVAILABLE;

    const auto* header = reinterpret_cast<const RawSmbiosHeader*>(raw.data());
    const uint8_t* ptr = raw.data() + sizeof(RawSmbiosHeader);
    const uint8_t* end = raw.data() + std::min<size_t>(raw.size(), sizeof(RawSmbiosHeader) + header->length);

    int32_t dimm_count = 0;
    while (ptr + sizeof(SmbiosStructHeader) <= end) {
        const auto* sh = reinterpret_cast<const SmbiosStructHeader*>(ptr);
        if (sh->length < sizeof(SmbiosStructHeader) || ptr + sh->length > end) break;
        const uint8_t* str_start = ptr + sh->length;

        if (sh->type == 0 && sh->length >= 0x06) { // BIOS Information
            CopyStr(out_info->bios_vendor, sizeof(out_info->bios_vendor), GetSmbiosString(str_start, end, ptr[0x04]));
            CopyStr(out_info->bios_version, sizeof(out_info->bios_version), GetSmbiosString(str_start, end, ptr[0x05]));
        } else if (sh->type == 1 && sh->length >= 0x1A) { // System Information
            CopyStr(out_info->manufacturer, sizeof(out_info->manufacturer), GetSmbiosString(str_start, end, ptr[0x04]));
            CopyStr(out_info->product, sizeof(out_info->product), GetSmbiosString(str_start, end, ptr[0x05]));
            CopyStr(out_info->family, sizeof(out_info->family), GetSmbiosString(str_start, end, ptr[0x1A - 1]));
        } else if (sh->type == 2 && sh->length >= 0x06) { // Baseboard Information
            CopyStr(out_info->board_manufacturer, sizeof(out_info->board_manufacturer), GetSmbiosString(str_start, end, ptr[0x04]));
            CopyStr(out_info->board_product, sizeof(out_info->board_product), GetSmbiosString(str_start, end, ptr[0x05]));
        } else if (sh->type == 17 && sh->length >= 0x1B) { // Memory Device (DIMM)
            const uint16_t rawSize = ReadU16(ptr + 0x0C);
            uint32_t capacityMib = 0;
            if (rawSize == 0x7FFFu && sh->length >= 0x20) {
                capacityMib = ReadU32(ptr + 0x1C) & 0x7FFFFFFFu;
            } else if (rawSize != 0 && rawSize != 0xFFFFu) {
                capacityMib = (rawSize & 0x8000u) ? (rawSize & 0x7FFFu) / 1024u : static_cast<uint32_t>(rawSize);
            }
            if (capacityMib > 0) {
                if (out_dimms && dimm_count < dimm_cap) {
                    ti_dimm_info_t d{};
                    d.capacity_mib = capacityMib;
                    d.speed_mts = ReadU16(ptr + 0x15);
                    if (sh->length >= 0x22) d.configured_speed_mts = ReadU16(ptr + 0x20);
                    if (sh->length >= 0x28) d.voltage_mv = ReadU16(ptr + 0x26);
                    CopyStr(d.locator, sizeof(d.locator), GetSmbiosString(str_start, end, ptr[0x10]));
                    CopyStr(d.manufacturer, sizeof(d.manufacturer), GetSmbiosString(str_start, end, ptr[0x17]));
                    CopyStr(d.part_number, sizeof(d.part_number), GetSmbiosString(str_start, end, ptr[0x1A]));
                    out_dimms[dimm_count] = d;
                }
                dimm_count++;
            }
        }

        // Advance past double-null terminator
        const uint8_t* next = str_start;
        while (next + 1 < end && !(next[0] == 0 && next[1] == 0)) {
            next++;
        }
        if (next + 1 >= end) break;
        ptr = next + 2;
        if (sh->type == 127) break; // End-of-table
    }

    out_info->dimm_count = static_cast<uint32_t>(dimm_count);
    if (out_dimm_count) *out_dimm_count = dimm_count;
    return TI_OK;
}

} // namespace ti_internal
