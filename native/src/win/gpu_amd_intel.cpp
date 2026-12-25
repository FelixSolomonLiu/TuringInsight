// SPDX-License-Identifier: GPL-3.0-or-later
#include "turing_abi.h"

#include <cmath>
#include <cstdint>
#include <cstring>
#include <limits>
#include <mutex>
#include <string>
#include <unordered_map>
#include <vector>

#include <windows.h>

// Official vendor headers (staged as SYSTEM includes under native/third_party/).
// Both APIs are loaded purely dynamically via LoadLibraryExW(..., LOAD_LIBRARY_SEARCH_SYSTEM32);
// no vendor .lib or driver binary is linked or redistributed.
#include <igcl_api.h>
#include <ADLX.h>
#include <IPerformanceMonitoring.h>

namespace {

constexpr double kNaN = std::numeric_limits<double>::quiet_NaN();

ti_gpu_sample_t MakeEmptyGpu(uint32_t vendorId, const char* backend) {
    ti_gpu_sample_t g{};
    g.vendor_id = vendorId;
    g.util_pct = kNaN;
    g.temp_c = kNaN;
    g.hotspot_c = kNaN;
    g.power_w = kNaN;
    g.power_limit_w = kNaN;
    g.vram_used_mib = kNaN;
    g.vram_total_mib = kNaN;
    g.core_mhz = kNaN;
    g.mem_mhz = kNaN;
    g.fan_rpm = kNaN;
    g.fan_duty_pct = kNaN;
    g.voltage_v = kNaN;
    std::strncpy(g.backend, backend, sizeof(g.backend) - 1);
    return g;
}

// ---------------------------------------------------------------------------
// 1. AMD ADLX (primary on modern Radeon drivers: amdadlx64.dll)
// ---------------------------------------------------------------------------
std::mutex g_vendorMutex;

HMODULE g_adlxDll = nullptr;
bool g_checkedAdlx = false;
bool g_adlxReady = false;
adlx::IADLXSystem* g_adlxSys = nullptr;
ADLXTerminate_Fn g_adlxTerminate = nullptr;

void EnsureAdlx() {
    if (g_checkedAdlx) return;
    g_checkedAdlx = true;
    g_adlxDll = LoadLibraryExW(ADLX_DLL_NAMEW, nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (!g_adlxDll) return;
    auto initFn = reinterpret_cast<ADLXInitialize_Fn>(GetProcAddress(g_adlxDll, ADLX_INIT_FUNCTION_NAME));
    g_adlxTerminate = reinterpret_cast<ADLXTerminate_Fn>(GetProcAddress(g_adlxDll, ADLX_TERMINATE_FUNCTION_NAME));
    if (!initFn) {
        FreeLibrary(g_adlxDll);
        g_adlxDll = nullptr;
        return;
    }
    adlx::IADLXSystem* sys = nullptr;
    if (ADLX_SUCCEEDED(initFn(ADLX_FULL_VERSION, &sys)) && sys) {
        g_adlxSys = sys;
        g_adlxReady = true;
    } else {
        FreeLibrary(g_adlxDll);
        g_adlxDll = nullptr;
        g_adlxTerminate = nullptr;
    }
}

bool ReadAmdGpusAdlx(ti_gpu_sample_t* out_gpus, int32_t capacity, int32_t* out_count) {
    EnsureAdlx();
    if (!g_adlxReady || !g_adlxSys || *out_count >= capacity) return false;

    adlx::IADLXGPUList* gpuList = nullptr;
    if (ADLX_FAILED(g_adlxSys->GetGPUs(&gpuList)) || !gpuList) return false;

    adlx::IADLXPerformanceMonitoringServices* perf = nullptr;
    (void)g_adlxSys->GetPerformanceMonitoringServices(&perf);

    const adlx_uint n = gpuList->Size();
    int32_t added = 0;
    for (adlx_uint i = 0; i < n && *out_count < capacity; ++i) {
        adlx::IADLXGPU* gpu = nullptr;
        if (ADLX_FAILED(gpuList->At(i, &gpu)) || !gpu) continue;

        const char* vendorStr = nullptr;
        uint32_t vendorId = 0x1002u;
        if (ADLX_SUCCEEDED(gpu->VendorId(&vendorStr)) && vendorStr && vendorStr[0]) {
            const unsigned long parsed = std::strtoul(vendorStr, nullptr, 16);
            if (parsed > 0 && parsed <= 0xFFFFul) vendorId = static_cast<uint32_t>(parsed);
        }
        if (vendorId != 0x1002u) {
            gpu->Release();
            continue;
        }

        ti_gpu_sample_t g = MakeEmptyGpu(0x1002u, "AMD ADLX");
        const char* nameStr = nullptr;
        if (ADLX_SUCCEEDED(gpu->Name(&nameStr)) && nameStr) {
            std::strncpy(g.name, nameStr, sizeof(g.name) - 1);
        }
        adlx_int uniqueId = 0;
        if (ADLX_SUCCEEDED(gpu->UniqueId(&uniqueId)) && uniqueId >= 0) {
            g.bus_number = static_cast<uint32_t>(uniqueId);
        }
        adlx_uint totalVramMb = 0;
        if (ADLX_SUCCEEDED(gpu->TotalVRAM(&totalVramMb)) && totalVramMb > 0) {
            g.vram_total_mib = static_cast<double>(totalVramMb);
        }

        if (perf) {
            adlx::IADLXGPUMetrics* metrics = nullptr;
            if (ADLX_SUCCEEDED(perf->GetCurrentGPUMetrics(gpu, &metrics)) && metrics) {
                adlx_double dval = 0.0;
                adlx_int ival = 0;
                if (ADLX_SUCCEEDED(metrics->GPUUsage(&dval)) && std::isfinite(dval)) g.util_pct = dval;
                if (ADLX_SUCCEEDED(metrics->GPUTemperature(&dval)) && std::isfinite(dval)) g.temp_c = dval;
                if (ADLX_SUCCEEDED(metrics->GPUHotspotTemperature(&dval)) && std::isfinite(dval)) g.hotspot_c = dval;
                if (ADLX_SUCCEEDED(metrics->GPUTotalBoardPower(&dval)) && std::isfinite(dval)) {
                    g.power_w = dval;
                } else if (ADLX_SUCCEEDED(metrics->GPUPower(&dval)) && std::isfinite(dval)) {
                    g.power_w = dval;
                }
                if (ADLX_SUCCEEDED(metrics->GPUClockSpeed(&ival)) && ival >= 0) g.core_mhz = static_cast<double>(ival);
                if (ADLX_SUCCEEDED(metrics->GPUVRAMClockSpeed(&ival)) && ival >= 0) g.mem_mhz = static_cast<double>(ival);
                if (ADLX_SUCCEEDED(metrics->GPUFanSpeed(&ival)) && ival >= 0) g.fan_rpm = static_cast<double>(ival);
                if (ADLX_SUCCEEDED(metrics->GPUVRAM(&ival)) && ival >= 0) g.vram_used_mib = static_cast<double>(ival);
                if (ADLX_SUCCEEDED(metrics->GPUVoltage(&ival)) && ival >= 0) g.voltage_v = static_cast<double>(ival) / 1000.0;
                metrics->Release();
            }
        }

        out_gpus[(*out_count)++] = g;
        ++added;
        gpu->Release();
    }

    if (perf) perf->Release();
    gpuList->Release();
    return added > 0;
}

// ---------------------------------------------------------------------------
// 2. AMD ADL2 fallback (legacy Radeon drivers: atiadlxx.dll)
// ---------------------------------------------------------------------------
using AdlMallocFn = void*(__cdecl*)(int size);
using Adl2CreateFn = int(__cdecl*)(AdlMallocFn alloc, int enumConnectedOnly, void** context);
using Adl2DestroyFn = int(__cdecl*)(void* context);
using Adl2GetCountFn = int(__cdecl*)(void* context, int* count);
using Adl2GetAdaptersFn = int(__cdecl*)(void* context, void* info, int inputSize);
using Adl2GetTempFn = int(__cdecl*)(void* context, int adapterIndex, int tempType, int* millidegrees);
using Adl2GetFanFn = int(__cdecl*)(void* context, int adapterIndex, void* control);
using Adl2QueryPmLogFn = int(__cdecl*)(void* context, int adapterIndex, void* pmLogDataOutput);

struct AdlAdapterInfo {
    int size;
    int adapterIndex;
    char udid[256];
    int busNumber;
    int deviceNumber;
    int functionNumber;
    int vendorId;
    char adapterName[256];
    char displayName[256];
    int present;
    int exist;
    char driverPath[256];
    char driverPathExt[256];
    char pnpString[256];
    int osDisplayIndex;
};

struct AdlSingleSensorData {
    int supported;
    int value;
};

struct AdlPmLogDataOutput {
    int size;
    AdlSingleSensorData sensors[256];
};

struct AdlOdNFanControl {
    int mode;
    int fanControlMode;
    int currentFanSpeedMode;
    int currentFanSpeed;
    int targetFanSpeed;
    int targetTemperature;
    int minPerformanceClock;
    int minFanLimit;
};

constexpr int kPmLogClkGfx = 1;
constexpr int kPmLogClkMem = 2;
constexpr int kPmLogTempEdge = 8;
constexpr int kPmLogFanRpm = 14;
constexpr int kPmLogFanPct = 15;
constexpr int kPmLogActivityGfx = 19;
constexpr int kPmLogGfxVoltage = 21;
constexpr int kPmLogAsicPower = 23;
constexpr int kPmLogTempHotspot = 27;
constexpr int kPmLogGfxPower = 30;

void* __cdecl AdlAlloc(int size) {
    return size > 0 ? HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, static_cast<SIZE_T>(size)) : nullptr;
}

HMODULE g_adl = nullptr;
void* g_adlCtx = nullptr;
bool g_checkedAdl = false;
bool g_adlReady = false;
Adl2GetCountFn g_adlGetCount = nullptr;
Adl2GetAdaptersFn g_adlGetAdapters = nullptr;
Adl2GetTempFn g_adlGetTemp = nullptr;
Adl2GetFanFn g_adlGetFan = nullptr;
Adl2QueryPmLogFn g_adlQueryPmLog = nullptr;

void EnsureAdl() {
    if (g_checkedAdl) return;
    g_checkedAdl = true;
    g_adl = LoadLibraryExW(L"atiadlxx.dll", nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (!g_adl) return;
    auto create = reinterpret_cast<Adl2CreateFn>(GetProcAddress(g_adl, "ADL2_Main_Control_Create"));
    auto destroy = reinterpret_cast<Adl2DestroyFn>(GetProcAddress(g_adl, "ADL2_Main_Control_Destroy"));
    g_adlGetCount = reinterpret_cast<Adl2GetCountFn>(GetProcAddress(g_adl, "ADL2_Adapter_NumberOfAdapters_Get"));
    g_adlGetAdapters = reinterpret_cast<Adl2GetAdaptersFn>(GetProcAddress(g_adl, "ADL2_Adapter_AdapterInfo_Get"));
    g_adlGetTemp = reinterpret_cast<Adl2GetTempFn>(GetProcAddress(g_adl, "ADL2_OverdriveN_Temperature_Get"));
    g_adlGetFan = reinterpret_cast<Adl2GetFanFn>(GetProcAddress(g_adl, "ADL2_OverdriveN_FanControl_Get"));
    g_adlQueryPmLog = reinterpret_cast<Adl2QueryPmLogFn>(GetProcAddress(g_adl, "ADL2_New_QueryPMLogData_Get"));
    if (create && g_adlGetCount && g_adlGetAdapters && create(&AdlAlloc, 1, &g_adlCtx) == 0 && g_adlCtx) {
        g_adlReady = true;
    } else {
        if (g_adlCtx && destroy) destroy(g_adlCtx);
        g_adlCtx = nullptr;
        FreeLibrary(g_adl);
        g_adl = nullptr;
    }
}

void ReadAmdGpusAdl2(ti_gpu_sample_t* out_gpus, int32_t capacity, int32_t* out_count) {
    EnsureAdl();
    if (!g_adlReady || !g_adlCtx || *out_count >= capacity) return;

    int count = 0;
    if (g_adlGetCount(g_adlCtx, &count) != 0 || count <= 0) return;

    std::vector<AdlAdapterInfo> infos(static_cast<size_t>(count));
    const int bytes = static_cast<int>(infos.size() * sizeof(AdlAdapterInfo));
    if (g_adlGetAdapters(g_adlCtx, infos.data(), bytes) != 0) return;

    std::vector<int> seenBuses;
    for (int i = 0; i < count && *out_count < capacity; ++i) {
        const auto& info = infos[static_cast<size_t>(i)];
        if (info.vendorId != 1002 && info.vendorId != 0x1002) continue;
        bool dup = false;
        for (int b : seenBuses) { if (b == info.busNumber) { dup = true; break; } }
        if (dup) continue;
        seenBuses.push_back(info.busNumber);

        ti_gpu_sample_t g = MakeEmptyGpu(0x1002u, "AMD ADL2");
        g.bus_number = static_cast<uint32_t>(info.busNumber >= 0 ? info.busNumber : 0);
        std::strncpy(g.name, info.adapterName, sizeof(g.name) - 1);

        if (g_adlQueryPmLog) {
            AdlPmLogDataOutput pm{};
            pm.size = static_cast<int>(sizeof(pm));
            if (g_adlQueryPmLog(g_adlCtx, info.adapterIndex, &pm) == 0) {
                if (pm.sensors[kPmLogTempEdge].supported) g.temp_c = pm.sensors[kPmLogTempEdge].value;
                if (pm.sensors[kPmLogTempHotspot].supported) g.hotspot_c = pm.sensors[kPmLogTempHotspot].value;
                if (pm.sensors[kPmLogClkGfx].supported) g.core_mhz = pm.sensors[kPmLogClkGfx].value;
                if (pm.sensors[kPmLogClkMem].supported) g.mem_mhz = pm.sensors[kPmLogClkMem].value;
                if (pm.sensors[kPmLogFanRpm].supported) g.fan_rpm = pm.sensors[kPmLogFanRpm].value;
                if (pm.sensors[kPmLogFanPct].supported) g.fan_duty_pct = pm.sensors[kPmLogFanPct].value;
                if (pm.sensors[kPmLogActivityGfx].supported) g.util_pct = pm.sensors[kPmLogActivityGfx].value;
                if (pm.sensors[kPmLogGfxVoltage].supported) g.voltage_v = static_cast<double>(pm.sensors[kPmLogGfxVoltage].value) / 1000.0;
                if (pm.sensors[kPmLogAsicPower].supported) g.power_w = pm.sensors[kPmLogAsicPower].value;
                else if (pm.sensors[kPmLogGfxPower].supported) g.power_w = pm.sensors[kPmLogGfxPower].value;
            }
        }
        if (std::isnan(g.temp_c) && g_adlGetTemp) {
            int milliC = 0;
            if (g_adlGetTemp(g_adlCtx, info.adapterIndex, 1, &milliC) == 0 && milliC > 0 && milliC < 130000) {
                g.temp_c = static_cast<double>(milliC) / 1000.0;
            }
        }
        if (g_adlGetFan) {
            AdlOdNFanControl fan{};
            if (g_adlGetFan(g_adlCtx, info.adapterIndex, &fan) == 0) {
                if (fan.currentFanSpeedMode == 0 && std::isnan(g.fan_rpm) && fan.currentFanSpeed >= 0) {
                    g.fan_rpm = fan.currentFanSpeed;
                } else if (fan.currentFanSpeedMode != 0 && std::isnan(g.fan_duty_pct) && fan.currentFanSpeed >= 0 && fan.currentFanSpeed <= 100) {
                    g.fan_duty_pct = fan.currentFanSpeed;
                }
                g.has_fan_control = (fan.minFanLimit >= 0 && fan.minFanLimit < 100) ? 1u : 0u;
            }
        }

        out_gpus[(*out_count)++] = g;
    }
}

// ---------------------------------------------------------------------------
// 3. Intel Arc IGCL (ControlLib.dll, official igcl_api.h)
// ---------------------------------------------------------------------------
using CtlInitFn = ctl_result_t(CTL_APICALL*)(ctl_init_args_t*, ctl_api_handle_t*);
using CtlCloseFn = ctl_result_t(CTL_APICALL*)(ctl_api_handle_t);
using CtlEnumDevicesFn = ctl_result_t(CTL_APICALL*)(ctl_api_handle_t, uint32_t*, ctl_device_adapter_handle_t*);
using CtlGetDevicePropsFn = ctl_result_t(CTL_APICALL*)(ctl_device_adapter_handle_t, ctl_device_adapter_properties_t*);
using CtlPowerTelemetryGetFn = ctl_result_t(CTL_APICALL*)(ctl_device_adapter_handle_t, ctl_power_telemetry_t*);

struct IgclEnergyState {
    double lastTimeSec = 0.0;
    double lastEnergyJ = 0.0;
    double lastActivitySec = 0.0;
    bool initialized = false;
};

HMODULE g_igclDll = nullptr;
ctl_api_handle_t g_igclHandle = nullptr;
bool g_checkedIgcl = false;
bool g_igclReady = false;
CtlEnumDevicesFn g_ctlEnumDevices = nullptr;
CtlGetDevicePropsFn g_ctlGetDeviceProps = nullptr;
CtlPowerTelemetryGetFn g_ctlPowerTelemetryGet = nullptr;
std::unordered_map<uint64_t, IgclEnergyState> g_igclStates;

double ReadIgclItem(const ctl_oc_telemetry_item_t& item, bool* outValid = nullptr) {
    if (!item.bSupported) {
        if (outValid) *outValid = false;
        return kNaN;
    }
    double val = kNaN;
    switch (item.type) {
    case CTL_DATA_TYPE_INT8: val = static_cast<double>(item.value.data8); break;
    case CTL_DATA_TYPE_UINT8: val = static_cast<double>(item.value.datau8); break;
    case CTL_DATA_TYPE_INT16: val = static_cast<double>(item.value.data16); break;
    case CTL_DATA_TYPE_UINT16: val = static_cast<double>(item.value.datau16); break;
    case CTL_DATA_TYPE_INT32: val = static_cast<double>(item.value.data32); break;
    case CTL_DATA_TYPE_UINT32: val = static_cast<double>(item.value.datau32); break;
    case CTL_DATA_TYPE_INT64: val = static_cast<double>(item.value.data64); break;
    case CTL_DATA_TYPE_UINT64: val = static_cast<double>(item.value.datau64); break;
    case CTL_DATA_TYPE_FLOAT: val = static_cast<double>(item.value.datafloat); break;
    case CTL_DATA_TYPE_DOUBLE: val = item.value.datadouble; break;
    default: val = kNaN; break;
    }
    const bool ok = std::isfinite(val);
    if (outValid) *outValid = ok;
    return ok ? val : kNaN;
}

void EnsureIgcl() {
    if (g_checkedIgcl) return;
    g_checkedIgcl = true;
    g_igclDll = LoadLibraryExW(L"ControlLib.dll", nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (!g_igclDll) return;
    auto initFn = reinterpret_cast<CtlInitFn>(GetProcAddress(g_igclDll, "ctlInit"));
    auto closeFn = reinterpret_cast<CtlCloseFn>(GetProcAddress(g_igclDll, "ctlClose"));
    g_ctlEnumDevices = reinterpret_cast<CtlEnumDevicesFn>(GetProcAddress(g_igclDll, "ctlEnumerateDevices"));
    g_ctlGetDeviceProps = reinterpret_cast<CtlGetDevicePropsFn>(GetProcAddress(g_igclDll, "ctlGetDeviceProperties"));
    g_ctlPowerTelemetryGet = reinterpret_cast<CtlPowerTelemetryGetFn>(GetProcAddress(g_igclDll, "ctlPowerTelemetryGet"));
    if (!initFn || !g_ctlEnumDevices || !g_ctlGetDeviceProps || !g_ctlPowerTelemetryGet) {
        FreeLibrary(g_igclDll);
        g_igclDll = nullptr;
        return;
    }
    ctl_init_args_t args{};
    args.Size = sizeof(args);
    args.Version = 0;
    args.AppVersion = CTL_IMPL_VERSION;
    args.flags = CTL_INIT_FLAG_USE_LEVEL_ZERO;
    ctl_result_t res = initFn(&args, &g_igclHandle);
    if (res != CTL_RESULT_SUCCESS && res != CTL_RESULT_SUCCESS_STILL_OPEN_BY_ANOTHER_CALLER) {
        args.flags = 0;
        res = initFn(&args, &g_igclHandle);
    }
    if ((res == CTL_RESULT_SUCCESS || res == CTL_RESULT_SUCCESS_STILL_OPEN_BY_ANOTHER_CALLER) && g_igclHandle) {
        g_igclReady = true;
    } else {
        if (g_igclHandle && closeFn) (void)closeFn(g_igclHandle);
        g_igclHandle = nullptr;
        FreeLibrary(g_igclDll);
        g_igclDll = nullptr;
    }
}

void ReadIntelGpusIgcl(ti_gpu_sample_t* out_gpus, int32_t capacity, int32_t* out_count) {
    EnsureIgcl();
    if (!g_igclReady || !g_igclHandle || *out_count >= capacity) return;

    uint32_t devCount = 0;
    if (g_ctlEnumDevices(g_igclHandle, &devCount, nullptr) != CTL_RESULT_SUCCESS || devCount == 0) return;
    std::vector<ctl_device_adapter_handle_t> devices(devCount, nullptr);
    if (g_ctlEnumDevices(g_igclHandle, &devCount, devices.data()) != CTL_RESULT_SUCCESS) return;

    for (uint32_t i = 0; i < devCount && *out_count < capacity; ++i) {
        if (!devices[i]) continue;
        ctl_device_adapter_properties_t props{};
        props.Size = sizeof(props);
        props.Version = 2;
        if (g_ctlGetDeviceProps(devices[i], &props) != CTL_RESULT_SUCCESS) {
            props = {};
            props.Size = sizeof(props);
            props.Version = 1;
            if (g_ctlGetDeviceProps(devices[i], &props) != CTL_RESULT_SUCCESS) continue;
        }
        if (props.pci_vendor_id != 0x8086u) continue;

        ti_gpu_sample_t g = MakeEmptyGpu(0x8086u, "Intel IGCL");
        g.bus_number = props.adapter_bdf.bus;
        std::strncpy(g.name, props.name, sizeof(g.name) - 1);

        ctl_power_telemetry_t tm{};
        tm.Size = sizeof(tm);
        tm.Version = 0;
        if (g_ctlPowerTelemetryGet(devices[i], &tm) == CTL_RESULT_SUCCESS) {
            bool ok = false;
            double v = ReadIgclItem(tm.gpuCurrentTemperature, &ok);
            if (ok && v > 0.0 && v < 150.0) g.temp_c = v;

            v = ReadIgclItem(tm.gpuCurrentClockFrequency, &ok);
            if (ok && v >= 0.0) g.core_mhz = v;

            v = ReadIgclItem(tm.vramCurrentClockFrequency, &ok);
            if (ok && v >= 0.0) g.mem_mhz = v;

            v = ReadIgclItem(tm.gpuVoltage, &ok);
            if (ok && v >= 0.0) {
                g.voltage_v = (tm.gpuVoltage.units == CTL_UNITS_VOLTAGE_MILLIVOLTS) ? (v / 1000.0) : v;
            }

            for (int f = 0; f < CTL_FAN_COUNT; ++f) {
                const double fv = ReadIgclItem(tm.fanSpeed[f], &ok);
                if (!ok || fv < 0.0) continue;
                if (tm.fanSpeed[f].units == CTL_UNITS_ANGULAR_SPEED_RPM && std::isnan(g.fan_rpm)) g.fan_rpm = fv;
                else if (tm.fanSpeed[f].units == CTL_UNITS_PERCENT && std::isnan(g.fan_duty_pct)) g.fan_duty_pct = fv;
            }

            // Compute instantaneous power (W) and global activity (%) from monotonic IGCL counters.
            bool tsOk = false;
            const double nowSec = ReadIgclItem(tm.timeStamp, &tsOk);
            bool eOk = false;
            double energyJ = ReadIgclItem(tm.totalCardEnergyCounter, &eOk);
            if (!eOk) energyJ = ReadIgclItem(tm.gpuEnergyCounter, &eOk);
            bool actOk = false;
            const double actSec = ReadIgclItem(tm.globalActivityCounter, &actOk);

            if (tsOk) {
                const uint64_t key = (static_cast<uint64_t>(props.pci_device_id) << 32) |
                                     (static_cast<uint64_t>(props.adapter_bdf.bus) << 16) |
                                     static_cast<uint64_t>(props.adapter_bdf.device << 8) |
                                     static_cast<uint64_t>(props.adapter_bdf.function);
                auto& st = g_igclStates[key];
                if (st.initialized && nowSec > st.lastTimeSec) {
                    const double dt = nowSec - st.lastTimeSec;
                    if (eOk && energyJ >= st.lastEnergyJ && dt > 0.05) {
                        const double watts = (energyJ - st.lastEnergyJ) / dt;
                        if (std::isfinite(watts) && watts >= 0.0 && watts < 1500.0) g.power_w = watts;
                    }
                    if (actOk && actSec >= st.lastActivitySec && dt > 0.05) {
                        const double pct = ((actSec - st.lastActivitySec) / dt) * 100.0;
                        if (std::isfinite(pct)) g.util_pct = pct > 100.0 ? 100.0 : (pct < 0.0 ? 0.0 : pct);
                    }
                }
                if (eOk) st.lastEnergyJ = energyJ;
                if (actOk) st.lastActivitySec = actSec;
                st.lastTimeSec = nowSec;
                st.initialized = true;
            }
        }

        out_gpus[(*out_count)++] = g;
    }
}

} // namespace

namespace ti_internal {

int32_t ReadNvidiaGpus(ti_gpu_sample_t* out_gpus, int32_t capacity, int32_t* out_count);

int32_t ReadGpus(ti_gpu_sample_t* out_gpus, int32_t capacity, int32_t* out_count) {
    if (!out_gpus || !out_count || capacity <= 0) return TI_ERR_INVALID_ARG;
    *out_count = 0;

    (void)ReadNvidiaGpus(out_gpus, capacity, out_count);

    std::lock_guard<std::mutex> lock(g_vendorMutex);
    if (!ReadAmdGpusAdlx(out_gpus, capacity, out_count)) {
        ReadAmdGpusAdl2(out_gpus, capacity, out_count);
    }
    ReadIntelGpusIgcl(out_gpus, capacity, out_count);
    return *out_count > 0 ? TI_OK : TI_ERR_UNAVAILABLE;
}

} // namespace ti_internal
