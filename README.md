<div align="center">

<img src="docs/images/logo.png" alt="TuringInsight" width="80" height="80" />

# 图灵洞见 · TuringInsight

**跨平台、零遥测、本地优先的硬件监控与安全风扇控制工具**

[![Release](https://img.shields.io/github/v/release/FelixSolomonLiu/TuringInsight?style=flat-square&label=Release&color=00D9FF&labelColor=0A151B)](https://github.com/FelixSolomonLiu/TuringInsight/releases/latest)
[![Platforms](https://img.shields.io/badge/Win%2010%2F11%20x64%2Farm64%20%7C%20Linux%20x64%2Farm64-0078D4?style=flat-square&labelColor=0A151B)](#-下载)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?style=flat-square&labelColor=0A151B)](https://dotnet.microsoft.com/)
[![C++20 Native](https://img.shields.io/badge/C%2B%2B20-Native%20ABI%20v3-00599C?style=flat-square&labelColor=0A151B)](#-工作原理)
[![License](https://img.shields.io/badge/GPL--3.0--or--later-FFB020?style=flat-square&labelColor=0A151B)](LICENSE)

[下载](#-下载) · [核心升级](#-r212-全栈进化与性能里程碑) · [工作模式](#-工作模式与权限) · [工作原理](#-工作原理) · [快捷键](#-快捷键) · [构建](#-从源码构建) · [FAQ](#-常见问题)

</div>

<br />

<p align="center">
  <img src="docs/images/turinginsight-showcase.gif" alt="TuringInsight 默认主题实机演示" width="960" />
</p>
<p align="center">
  <sub>Windows 11 默认主题实机演示 · Intel Core i5-10400F · GTX 1660 SUPER · Gigabyte H470M K<br />
  系统总览 → 性能（CPU / GPU / 磁盘网络）→ 散热监控 → 硬件信息 → 传感器目录 → 采集诊断 → SQLite 历史与告警</sub>
</p>

---

## 为什么做这个工具

大多数硬件监控工具要么界面割裂、广告和提权弹窗繁杂，要么在驱动/固件未暴露数据时填入假的 `0`。TuringInsight 追求三件事：

- **只看真实数据**：硬件未暴露或当前权限读不到的传感器直接标注 `--`，并在诊断页说明原因。
- **监控归监控，控制归控制**：日常采样保持纯只读、零管理员弹窗；风扇调节单独隔离在受看门狗保护的子进程会话内，换电脑自动按硬件能力分级降级。
- **全本地、零上报**：SQLite 长期历史、告警规则、传感器别名与配置备份都保存在本机用户目录，不包含任何遥测上报、账号体系或云端依赖。

---

## r212 全栈进化与性能里程碑

当前版本 **`1.3.3+r212`** 已完成 **C++20 原生底层 ABI v3 + 全硬件控温守护 + 专业级原生游戏 HUD + 全量审计与内存优化**，并通过 Windows（x64 / ARM64）+ Linux（x64 / arm64）全平台构建交付：

- **C++20 原生核心引擎（`TI_ABI_VERSION 3` · 24 导出 · Ring v3）**：`turing_native.dll` / `libturing_native.so`（**92.5 KB**）全量覆盖 NT/IPHelper 系统与零句柄进程排序快照（`ti_read_top_processes_ex`，支持工作集 / 私有内存 / CPU / 磁盘 I/O）、笔记本/掌机电池充放电功率与健康度（`ti_read_battery`）、SMBIOS/DIMM、NVMe + SATA SMART IOCTL、NVIDIA NVML/NVAPI（含限频原因 `throttle_flags`）、**官方 AMD ADLX（遥测 + 手动风扇调速/自动恢复，保留 ADL2 `ti_set_amd_fan_auto_adl2` 回退）**、**官方 Intel Arc IGCL（多风扇遥测 + 固定占空比调速/自动恢复）**、Windows 电源档位、原生 WMI COM（**零 `System.Management` 依赖**）、Linux 对称原生探针（`/proc/net/dev`、`/proc/diskstats`、`/proc/<pid>/statm`、`libnvidia-ml.so.1` 动态加载）与无锁 seqlock 共享内存 `Local\TuringInsight.Ring.v3`。
- **双端纯 C++20 轻量守护与极速 `--json-once` CLI**：Windows `turing_daemon.exe`（**47.0 KB**，实测 **`PM 17.4 MB`**）与 Linux `turing_daemon` 零 .NET CLR 常驻，支持 UI 共享内存复用与 `TaskbarCreated` 托盘重建；`turing_daemon --json-once` 可毫秒级导出单行脱敏 JSON 快照（缺失字段真实返回 `null`）。
- **独立原生 Game HUD 专业升级（`turing_hud` · 57.0 KB）**：
  - **Windows**（[win_d2d_hud.cpp](native/hud/win_d2d_hud.cpp)）：Direct2D + DirectWrite 渲染（含 256 条文本宽度缓存与诊断限频标签），实测 **`PM 5.0–6.2 MB` / `WS 14.0–14.4 MB` / 句柄 `146–158`**（较旧 Avalonia Overlay 降 **93%+**）。
  - **Linux**（[linux_x11_hud.cpp](native/hud/linux_x11_hud.cpp)）：X11 + **Cairo + Pango** 抗锯齿圆角药丸、32-bit ARGB 半透明背景、`Expose` / `XRaiseWindow` 维持与 `XShape` 点击穿透。
  - **新增电竞与直播特性**：**60 点 1px 实时帧时间微曲线**（卡顿尖峰自动按 `22ms / 34ms` 橙红着色，附 `16.7ms` 参考线）、**直播/录屏隐身（`WDA_EXCLUDEFROMCAPTURE` OBS 防捕获）**、**自定义模块显示顺序**（帧率 / CPU / GPU / 内存自由排列）、**PresentMode 与 GPU Busy 诊断展示**、**游戏内快捷键即时切换位置与布局**，以及可选外部 **RTSS SharedMemory v2** 零注入桥接。
- **全硬件分层控温、水冷桥接与崩溃回滚**：
  - 独立看门狗 `turing_fan_guard`（**38.0 KB**）支持 `--lock-name` 跨进程锁、ADLX/ADL2 分离回滚与 `--restore-arg` 原始 `pwm*_enable` 基线令牌，主程序异常退出时自动回滚 NVAPI / ADLX / ADL2 / IGCL / Windows 电源计划 / Lenovo GameZone WMI / Linux hwmon / ACPI `platform_profile` / ASUS `asus-nb-wmi`。
  - 扩展多品牌 OEM 识别（联想拯救者精准匹配 / 华硕 ROG·天选 Windows+Linux / 戴尔外星人 / 惠普暗影精灵 / 微星）、Linux Polkit 提权检测与可选外部 **`liquidctl` 一体式水冷只读桥接**（自动发现本机 `liquidctl status --json` 读取 NZXT / 海盗船 / 联力水冷液温与泵速，未安装时静默标记为可选增强）。
- **散热调校前后 3 分钟实测对比、根因告警与零句柄排行**：
  - **散热监控页新增「前后 3 分钟实测对比」**：一键录制调校前基线与调校后窗口，自动计算 CPU/GPU 均温、峰值温度、风扇均值与核心功耗变化量（`Δ°C / ΔRPM / ΔW`），并导出 Markdown + JSON 实测报告。
  - **告警根因自动归因**：高温/高负载告警触发时自动附带实时负载、功耗、风扇转速、GPU 限频原因与 Top CPU 进程归因摘要。
  - **快捷总览零句柄全排行与电池胶囊**：单击 CPU / 内存 / **磁盘** 卡片即可展开对应实时 Top 进程（单次 `NtQuerySystemInformation` 扫描，零 `OpenProcess` 句柄开销）；笔记本/掌机自动在顶部功耗胶囊展示电量、充放电瓦数、剩余续航与电池健康度（台式机自动隐藏）。
  - **冷启动与内存实测**：主窗稳态 `PM 139.1–148.7 MB`（WS `79.4–98.6 MB`），托盘最小化（`--minimized`）延迟建窗 + 冷休眠 `PM 63.0–71.1 MB`；全套 **544 项单元测试 + 118 项无头 UI 布局校验** 100% 零失败通过，并通过 `scripts/verify-soak.ps1` 稳定性浸泡校验。

---

## 下载

最新版本：[**`v1.3.3-r212`**](https://github.com/FelixSolomonLiu/TuringInsight/releases/tag/v1.3.3-r212)（全部发行包均附带 SHA-256 校验文件，自包含免装 .NET 运行时）。

| Windows 10 / 11 (x64) | Windows 11 (ARM64) | Linux x64 | Linux arm64 |
| :--- | :--- | :--- | :--- |
| [安装向导 (.exe)](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r212/TuringInsight-1.3.3-win-x64-setup-r212.exe) | [绿色便携版 (.zip)](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r212/TuringInsight-1.3.3-win-arm64-portable-r212.zip) | [Debian / Ubuntu (.deb)](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r212/turing-insight_1.3.3-212_amd64.deb) | [Debian / Ubuntu (.deb)](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r212/turing-insight_1.3.3-212_arm64.deb) |
| [绿色便携版 (.zip)](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r212/TuringInsight-1.3.3-win-x64-portable-r212.zip) | [ARM64 SHA-256](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r212/TuringInsight-1.3.3-win-arm64-portable-r212-SHA256SUMS.txt) | [通用自包含 (.tar.gz)](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r212/TuringInsight-1.3.3-linux-x64-r212.tar.gz) | [通用自包含 (.tar.gz)](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r212/TuringInsight-1.3.3-linux-arm64-r212.tar.gz) |
| [Setup SHA-256](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r212/TuringInsight-1.3.3-win-x64-setup-r212-SHA256SUMS.txt) · [ZIP SHA-256](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r212/TuringInsight-1.3.3-win-x64-portable-r212-SHA256SUMS.txt) | — | [x64 SHA-256](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r212/TuringInsight-linux-x64-SHA256SUMS.txt) | [arm64 SHA-256](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r212/TuringInsight-linux-arm64-SHA256SUMS.txt) |

**Linux 安装提示**

```bash
# Ubuntu / Debian（自动安装 Cairo / Pango 等 HUD 运行库依赖）
sudo apt install ./turing-insight_1.3.3-212_amd64.deb

# Wayland 桌面建议为系统快捷键绑定浮窗呼出：
/usr/bin/turing-insight --toggle-quick-overview
```

**Windows 轻量常驻与脚本直读提示**：除直接运行 `TuringInsight.exe`（支持 `--minimized` 延迟建窗）外，可在设置中勾选「开机使用轻量 C++ 守护」启动 `turing_daemon.exe`（约 `17.4 MB` 内存），或通过 `turing_daemon.exe --json-once` 毫秒级获取当前整机遥测 JSON。

---

## 工作模式与权限

不同硬件平台暴露的传感器和风扇控制接口差异很大，TuringInsight 会在启动时自动探测并切换对应能力：

| 能力 | 默认监控 | 档位模式（Tier B） | PWM / 温控曲线（Tier A） | 游戏 HUD |
| :--- | :---: | :---: | :---: | :---: |
| 温度 / 负载 / 频率 / 功耗 / 磁盘 / 网络 / 电池 | ✓ | ✓ | ✓ | ✓（FPS / 1%L / 帧时间曲线） |
| SQLite 历史（7/14/30 天）与根因归因告警 | ✓ | ✓ | ✓ | — |
| 散热调校前后 3 分钟实测对比（Markdown + JSON） | ✓ | ✓ | ✓ | — |
| 硬件切换：`安静 / 均衡 / 性能` | — | ✓ | ✓ | — |
| 自定义固定占空比 / 4 节点曲线 | — | — | ✓ | — |
| 需要管理员 / `pkexec` 提权 | 否 | 视接口 | 是 | 仅一次性加入 ETW 组 |
| 退出 / 崩溃自动恢复默认 | — | ✓（独立看门狗） | ✓（独立看门狗） | 不注入进程 |

- **PWM 通道**：Windows 支持 `NVAPI`（含 `0 RPM` 停转唤醒）、**`AMD ADLX`（含 80°C→100% 保护上限，兼容 `ADL2` 回退）**、**`Intel IGCL`**、`LHM SuperIO`（`SlowRamp` 校验）；Linux 支持 `/sys/class/hwmon/*/pwm*`。
- **档位降级**：硬件锁死 PWM 时自动提供 Windows `powercfg`、联想 Legion GameZone WMI、Linux ACPI `platform_profile` 或华硕 Linux `asus-nb-wmi` 官方散热策略，并对华硕/戴尔/惠普/微星 WMI 做安全只读识别。
- **硬件验证边界**：已在 Windows 11 + NVIDIA GTX 1660 SUPER + NVMe/SATA + Gigabyte H470M K 完成实机全量验证；AMD ADLX、Intel Arc IGCL、`liquidctl` 水冷桥接、RTSS 共享内存桥接、Linux x64/arm64 与 Windows ARM64 已通过官方头文件编译、自动化测试与 CI 出包验证，欢迎对应真机用户反馈适配报告（风扇页「导出兼容报告」生成脱敏 JSON）。

---

## 桌面形态

| 形态 | 触发方式 | 定位 |
| :--- | :--- | :--- |
| **主工作台** | 点击托盘左键 / 双击启动 | 总览、性能深剖（CPU/GPU/内存/存储网络）、散热与前后对比测评 + 风扇控制、12 类硬件清单、传感器目录、采集诊断、历史告警、设置与环境自检 |
| **边缘快捷总览** | `Ctrl + Shift + Space` 或屏幕边缘悬停 | 可拖拽调宽并记忆（`440–1080px`）、顶部实时功耗/累计耗电/笔记本电池胶囊、可折叠趋势图、点击卡片原地切换 CPU/GPU/内存/**磁盘读写进程**/网络排行 |
| **任务栏快览 & 原生游戏 HUD** | 右键托盘 / `Ctrl + Shift + O` | 紧凑状态卡片（含磁盘 I/O 与网络）和零注入透明 FPS / 60 点帧时间曲线悬浮条（支持 OBS 录屏隐身与模块重排） |
| **纯 C++20 托盘守护 & JSON CLI** | `turing_daemon` / `--json-once` | 约 `17.4 MB` 内存常驻托盘与共享内存采集，支持 `--json-once` 毫秒级输出单行 JSON 快照 |

---

## 工作原理

```text
TuringInsight.UI (Avalonia 12 · 延迟建窗 · 纯安全托管宿主) ──┐
                                                             ├── HardwareDashboard.Contracts (版本化 DTO)
                                                             │        │
                                                             └── HardwareDashboard.Application (采样 / SQLite / 根因告警 / 分层风扇 / liquidctl 桥接)
                                                                      ├── C++20 native/ (turing_native.dll/.so · ABI v3 · 24 导出 · Ring v3)
                                                                      │   ├── Windows: NT/IPHelper · SMBIOS · NVMe/SATA IOCTL · NVML/NVAPI · ADLX/ADL2 · IGCL · WMI COM · Battery/powrprof
                                                                      │   ├── Linux:   /proc (stat/net/disk/io) · /sys (hwmon/power_supply/drm/dmi) · NVML dlopen · platform_profile
                                                                      │   ├── turing_hud (Win SW Direct2D + WDA 防捕获 / Linux Cairo+Pango+ARGB · 60 点帧时间曲线)
                                                                      │   ├── turing_daemon (Win32 托盘守护 / Linux 后台守护 + --json-once 极速输出)
                                                                      │   └── turing_fan_guard (全通道 --restore-arg 独立崩溃回滚看门狗)
                                                                      └── TuringInsight.Agent (独立 IPC 采集宿主 + 风扇看门狗会话)
```

1. **进程解耦与低开销**：Agent 异常断开或系统休眠唤醒后自动重连，期间由进程内只读采样保底；托盘后台冷休眠与 `--minimized` 延迟建窗显著压低常驻内存，恢复时自动重载。
2. **原生层安全边界**：C++20 `native/` 以严格版本化、字节对齐 `static_assert` 校验的 `extern "C"` ABI v3（[NativeAbiContractTests.cs](tests/HardwareDashboard.Application.Tests/NativeAbiContractTests.cs)）提供零句柄探针、seqlock 共享内存及受限守护；AMD ADLX / Intel IGCL / Linux NVML / RTSS 均为运行时按需动态访问，绝不捆绑驱动或注入游戏进程。
3. **防误用保护**：风扇编辑曲线按 `厂商 + 型号 + 主板 + BIOS` 硬件指纹隔离保存，跨机绝不误套旧曲线；接管期间检测 `FanControl` / `MSIAfterburner` / `SIV` 冲突，8 秒心跳中断即自动回滚固件默认。
4. **隐私边界**：导出配置单、诊断报告、前后对比测评报告、备份与兼容报告均剥离主机名、用户名、序列号、MAC 与 IP。

---

## 快捷键

| 快捷键 | 操作 |
| :--- | :--- |
| `Ctrl + Shift + Space` | 呼出 / 收起边缘快捷总览浮窗 |
| `Ctrl + Shift + O` | 切换原生游戏性能 HUD 显隐 |
| `Ctrl + Shift + P` | 游戏/预览激活时循环切换 HUD 顶部左 / 中 / 右位置 |
| `Ctrl + Shift + 1 / 2 / 3` | 游戏/预览激活时切换 HUD 横向 / 竖向 / 详细诊断布局 |
| `Ctrl + 1` ~ `Ctrl + 8` | 切换主界面 8 个页面 |
| 托盘左键 / 右键 | 左键打开主界面 · 右键弹出任务栏快览 |

---

## 常见问题

<details>
<summary><b>为什么某几项温度或风扇转速显示 <code>--</code>？</b></summary>
部分主板 EC 或笔记本未向普通用户/当前驱动暴露对应传感器。程序遵守“只读不伪造”原则，直接在《采集与诊断中心》列出原因，可在《设置 → 环境与依赖》检查可选组件。
</details>

<details>
<summary><b>为什么换了一台电脑后只能切「安静 / 均衡 / 性能」，不能拉百分比？</b></summary>
不同品牌电脑的 EC 开放程度不同，部分轻薄本或品牌机锁死了直接 PWM 写入。程序会自动降级到档位模式或只读诊断；点击风扇页「导出兼容报告」即可获取脱敏信息用于后续适配。
</details>

<details>
<summary><b>一体式水冷（如 NZXT / 海盗船）怎么显示水温和水泵转速？</b></summary>
在本机安装开源工具 <code>liquidctl</code> 并确保其在 <code>PATH</code> 中，TuringInsight 会自动以 5 秒只读节奏通过 <code>liquidctl status --json</code> 识别液温、泵速与风扇传感器（无需额外配置）。
</details>

<details>
<summary><b>游戏 HUD 不显示 FPS 或直播不想被 OBS 录进去怎么办？</b></summary>
在《设置 → 游戏 HUD》点击一次授权加入 <code>Performance Log Users</code> 组并重新登录即可启用 PresentMon 2.6.0 ETW 真实帧采集；勾选「直播/录屏隐身」即可通过 Windows <code>WDA_EXCLUDEFROMCAPTURE</code> 让 HUD 仅自己可见、不被 OBS 或录屏捕获。
</details>

---

## 从源码构建

需要 **.NET 10 SDK** 与 **CMake + MSVC / g++**（Linux 另需 `pkg-config libx11-dev libxext-dev libcairo2-dev libpango1.0-dev`；可选 Inno Setup 6 生成 Windows 安装向导、`dpkg-deb` 生成 Linux `.deb`）：

```powershell
# Windows: 编译 C++20 原生层（含 turing_native / turing_hud / turing_daemon / turing_fan_guard）并运行 CTest
.\scripts\build-native.ps1 -Configuration Release -RunTests:$true

# Windows: 构建与全部 544 项自动化测试 + 118 项 UI 布局校验
dotnet restore HardwareDashboard.sln --configfile NuGet.config
dotnet build HardwareDashboard.sln -c Release --no-restore
dotnet test HardwareDashboard.sln -c Release --no-build --no-restore
dotnet restore tools/UiLayoutVerifier/UiLayoutVerifier.csproj --configfile NuGet.config
dotnet run --project tools/UiLayoutVerifier/UiLayoutVerifier.csproj -c Release --no-restore

# 生成 x64 / ARM64 便携版 ZIP 与安装向导 EXE（输出至 outputs/）
.\scripts\build-portable.ps1
.\scripts\build-portable.ps1 -RuntimeIdentifier win-arm64
.\scripts\build-installer.ps1
```

```bash
# Linux: 编译原生层（含 Cairo + Pango + ARGB X11 HUD 与 turing_daemon）并构建自包含 .tar.gz 与 .deb
chmod +x scripts/build-native.sh scripts/build-linux-packages.sh
./scripts/build-native.sh
./scripts/build-linux-packages.sh linux-x64    # 或 linux-arm64
```

<details>
<summary><b>守护 JSON 快照与 Agent 独立命令行模式</b></summary>

```powershell
.\native\build\Release\turing_daemon.exe --json-once
dotnet run --project src/HardwareDashboard.Agent/HardwareDashboard.Agent.csproj -- --local --once --interval-ms 1000
dotnet run --project src/HardwareDashboard.Agent/HardwareDashboard.Agent.csproj -- --fan-probe
```

</details>

---

## 参与贡献与许可

- 欢迎提交 Issue / PR，贡献请遵循 DCO sign-off（[CONTRIBUTING.md](CONTRIBUTING.md)）；安全问题请通过 [SECURITY.md](SECURITY.md) 私密披露。
- 本项目以 [**GPL-3.0-or-later**](LICENSE) 开源发布，第三方组件、Intel IGCL / AMD ADLX 头文件及字体声明见 [NOTICE](NOTICE) 与 [THIRD_PARTY.md](THIRD_PARTY.md)。
