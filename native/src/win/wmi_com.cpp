// SPDX-License-Identifier: GPL-3.0-or-later
// Cached COM IWbemLocator / IWbemServices helper for read-only Windows WMI queries
// and whitelisted Lenovo Legion thermal getters/modes, eliminating System.Management.
#include "turing_abi.h"

#include <cmath>
#include <cstdio>
#include <cstring>
#include <limits>
#include <string>

#include <windows.h>
#include <oleauto.h>
#include <wbemidl.h>
#include <wrl/client.h>

using Microsoft::WRL::ComPtr;

namespace {

struct CoInitGuard {
    bool shouldUninit = false;
    bool ok = false;

    CoInitGuard() {
        const HRESULT hr = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
        if (hr == S_OK || hr == S_FALSE) {
            shouldUninit = true;
            ok = true;
        } else if (hr == RPC_E_CHANGED_MODE) {
            // Thread is already initialized as STA; COM calls still work safely on this thread.
            ok = true;
        }
    }

    ~CoInitGuard() {
        if (shouldUninit) {
            CoUninitialize();
        }
    }
};

std::wstring Utf8ToWide(const char* src) {
    if (!src || !src[0]) return {};
    const int needed = MultiByteToWideChar(CP_UTF8, 0, src, -1, nullptr, 0);
    if (needed <= 1) return {};
    std::wstring out(static_cast<size_t>(needed - 1), L'\0');
    MultiByteToWideChar(CP_UTF8, 0, src, -1, out.data(), needed);
    return out;
}

std::string WideToUtf8(const wchar_t* src, int len = -1) {
    if (!src) return {};
    const int needed = WideCharToMultiByte(CP_UTF8, 0, src, len, nullptr, 0, nullptr, nullptr);
    if (needed <= 0) return {};
    std::string out(static_cast<size_t>(needed), '\0');
    WideCharToMultiByte(CP_UTF8, 0, src, len, out.data(), needed, nullptr, nullptr);
    if (len < 0 && !out.empty() && out.back() == '\0') out.pop_back();
    return out;
}

void AppendJsonEscaped(std::string& out, const std::string& raw) {
    out.push_back('"');
    for (unsigned char c : raw) {
        switch (c) {
            case '"': out += "\\\""; break;
            case '\\': out += "\\\\"; break;
            case '\b': out += "\\b"; break;
            case '\f': out += "\\f"; break;
            case '\n': out += "\\n"; break;
            case '\r': out += "\\r"; break;
            case '\t': out += "\\t"; break;
            default:
                if (c < 0x20) {
                    char buf[8]{};
                    std::snprintf(buf, sizeof(buf), "\\u%04x", static_cast<unsigned int>(c));
                    out += buf;
                } else {
                    out.push_back(static_cast<char>(c));
                }
                break;
        }
    }
    out.push_back('"');
}

void AppendVariantJson(std::string& out, const VARIANT& v) {
    const VARTYPE vt = v.vt;
    if (vt == VT_EMPTY || vt == VT_NULL) {
        out += "null";
        return;
    }
    if (vt & VT_ARRAY) {
        SAFEARRAY* psa = v.parray;
        if (!psa) { out += "null"; return; }
        LONG lo = 0, hi = -1;
        if (FAILED(SafeArrayGetLBound(psa, 1, &lo)) || FAILED(SafeArrayGetUBound(psa, 1, &hi)) || hi < lo) {
            out += "[]";
            return;
        }
        out.push_back('[');
        const VARTYPE elemVt = static_cast<VARTYPE>(vt & ~VT_ARRAY);
        bool first = true;
        for (LONG i = lo; i <= hi && (i - lo) < 64; ++i) {
            if (!first) out.push_back(',');
            first = false;
            if (elemVt == VT_BSTR) {
                BSTR b = nullptr;
                if (SUCCEEDED(SafeArrayGetElement(psa, &i, &b)) && b) {
                    AppendJsonEscaped(out, WideToUtf8(b, static_cast<int>(SysStringLen(b))));
                    SysFreeString(b);
                } else {
                    out += "null";
                }
            } else if (elemVt == VT_I4 || elemVt == VT_INT) {
                LONG val = 0;
                if (SUCCEEDED(SafeArrayGetElement(psa, &i, &val))) out += std::to_string(val);
                else out += "null";
            } else if (elemVt == VT_UI4 || elemVt == VT_UINT) {
                ULONG val = 0;
                if (SUCCEEDED(SafeArrayGetElement(psa, &i, &val))) out += std::to_string(val);
                else out += "null";
            } else if (elemVt == VT_UI2) {
                USHORT val = 0;
                if (SUCCEEDED(SafeArrayGetElement(psa, &i, &val))) out += std::to_string(val);
                else out += "null";
            } else if (elemVt == VT_UI1) {
                BYTE val = 0;
                if (SUCCEEDED(SafeArrayGetElement(psa, &i, &val))) out += std::to_string(val);
                else out += "null";
            } else if (elemVt == VT_VARIANT) {
                VARIANT item{};
                VariantInit(&item);
                if (SUCCEEDED(SafeArrayGetElement(psa, &i, &item))) {
                    AppendVariantJson(out, item);
                    VariantClear(&item);
                } else {
                    out += "null";
                }
            } else {
                out += "null";
            }
        }
        out.push_back(']');
        return;
    }

    switch (vt) {
        case VT_BOOL: out += (v.boolVal == VARIANT_FALSE ? "false" : "true"); break;
        case VT_BSTR:
            if (v.bstrVal) AppendJsonEscaped(out, WideToUtf8(v.bstrVal, static_cast<int>(SysStringLen(v.bstrVal))));
            else out += "null";
            break;
        case VT_I1: out += std::to_string(static_cast<int>(v.cVal)); break;
        case VT_UI1: out += std::to_string(static_cast<unsigned int>(v.bVal)); break;
        case VT_I2: out += std::to_string(static_cast<int>(v.iVal)); break;
        case VT_UI2: out += std::to_string(static_cast<unsigned int>(v.uiVal)); break;
        case VT_I4: case VT_INT: out += std::to_string(v.lVal); break;
        case VT_UI4: case VT_UINT: out += std::to_string(v.ulVal); break;
        case VT_I8: out += std::to_string(v.llVal); break;
        case VT_UI8: out += std::to_string(v.ullVal); break;
        case VT_R4:
            if (std::isfinite(v.fltVal)) {
                char buf[64]{};
                std::snprintf(buf, sizeof(buf), "%.6g", static_cast<double>(v.fltVal));
                out += buf;
            } else out += "null";
            break;
        case VT_R8:
            if (std::isfinite(v.dblVal)) {
                char buf[64]{};
                std::snprintf(buf, sizeof(buf), "%.12g", v.dblVal);
                out += buf;
            } else out += "null";
            break;
        default: {
            VARIANT coerced{};
            VariantInit(&coerced);
            if (SUCCEEDED(VariantChangeType(&coerced, const_cast<VARIANT*>(&v), 0, VT_BSTR)) && coerced.bstrVal) {
                AppendJsonEscaped(out, WideToUtf8(coerced.bstrVal, static_cast<int>(SysStringLen(coerced.bstrVal))));
            } else {
                out += "null";
            }
            VariantClear(&coerced);
            break;
        }
    }
}

HRESULT ConnectNamespace(const std::wstring& ns, ComPtr<IWbemServices>& outSvc, bool& outAccessDenied) {
    outAccessDenied = false;
    // Initialize security once per process; ignore RPC_E_TOO_LATE when already configured by host CLR.
    static const bool s_secInit = []() {
        HRESULT hr = CoInitializeSecurity(
            nullptr, -1, nullptr, nullptr,
            RPC_C_AUTHN_LEVEL_DEFAULT,
            RPC_C_IMP_LEVEL_IMPERSONATE,
            nullptr, EOAC_NONE, nullptr);
        return SUCCEEDED(hr) || hr == RPC_E_TOO_LATE;
    }();
    (void)s_secInit;

    // Intentionally scoped to the active COM apartment call (no thread_local ComPtr
    // surviving CoUninitialize or releasing out-of-proc proxies under the loader lock).
    ComPtr<IWbemLocator> locator;
    HRESULT hr = CoCreateInstance(CLSID_WbemLocator, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&locator));
    if (FAILED(hr)) return hr;

    BSTR bstrNs = SysAllocString(ns.c_str());
    if (!bstrNs) return E_OUTOFMEMORY;
    ComPtr<IWbemServices> svc;
    hr = locator->ConnectServer(bstrNs, nullptr, nullptr, nullptr, 0, nullptr, nullptr, &svc);
    SysFreeString(bstrNs);
    if (hr == WBEM_E_ACCESS_DENIED || hr == E_ACCESSDENIED) {
        outAccessDenied = true;
        return hr;
    }
    if (FAILED(hr) || !svc) return FAILED(hr) ? hr : E_FAIL;

    hr = CoSetProxyBlanket(
        svc.Get(),
        RPC_C_AUTHN_WINNT,
        RPC_C_AUTHZ_NONE,
        nullptr,
        RPC_C_AUTHN_LEVEL_CALL,
        RPC_C_IMP_LEVEL_IMPERSONATE,
        nullptr,
        EOAC_NONE);
    if (FAILED(hr)) return hr;

    outSvc = svc;
    return S_OK;
}

bool ExtractFirstNumericProperty(IWbemClassObject* obj, double& outVal) {
    if (!obj) return false;
    SAFEARRAY* names = nullptr;
    if (FAILED(obj->GetNames(nullptr, WBEM_FLAG_ALWAYS | WBEM_FLAG_NONSYSTEM_ONLY, nullptr, &names)) || !names) {
        return false;
    }
    bool found = false;
    LONG lo = 0, hi = -1;
    if (SUCCEEDED(SafeArrayGetLBound(names, 1, &lo)) && SUCCEEDED(SafeArrayGetUBound(names, 1, &hi))) {
        for (LONG i = lo; i <= hi; ++i) {
            BSTR name = nullptr;
            if (FAILED(SafeArrayGetElement(names, &i, &name)) || !name) continue;
            if (_wcsicmp(name, L"ReturnValue") == 0) {
                SysFreeString(name);
                continue;
            }
            VARIANT v{};
            VariantInit(&v);
            if (SUCCEEDED(obj->Get(name, 0, &v, nullptr, nullptr)) && v.vt != VT_EMPTY && v.vt != VT_NULL) {
                VARIANT dbl{};
                VariantInit(&dbl);
                if (SUCCEEDED(VariantChangeType(&dbl, &v, 0, VT_R8)) && std::isfinite(dbl.dblVal)) {
                    outVal = dbl.dblVal;
                    found = true;
                }
                VariantClear(&dbl);
            }
            VariantClear(&v);
            SysFreeString(name);
            if (found) break;
        }
    }
    SafeArrayDestroy(names);
    return found;
}

bool InvokeLenovoGetter(
    IWbemServices* svc,
    IWbemClassObject* clsObj,
    const wchar_t* objPath,
    const wchar_t* methodName,
    const wchar_t* paramName,
    uint8_t paramValue,
    double& outValue,
    bool& outAccessDenied) {
    outAccessDenied = false;
    ComPtr<IWbemClassObject> inSig;
    if (FAILED(clsObj->GetMethod(methodName, 0, &inSig, nullptr)) || !inSig) return false;
    ComPtr<IWbemClassObject> inInst;
    if (FAILED(inSig->SpawnInstance(0, &inInst)) || !inInst) return false;

    VARIANT arg{};
    VariantInit(&arg);
    arg.vt = VT_UI1;
    arg.bVal = paramValue;
    HRESULT hr = inInst->Put(paramName, 0, &arg, 0);
    VariantClear(&arg);
    if (FAILED(hr)) return false;

    BSTR bPath = SysAllocString(objPath);
    BSTR bMethod = SysAllocString(methodName);
    ComPtr<IWbemClassObject> outObj;
    hr = svc->ExecMethod(bPath, bMethod, 0, nullptr, inInst.Get(), &outObj, nullptr);
    SysFreeString(bPath);
    SysFreeString(bMethod);
    if (hr == WBEM_E_ACCESS_DENIED || hr == E_ACCESSDENIED) {
        outAccessDenied = true;
        return false;
    }
    if (FAILED(hr) || !outObj) return false;
    return ExtractFirstNumericProperty(outObj.Get(), outValue);
}

int32_t ReturnJson(const std::string& json, char* out_json, int32_t capacity, int32_t* out_len) {
    const int32_t needed = static_cast<int32_t>(json.size()) + 1;
    if (out_len) *out_len = static_cast<int32_t>(json.size());
    if (!out_json || capacity < needed) {
        return TI_ERR_BUFFER_SMALL;
    }
    std::memcpy(out_json, json.data(), json.size());
    out_json[json.size()] = '\0';
    return TI_OK;
}

} // namespace

namespace ti_internal {

int32_t WmiQueryJson(const char* ns_utf8, const char* wql_utf8, char* out_json, int32_t capacity, int32_t* out_len) {
    if (!ns_utf8 || !wql_utf8 || !out_len) return TI_ERR_INVALID_ARG;
    *out_len = 0;

    const std::wstring ns = Utf8ToWide(ns_utf8);
    const std::wstring wql = Utf8ToWide(wql_utf8);
    if (ns.empty() || wql.empty()) return TI_ERR_INVALID_ARG;

    CoInitGuard co;
    if (!co.ok) return TI_ERR_UNAVAILABLE;

    ComPtr<IWbemServices> svc;
    bool accessDenied = false;
    HRESULT hr = ConnectNamespace(ns, svc, accessDenied);
    if (accessDenied) return TI_ERR_ACCESS;
    if (FAILED(hr) || !svc) return TI_ERR_UNAVAILABLE;

    BSTR bLang = SysAllocString(L"WQL");
    BSTR bQuery = SysAllocString(wql.c_str());
    ComPtr<IEnumWbemClassObject> enumerator;
    hr = svc->ExecQuery(bLang, bQuery, WBEM_FLAG_FORWARD_ONLY | WBEM_FLAG_RETURN_IMMEDIATELY, nullptr, &enumerator);
    SysFreeString(bLang);
    SysFreeString(bQuery);
    if (hr == WBEM_E_ACCESS_DENIED || hr == E_ACCESSDENIED) return TI_ERR_ACCESS;
    if (FAILED(hr) || !enumerator) return TI_ERR_UNAVAILABLE;

    std::string json;
    json.reserve(4096);
    json.push_back('[');
    bool firstRow = true;

    for (int rowCount = 0; rowCount < 512; ++rowCount) {
        IWbemClassObject* rawObj = nullptr;
        ULONG returned = 0;
        hr = enumerator->Next(5000, 1, &rawObj, &returned);
        if (hr == WBEM_E_ACCESS_DENIED || hr == E_ACCESSDENIED) return TI_ERR_ACCESS;
        if (FAILED(hr)) {
            if (rowCount == 0) return TI_ERR_UNAVAILABLE;
            break;
        }
        if (hr == WBEM_S_TIMEDOUT || returned == 0 || !rawObj) break;
        ComPtr<IWbemClassObject> obj;
        obj.Attach(rawObj);

        if (!firstRow) json.push_back(',');
        firstRow = false;
        json.push_back('{');

        SAFEARRAY* names = nullptr;
        if (SUCCEEDED(obj->GetNames(nullptr, WBEM_FLAG_ALWAYS | WBEM_FLAG_NONSYSTEM_ONLY, nullptr, &names)) && names) {
            LONG lo = 0, hi = -1;
            bool firstProp = true;
            if (SUCCEEDED(SafeArrayGetLBound(names, 1, &lo)) && SUCCEEDED(SafeArrayGetUBound(names, 1, &hi))) {
                for (LONG i = lo; i <= hi; ++i) {
                    BSTR propName = nullptr;
                    if (FAILED(SafeArrayGetElement(names, &i, &propName)) || !propName) continue;
                    VARIANT val{};
                    VariantInit(&val);
                    if (SUCCEEDED(obj->Get(propName, 0, &val, nullptr, nullptr))) {
                        if (!firstProp) json.push_back(',');
                        firstProp = false;
                        AppendJsonEscaped(json, WideToUtf8(propName, static_cast<int>(SysStringLen(propName))));
                        json.push_back(':');
                        AppendVariantJson(json, val);
                    }
                    VariantClear(&val);
                    SysFreeString(propName);
                }
            }
            SafeArrayDestroy(names);
        }
        json.push_back('}');
    }
    json.push_back(']');
    return ReturnJson(json, out_json, capacity, out_len);
}

int32_t WmiClassExists(const char* ns_utf8, const char* class_name_utf8, int32_t* out_exists) {
    if (!ns_utf8 || !class_name_utf8 || !out_exists) return TI_ERR_INVALID_ARG;
    *out_exists = 0;

    const std::wstring ns = Utf8ToWide(ns_utf8);
    const std::wstring cls = Utf8ToWide(class_name_utf8);
    if (ns.empty() || cls.empty()) return TI_ERR_INVALID_ARG;

    CoInitGuard co;
    if (!co.ok) return TI_ERR_UNAVAILABLE;

    ComPtr<IWbemServices> svc;
    bool accessDenied = false;
    HRESULT hr = ConnectNamespace(ns, svc, accessDenied);
    if (accessDenied) return TI_ERR_ACCESS;
    if (FAILED(hr) || !svc) return TI_ERR_UNAVAILABLE;

    BSTR bCls = SysAllocString(cls.c_str());
    ComPtr<IWbemClassObject> obj;
    hr = svc->GetObject(bCls, 0, nullptr, &obj, nullptr);
    SysFreeString(bCls);
    if (SUCCEEDED(hr) && obj) {
        *out_exists = 1;
        return TI_OK;
    }
    if (hr == WBEM_E_ACCESS_DENIED || hr == E_ACCESSDENIED) return TI_ERR_ACCESS;
    return TI_OK;
}

int32_t LenovoReadSensors(double* out_cpu_temp, double* out_gpu_temp, double* out_cpu_fan, double* out_gpu_fan, int32_t* out_access_denied) {
    const double kNaN = std::numeric_limits<double>::quiet_NaN();
    if (out_cpu_temp) *out_cpu_temp = kNaN;
    if (out_gpu_temp) *out_gpu_temp = kNaN;
    if (out_cpu_fan) *out_cpu_fan = kNaN;
    if (out_gpu_fan) *out_gpu_fan = kNaN;
    if (out_access_denied) *out_access_denied = 0;

    CoInitGuard co;
    if (!co.ok) return TI_ERR_UNAVAILABLE;

    ComPtr<IWbemServices> svc;
    bool accessDenied = false;
    HRESULT hr = ConnectNamespace(L"root\\WMI", svc, accessDenied);
    if (accessDenied) {
        if (out_access_denied) *out_access_denied = 1;
        return TI_ERR_ACCESS;
    }
    if (FAILED(hr) || !svc) return TI_ERR_UNAVAILABLE;

    BSTR bLang = SysAllocString(L"WQL");
    BSTR bQuery = SysAllocString(L"SELECT * FROM LENOVO_FAN_METHOD");
    ComPtr<IEnumWbemClassObject> enumerator;
    hr = svc->ExecQuery(bLang, bQuery, WBEM_FLAG_FORWARD_ONLY | WBEM_FLAG_RETURN_IMMEDIATELY, nullptr, &enumerator);
    SysFreeString(bLang);
    SysFreeString(bQuery);
    if (hr == WBEM_E_ACCESS_DENIED || hr == E_ACCESSDENIED) {
        if (out_access_denied) *out_access_denied = 1;
        return TI_ERR_ACCESS;
    }
    if (FAILED(hr) || !enumerator) return TI_ERR_UNAVAILABLE;

    IWbemClassObject* rawInst = nullptr;
    ULONG returned = 0;
    hr = enumerator->Next(3000, 1, &rawInst, &returned);
    if (FAILED(hr) || returned == 0 || !rawInst) return TI_ERR_UNAVAILABLE;
    ComPtr<IWbemClassObject> inst;
    inst.Attach(rawInst);

    VARIANT relPath{};
    VariantInit(&relPath);
    if (FAILED(inst->Get(L"__RELPATH", 0, &relPath, nullptr, nullptr)) || relPath.vt != VT_BSTR || !relPath.bstrVal) {
        VariantClear(&relPath);
        return TI_ERR_UNAVAILABLE;
    }

    BSTR bCls = SysAllocString(L"LENOVO_FAN_METHOD");
    ComPtr<IWbemClassObject> clsObj;
    hr = svc->GetObject(bCls, 0, nullptr, &clsObj, nullptr);
    SysFreeString(bCls);
    if (FAILED(hr) || !clsObj) {
        VariantClear(&relPath);
        return TI_ERR_UNAVAILABLE;
    }

    double v = 0;
    bool denied = false;
    if (out_cpu_temp && InvokeLenovoGetter(svc.Get(), clsObj.Get(), relPath.bstrVal, L"Fan_GetCurrentSensorTemperature", L"SensorID", 3, v, denied)) {
        *out_cpu_temp = v;
    }
    if (denied && out_access_denied) *out_access_denied = 1;
    if (out_gpu_temp && InvokeLenovoGetter(svc.Get(), clsObj.Get(), relPath.bstrVal, L"Fan_GetCurrentSensorTemperature", L"SensorID", 4, v, denied)) {
        *out_gpu_temp = v;
    }
    if (denied && out_access_denied) *out_access_denied = 1;
    if (out_cpu_fan && InvokeLenovoGetter(svc.Get(), clsObj.Get(), relPath.bstrVal, L"Fan_GetCurrentFanSpeed", L"FanID", 0, v, denied)) {
        *out_cpu_fan = v;
    }
    if (denied && out_access_denied) *out_access_denied = 1;
    if (out_gpu_fan && InvokeLenovoGetter(svc.Get(), clsObj.Get(), relPath.bstrVal, L"Fan_GetCurrentFanSpeed", L"FanID", 1, v, denied)) {
        *out_gpu_fan = v;
    }
    if (denied && out_access_denied) *out_access_denied = 1;

    VariantClear(&relPath);
    return (out_access_denied && *out_access_denied) ? TI_ERR_ACCESS : TI_OK;
}

int32_t LenovoSmartFanMode(int32_t set_mode, int32_t* out_current_mode, int32_t* out_supports_write) {
    if (out_current_mode) *out_current_mode = -1;
    if (out_supports_write) *out_supports_write = 0;

    CoInitGuard co;
    if (!co.ok) return TI_ERR_UNAVAILABLE;

    ComPtr<IWbemServices> svc;
    bool accessDenied = false;
    HRESULT hr = ConnectNamespace(L"root\\WMI", svc, accessDenied);
    if (accessDenied) return TI_ERR_ACCESS;
    if (FAILED(hr) || !svc) return TI_ERR_UNAVAILABLE;

    BSTR bLang = SysAllocString(L"WQL");
    BSTR bQuery = SysAllocString(L"SELECT * FROM LENOVO_GAMEZONE_DATA");
    ComPtr<IEnumWbemClassObject> enumerator;
    hr = svc->ExecQuery(bLang, bQuery, WBEM_FLAG_FORWARD_ONLY | WBEM_FLAG_RETURN_IMMEDIATELY, nullptr, &enumerator);
    SysFreeString(bLang);
    SysFreeString(bQuery);
    if (hr == WBEM_E_ACCESS_DENIED || hr == E_ACCESSDENIED) return TI_ERR_ACCESS;
    if (FAILED(hr) || !enumerator) return TI_ERR_UNAVAILABLE;

    IWbemClassObject* rawInst = nullptr;
    ULONG returned = 0;
    hr = enumerator->Next(3000, 1, &rawInst, &returned);
    if (FAILED(hr) || returned == 0 || !rawInst) return TI_ERR_UNAVAILABLE;
    ComPtr<IWbemClassObject> inst;
    inst.Attach(rawInst);

    VARIANT relPath{};
    VariantInit(&relPath);
    if (FAILED(inst->Get(L"__RELPATH", 0, &relPath, nullptr, nullptr)) || relPath.vt != VT_BSTR || !relPath.bstrVal) {
        VariantClear(&relPath);
        return TI_ERR_UNAVAILABLE;
    }

    BSTR bCls = SysAllocString(L"LENOVO_GAMEZONE_DATA");
    ComPtr<IWbemClassObject> clsObj;
    hr = svc->GetObject(bCls, 0, nullptr, &clsObj, nullptr);
    SysFreeString(bCls);
    if (FAILED(hr) || !clsObj) {
        VariantClear(&relPath);
        return TI_ERR_UNAVAILABLE;
    }

    ComPtr<IWbemClassObject> setInSig;
    const bool canWrite = SUCCEEDED(clsObj->GetMethod(L"SetSmartFanMode", 0, &setInSig, nullptr)) && setInSig != nullptr;
    if (out_supports_write) *out_supports_write = canWrite ? 1 : 0;

    if (out_current_mode) {
        BSTR bGet = SysAllocString(L"GetSmartFanMode");
        ComPtr<IWbemClassObject> outObj;
        hr = svc->ExecMethod(relPath.bstrVal, bGet, 0, nullptr, nullptr, &outObj, nullptr);
        SysFreeString(bGet);
        if (SUCCEEDED(hr) && outObj) {
            VARIANT v{};
            VariantInit(&v);
            if (SUCCEEDED(outObj->Get(L"Data", 0, &v, nullptr, nullptr))) {
                VARIANT i32{};
                VariantInit(&i32);
                if (SUCCEEDED(VariantChangeType(&i32, &v, 0, VT_I4))) {
                    *out_current_mode = i32.lVal;
                }
                VariantClear(&i32);
            }
            VariantClear(&v);
        }
    }

    if (set_mode >= 1 && set_mode <= 3) {
        if (!canWrite) {
            VariantClear(&relPath);
            return TI_ERR_UNSUPPORTED;
        }
        ComPtr<IWbemClassObject> inInst;
        if (FAILED(setInSig->SpawnInstance(0, &inInst)) || !inInst) {
            VariantClear(&relPath);
            return TI_ERR_INTERNAL;
        }
        VARIANT arg{};
        VariantInit(&arg);
        arg.vt = VT_UI4;
        arg.ulVal = static_cast<ULONG>(set_mode);
        hr = inInst->Put(L"Data", 0, &arg, 0);
        VariantClear(&arg);
        if (FAILED(hr)) {
            VariantClear(&relPath);
            return TI_ERR_UNAVAILABLE;
        }

        BSTR bSet = SysAllocString(L"SetSmartFanMode");
        ComPtr<IWbemClassObject> outObj;
        hr = svc->ExecMethod(relPath.bstrVal, bSet, 0, nullptr, inInst.Get(), &outObj, nullptr);
        SysFreeString(bSet);
        VariantClear(&relPath);
        if (hr == WBEM_E_ACCESS_DENIED || hr == E_ACCESSDENIED) return TI_ERR_ACCESS;
        if (FAILED(hr)) return TI_ERR_UNAVAILABLE;
        if (outObj) {
            VARIANT rv{};
            VariantInit(&rv);
            if (SUCCEEDED(outObj->Get(L"ReturnValue", 0, &rv, nullptr, nullptr))) {
                VARIANT i32{};
                VariantInit(&i32);
                const bool bad = SUCCEEDED(VariantChangeType(&i32, &rv, 0, VT_I4)) && i32.lVal != 0;
                VariantClear(&i32);
                VariantClear(&rv);
                if (bad) return TI_ERR_UNAVAILABLE;
            } else {
                VariantClear(&rv);
            }
        }
        return TI_OK;
    }

    VariantClear(&relPath);
    return TI_OK;
}

} // namespace ti_internal
