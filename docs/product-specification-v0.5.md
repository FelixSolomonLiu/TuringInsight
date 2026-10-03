# 图灵洞见（TuringInsight） 0.5 Preview 技术说明

> 状态：已实现并完成 Windows 真机验证  
> 日期：2026-08-27  
> 许可证：GPL-3.0-or-later

## 本版目标

0.5 Preview 将 GPU 型号、实时总负载和专用显存从模拟值替换为 Windows 10/11 本机只读数据，同时保持无提权、无厂商 SDK、无外部进程和无硬件写入。GPU 温度、功耗与风扇 RPM 继续使用模拟 Provider，并在 UI 中逐项标注来源。

## 架构

```text
SamplingCoordinator
  ├─ RuntimeSystemTelemetryProvider  CPU / memory / network
  ├─ RuntimeGpuTelemetryProvider     GPU / dedicated VRAM
  │    └─ WindowsGpuTelemetryProbe
  │         ├─ PDH: GPU Engine + GPU Adapter Memory
  │         └─ DXGI: adapter name + LUID + memory capacity
  └─ SimulatedHardwareProvider       temperature / power / storage / fans
```

`RuntimeGpuTelemetryProvider` 只依赖 Application/Domain 契约。平台调用封装在内部 probe 中，可以由单元测试注入固定结果，也可以在非 Windows 平台安全替换。

## GPU 负载语义

Windows 的 GPU Engine 计数器按进程与引擎暴露。Provider 采用以下聚合：

1. 从实例名解析适配器 LUID、物理适配器和引擎编号。
2. 将同一物理引擎的各进程利用率相加。
3. 选择每块适配器最忙的引擎。
4. 选择所有适配器中的最大值作为仪表盘总 GPU 负载，并限制在 0–100%。

该语义与微软对任务管理器 GPU 总利用率的公开说明一致，不使用容易误导的所有引擎平均值。

## 显存与设备识别

- 专用显存已用量来自 `GPU Adapter Memory(*)\\Dedicated Usage`。
- 专用显存容量来自 DXGI `DedicatedVideoMemory`。
- PDH 实例与 DXGI 适配器通过 LUID 对应。
- 多 GPU 时，已用量与容量分别求和；总负载仍选择最忙引擎。
- UI 显示 `已用 / 容量`，单位按 GiB 格式化。

DXGI 容量使用进程位数对应的 `SIZE_T`，因此不会受到旧 `Win32_VideoController.AdapterRAM` 32 位字段约 4 GiB 上限影响。

## 质量与降级

| 情况 | 读数质量 | Provider 状态 |
|---|---|---|
| 全部适配器均返回指标 | `Good` | `Healthy` |
| 首帧 GPU Engine 尚未形成差值 | `Unavailable` | `Degraded` |
| 部分适配器缺少指标 | `Estimated` | `Degraded` |
| 无支持适配器、无 PDH/DXGI 或非 Windows | `Unavailable` | `Unavailable` |

任何 GPU Provider 失败都会被 `SamplingCoordinator` 隔离，不会中止 CPU、内存、网络或模拟传感器采样。缺失值显示 `--`，不会用 0 冒充。

## 安全边界

- 不加载 NVIDIA NVML、AMD ADL 或第三方原生 SDK。
- 不执行 `nvidia-smi`、PowerShell、WMI 命令或其他子进程。
- 不打开 EC、SMBus、PCI BAR、设备路径或可写 sysfs。
- 不请求 UAC/管理员权限，不安装服务或驱动。
- 不提供 GPU 超频、功耗限制、风扇控制或性能模式写入。

## 平台范围

- Windows 11：已在 build 22631、RTX 3060 Laptop GPU 上真机验证。
- Windows 10：兼容目标；GPU 数据需要 WDDM 2.0 或更高版本驱动。不可用时安全降级。
- Linux/macOS：应用和通用系统 Provider 继续运行；真实 GPU Provider 在本版返回不可用，后续按 DRM/sysfs 与公共 API 分别实现。

## 验证基线

- Domain tests：31。
- Application/Contracts tests：55。
- 总计：86。
- 真机显示 RTX 3060 Laptop GPU、动态 GPU 负载与约 5.9 GiB 专用显存容量。
- Release 构建 0 警告、0 错误，格式检查与 Windows x64 自包含单文件发布均已通过。
