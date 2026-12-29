// SPDX-License-Identifier: GPL-3.0-or-later
#pragma once

#include <stdint.h>

#ifdef _WIN32
  #ifdef TURING_NATIVE_EXPORTS
    #define TI_API __declspec(dllexport)
  #else
    #define TI_API __declspec(dllimport)
  #endif
#else
  #define TI_API __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
extern "C" {
#endif

#define TI_ABI_VERSION   3u
#define TI_SHM_MAGIC     0x54495247u /* "TIRG" */
#define TI_RING_CAPACITY 3600u       /* 30 minutes at 0.5s cadence */

#define TI_OK                0
#define TI_ERR_INVALID_ARG  -1
#define TI_ERR_UNAVAILABLE  -2
#define TI_ERR_ACCESS       -3
#define TI_ERR_BUFFER_SMALL -4
#define TI_ERR_INTERNAL     -5
#define TI_ERR_UNSUPPORTED  -6

#define TI_POWER_QUIET       0
#define TI_POWER_BALANCED    1
#define TI_POWER_PERFORMANCE 2

#define TI_HUD_LAYOUT_HORIZONTAL 0u
#define TI_HUD_LAYOUT_VERTICAL   1u
#define TI_HUD_LAYOUT_DIAGNOSTIC 2u

#define TI_HUD_SIZE_SMALL        0u
#define TI_HUD_SIZE_STANDARD     1u
#define TI_HUD_SIZE_LARGE        2u

#define TI_HUD_ANCHOR_TOP_LEFT   0u
#define TI_HUD_ANCHOR_TOP_CENTER 1u
#define TI_HUD_ANCHOR_TOP_RIGHT  2u

#define TI_HUD_FLAG_FPS              (1u << 0)
#define TI_HUD_FLAG_ONE_PCT_LOW      (1u << 1)
#define TI_HUD_FLAG_FRAME_TIME       (1u << 2)
#define TI_HUD_FLAG_CLOCK            (1u << 3)
#define TI_HUD_FLAG_CPU              (1u << 4)
#define TI_HUD_FLAG_GPU              (1u << 5)
#define TI_HUD_FLAG_MEM              (1u << 6)
#define TI_HUD_FLAG_POWER            (1u << 7)
#define TI_HUD_FLAG_FANS             (1u << 8)
#define TI_HUD_FLAG_VRAM             (1u << 9)
#define TI_HUD_FLAG_UTIL             (1u << 10)
#define TI_HUD_FLAG_TEMP             (1u << 11)
#define TI_HUD_FLAG_FREQ             (1u << 12)
#define TI_HUD_FLAG_MEM_DETAILS      (1u << 13)
#define TI_HUD_FLAG_MEM_RATE         (1u << 14)
#define TI_HUD_FLAG_AUTO_ADJUST      (1u << 15)
#define TI_HUD_FLAG_FRAMETIME_GRAPH  (1u << 16)
#define TI_HUD_FLAG_EXCLUDE_CAPTURE  (1u << 17)
#define TI_HUD_FLAG_PRESENT_MODE     (1u << 18)

#define TI_HUD_MOD_FRAME 0u
#define TI_HUD_MOD_CPU   1u
#define TI_HUD_MOD_GPU   2u
#define TI_HUD_MOD_MEM   3u

/* Process snapshot sort modes for ti_read_top_processes_ex */
#define TI_PROC_SORT_WORKING_SET   0
#define TI_PROC_SORT_PRIVATE_BYTES 1
#define TI_PROC_SORT_CPU_TIME      2
#define TI_PROC_SORT_IO_BYTES      3

/* GPU throttle/limit & topology bits stored in ti_gpu_sample_t::throttle_flags (ABI v3-compatible). */
#define TI_GPU_THROTTLE_IDLE        (1u << 0)
#define TI_GPU_THROTTLE_POWER_CAP   (1u << 1)
#define TI_GPU_THROTTLE_THERMAL     (1u << 2)
#define TI_GPU_THROTTLE_SW_THERMAL  (1u << 3)
#define TI_GPU_THROTTLE_HW_SLOWDOWN (1u << 4)
#define TI_GPU_THROTTLE_VRAM_HIGH   (1u << 5)
#define TI_GPU_THROTTLE_SYNC_BOOST  (1u << 6)
#define TI_GPU_FLAG_DISCRETE        (1u << 31)
/* Bits 24..27 carry detected controllable/enumerated fan count (0..15) for multi-fan GPUs (e.g. Intel Arc). */
#define TI_GPU_FAN_COUNT_SHIFT      24u
#define TI_GPU_FAN_COUNT_MASK       (0x0Fu << TI_GPU_FAN_COUNT_SHIFT)

#pragma pack(push, 8)

typedef struct ti_system_sample_t {
    double cpu_usage_pct;
    double net_rx_bytes_per_sec;
    double net_tx_bytes_per_sec;
    double disk_read_bytes_per_sec;
    double disk_write_bytes_per_sec;
    uint64_t mem_total_bytes;
    uint64_t mem_available_bytes;
    uint64_t mem_used_bytes;
    uint64_t commit_total_bytes;
    uint64_t commit_limit_bytes;
    uint64_t uptime_seconds;
    uint32_t process_count;
    uint32_t thread_count;
    uint32_t handle_count;
    uint32_t reserved0;
} ti_system_sample_t;

typedef struct ti_process_entry_t {
    uint32_t pid;
    uint32_t parent_pid;
    uint32_t thread_count;
    uint32_t handle_count;
    uint64_t working_set_bytes;
    uint64_t private_bytes;
    uint64_t cpu_time_100ns;
    uint64_t io_read_bytes;
    uint64_t io_write_bytes;
    char name[64];
} ti_process_entry_t;

typedef struct ti_battery_info_t {
    uint32_t present;          /* 0 = desktop/no battery, 1 = battery present */
    uint32_t charging;         /* 0 = discharging, 1 = charging, 2 = AC/full */
    double charge_pct;         /* 0..100, NaN if unavailable */
    double rate_watts;         /* positive W (charge or discharge), NaN if unavailable */
    double health_pct;         /* full_charge / design_capacity * 100, NaN if unavailable */
    int32_t remaining_minutes; /* -1 if unavailable or on AC */
    uint32_t reserved0;
} ti_battery_info_t;

typedef struct ti_smbios_info_t {
    char manufacturer[64];
    char product[64];
    char family[64];
    char board_manufacturer[64];
    char board_product[64];
    char bios_vendor[64];
    char bios_version[64];
    uint32_t dimm_count;
    uint32_t reserved0;
} ti_smbios_info_t;

typedef struct ti_dimm_info_t {
    uint32_t capacity_mib;
    uint32_t speed_mts;
    uint32_t configured_speed_mts;
    uint32_t voltage_mv;
    char manufacturer[48];
    char part_number[48];
    char locator[32];
} ti_dimm_info_t;

typedef struct ti_disk_smart_t {
    uint32_t disk_index;
    int32_t temp_celsius;      /* INT32_MIN if unavailable */
    int32_t health_pct;        /* -1 if unavailable */
    uint32_t is_nvme;
    uint64_t power_on_hours;
    uint64_t power_cycles;
    uint64_t tbw_gb;
    char model[64];
} ti_disk_smart_t;

typedef struct ti_gpu_sample_t {
    uint32_t vendor_id;        /* 0x10DE NVIDIA, 0x1002 AMD, 0x8086 Intel */
    uint32_t bus_number;
    double util_pct;           /* NaN if unavailable */
    double temp_c;
    double hotspot_c;
    double power_w;
    double power_limit_w;
    double vram_used_mib;
    double vram_total_mib;
    double core_mhz;
    double mem_mhz;
    double fan_rpm;
    double fan_duty_pct;
    double voltage_v;
    uint32_t has_fan_control;
    uint32_t throttle_flags;   /* TI_GPU_THROTTLE_* + bits 24..27 fan count + bit 31 discrete */
    char name[64];
    char backend[24];
} ti_gpu_sample_t;

typedef struct ti_ring_point_t {
    int64_t timestamp_utc_ms;
    float cpu_pct;
    float gpu_pct;
    float mem_pct;
    float disk_pct;
    float cpu_temp_c;
    float gpu_temp_c;
} ti_ring_point_t;

typedef struct ti_shm_snapshot_t {
    uint32_t magic;
    uint32_t version;
    uint64_t sequence;
    int64_t timestamp_utc_ms;
    float fps;
    float one_pct_low;
    float frame_time_ms;
    uint32_t hud_visible;
    uint32_t hud_layout;       /* 0=Horizontal, 1=Vertical, 2=Diagnostic */
    uint32_t hud_opacity_pct;
    int32_t hud_pos_x;
    int32_t hud_pos_y;
    uint32_t hud_size;         /* 0=Small, 1=Standard, 2=Large */
    uint32_t hud_anchor;       /* 0=TopLeft, 1=TopCenter, 2=TopRight */
    uint32_t hud_flags;        /* TI_HUD_FLAG_* bitmask */
    float p99_frame_time_ms;
    float point_one_pct_low;
    float cpu_temp_c;
    float cpu_clock_mhz;
    float cpu_power_w;
    float cpu_fan_rpm;
    float gpu_clock_mhz;
    float gpu_fan_rpm;
    float mem_data_rate_mts;
    float disk_pct;
    int32_t target_left;
    int32_t target_top;
    int32_t target_width;
    int32_t target_height;
    uint32_t reserved0;
    ti_system_sample_t sys;
    ti_gpu_sample_t gpu;
    ti_disk_smart_t top_disk;
    char cpu_temp_label[32];
    char hud_game_name[64];
    char hud_state[24];
    float frame_time_ring[60]; /* 60-point frame-time sparkline in ms */
    float gpu_busy_ms;
    uint32_t frame_time_count; /* valid entries in frame_time_ring (0..60) */
    uint8_t hud_order[8];      /* module display order: TI_HUD_MOD_* */
    char present_mode[32];     /* e.g. "HW: Independent Flip" */
    ti_battery_info_t battery;
} ti_shm_snapshot_t;

typedef struct ti_shm_ring_t {
    uint32_t magic;
    uint32_t version;
    uint32_t capacity;
    uint32_t write_index;
    uint64_t seqlock;          /* odd = writer active, even = consistent snapshot */
    ti_shm_snapshot_t latest;
    ti_ring_point_t points[TI_RING_CAPACITY];
} ti_shm_ring_t;

#pragma pack(pop)

#ifdef __cplusplus
static_assert(sizeof(ti_system_sample_t) == 104, "ti_system_sample_t ABI size mismatch");
static_assert(sizeof(ti_process_entry_t) == 120, "ti_process_entry_t ABI size mismatch");
static_assert(sizeof(ti_battery_info_t) == 40, "ti_battery_info_t ABI size mismatch");
static_assert(sizeof(ti_smbios_info_t) == 456, "ti_smbios_info_t ABI size mismatch");
static_assert(sizeof(ti_dimm_info_t) == 144, "ti_dimm_info_t ABI size mismatch");
static_assert(sizeof(ti_disk_smart_t) == 104, "ti_disk_smart_t ABI size mismatch");
static_assert(sizeof(ti_gpu_sample_t) == 200, "ti_gpu_sample_t ABI size mismatch");
static_assert(sizeof(ti_ring_point_t) == 32, "ti_ring_point_t ABI size mismatch");
static_assert(sizeof(ti_shm_snapshot_t) == 984, "ti_shm_snapshot_t ABI size mismatch");
#endif

TI_API uint32_t ti_get_abi_version(void);
TI_API int32_t ti_read_system(ti_system_sample_t* out_sample);
TI_API int32_t ti_read_top_processes(ti_process_entry_t* out_list, int32_t capacity, int32_t* out_count);
TI_API int32_t ti_read_top_processes_ex(ti_process_entry_t* out_list, int32_t capacity, int32_t sort_mode, int32_t* out_count);
TI_API int32_t ti_read_battery(ti_battery_info_t* out_battery);
TI_API int32_t ti_read_smbios(ti_smbios_info_t* out_info, ti_dimm_info_t* out_dimms, int32_t dimm_cap, int32_t* out_dimm_count);
TI_API int32_t ti_read_disks_smart(ti_disk_smart_t* out_disks, int32_t capacity, int32_t* out_count);
TI_API int32_t ti_read_gpus(ti_gpu_sample_t* out_gpus, int32_t capacity, int32_t* out_count);
TI_API int32_t ti_set_nvidia_fan_duty(uint32_t bus_number, uint32_t cooler_id, uint32_t duty_pct);
TI_API int32_t ti_set_nvidia_fan_auto(uint32_t bus_number, uint32_t cooler_id);
TI_API int32_t ti_set_amd_fan_duty(uint32_t unique_id, uint32_t duty_pct);
TI_API int32_t ti_set_amd_fan_auto(uint32_t unique_id);
TI_API int32_t ti_set_amd_fan_auto_adl2(uint32_t bus_number);
TI_API int32_t ti_set_intel_fan_duty(uint32_t bus_number, uint32_t fan_index, uint32_t duty_pct);
TI_API int32_t ti_set_intel_fan_auto(uint32_t bus_number, uint32_t fan_index);
TI_API int32_t ti_get_power_scheme_mode(int32_t* out_mode);
TI_API int32_t ti_set_power_scheme_mode(int32_t mode);
TI_API int32_t ti_shm_publish(const ti_shm_snapshot_t* snapshot);
TI_API int32_t ti_shm_read_latest(ti_shm_snapshot_t* out_snapshot);
TI_API int32_t ti_shm_read_ring(ti_ring_point_t* out_points, int32_t capacity, int32_t* out_count);
TI_API int32_t ti_wmi_query_json(const char* ns_utf8, const char* wql_utf8, char* out_json, int32_t capacity, int32_t* out_len);
TI_API int32_t ti_wmi_class_exists(const char* ns_utf8, const char* class_name_utf8, int32_t* out_exists);
TI_API int32_t ti_lenovo_read_sensors(double* out_cpu_temp, double* out_gpu_temp, double* out_cpu_fan, double* out_gpu_fan, int32_t* out_access_denied);
TI_API int32_t ti_lenovo_smart_fan_mode(int32_t set_mode, int32_t* out_current_mode, int32_t* out_supports_write);

#ifdef __cplusplus
}
#endif
