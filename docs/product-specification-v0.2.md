# 图灵洞见（TuringInsight） UI 与跨平台技术规格 v0.2

> 文档状态：v0.2 设计基线已确认；M1 只读模拟器基础纵向切片已于 2026-08-23 落地  
> 基准日期：2026-08-23  
> 文档定义阶段：UI 概念设计、GitHub 复用选型、平台范围与技术边界定义  
> v0.2 规格基线不定义：项目脚手架、业务代码、驱动、安装程序、硬件写入或风扇测试
>
> v0.2 决策：项目自有代码采用 `GPL-3.0-or-later`。后续实现以本规格为基线；当前已落地的范围见仓库 `README.md`。

> **范围提示：**除“当前进度”或“已实现”明确标注的内容外，本文描述的是规划能力，不代表真实硬件遥测、系统服务、IPC、安装包或风扇控制当前已经可用。

## 1. 执行摘要

产品采用“共享跨平台 UI 与领域层 + 各操作系统独立 Agent/Provider”的结构。

推荐默认路线：

- UI：Avalonia 12.1 + C# + .NET 10 LTS。
- 项目许可证：GPL-3.0-or-later，允许商业使用，但向外分发程序时必须按许可证提供对应源码和许可文本。
- 共享层：设备模型、传感器模型、历史、告警、风扇曲线、配置和 IPC 契约。
- 平台层：Windows、Linux、macOS 分别实现采集、权限、服务生命周期和通知。
- 开源复用：优先组合成熟库和官方 SDK，不 Fork 完整监控产品，不重复实现 USB 设备协议、主板传感器映射和 GPU 厂商接口。
- Windows 10/11：首发平台，提供完整监控；风扇控制仅对白名单硬件开放。
- Linux：第二阶段，优先只读监控；风扇控制后置。
- macOS：第三阶段，只承诺基础监控；v1 不提供风扇控制。

### 1.1 Windows 10 的重要限制

Windows 10 Home/Pro 22H2 已于 2025-10-14 结束 Microsoft 支持；ESU 和 LTSC 有各自生命周期。[Windows 10 发布信息](https://learn.microsoft.com/en-us/windows/release-health/release-information)

.NET 10 的官方 Windows 支持矩阵目前包含 Windows 11，以及仍在生命周期内的 Windows 10 Enterprise/IoT/LTSC 版本；普通 Windows 10 22H2 不在官方支持表内，且 .NET 明确不测试已被操作系统厂商停止支持的版本。[.NET 10 支持系统](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md)

因此必须在以下两条路线中确认一条：

1. **推荐：Avalonia/.NET 路线。** Windows 10 22H2 定义为“由本产品自行测试的兼容系统”，不声称仍受 Microsoft/.NET 官方支持。开发速度快，与 Windows 硬件库衔接最好。
2. **严格 Win10 上游支持：Qt/C++ 路线。** Qt 6.10 当前明确支持 Windows 10 1809+、Windows 11、Linux 和 macOS，但开发、内存安全、C++/QML 和许可证合规成本更高。[Qt 6.10 支持平台](https://doc.qt.io/qt-6.10/supported-platforms.html)

除非“框架厂商必须正式支持普通 Win10”是硬性要求，本文件按 Avalonia/.NET 路线继续设计。

## 2. 产品目标

- 在 Windows 10/11 提供系统信息、硬件清单、实时性能、温度、RPM、功耗、磁盘健康、历史和告警。
- 在 Windows 已验证主板、GPU 或外置控制器上提供安全风扇曲线。
- 在 Linux/macOS 保持相同信息架构和交互语言，同时根据平台实际能力降级。
- 所有功能以 Provider 返回的能力为准，不根据操作系统或硬件名称进行猜测。
- 未验证硬件绝不执行 PWM、EC、MSR、物理内存、端口或寄存器写入。
- 默认离线、本地优先、无需账号、不开放网络监听。

## 3. v1 非目标

- 对所有主板、品牌机和笔记本承诺风扇控制。
- 探测未知 EC 或猜测 Super I/O 寄存器。
- CPU/GPU 超频、降压、电压、功耗限制写入。
- BIOS 修改、RGB 灯效、云账号、远程控制和手机客户端。
- 自研“万能”内核驱动。
- Linux/macOS 主板风扇控制。
- 第三方未签名 Provider 市场。

## 4. 支持等级

| 等级 | 定义 |
|---|---|
| L1 完整支持 | 纳入发布阻断测试；提供完整 UI、历史、告警及白名单控制 |
| L2 监控支持 | 纳入基础回归；提供只读监控、历史、告警和导出 |
| L3 预览支持 | 可以运行，但硬件覆盖、桌面集成或安装体验不作完整承诺 |
| 不支持 | 不进入测试矩阵，不承诺运行或硬件访问 |

## 5. 建议平台矩阵

| 平台 | 架构 | v1 级别 | 控制能力 | 备注 |
|---|---:|---|---|---|
| Windows 11 当前受支持版本 | x64 | L1 | 白名单硬件 | 首发主平台 |
| Windows 10 22H2 Build 19045 | x64 | L1 兼容目标 | 白名单硬件 | 产品自行测试；不声称 Microsoft/.NET 上游支持 |
| Windows 10 LTSC 在生命周期内版本 | x64 | L1 | 白名单硬件 | 需逐版本验证运行时与驱动 |
| Windows 11 on ARM | ARM64 | L3 | 默认关闭 | 第二阶段评估 Provider 覆盖 |
| Ubuntu 22.04/24.04 LTS | x64 | L2 | v1 关闭 | X11/XWayland 首发 |
| Debian 12/13、其他 Linux | x64 | L3 | 关闭 | 符合运行时依赖但不作全面保证 |
| macOS 14+ | Apple Silicon、Intel | L2 只读 | v1 关闭 | 温度能力按公开接口和机型确定 |

明确不支持：

- Windows 7、8、8.1 和 32 位 Windows。
- WSL 作为完整硬件监控环境。
- Hackintosh、ChromeOS、BSD、Android、iOS。
- 虚拟机中的完整温度、风扇和硬件控制能力。

## 6. UI 设计方向

### 6.1 设计原则

- 信息优先：不使用巨大装饰卡片，把温度、负载、功耗和 RPM 放在第一视线。
- 能力驱动：可读、可控、已验证、不可用四种状态必须清楚区分。
- 安全可见：当前由谁控制风扇、固件回退是否可用、最后更新时间必须可见。
- 跨平台一致：页面结构和品牌视觉一致；窗口材质、通知、菜单和快捷键适配平台。
- 渐进复杂度：总览适合普通用户，散热控制和诊断页面承载高级信息。
- 不能把“无法读取”显示为 0°C、0 RPM 或 0 W。

### 6.2 信息架构

1. **总览**
   - CPU、GPU、内存、散热四个核心指标。
   - 最近 5 分钟 CPU/GPU 曲线。
   - 风扇与水泵状态、系统磁盘和网络摘要。
   - 全局配置档：静音、均衡、性能。

2. **性能**
   - CPU 总体与每核负载、频率、功耗和温度。
   - GPU 引擎、显存、编码器、频率、功耗和温度。
   - 内存、磁盘 I/O、网络吞吐与历史范围选择。
   - CSV/JSON 导出。

3. **散热控制**
   - 风扇和水泵通道列表、RPM、来源与控制状态。
   - 温度/PWM 曲线、迟滞、升速/降速、最低稳定输出。
   - 校准、短时测试、应用曲线、恢复固件控制。
   - 安全提示、冲突提示和审计状态。

4. **硬件信息**
   - 主板、BIOS、CPU、GPU、内存条、磁盘、网络和电池。
   - 设备树、总线、驱动、固件、Provider 和能力报告。
   - 脱敏诊断报告导出。

5. **告警**
   - 阈值、持续时间、恢复阈值和通知方式。
   - 温度过高、RPM 停转、磁盘健康变化、Provider 断流。
   - 最近事件和审计历史。

6. **兼容性与诊断**
   - 操作系统、Agent、Provider、驱动和权限状态。
   - 每个平台与设备的可用能力及不可用原因。
   - HVCI/驱动阻止、Linux 权限、macOS Helper 等诊断。

7. **托盘**
   - CPU/GPU 温度、当前配置档、打开主窗口、暂停监控、恢复固件控制。
   - Linux 托盘是否可用取决于桌面环境；不可用时不影响主程序。

### 6.3 响应式与平台外观

- 基准窗口：1280×800；推荐默认 1440×900。
- 最小可用窗口：900×600；低于 760 px 时侧栏变为紧凑导航。
- 卡片在窄窗口改为单列，不使用水平滚动承载主要内容。
- 支持 100%–300% DPI、多显示器和运行时 DPI 变化。
- Windows 11：可选 Mica/圆角；所有信息必须在关闭透明效果后仍清晰。
- Windows 10：不依赖 Mica，使用不透明 Fluent 风格表面。
- Linux：默认不透明背景，避免依赖 compositor 模糊和透明。
- macOS：可适度使用原生材质，但核心布局与其他平台一致。
- 支持浅色、深色、跟随系统、高对比和减少动画。
- 中文和英文从第一版即使用资源文件，不把文字硬编码在视图中。

Avalonia 12 当前覆盖 Windows 10/11、macOS Intel/Apple Silicon、Linux X11/Wayland 等平台；Windows 使用 Win32/Direct3D+Skia，macOS 使用自身原生后端，Linux 默认走 X11/XWayland，原生 Wayland 仍应独立验证。[Avalonia 平台概览](https://docs.avaloniaui.net/docs/welcome)、[Windows 后端](https://docs.avaloniaui.net/docs/platform-specific-guides/windows)、[Linux 后端](https://docs.avaloniaui.net/docs/platform-specific-guides/linux)、[macOS 后端](https://docs.avaloniaui.net/docs/platform-specific-guides/macos)

## 7. UI 技术路线决策

### 7.1 方案 A：Avalonia 12.1 + .NET 10，推荐

优点：

- Windows、Linux、macOS 共享 C#、XAML、MVVM 和渲染逻辑。
- 可以复用 Windows 侧 .NET 硬件库、领域模型和测试工具。
- UI 与后台可以使用同一语言和协议类型。
- 开发速度、招聘和长期维护成本较低。
- Avalonia 核心是开源跨平台 UI 框架；12.1 已提供 Windows、macOS、Linux 后端和 SBOM。[Avalonia 12.1](https://avaloniaui.net/blog/release-12-1)

限制：

- 普通 Windows 10 22H2 需要由产品自行承担兼容回归。
- Linux Wayland、系统托盘、通知和窗口效果需按桌面环境降级。
- macOS 高级系统 API 仍需要独立的 macOS target 或原生桥接。
- 接入 200+ 真实传感器或选用第三方图表库前，必须验证刷新性能和许可证。

### 7.2 方案 B：Qt Quick + C++20

适用条件：必须获得 UI 框架厂商对 Windows 10 的正式支持承诺。

优点：

- Qt 当前明确测试 Windows 10 1809+、Windows 11、Linux 和 macOS。
- 系统原生 API、驱动和硬件库的 C/C++ 集成直接。
- 平台工具链成熟。

代价：

- C++、QML、跨平台构建和内存安全成本更高。
- 现有 .NET 硬件库需要重写、桥接或放在独立服务中。
- Qt 为商业/GPL/LGPL 多许可证；当前 GPLv3+ 项目可以制定兼容的开源分发方案，但仍须逐模块核对 Qt 许可证与动态链接要求。[Qt 许可证](https://doc.qt.io/qt-6/licensing.html)
- 预计整体工期比 Avalonia 路线增加约 25%–45%。

### 7.3 不采用

- WinUI 3：Windows 体验优秀，但 Linux/macOS 必须重写 UI。
- WPF：仅 Windows。
- .NET MAUI：Windows/macOS可用，但 Linux 桌面不是正式目标平台；Linux开发主机只能目标 Android。[.NET MAUI 支持平台](https://learn.microsoft.com/en-us/dotnet/maui/supported-platforms?view=net-maui-10.0)
- Electron/PWA：资源占用较高，底层硬件和特权服务仍需另写原生层。

### 7.4 开源许可证路线（已确认）

项目自有源代码统一采用 **GNU GPL v3 or later**，SPDX 标识为：

```text
SPDX-License-Identifier: GPL-3.0-or-later
```

采用这一许可证的原因：

- 与 liquidctl 的 GPL-3.0-or-later、CoolerControl 的 GPL-3.0-or-later 和 NBFC-Linux 的 GPL-3.0 方向一致。
- 允许个人、企业和硬件厂商使用、修改和销售本软件；向外分发二进制或修改版本时，必须按 GPL 条款提供相应源码和相同自由。
- 不需要使用 AGPL：本产品默认只提供本机 IPC，不以网络服务作为主要交付形态。未来若增加云端服务，再单独审查服务端许可证。
- Avalonia 继续作为 UI 框架；选择开源路线并不改变 Avalonia/.NET 的技术优势，也不需要为兼容 GPL 而切换到 Qt。

许可证治理规则：

- 仓库必须包含 `LICENSE`、`LICENSES/`、`NOTICE`、`THIRD_PARTY.md` 和机器可读 SBOM；GPL 正文可同时以 `COPYING` 提供。
- 自有源码文件使用 GPL-3.0-or-later SPDX 头；第三方文件保留其原始版权、许可证和 SPDX 标识，不批量改写成 GPL。
- 每个 Provider 在合入前记录来源仓库、固定版本或 commit、许可证、修改内容、构建方式和对应源码获取方式。
- 发布包同时提供精确版本的源码归档、构建说明、依赖清单和第三方许可文本。
- 社区贡献初期使用 Developer Certificate of Origin（DCO）；如果未来需要双许可证，再另行设计 CLA，不能追溯假定贡献者已授权。
- 本文件是工程合规设计，不代替正式法律意见；发布候选版必须完成一次许可证审计。

## 8. 总体架构

```text
HardwareDashboard.UI
Avalonia、MVVM、主题、导航、图表、托盘壳
                         │
            版本化 IPC + 能力协商
                         │
        ┌────────────────┼────────────────┐
        │                │                │
Windows Agent       Linux Agent       macOS Agent
Windows Service     systemd service    launchd service/helper
Named Pipe          Unix Socket        Unix Socket/XPC桥接
        │                │                │
Windows Provider    Linux Provider     macOS Provider
WMI/PDH/DXGI/LHM    /proc/sys/hwmon    Mach/IOKit/公开API
GPU厂商SDK           libsensors/GPU      可选传感器Provider
        │                │                │
  最小权限Broker      root/polkit        签名Helper
```

### 8.1 共享模块

- `Dashboard.Domain`：设备、传感器、执行器、样本、曲线和状态机。
- `Dashboard.Application`：采样编排、告警、历史、配置档和导出。
- `Dashboard.Contracts`：IPC DTO、协议版本和能力位。
- `Dashboard.UI`：Avalonia 页面、组件、ViewModel、主题和本地化。
- `Dashboard.Storage`：SQLite、迁移、保留策略。
- `Dashboard.Simulator`：模拟硬件、录制轨迹和故障注入。

### 8.2 平台模块

- `Dashboard.Host.Windows/Linux/Mac`
- `Dashboard.Agent.Windows/Linux/Mac`
- `Dashboard.Provider.Windows.*`
- `Dashboard.Provider.Linux.*`
- `Dashboard.Provider.Mac.*`
- `Dashboard.ControlBroker.*`
- `Dashboard.Installer.*`

UI 永远以普通用户权限运行；硬件控制权限仅授予范围最小的 Broker。

### 8.3 开源组件隔离

```text
GPL-3.0-or-later 自有代码
├── Dashboard.UI / Domain / Application / Contracts
├── Dashboard.ControlEngine（原创安全控制状态机）
├── Dashboard.Agent.*
└── Dashboard.Provider.*（每个第三方项目一个 Adapter）
    ├── Windows.LibreHardwareMonitor   MPL-2.0 边界
    ├── Windows.NvApi                  MIT 头文件 + 系统驱动 DLL
    ├── Windows.Adlx                   可选专有 SDK 边界
    ├── Linux.LmSensors                LGPL-2.1-or-later 动态库
    ├── Linux.Lact                     MIT
    ├── Mac.Macmon                     MIT，可选进程/原生桥接
    └── CrossPlatform.Liquidctl        GPL-3.0-or-later sidecar
```

每个 Adapter 必须可以独立禁用、升级和崩溃隔离。进程外 Provider 的目的主要是隔离权限、运行时、USB 独占和故障；不能把“进程外调用”当作规避许可证义务的自动手段。

一个物理设备只能有一个写入 Owner。Provider 管理器发现 CoolerControl、liquidctl、Fan Control 或 OEM 软件已接管设备时，其他 Provider 自动降为只读，除非用户明确完成控制权切换。

## 9. 平台硬件数据来源

### 9.1 Windows 10/11

- 静态清单：WMI/CIM、SMBIOS。
- CPU/RAM/磁盘/网络/GPU实时性能：PDH、Win32、DXGI。
- 磁盘健康：Windows Storage API、`MSFT_StorageReliabilityCounter`。
- 温度、主板电压、RPM：LibreHardwareMonitor/PawnIO 或 OEM Provider。
- NVIDIA：NVAPI/NVML；AMD：ADLX；Intel：IGCL。
- Agent：Windows Service。
- IPC：显式 ACL、拒绝远程客户端的 Named Pipe。

### 9.2 Linux

- 系统负载：`/proc`、`/sys`、标准系统调用。
- 温度、风扇、电压：Linux hwmon 和 libsensors。
- GPU：NVIDIA/AMD/Intel 驱动提供的厂商接口或 sysfs。
- 磁盘：SMART/NVMe 库或稳定 API；不把解析本地化命令行文本作为核心协议。
- Agent：systemd service。
- IPC：文件权限受控的 Unix Domain Socket。
- 提权：专用最小权限服务或 polkit；UI 不以 root 运行。

Linux 内核 hwmon 定义了温度、风扇和 PWM 类型；能否控制取决于内核驱动是否暴露对应属性。官方 lm-sensors 的 `pwmconfig/fancontrol` 也明确要求 root，并警告测试会短时停止风扇，因此 v1 只做读取。[Linux hwmon API](https://www.kernel.org/doc/html/v6.12/hwmon/hwmon-kernel-api.html)、[pwm-fan](https://docs.kernel.org/hwmon/pwm-fan.html)、[lm-sensors fancontrol](https://github.com/lm-sensors/lm-sensors/blob/master/doc/fancontrol.txt)

### 9.3 macOS

- CPU、内存和基础系统统计：公开 Mach/System API。
- 设备、存储、网络和电源：公开 IOKit/SystemConfiguration 接口。
- 高级温度与风扇传感器：独立可选 Provider，只有存在稳定公开接口或许可清晰的实现时启用。
- Agent：launchd；需要特权时使用签名并授权的 Helper。
- v1 不使用私有 SMC 写入，不提供风扇控制。

Apple 公开的 IOKit 用于访问设备和驱动，但公开文档并没有提供通用的 Mac 风扇控制接口；Apple 将内部温度与风扇交由系统管理。因此 macOS v1 采取保守的只读策略。[Apple IOKit](https://developer.apple.com/documentation/iokit)、[Apple 风扇与温度说明](https://support.apple.com/en-ie/101576)

### 9.4 GitHub 复用决策矩阵

截至 2026-08-23，没有单一开源项目能够完整覆盖 Windows、Linux、macOS 的硬件监控和安全风扇写入。采用“共享产品层 + 平台 Provider 组合”，不 Fork 某个完整产品。

| 项目 | 平台/许可证 | 采用方式 | 明确边界 |
|---|---|---|---|
| [Hardware.Info](https://github.com/Jinjinov/Hardware.Info) | 跨平台 / MIT | 直接 NuGet 集成，负责 BIOS、主板、CPU、内存、磁盘、GPU、网卡等静态清单 | 缓存低频结果；不用于每秒采样、温度或风扇控制 |
| [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) | Windows / MPL-2.0 | Windows 传感器主 Provider；读取 CPU、GPU、主板、存储、温度、功耗和 RPM；只对能力明确且命中白名单的 Control 写入 | 保留 MPL 文件及版权；修改的 MPL 文件继续提供 MPL 源码；审计第三方 notices |
| [Exo](https://github.com/hexawyz/Exo) | Windows / MIT | 借鉴并按需复用后台服务、插件发现、设备白名单、Sensor/Cooler 抽象和 IPC 思路 | 不采用 WinUI 3 前端，不整仓 Fork |
| [PawnIO](https://github.com/namazso/PawnIO) | Windows / GPL-2.0-or-later + 例外 | 优先沿用 LHM 集成；独立处理安装、签名、升级、撤销和源码分发 | 禁止回退 WinRing0；驱动及派生修改仍按 GPL，加载模块必须许可证兼容 |
| [NVIDIA NVAPI](https://github.com/NVIDIA/nvapi) | Windows / MIT 接口代码 | 官方 GPU 监控 Provider；运行时调用系统驱动 DLL | 不重新分发 NVIDIA 驱动；风扇写入只作为设备/驱动白名单实验功能 |
| [AMD ADLX](https://github.com/GPUOpen-LibrariesAndSDKs/ADLX) | Windows / AMD 专有 SDK 协议 | 可选独立 Helper，通过开放 IPC 接入；优先使用用户系统已有 AMD 运行时 | 许可证审核前不进入默认构建和官方安装包；不把专有源码或静态库并入 GPL 核心 |
| [lm-sensors](https://github.com/lm-sensors/lm-sensors) | Linux / libsensors LGPL-2.1-or-later，其他部分多为 GPL | 动态链接 libsensors，读取 hwmon 温度、电压和 RPM | 逐文件核对 SPDX；GPL-2.0-only 文件不得直接并入 GPLv3+ 核心；PWM 首版关闭 |
| [LACT](https://github.com/ilya-zlobintsev/LACT) | Linux / MIT | 复用或借鉴 GPU 枚举、daemon/client、schema、profile 和恢复结构 | 超频、降压和功率限制不在本产品范围；远程接口不默认开放 |
| [liquidctl](https://github.com/liquidctl/liquidctl) | Windows/Linux/macOS / GPL-3.0-or-later | 作为随项目管理的独立 sidecar，覆盖支持的 AIO、泵和 USB 风扇控制器 | 提供对应源码和构建信息；默认禁止 `--unsafe`；不自动替换 Windows USB 驱动 |
| [macmon](https://github.com/vladkens/macmon) | Apple Silicon / MIT | macOS 实时只读 Provider，可消费 JSON 流或封装 Rust Library | 使用私有接口，必须有版本兼容测试和备用 Provider；不支持 Intel Mac，不写风扇 |
| [Stats](https://github.com/exelban/stats) | macOS / MIT | 学习 SMC 读取、传感器名称映射、模块化采样和特权 Helper 安全边界 | 风扇写入为未维护旧功能，不进入产品；不能直接复用 AppKit UI |
| [CoolerControl](https://github.com/codifryed/coolercontrol) | Linux / GPL-3.0-or-later | 学习或有选择地复用 profile、混合温源、迟滞、响应时间、校准、告警和睡眠恢复 | 复制代码时保留归属、注明修改；图标、字体、前端依赖逐项核对 |
| [NBFC-Linux](https://github.com/nbfc-linux/nbfc-linux) | Linux 笔记本 / GPL-3.0 | 仅作为用户主动启用的独立兼容 Provider | 默认关闭；只读探测后按机型、BIOS 和 EC 指纹白名单启用；绝不作为通用回退 |
| [fastfetch](https://github.com/fastfetch-cli/fastfetch) | 跨平台 / MIT | 首次硬件识别和诊断导出的低频兜底 | 不用于实时采样或风扇控制；JSON 契约需版本适配 |
| [Fan Control](https://github.com/Rem0o/FanControl.Releases) | Windows / 闭源、个人非商业许可 | 仅把公开功能描述转化为独立需求和黑盒验收标准 | 禁止复制、修改、反编译、逆向、重新分发主程序及受限二进制；开源路线不会改变这一限制 |
| [OpenHardwareMonitor](https://github.com/openhardwaremonitor/openhardwaremonitor) | Windows / MPL-2.0 + 旧驱动 | 仅用于理解历史传感器算法 | 不进入运行时和安装包；不使用其 WinRing0 驱动 |

### 9.5 不重复造轮子的具体范围

直接复用成熟实现：

- 静态硬件枚举、Windows 主板和 CPU/GPU 传感器、Linux hwmon 标签与缩放。
- NVIDIA/AMD 官方 GPU 接口、USB 水冷和风扇控制器设备协议。
- macOS Apple Silicon 采样、部分传感器名称映射和系统 Helper 安全模式。

仍由本项目原创实现：

- 统一设备、传感器、执行器、能力和质量模型。
- 跨平台 UI、配置格式、IPC、历史、告警、诊断与迁移。
- 风扇控制状态机、线性曲线、混合温源、迟滞、升降速率、最低稳定输出、紧急阈值和固件回退。
- 写入 Owner 仲裁、OEM 软件冲突检测、硬件白名单和测试矩阵。

原创控制引擎可以学习 Fan Control、CoolerControl 和 lm-sensors 已公开的功能行为，但实现、测试和文档必须独立完成，不能通过反编译闭源产品获得实现细节。

## 10. 能力驱动协议

每个 Provider 必须返回能力报告，UI 不自行猜测：

```text
CanRead
CanControl
ControlKind
RequiresElevation
ReasonUnavailable
RiskLevel
SupportsRestoreAuto
MinimumSafeValue
SupportsZeroRpm
DataFreshness
ProviderVersion
CompatibilityConfidence
```

UI 根据能力报告决定：

- 正常显示和操作。
- 只读显示。
- 禁用并解释原因。
- 完全隐藏危险操作。

统一数据状态：

- `Good`
- `Stale`
- `Unavailable`
- `Estimated`
- `PermissionDenied`
- `ProviderFault`
- `DeviceRemoved`

## 11. 核心数据模型

```text
HardwareDevice
  Id, ParentId, Type, Vendor, Model, Bus, Capabilities

SensorDescriptor
  SensorId, DeviceId, Kind, Unit, Range, Provider, Precision

SensorSample
  SensorId, TimestampUtc, MonotonicTimestamp, Value, Quality

ActuatorDescriptor
  ActuatorId, DeviceId, Type, Range, FeedbackSensorId, Capabilities

ControlProfile
  Sources, CurvePoints, Hysteresis, StepUp, StepDown, FailSafe

ProviderHealth / AlertRule / AlertEvent / AuditEvent
```

设备稳定 ID 不能使用 `hwmon0`、PDH instance index 等临时编号；优先使用总线路径、厂商/设备 ID、稳定硬件路径和脱敏散列。

## 12. 采样、历史和性能

- 系统清单：启动时和设备变化时刷新。
- 常规性能、温度和 RPM：默认 1 Hz。
- 控制循环：500 ms–1 s，独立于 UI 帧率。
- 磁盘健康：30–60 s。
- UI 可以 2–4 Hz 合并刷新，但不要求底层每项都高频采集。
- 每个 Provider 一次批量采样，不为每个传感器创建线程。
- UI 实时数据来自 IPC 内存流，不轮询 SQLite。
- 原始 1 秒数据保留 24 小时或 7 天。
- 分钟 `min/max/avg` 默认保留 90 天。
- 大时间范围使用 min/max bucket 或 LTTB 降采样。
- 支持热插拔、eGPU、睡眠、现代待机、快速启动和设备重枚举。

性能目标：

- 200 个模拟传感器、1 Hz 采样，页面切换和图表保持流畅。
- Agent 平均 CPU 目标低于 1%，工作集低于 150 MB。
- UI 静止 CPU 目标低于 1%，工作集低于 250 MB。
- 冷启动目标低于 2.5 秒。
- 连续 72 小时无明显句柄、线程和数据库增长。

## 13. 风扇控制安全规范

```text
Disabled → Observe → Armed → Active
                         │
       过热、断流、写入失败、设备移除
                         ▼
                      FailSafe
                         │
              Restore Firmware Control
```

- 首次启动永远只读。
- 只有白名单命中、可恢复固件模式、校准成功并有可靠温度源时才能进入 `Armed`。
- CPU 风扇和水泵默认禁止 0 RPM；水泵使用更高安全下限。
- 温度为 NaN、数据过期、连续读取失败、PWM 写入失败或 RPM 与命令不符时进入 FailSafe。
- 达到关键温度时跳过静音限制、迟滞和缓升，直接请求安全上限。
- 服务停止、升级、卸载和睡眠前尝试恢复固件控制。
- 恢复后先保持固件控制，连续稳定若干周期后再接管。
- UI 崩溃不能影响控制循环。
- 检测并提示 Fan Control、Armoury Crate、MSI Center 等其他控制软件冲突。
- 未知硬件、未知 BIOS、未知 EC 和无回退能力的通道不显示控制按钮。

## 14. IPC 与安全

- UI 和 Agent 使用版本化本机 IPC，不使用本地 HTTP 作为默认协议。
- Windows：Named Pipe；Linux/macOS：Unix Domain Socket，macOS 特权功能可另用签名 Helper/XPC 桥接。
- 只读和控制端点分开授权。
- 握手包含协议 major/minor、UI版本、Agent版本和能力位。
- 帧长度上限、超时、速率限制、取消、背压和畸形消息拒绝。
- 控制命令只能是 `ApplyProfile`、`RestoreFirmwareControl` 等语义命令。
- 不暴露任意文件执行、命令行、MSR、物理内存、端口或寄存器写入。
- 默认不监听网络，不上传序列号、UUID和用户路径。
- 诊断包必须允许用户预览并主动确认。
- 更新包、Agent、Broker、安装器和驱动必须签名。
- 不要求用户关闭 Defender、HVCI、SIP 或 Linux 安全策略。

## 15. 安装与发布

### Windows

- 签名 EXE/MSI 安装器，一次 UAC 安装 UI、Agent、ACL 和可选 Broker。
- x64 首发；ARM64 单独构建和验证。
- 便携版只提供有限只读模式，不安装服务和驱动。
- Win10 页面明确展示“兼容测试状态”和系统已结束主流支持的事实。

### Linux

- 首版 DEB，RPM 后续。
- 因 systemd 和硬件权限，不把 Flatpak 作为控制版主要交付方式。
- 无 Agent 权限时，UI 进入有限只读模式。
- X11/XWayland 首发；原生 Wayland 单独作为实验通道验证。

### macOS

- Developer ID 签名与 notarization。
- DMG 或 PKG 直接分发。
- 首版不以 Mac App Store 为主渠道。
- Intel 和 Apple Silicon 分包或提供 Universal Binary 方案。

### 所有平台

- Stable/Beta 更新通道。
- 更新包和版本清单签名。
- Agent/UI 协议不匹配时降级为只读并提示更新。
- 更新失败能回滚到 N-1，控制版更新前恢复固件模式。

### 开源发行门槛

- 官方源代码仓库、Release 源码归档和二进制构建必须对应同一签名 tag/commit。
- CI 生成 SPDX 或 CycloneDX SBOM，并运行 REUSE/许可证扫描；阻止未知许可证、`GPL-2.0-only` 文件和未经批准的专有 SDK 静态进入 GPLv3+ 核心。
- Release 随附 GPL 全文、第三方许可证、版权归属、修改说明、可重复的构建步骤和对应源码获取方式。
- 对 MPL 文件保留 MPL；对 LGPL 动态库保留替换/重新链接能力；对 GPL sidecar 提供其精确对应源码。
- 若发行落入 GPLv3 第 6 条所述 User Product 场景，发布流程必须同时准备许可证要求的安装信息，不能用签名或安全启动机制阻止用户安装其修改版本。
- ADLX Provider 在专项许可证审核通过前不进入默认构建、CI 发布产物和官方安装包。
- 第三方二进制制品固定版本、哈希和来源；漏洞、签名撤销或许可证变化可以独立禁用 Provider，而无需停发整个 UI。

## 16. 测试与验收

### 16.1 UI

- 900×600 到 4K、多显示器、100%–300% DPI 无遮挡。
- 全键盘可操作；Narrator、VoiceOver、Orca 可读取关键值。
- 图表以颜色、标签、线型共同区分。
- 高对比和减少动画模式正常。
- GPU 加速不可用、远程桌面或软件渲染时仍可操作。

### 16.2 平台

- Windows 10 22H2、Windows 10 LTSC目标版本和Windows 11完成安装、升级、睡眠、恢复和卸载测试。
- Ubuntu目标版本完成X11/XWayland、托盘、通知、历史和systemd测试。
- macOS Intel/Apple Silicon完成签名、公证、通知、睡眠恢复和卸载测试。
- 不支持的系统API不会导致启动崩溃。

### 16.3 数据

- 数据失效后2秒内标记为Stale，不继续显示为正常。
- 不可用项显示原因，不产生虚假0值。
- 热插拔和睡眠恢复后重新枚举。
- 三平台历史、告警和导出保持相同语义。
- SQLite损坏、磁盘满和迁移失败有恢复流程。

### 16.4 控制

- 未命中白名单无法触发硬件写入。
- UI崩溃不影响Agent安全循环。
- Agent停止、升级和睡眠前尝试恢复固件控制。
- 温度断流、RPM丢失、Provider卡死和驱动加载失败会进入FailSafe。
- 完成服务强杀、更新中断、设备移除和控制软件冲突故障注入。

## 17. 建议阶段与当前进度

| 阶段 | 交付内容 | 参考时间 |
|---|---|---:|
| 0 设计基线 | UI方向、分层、安全边界、GPLv3+策略、GitHub组件准入 | 已完成 |
| 1 M1.0 基础纵向切片 | 领域模型、确定性模拟Provider、实时UI、能力协议、Agent JSON | 已完成 |
| 2 M1.1 模拟验收 | 故障fixture、回放、显式写入拒绝、CI、跨平台启动验证 | 下一阶段 |
| 3 M2 Windows只读MVP | 清单、监控、历史、告警、托盘 | 4–6周 |
| 4 M3 安全本机Agent | IPC、身份与权限、安装升级、审计、威胁模型 | 3–5周 |
| 5 M4 Windows控制Beta | 白名单、校准、曲线、FailSafe | 6–10周 |
| 6 Linux监控版 | hwmon、GPU、磁盘、DEB、systemd | 3–5周 |
| 7 macOS监控版 | 系统数据、有限传感器、签名、公证 | 3–5周 |
| 8 发布加固 | 三平台回归、签名、升级、无障碍、长稳 | 3–5周 |

跨平台架构从第一天建立，但交付顺序仍建议为：Windows只读版 → Windows控制版 → Linux监控版 → macOS监控版。

## 18. 产品化前的 P0 决策记录

1. **已确认：**跨平台目标包括 Windows 10/11、Linux 与 macOS；BSD 暂不纳入首版。
2. **已确认：**Windows 10 定义为由本项目实机测试的兼容目标，不声称获得已停止支持版本的上游承诺。
3. **已确认：**产品文档明确提示普通 Windows 10 22H2 的支持周期状态。
4. **已确认：**UI 采用 Avalonia 12.1、C# 与 .NET 10；Qt 保留为严格上游 Win10 支持要求下的备选分析。
5. 首版是否只发布 x64；Windows ARM64 是否放到后续？
6. Linux 首版是否只保证 Ubuntu 22.04/24.04 LTS？
7. macOS 首版是否接受“基础监控、无风扇控制”？
8. 风扇控制首版是否限定台式机和少量主板白名单？
9. 是否需要支持笔记本；如需要，首批品牌和型号是什么？
10. **已确认：项目采用开源路线，自有代码许可证为 GPL-3.0-or-later。** 开源仍允许收费和商业发行，但分发义务按 GPLv3+ 执行。
11. **已确认：**采用科技感、简约、低干扰的中性跨平台视觉；Windows 11 材质只作为可选增强。
12. 是否需要中英双语首发？
13. 是否需要便携版；是否接受便携版只读？
14. 首批测试CPU、GPU、主板、SSD、AIO和风扇控制器型号是什么？

M1.0 只读模拟器不依赖其余硬件和发行决策，因此已进入编码并完成基础纵向切片。第 5–9、12–14 项仍待产品化确认；在目标硬件、权限、恢复策略与实机矩阵确认前，不安装驱动，也不进入任何硬件写入阶段。
