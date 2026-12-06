# 图灵洞见：跨电脑真实硬件遥测的安全采集方案

研究日期：2026-10-09。范围为 Windows 10/11 的**只读**监控，不含风扇控制写入。结论来自下列厂商/项目一手资料；接口存在不等于用户的具体型号支持，更不等于已经实机验收。

## 结论与两档可实施方案

**没有一个 Windows 官方通用 API 能在 Intel/AMD、台式机/笔记本上同时保证 CPU Package 温度、Package 功率及实际 CPU 风扇 RPM。** Windows `Win32_TemperatureProbe.CurrentReading` 官方注明当前 WMI 实现不填充；`Win32_Fan.DesiredSpeed` 是请求转速，实际值需另有关联测速传感器，`SetSpeed` 未实现。[微软温度探针](https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-temperatureprobe)、[微软风扇类](https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-fan)。ACPI 热区只应标“热区”，不能改名为 CPU Package；Windows 性能计数器/PDH 适于系统使用率等，每秒以上高频采集也不是其官方推荐用途。[Windows 热设计指南](https://learn.microsoft.com/en-us/windows-hardware/design/device-experiences/design-guide)、[性能计数器说明](https://learn.microsoft.com/en-us/windows/win32/perfctrs/about-performance-counters)。

**方案 A（近期首选，低改动）：** 继续使用 LibreHardwareMonitor（LHM）+ 用户授权的只读 Agent/PawnIO 读 CPU、主板和可暴露的 DIMM 传感器；GPU 按厂商选用 NVIDIA NVML、AMD ADLX、Intel IGCL 官方只读接口，Windows DXGI/PDH 仅负责其确能提供的使用率/显存等指标。每个采集器独立进程，不能让 NVIDIA 原生调用异常使 CPU Agent 一同退出。LHM 官方涵盖 CPU/GPU/主板/存储，但提示某些传感器需管理员权限；PawnIO 是内核驱动，其存在不保证某个 EC/BIOS 暴露数据。[LHM README](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/master/README.md)、[PawnIO 官方项目](https://github.com/namazso/PawnIO)。

**方案 B（逐机提高覆盖率）：** 在 A 稳定之后，按厂商加**可选**适配器，仅对通过机型/驱动/许可检查的设备启用：AMD Ryzen CPU 尝试 AMD uProf 5.3 `AMDPowerProfileAPI`；Intel CPU 可评估 Intel Power Gadget API；AMD GPU 用 ADLX，Intel GPU 用 IGCL。每个适配器单独开关、失败即回退 A，不静默装驱动，不以厂商宣传的“支持系列”替代该机读值验收。AMD uProf 5.3 文档确实列有 AMD Ryzen 5000 的 Live Power Profiling、Package 平均功率和以 Tctl 为参照的温度；**但 API 要求 AMD Power Profiling 驱动已安装运行**。5.1 发布说明曾列 Windows Power Profile API 故障，5.3 对应已知问题页不再列该项；这不是 5800H 可用/问题已完全修复的证明。[AMD 5.3 支持矩阵](https://docs.amd.com/r/en-US/63856-uProf-release-notes/2.-Supported-Processors)、[指标定义](https://docs.amd.com/r/en-US/57368-uProf-user-guide/12.2.-Metrics)、[API 驱动前提](https://docs.amd.com/r/en-US/57368-uProf-user-guide/12.4.2.1.-Using-the-APIs)、[5.3 已知问题](https://docs.amd.com/r/en-US/63856-uProf-release-notes/5.4.-Power-Profiling?contentId=cGtSwYiHs0dQhlr5AagvVw)、[5.1 已知问题](https://docs.amd.com/r/en-US/63856-uProf-release-notes/Power-Profiling?contentId=QavRMQX1S_~Y2QqIKwZ5kw)。

## 每项指标的来源优先级

| 指标 | 优先级与严格含义 | 不能拿来补空值的东西 |
| --- | --- | --- |
| CPU Package 温度 | A：LHM 中明确属于 CPU 的 Package 或 AMD Tctl/Tdie 节点；B：对应厂商 API 实机验证后选择并标明温度定义。AMD uProf 的 Package 温度是采样平均、参照 Tctl，不能默认等同 Tdie。[AMD 指标定义](https://docs.amd.com/r/en-US/57368-uProf-user-guide/12.2.-Metrics) | ACPI 热区、GPU 温度、主板“CPU Socket”、Tjmax。 |
| CPU Package 功率 | A：LHM `CPU Package Power`；B：AMD uProf 或 Intel Power Gadget 读到的**实际估算/采样平均功率**，并显示源/时间。Intel 文档说明 Power Gadget 通过 MSR/能量计数器和驱动获取估算功率，两次采样后才能得功率。[Intel Power Gadget API](https://www.intel.com/content/www/us/en/developer/articles/training/using-the-intel-power-gadget-30-api-on-windows.html) | 额定 TDP、功率上限、Windows CPU 利用率乘常数。 |
| CPU 风扇 RPM | A：明确命名 CPU_FAN/CPU Fan 的主板/OEM 传感器；B：某型号官方 OEM 接口确证映射。无法确认归属时按原名显示“机箱风扇/最快”，不要标 CPU 风扇。[微软风扇语义](https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-fan) | `DesiredSpeed`、风扇控制百分比、GPU 风扇、最高非 GPU 风扇。**当前代码有误标风险**：`RuntimeLibreHardwareMonitorProvider.ChassisFanSensorId` 是 `Fastest Non-GPU Fan`，而总览 `CpuCoolingFanRpmText` 使用同一 `_activeChassisFanSensorId`；必须在改 UI 名称或建立可信映射后才叫“CPU 风扇”。 |
| 机箱风扇 RPM | LHM/OEM 原始主板风扇节点逐个按设备名展示；“最快”可作汇总但不能代表具体插座。[LHM 硬件覆盖](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/master/README.md) | 任意单风扇值冒充所有风扇。 |
| NVIDIA GPU 温度/功率/风扇 | NVML 优先：官方提供温度、功率及风扇查询；每项处理 `NOT_SUPPORTED`/`NO_PERMISSION`，同 GPU UUID 对齐，放隔离进程。[NVML 概览](https://docs.nvidia.com/deploy/nvml-api/latest/index.html)、[查询接口](https://docs.nvidia.com/deploy/nvml-api/latest/api/group__nvmlDeviceQueries.html) | `nvmlDeviceGetFanSpeed` 常为**百分比/目标速度**，不可直接标 RPM；只有确实返回 RPM 的接口才能标 RPM。[NVML 风扇语义](https://docs.nvidia.com/deploy/nvml-api/latest/api/group__nvmlDeviceQueries.html) |
| AMD GPU 温度/功率/风扇 | 新适配器优先 ADLX：官方 `IADLXGPUMetricsSupport` 先查询各项支持，再读温度、功率、RPM；驱动自带 ADLX DLL，许可需逐项审核。[ADLX 指标](https://gpuopen.com/manuals/adlx/adlx-sdk-references/adlx-interfaces/performance-monitoring/iadlxgpumetrics/)、[支持探测](https://gpuopen.com/manuals/adlx/adlx-sdk-references/adlx-interfaces/performance-monitoring/iadlxgpumetricssupport/)、[SDK/许可](https://github.com/GPUOpen-LibrariesAndSDKs/ADLX) | 旧 ADL 接口是图形硬件接口，不是 AMD CPU 传感器接口。[AMD ADL 说明](https://github.com/GPUOpen-LibrariesAndSDKs/display-library/blob/master/Public-Documents/README.md) |
| Intel GPU 温度/功率/风扇 | 可选 IGCL：官方 `ctlPowerTelemetryGetV2` 一次查询多项，逐项检查 `bSupported`；只对相应 Intel 驱动/64 位进程启用。[IGCL API](https://intel.github.io/drivers.gpu.control-library/Control/api.html)、[IGCL 前提](https://github.com/intel/drivers.gpu.control-library) | Intel 核显无风扇时不能展示“0 RPM”作硬件风扇读数。 |
| 内存温度 | **系统 DRAM DIMM**：只接受物理 DIMM/插槽温度传感器及其设备 ID；未暴露则“硬件未暴露”。LHM 版本须实际枚举验证，其官方发布记录包含 DIMM 温度功能。[LHM 发布记录](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases) | GPU VRAM/Hotspot、主板温度、RAM 使用率；ADLX/IGCL 的显存温度是 **VRAM**，并非系统内存。 |

## 不推荐替换为默认采集器的方案

- **纯 WMI/ACPI/PDH：** 适合 CPU 占用、内存、磁盘、系统状态，以及热区辅助诊断；上述微软文档已说明不能统一交付封装温度/真实 RPM。PDH 官方也不建议超过每秒一次的高频采集。[微软性能计数器](https://learn.microsoft.com/en-us/windows/win32/perfctrs/about-performance-counters)。
- **AMD uProf/Intel Power Gadget 独占默认：** 对单厂商 CPU 有诊断价值，但二者都依赖各自驱动，不能覆盖另一厂商；uProf 5.3 的 5800H 实测、再分发权利仍待验证。Intel PCM 的 Windows 指南要求管理员安装 MSR 驱动，不是“零权限更安全”的替换。[AMD API 驱动前提](https://docs.amd.com/r/en-US/57368-uProf-user-guide/12.4.2.1.-Using-the-APIs)、[Intel PCM Windows 指南](https://github.com/intel/pcm/blob/master/doc/WINDOWS_HOWTO.md)。
- **Intel Unified Telemetry Beta：** Intel 官方支持 Package 等指标，但目前标 Beta，Windows 11、Core Ultra Series 2 Lunar Lake 起、管理员权限，并非当前 Win10/5800H 或通用产品默认项。[官方规格](https://www.intel.com/content/www/us/en/developer/tools/intel-unified-telemetry.html)。
- **HWiNFO/AIDA64：** 两者适合用户自行运行后人工同刻对照。HWiNFO 的 SDK/捆绑与共享内存有许可边界，不能未经书面授权集成为默认采集。[HWiNFO SDK](https://www.hwinfo.com/sdk/)、[HWiNFO 许可](https://www.hwinfo.com/files/license.pdf)。AIDA64 官方确有共享内存/WMI 导出，但产品依赖会带来用户安装、运行及许可问题，集成授权需与 FinalWire 核实。[AIDA64 外部应用接口](https://www.aida64.com/user-manual/hardware-monitoring/external-applications)、[许可入口](https://www.aida64.com/licensing?language_content_entity=en)。
- **未公开 Lenovo/OEM EC 寄存器或任意驱动：** 不能根据相似型号写死寄存器，尤其不得以“读取方案”混入风扇写入；须等 OEM 公开文档/明确授权与逐 BIOS 白名单。PawnIO 仅为内核访问工具而非各机型的传感器定义。[PawnIO 官方项目](https://github.com/namazso/PawnIO)。

## 工程实施与逐机验收门槛

1. 每个数值存储 `metricDefinition + unit + source + deviceId + sensorId + captureTime + supportStatus + errorCode`；UI 区分 `未授权/无权限/驱动缺失/未暴露/采集崩溃/数据过期`。只显示本轮成功采样，不能把历史值伪装实时。
2. 按故障域隔离 LHM、NVML、ADLX、IGCL 与可选 uProf。每个采集子进程限时、心跳、异常退出熔断和人工重试；不用 `catch` 试图从原生访问冲突恢复。游戏场景下轻量采样，避免 CPU/GPU 厂商多库重叠以 0.25 秒轮询；PDH 自身以不高于 1 Hz 使用。[微软性能计数器采样建议](https://learn.microsoft.com/en-us/windows/win32/perfctrs/about-performance-counters)。
3. 测试矩阵至少含现有 Ryzen 7 5800H/Lenovo 82JQ、另一 AMD 台式机、一台 Intel 台式机，以及 NVIDIA/AMD/Intel GPU；每台保存 OS、CPU/主板/BIOS、显卡/驱动、内存条 SPD 温度能力、权限/驱动状态、原始传感器树与 UI 映射；冷启动、睡眠唤醒、GPU 驱动重启、游戏负载分别与用户自行运行的 HWiNFO/OEM 诊断同刻比较。差异要查**测量定义与采样窗口**，不为凑一致而硬编码修正。
4. 驱动仅从官方来源取得、先核对签名/哈希与再分发许可，安装要单独知情同意；只读 Agent 最小权限；风扇写入放独立权限和机型/BIOS 白名单。若某来源对目标硬件返回 `NOT_SUPPORTED`，明确显示缺失而不生成假数据。厂商 API 的可读性、授权和运行成本在集成前逐机原型验证。
