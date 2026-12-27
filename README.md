<div align="center">

<img src="docs/images/logo.png" alt="TuringInsight" width="80" height="80" />

# 图灵洞见 · TuringInsight

**跨平台、零遥测、本地优先的硬件监控与安全风扇控制工具**

[![Release](https://img.shields.io/github/v/release/FelixSolomonLiu/TuringInsight?style=flat-square&label=Release&color=00D9FF&labelColor=0A151B)](https://github.com/FelixSolomonLiu/TuringInsight/releases/latest)
[![Platforms](https://img.shields.io/badge/Windows%2010%2F11%20%7C%20Linux%20x64%2Farm64-0078D4?style=flat-square&labelColor=0A151B)](#-下载)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?style=flat-square&labelColor=0A151B)](https://dotnet.microsoft.com/)
[![C++20 Native](https://img.shields.io/badge/C%2B%2B20-Native%20ABI%20v2-00599C?style=flat-square&labelColor=0A151B)](#-工作原理)
[![License](https://img.shields.io/badge/GPL--3.0--or--later-FFB020?style=flat-square&labelColor=0A151B)](LICENSE)

[下载](#-下载) · [核心升级](#-r210-架构瘦身与性能里程碑) · [工作模式](#-工作模式与权限) · [工作原理](#-工作原理) · [快捷键](#-快捷键) · [构建](#-从源码构建) · [FAQ](#-常见问题)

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

## r210 架构、瘦身与性能里程碑

当前版本 **`1.3.3+r210`** 已完成 **C++20 原生底层 + C# `.NET 10` UI 深度瘦身** 全链路三批优化，并通过 Windows + Linux（x64 / arm64）双端 CI 与全平台出包：

- **C++20 原生核心引擎（`TI_ABI_VERSION 2`）**：`turing_native.dll` / `libturing_native.so`（仅 **77 KB**）16/16 导出全部接通——NT/IPHelper 系统与进程快照、SMBIOS/DIMM、NVMe + SATA SMART IOCTL、NVIDIA NVML/NVAPI、**官方 AMD ADLX（`amdadlx64.dll`，保留 ADL2 回退）**、**官方 Intel Arc IGCL（`ControlLib.dll`）**、Windows 电源档位、WMI COM（**彻底移除 `System.Management` 包与全部业务引用**）以及无锁 seqlock 共享内存 Ring v2（`Local\TuringInsight.Ring.v2`）。
- **独立纯 C++20 托盘守护 `turing_daemon.exe`（36.5 KB）**：零 .NET CLR、零 Avalonia，Windows 11 实测 **`PM 17.3 MB` / `WS 27.3 MB` / 句柄 `165`**；主面板完全关闭时仍可维持系统托盘实时读数、右键控制与共享内存 HUD 数据流，点击即可按需拉起主界面。
- **独立原生 Game HUD `turing_hud`（替代旧 Avalonia Overlay）**：
  - 已彻底下线独立的 `HardwareDashboard.Overlay` 项目与 EXE（消除重复嵌入字体约 `14.2 MB`），并删除冗余字体 `NotoSansCJKsc-VF.ttf`（`34.47 MB`）。
  - **Windows**（[win_d2d_hud.cpp](native/hud/win_d2d_hud.cpp)，**55 KB**）：Direct2D 软件渲染 + DirectWrite，支持横向 / 竖向 / 详细诊断三种布局、多屏锚点、Per-Monitor DPI 与点击穿透；实测 **`PM 5.1 MB` / `WS 14.0 MB` / 句柄 `147`**（较旧 Avalonia Overlay `86.7 MB` 降 **`94.1%`**）。
  - **Linux**（[linux_x11_hud.cpp](native/hud/linux_x11_hud.cpp)）：X11 + **Cairo + Pango** 抗锯齿圆角药丸、**32-bit ARGB 半透明背景**、UTF-8/中文语义配色与 `XShape` 点击穿透（无合成器或缺失 Cairo/Pango 时自动安全回退）。
- **冷启动 `39.2s → ~1–3s`（主窗 6 秒全指标就绪）**：旁路 `LibreHardwareMonitorLib` 最耗时的 `IsStorageEnabled`（`35.8s`）与冗余 `IsMemoryEnabled`（`2.25s`）枚举，在 `turing_native.dll` 就绪时改走原生 3 ms IOCTL SMART；实测启动 **6 秒** 即全指标就绪（`6 正常 · 1 降级 · 1 未就绪`）。
- **C# UI 深度瘦身与实测内存**：
  - 删除 `TuringInsightCJK-Medium.ttf`（保留 `Regular` + `SemiBold`），`TuringInsight.dll` 从 `16.57 MB` 降至 **`12.46 MB`（`-4.11 MB`）**；彻底清理废弃的 `OverlayViewModel.cs`、`GameOverlayClickThroughPolicy.cs` 与未打包 Logo 草稿；修复 `GpuTelemetryProbe` 接入 **Intel Arc (`0x8086`) IGCL** 路由。
  - 新增设置项 **「开机使用轻量 C++ 守护」**（[SettingsPage.axaml](src/HardwareDashboard.UI/Views/Pages/SettingsPage.axaml)），可一键切换 Windows 启动项至 `turing_daemon.exe`（约 `17.3 MB` 内存）。
  - 托盘模式（`--minimized`）延迟创建 `MainWindow`（启动态 `MainWinHandle=0`），实测 **`PM 62.7–75.1 MB`**；主窗启动 6s 实测 **`PM 137.3 MB` / `WS 245.0 MB`**（较 `r209` 再降 `17.4 MB`，早期 `r199` 基准为 `2,094 MB`）。
  - 安装包从 `r199` 的 `157.7 MB` 瘦身至 **`42.3 MB`（`-73.2%`）**；拆分 `MainViewModel.cs`、`MainViewModel.Insights.cs` 与 `QuickOverviewWindow.axaml.cs` 共 11 个 cohesive partial 文件。
- **可控历史库与交互打磨**：SQLite `auto_vacuum=INCREMENTAL`、保留期可选（`7D / 14D / 30D`）与一键压缩；游戏 HUD 三态开关（关闭 / 随游戏自动 / 常驻）；全量 CJK/Latin 字体与 5 套主题资源一致性校验通过。

---

## 下载

最新版本：[**`v1.3.3-r210`**](https://github.com/FelixSolomonLiu/TuringInsight/releases/tag/v1.3.3-r210)（全部发行包均附带 SHA-256 校验文件，免装 .NET 运行时）。

| Windows 10 / 11 (x64) | Linux x64 | Linux arm64 |
| :--- | :--- | :--- |
| [安装向导 (.exe · 42.3 MB)](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r210/TuringInsight-1.3.3-win-x64-setup-r210.exe) | [Debian / Ubuntu (.deb · 41.6 MB)](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r210/turing-insight_1.3.3-210_amd64.deb) | [Debian / Ubuntu (.deb · 38.9 MB)](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r210/turing-insight_1.3.3-210_arm64.deb) |
| [绿色便携版 (.zip · 57.3 MB)](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r210/TuringInsight-1.3.3-win-x64-portable-r210.zip) | [通用自包含 (.tar.gz · 51.6 MB)](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r210/TuringInsight-1.3.3-linux-x64-r210.tar.gz) | [通用自包含 (.tar.gz · 49.1 MB)](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r210/TuringInsight-1.3.3-linux-arm64-r210.tar.gz) |
| [Setup SHA-256](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r210/TuringInsight-1.3.3-win-x64-setup-r210-SHA256SUMS.txt) · [ZIP SHA-256](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r210/TuringInsight-1.3.3-win-x64-portable-r210-SHA256SUMS.txt) | [x64 SHA-256](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r210/TuringInsight-linux-x64-SHA256SUMS.txt) | [arm64 SHA-256](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r210/TuringInsight-linux-arm64-SHA256SUMS.txt) |

**Linux 安装提示**

```bash
# Ubuntu / Debian（自动安装 Cairo / Pango 等 HUD 运行库依赖）
sudo apt install ./turing-insight_1.3.3-210_amd64.deb

# Wayland 桌面建议为系统快捷键绑定浮窗呼出：
/usr/bin/turing-insight --toggle-quick-overview
```

**Windows 轻量常驻提示**：除直接运行 `TuringInsight.exe`（支持 `--minimized` 延迟建窗）外，也可直接启动同目录下的 `turing_daemon.exe` 以纯 C++20 守护形态常驻托盘（约 `17.3 MB` 内存），需要查看完整面板时双击托盘图标即可按需打开。

---

## 工作模式与权限

不同硬件平台暴露的传感器和风扇控制接口差异很大，TuringInsight 会在启动时自动探测并切换对应能力：

| 能力 | 默认监控 | 档位模式（Tier B） | PWM / 温控曲线（Tier A） | 游戏 HUD |
| :--- | :---: | :---: | :---: | :---: |
| 温度 / 负载 / 频率 / 功耗 / 磁盘 / 网络 | ✓ | ✓ | ✓ | ✓（FPS / 1% Low） |
| SQLite 历史（7/14/30 天）与防抖告警 | ✓ | ✓ | ✓ | — |
| 硬件切换：`安静 / 均衡 / 性能` | — | ✓ | ✓ | — |
| 自定义固定占空比 / 4 节点曲线 | — | — | ✓ | — |
| 需要管理员 / `pkexec` 提权 | 否 | 视接口 | 是 | 仅一次性加入 ETW 组 |
| 退出 / 崩溃自动恢复默认 | — | ✓ | ✓（独立看门狗） | 不注入进程 |

- **PWM 通道**：Windows 支持 `NVAPI`（含 `0 RPM` 停转唤醒）、`AMD ADL2`、`LHM SuperIO`（`SlowRamp` 校验）；Linux 支持 `/sys/class/hwmon/*/pwm*`。
- **档位降级**：硬件锁死 PWM 时自动提供 Windows `powercfg`、联想 Legion GameZone WMI 或 Linux ACPI `platform_profile`。
- **硬件验证边界**：已在 Windows 11 + NVIDIA GTX 1660 SUPER + NVMe/SATA + Gigabyte H470M K 完成实机全量验证；AMD ADLX/ADL2 与 Intel Arc IGCL 已基于官方头文件动态加载编译通过，Linux x64/arm64 已通过 CI 与出包，仍欢迎对应真机用户反馈适配报告（风扇页「导出兼容报告」生成脱敏 JSON）。

---

## 桌面形态

| 形态 | 触发方式 | 定位 |
| :--- | :--- | :--- |
| **主工作台** | 点击托盘左键 / 双击启动 | 总览、性能深剖（CPU/GPU/内存/存储网络）、散热与风扇控制、12 类硬件清单、传感器目录、采集诊断、历史告警、设置与环境自检 |
| **边缘快捷总览** | `Ctrl + Shift + Space` 或屏幕边缘悬停 | 可拖拽调宽并记忆（`440–1080px`）、顶部实时功耗与累计耗电胶囊、可折叠趋势图、点击卡片原地切换 CPU/GPU/内存/磁盘/网络排行 |
| **任务栏快览 & 原生游戏 HUD** | 右键托盘 / `Ctrl + Shift + O` | 紧凑状态卡片（含磁盘 I/O 与网络）和零注入透明 FPS / 帧时间悬浮条（由独立 C++20 `turing_hud` 渲染） |
| **纯 C++20 托盘守护** | 运行 `turing_daemon.exe` | 约 `17.3 MB` 内存常驻托盘与共享内存采集，主面板关闭时仍可持续供给原生游戏 HUD |

---

## 工作原理

```text
TuringInsight.UI (Avalonia 12 · 延迟建窗 · 纯 Win32 宿主) ──┐
                                                             ├── HardwareDashboard.Contracts (版本化 DTO)
                                                             │        │
                                                             └── HardwareDashboard.Application (采样 / SQLite / 告警 / 分层风扇路由)
                                                                      ├── C++20 native/ (turing_native.dll/.so · ABI v2 · 16 导出 · Ring v2)
                                                                      │   ├── Windows: SMBIOS · NVMe/SATA IOCTL · NVML/NVAPI · ADLX/ADL2 · IGCL · WMI COM · powrprof
                                                                      │   ├── Linux:   /proc · /sys hwmon · platform_profile · DRM
                                                                      │   ├── turing_hud (Win SW Direct2D / Linux Cairo+Pango+ARGB)
                                                                      │   ├── turing_daemon.exe (Win32 纯原生托盘与共享内存守护)
                                                                      │   └── turing_fan_guard (独立崩溃恢复风扇看门狗)
                                                                      └── TuringInsight.Agent (独立 IPC 采集宿主 + 风扇看门狗会话)
```

1. **进程解耦与低开销**：Agent 异常断开或系统休眠唤醒后自动重连，期间由进程内只读采样保底；托盘后台冷休眠与 `--minimized` 延迟建窗显著压低常驻内存，恢复时自动重载。
2. **原生层安全边界**：C++20 `native/` 以严格版本化、边界校验的 `extern "C"` ABI（[NativeAbiContractTests.cs](tests/HardwareDashboard.Application.Tests/NativeAbiContractTests.cs)）提供只读探针、seqlock 共享内存及受限守护；AMD ADLX / Intel IGCL 均为运行时按系统目录动态加载，不绑定或分发厂商驱动 DLL，缺失时平滑降级。
3. **防误用保护**：风扇编辑曲线按 `厂商 + 型号 + 主板 + BIOS` 硬件指纹隔离保存，跨机绝不误套旧曲线；接管期间检测 `FanControl` / `MSIAfterburner` / `SIV` 冲突，8 秒心跳中断即自动恢复固件默认。
4. **隐私边界**：导出配置单、诊断报告、备份与兼容报告均剥离主机名、用户名、序列号、MAC 与 IP。

---

## 快捷键

| 快捷键 | 操作 |
| :--- | :--- |
| `Ctrl + Shift + Space` | 呼出 / 收起边缘快捷总览浮窗 |
| `Ctrl + Shift + O` | 切换原生游戏性能 HUD 显隐 |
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
<summary><b>游戏 HUD 不显示 FPS 怎么办？</b></summary>
在《设置 → 游戏 HUD》点击一次授权，将当前账号加入 <code>Performance Log Users</code> 组并注销重新登录即可生效（使用 PresentMon 2.6.0 ETW 只读采集，不注入游戏）。
</details>

<details>
<summary><b>怎么迁移配置和告警规则到另一台电脑？</b></summary>
在《设置 → 常规与桌面》导出脱敏 JSON 备份即可在新机器还原语言、收藏、别名与告警规则；风扇曲线因绑定机器硬件指纹，换机后需重新验证。
</details>

---

## 从源码构建

需要 **.NET 10 SDK** 与 **CMake + MSVC / g++**（Linux 另需 `pkg-config libx11-dev libxext-dev libcairo2-dev libpango1.0-dev`；可选 Inno Setup 6 生成 Windows 安装向导、`dpkg-deb` 生成 Linux `.deb`）：

```powershell
# Windows: 编译 C++20 原生层（含 turing_native / turing_hud / turing_daemon / turing_fan_guard）并运行 CTest
.\scripts\build-native.ps1 -Configuration Release -RunTests:$true

# Windows: 构建与全部 530 项自动化测试 + 118 项 UI 布局校验
dotnet restore HardwareDashboard.sln --configfile NuGet.config
dotnet build HardwareDashboard.sln -c Release --no-restore
dotnet test HardwareDashboard.sln -c Release --no-build --no-restore
dotnet restore tools/UiLayoutVerifier/UiLayoutVerifier.csproj --configfile NuGet.config
dotnet run --project tools/UiLayoutVerifier/UiLayoutVerifier.csproj -c Release --no-restore

# 生成便携版 ZIP 与安装向导 EXE（输出至 outputs/）
.\scripts\build-portable.ps1
.\scripts\build-installer.ps1
```

```bash
# Linux: 编译原生层（含 Cairo + Pango + ARGB X11 HUD）并构建自包含 .tar.gz 与 .deb
chmod +x scripts/build-native.sh scripts/build-linux-packages.sh
./scripts/build-native.sh
./scripts/build-linux-packages.sh linux-x64    # 或 linux-arm64
```

<details>
<summary><b>Agent 独立命令行模式</b></summary>

```powershell
dotnet run --project src/HardwareDashboard.Agent/HardwareDashboard.Agent.csproj -- --local --once --interval-ms 1000
dotnet run --project src/HardwareDashboard.Agent/HardwareDashboard.Agent.csproj -- --fan-probe
```

</details>

---

## 参与贡献与许可

- 欢迎提交 Issue / PR，贡献请遵循 DCO sign-off（[CONTRIBUTING.md](CONTRIBUTING.md)）；安全问题请通过 [SECURITY.md](SECURITY.md) 私密披露。
- 本项目以 [**GPL-3.0-or-later**](LICENSE) 开源发布，第三方组件、Intel IGCL / AMD ADLX 头文件及字体声明见 [NOTICE](NOTICE) 与 [THIRD_PARTY.md](THIRD_PARTY.md)。
