# HWiNFO 实机对照：图灵洞见 1.3.3

采样日期：2026-09-05。HWiNFO 8.52-6060 便携版以传感器模式运行，签名有效且 Shared Memory 已启用。图灵洞见处于真实数据模式（模拟回退关闭）。

## 对照结果

| 指标 | HWiNFO | 图灵洞见 | 结论 |
| --- | ---: | ---: | --- |
| 内存使用率 | 82.3% | 82.37% | 对齐，差异 0.07 个百分点 |
| GPU 温度 | 56.66°C | 56°C | 对齐，差异 0.66°C |
| GPU 板卡功耗 | 24.25 W | 24.27 W | 对齐，差异 0.02 W |
| GPU D3D 忙碌度 | 18.08% | 20.69% | 同类实时读数，差异 2.61 个百分点；图灵洞见标为 `estimated` |
| GPU 已分配显存 | 2173.68 MB | 2132.81 MB | 同类 WDDM 聚合值，差异约 1.9%；图灵洞见标为 `estimated` |
| CPU 使用率 | 18.28–20.52% | 5.42% | 统计口径不同，不能直接互判错误 |

## CPU 差异判定

图灵洞见的 CPU 值来自 Windows `Processor Information(_Total)\\% Processor Time` 同类系统计数。独立连续 5 次系统计数器读数为 2.66%–4.40%，与图灵洞见的低个位数读数一致。

HWiNFO 的 `Total CPU Usage` 在同一段时间为 18.28%–20.52%，并且同时提供了不同的 `Total CPU Utility`。这说明两者使用了不同的采样窗口或统计口径；不得将 HWiNFO 的该字段直接当作图灵洞见 `CPU / TOTAL DELTA` 的真值。

## 真实但可能不可用的传感器

HWiNFO 检出了以下读数。若当前设备、权限或 LibreHardwareMonitor 未能提供同一来源，图灵洞见应保持 `--`，不能模拟填充：

- CPU (Tctl/Tdie)：87.38°C–90.00°C。
- CPU Package Power：25.44–27.30 W。
- 两块物理盘温度：67°C、49°C；复核期间同时发现第二块盘的 `Critical` 阈值为 94°C。

本次 HWiNFO 315 项读数中未暴露风扇 RPM 项，因此不能据此要求图灵洞见显示风扇转速。

## 结论

- 图灵洞见已验证的 CPU、内存、GPU 温度、GPU 功耗和显存数据均来自真实只读来源，无模拟数据混入。
- GPU 忙碌度和已用显存为 Windows 驱动聚合估值，界面必须继续保留 `estimated` 语义，不应宣传为硬件传感器精确值。
- CPU 温度、功耗和风扇 RPM 是否可用取决于当前权限与驱动暴露；不可用属于数据来源缺口，不是零值或假数据。
- 磁盘温度选择器已排除 `Warning`、`Critical` 等阈值读数，避免把 94°C 这类阈值误报为实时温度。

## 已实施的界面修正

- CPU 卡片改为显示 `WIN PROC TIME / 0.5 S`（中文为 `WIN 处理器时间 / 0.5 秒`），避免与 HWiNFO 的 `Total CPU Usage` 混为同一指标。
- GPU 利用率改为 `GPU / WDDM ENGINE / EST`，显存改为 `WDDM VRAM / ESTIMATED`，明确其为 Windows 驱动聚合估算。
- 内存卡片改为 `WIN MEMORY STATUS / DIRECT`，明确其为 Windows 直接读取值。
