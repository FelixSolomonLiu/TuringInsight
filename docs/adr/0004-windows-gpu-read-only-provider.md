# ADR-0004：Windows GPU 使用 WDDM PDH 与 DXGI 只读 Provider

- 状态：已接受并实现
- 日期：2026-08-27

## 背景

GPU 厂商 SDK 能提供丰富指标，但会引入厂商绑定、原生二进制、许可证、加载失败与驱动兼容风险。第一阶段只需要跨厂商的型号、总负载和专用显存，且不能提权或启动外部工具。

## 决策

Windows 10/11 使用系统内置接口：PDH 消费 WDDM 的 GPU Engine 与 GPU Adapter Memory 计数器，DXGI 枚举适配器并提供名称、LUID 与专用显存容量。通过 LUID 关联两类结果。总负载采用最忙引擎语义。

Provider 仅声明 `Inventory | Telemetry | Utilization`，不声明温度、功耗、风扇或控制能力。非 Windows、无 WDDM 2.0 或计数器不可用时返回明确质量状态。

## 结果

- 不新增 NuGet 或原生运行时依赖。
- NVIDIA、AMD、Intel 的 WDDM 2.0+ 驱动可共用一个读取路径。
- 首次采样需要预热；多 GPU 与部分缺失需要质量标记。
- 温度、功耗和风扇仍需后续经过准入的厂商/开源 Provider。
