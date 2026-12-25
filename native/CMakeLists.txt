cmake_minimum_required(VERSION 3.20)
project(TuringInsightNative VERSION 2.0.0 LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)

if(MSVC)
    add_compile_options(/W4 /WX /O2 /EHsc /utf-8 /permissive- /Zc:__cplusplus /external:anglebrackets /external:W0)
    add_compile_definitions(NOMINMAX WIN32_LEAN_AND_MEAN _CRT_SECURE_NO_WARNINGS UNICODE _UNICODE)
    # Statically link CRT only if desired; dynamic keeps binary tiny and consistent on Win10/11.
else()
    add_compile_options(-O3 -Wall -Wextra -Werror -fvisibility=hidden)
endif()

include_directories(${CMAKE_CURRENT_SOURCE_DIR}/include)

set(NATIVE_COMMON_SOURCES
    src/abi_exports.cpp
    src/shm_ring.cpp
)

if(WIN32)
    set(NATIVE_PLATFORM_SOURCES
        src/win/sys_nt_probe.cpp
        src/win/smbios_rsmb.cpp
        src/win/storage_ioctl_smart.cpp
        src/win/gpu_nvidia.cpp
        src/win/gpu_amd_intel.cpp
        src/win/power_native.cpp
        src/win/wmi_com.cpp
    )
    set(NATIVE_PLATFORM_LIBS iphlpapi powrprof ole32 oleaut32 wbemuuid)
else()
    set(NATIVE_PLATFORM_SOURCES
        src/linux/linux_probes.cpp
    )
    set(NATIVE_PLATFORM_LIBS pthread rt dl)
endif()

# 1. Shared native telemetry & control engine (turing_native.dll / libturing_native.so)
add_library(turing_native SHARED ${NATIVE_COMMON_SOURCES} ${NATIVE_PLATFORM_SOURCES})
target_compile_definitions(turing_native PRIVATE TURING_NATIVE_EXPORTS)
if(WIN32)
    # Stage vendor headers as SYSTEM includes so /W4 /WX applies strictly to our code.
    target_include_directories(turing_native SYSTEM PRIVATE
        ${CMAKE_CURRENT_SOURCE_DIR}/third_party/igcl
        ${CMAKE_CURRENT_SOURCE_DIR}/third_party/adlx
    )
endif()
target_link_libraries(turing_native PRIVATE ${NATIVE_PLATFORM_LIBS})
set_target_properties(turing_native PROPERTIES
    PREFIX ""
    OUTPUT_NAME "turing_native"
)
if(UNIX)
    set_target_properties(turing_native PROPERTIES PREFIX "lib")
endif()

# 2. Standalone tiny native fan watchdog (turing_fan_guard.exe / turing_fan_guard)
add_executable(turing_fan_guard fan_guard/main_fan_guard.cpp)
if(WIN32)
    # Only kernel32/user32 needed (nvapi64.dll loaded dynamically with LOAD_LIBRARY_SEARCH_SYSTEM32).
else()
    target_link_libraries(turing_fan_guard PRIVATE pthread dl)
endif()

# 3. Standalone ultra-lightweight native game HUD (turing_hud.exe / turing_hud)
if(WIN32)
    add_executable(turing_hud WIN32 hud/win_d2d_hud.cpp src/shm_ring.cpp)
    target_link_libraries(turing_hud PRIVATE d2d1 dwrite dwmapi user32 gdi32)

    # 3b. Standalone ultra-lightweight pure C++20 Win32 tray & telemetry daemon (< 5 MB RAM)
    add_executable(turing_daemon WIN32 daemon/win_tray_daemon.cpp)
    target_link_libraries(turing_daemon PRIVATE shell32 user32)
else()
    find_package(X11)
    if(X11_FOUND AND X11_Xshape_FOUND)
        add_executable(turing_hud hud/linux_x11_hud.cpp src/shm_ring.cpp)
        target_include_directories(turing_hud PRIVATE ${X11_INCLUDE_DIR})
        target_link_libraries(turing_hud PRIVATE ${X11_LIBRARIES} ${X11_Xext_LIB} pthread rt)

        find_package(PkgConfig QUIET)
        if(PkgConfig_FOUND)
            pkg_check_modules(CAIRO cairo)
            pkg_check_modules(PANGOCAIRO pangocairo)
            if(CAIRO_FOUND AND PANGOCAIRO_FOUND)
                target_compile_definitions(turing_hud PRIVATE TI_HAVE_CAIRO_PANGO)
                target_include_directories(turing_hud SYSTEM PRIVATE ${CAIRO_INCLUDE_DIRS} ${PANGOCAIRO_INCLUDE_DIRS})
                target_link_libraries(turing_hud PRIVATE ${CAIRO_LIBRARIES} ${PANGOCAIRO_LIBRARIES})
                message(STATUS "turing_hud: enabled Cairo + Pango rendering")
            else()
                message(STATUS "turing_hud: Cairo/Pango not found; falling back to X11 core text")
            endif()
        endif()
    elseif(X11_FOUND)
        message(STATUS "libXext/Xshape not found; skipping native X11 HUD")
    endif()
endif()

# 4. Native ABI & functional smoke tests
enable_testing()
add_executable(native_abi_tests tests/native_abi_tests.cpp)
target_link_libraries(native_abi_tests PRIVATE turing_native)
add_test(NAME native_abi_tests COMMAND native_abi_tests)
