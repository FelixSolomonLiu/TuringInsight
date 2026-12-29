// SPDX-License-Identifier: GPL-3.0-or-later
#include "turing_abi.h"

namespace ti_internal {
int32_t ReadSystem(ti_system_sample_t* out_sample);
int32_t ReadTopProcesses(ti_process_entry_t* out_list, int32_t capacity, int32_t* out_count);
int32_t ReadTopProcessesEx(ti_process_entry_t* out_list, int32_t capacity, int32_t sort_mode, int32_t* out_count);
int32_t ReadBattery(ti_battery_info_t* out_battery);
int32_t ReadSmbios(ti_smbios_info_t* out_info, ti_dimm_info_t* out_dimms, int32_t dimm_cap, int32_t* out_dimm_count);
int32_t ReadDisksSmart(ti_disk_smart_t* out_disks, int32_t capacity, int32_t* out_count);
int32_t ReadGpus(ti_gpu_sample_t* out_gpus, int32_t capacity, int32_t* out_count);
int32_t SetNvidiaFanDuty(uint32_t bus_number, uint32_t cooler_id, uint32_t duty_pct);
int32_t SetNvidiaFanAuto(uint32_t bus_number, uint32_t cooler_id);
int32_t SetAmdFanDuty(uint32_t unique_id, uint32_t duty_pct);
int32_t SetAmdFanAuto(uint32_t unique_id);
int32_t SetAmdFanAutoAdl2(uint32_t bus_number);
int32_t SetIntelFanDuty(uint32_t bus_number, uint32_t fan_index, uint32_t duty_pct);
int32_t SetIntelFanAuto(uint32_t bus_number, uint32_t fan_index);
int32_t GetPowerSchemeMode(int32_t* out_mode);
int32_t SetPowerSchemeMode(int32_t mode);
int32_t ShmPublish(const ti_shm_snapshot_t* snapshot);
int32_t ShmReadLatest(ti_shm_snapshot_t* out_snapshot);
int32_t ShmReadRing(ti_ring_point_t* out_points, int32_t capacity, int32_t* out_count);
int32_t WmiQueryJson(const char* ns_utf8, const char* wql_utf8, char* out_json, int32_t capacity, int32_t* out_len);
int32_t WmiClassExists(const char* ns_utf8, const char* class_name_utf8, int32_t* out_exists);
int32_t LenovoReadSensors(double* out_cpu_temp, double* out_gpu_temp, double* out_cpu_fan, double* out_gpu_fan, int32_t* out_access_denied);
int32_t LenovoSmartFanMode(int32_t set_mode, int32_t* out_current_mode, int32_t* out_supports_write);
} // namespace ti_internal

extern "C" {

TI_API uint32_t ti_get_abi_version(void) {
    return TI_ABI_VERSION;
}

TI_API int32_t ti_read_system(ti_system_sample_t* out_sample) {
    try { return ti_internal::ReadSystem(out_sample); }
    catch (...) { return TI_ERR_INTERNAL; }
}

TI_API int32_t ti_read_top_processes(ti_process_entry_t* out_list, int32_t capacity, int32_t* out_count) {
    try { return ti_internal::ReadTopProcesses(out_list, capacity, out_count); }
    catch (...) { return TI_ERR_INTERNAL; }
}

TI_API int32_t ti_read_top_processes_ex(ti_process_entry_t* out_list, int32_t capacity, int32_t sort_mode, int32_t* out_count) {
    try { return ti_internal::ReadTopProcessesEx(out_list, capacity, sort_mode, out_count); }
    catch (...) { return TI_ERR_INTERNAL; }
}

TI_API int32_t ti_read_battery(ti_battery_info_t* out_battery) {
    try { return ti_internal::ReadBattery(out_battery); }
    catch (...) { return TI_ERR_INTERNAL; }
}

TI_API int32_t ti_read_smbios(ti_smbios_info_t* out_info, ti_dimm_info_t* out_dimms, int32_t dimm_cap, int32_t* out_dimm_count) {
    try { return ti_internal::ReadSmbios(out_info, out_dimms, dimm_cap, out_dimm_count); }
    catch (...) { return TI_ERR_INTERNAL; }
}

TI_API int32_t ti_read_disks_smart(ti_disk_smart_t* out_disks, int32_t capacity, int32_t* out_count) {
    try { return ti_internal::ReadDisksSmart(out_disks, capacity, out_count); }
    catch (...) { return TI_ERR_INTERNAL; }
}

TI_API int32_t ti_read_gpus(ti_gpu_sample_t* out_gpus, int32_t capacity, int32_t* out_count) {
    try { return ti_internal::ReadGpus(out_gpus, capacity, out_count); }
    catch (...) { return TI_ERR_INTERNAL; }
}

TI_API int32_t ti_set_nvidia_fan_duty(uint32_t bus_number, uint32_t cooler_id, uint32_t duty_pct) {
    try { return ti_internal::SetNvidiaFanDuty(bus_number, cooler_id, duty_pct); }
    catch (...) { return TI_ERR_INTERNAL; }
}

TI_API int32_t ti_set_nvidia_fan_auto(uint32_t bus_number, uint32_t cooler_id) {
    try { return ti_internal::SetNvidiaFanAuto(bus_number, cooler_id); }
    catch (...) { return TI_ERR_INTERNAL; }
}

TI_API int32_t ti_set_amd_fan_duty(uint32_t unique_id, uint32_t duty_pct) {
    try { return ti_internal::SetAmdFanDuty(unique_id, duty_pct); }
    catch (...) { return TI_ERR_INTERNAL; }
}

TI_API int32_t ti_set_amd_fan_auto(uint32_t unique_id) {
    try { return ti_internal::SetAmdFanAuto(unique_id); }
    catch (...) { return TI_ERR_INTERNAL; }
}

TI_API int32_t ti_set_amd_fan_auto_adl2(uint32_t bus_number) {
    try { return ti_internal::SetAmdFanAutoAdl2(bus_number); }
    catch (...) { return TI_ERR_INTERNAL; }
}

TI_API int32_t ti_set_intel_fan_duty(uint32_t bus_number, uint32_t fan_index, uint32_t duty_pct) {
    try { return ti_internal::SetIntelFanDuty(bus_number, fan_index, duty_pct); }
    catch (...) { return TI_ERR_INTERNAL; }
}

TI_API int32_t ti_set_intel_fan_auto(uint32_t bus_number, uint32_t fan_index) {
    try { return ti_internal::SetIntelFanAuto(bus_number, fan_index); }
    catch (...) { return TI_ERR_INTERNAL; }
}

TI_API int32_t ti_get_power_scheme_mode(int32_t* out_mode) {
    try { return ti_internal::GetPowerSchemeMode(out_mode); }
    catch (...) { return TI_ERR_INTERNAL; }
}

TI_API int32_t ti_set_power_scheme_mode(int32_t mode) {
    try { return ti_internal::SetPowerSchemeMode(mode); }
    catch (...) { return TI_ERR_INTERNAL; }
}

TI_API int32_t ti_shm_publish(const ti_shm_snapshot_t* snapshot) {
    try { return ti_internal::ShmPublish(snapshot); }
    catch (...) { return TI_ERR_INTERNAL; }
}

TI_API int32_t ti_shm_read_latest(ti_shm_snapshot_t* out_snapshot) {
    try { return ti_internal::ShmReadLatest(out_snapshot); }
    catch (...) { return TI_ERR_INTERNAL; }
}

TI_API int32_t ti_shm_read_ring(ti_ring_point_t* out_points, int32_t capacity, int32_t* out_count) {
    try { return ti_internal::ShmReadRing(out_points, capacity, out_count); }
    catch (...) { return TI_ERR_INTERNAL; }
}

TI_API int32_t ti_wmi_query_json(const char* ns_utf8, const char* wql_utf8, char* out_json, int32_t capacity, int32_t* out_len) {
    try { return ti_internal::WmiQueryJson(ns_utf8, wql_utf8, out_json, capacity, out_len); }
    catch (...) { return TI_ERR_INTERNAL; }
}

TI_API int32_t ti_wmi_class_exists(const char* ns_utf8, const char* class_name_utf8, int32_t* out_exists) {
    try { return ti_internal::WmiClassExists(ns_utf8, class_name_utf8, out_exists); }
    catch (...) { return TI_ERR_INTERNAL; }
}

TI_API int32_t ti_lenovo_read_sensors(double* out_cpu_temp, double* out_gpu_temp, double* out_cpu_fan, double* out_gpu_fan, int32_t* out_access_denied) {
    try { return ti_internal::LenovoReadSensors(out_cpu_temp, out_gpu_temp, out_cpu_fan, out_gpu_fan, out_access_denied); }
    catch (...) { return TI_ERR_INTERNAL; }
}

TI_API int32_t ti_lenovo_smart_fan_mode(int32_t set_mode, int32_t* out_current_mode, int32_t* out_supports_write) {
    try { return ti_internal::LenovoSmartFanMode(set_mode, out_current_mode, out_supports_write); }
    catch (...) { return TI_ERR_INTERNAL; }
}

} // extern "C"
