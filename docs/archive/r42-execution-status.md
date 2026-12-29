# 图灵洞见（TuringInsight）1.3.3 r42 执行状态

> 记录日期：2026-09-22。本文件只陈述可由代码、自动化和发行包证明的结果。真实硬件与外部软件的同刻对照仍需要在目标设备执行。

## r42 已完成

| 范围 | 交付内容 | 自动证据 |
| --- | --- | --- |
| 同刻对照 | 设置页新增“同刻对照采样”，从最后一帧本机快照生成 CSV 和 JSON | `TelemetryComparisonExporterTests` |
| 真实边界 | 每一行带设备、传感器 ID、单位、Provider、质量、来源和任务管理器/HWiNFO 参考项；文件不包含外部软件数值 | `TelemetryComparisonExporterTests` |
| 质量解释 | `good`、`estimated`、`stale`、`unavailable` 与 `SIMULATED` 均有明确的对照处理说明；缺失值不被 0 或推断值替代 | `TelemetryComparisonExporterTests` |
| 隐私 | 同刻对照文件不包含用户名、主机名、序列号、MAC、IP 或 Provider 诊断文本 | `TelemetryComparisonExporterTests` |
| UI 布局 | 修复设置页诊断区域 5 行命令的网格声明，防止“同刻对照 / 历史维护 / 配置恢复”落到同一未声明行而互相覆盖 | `UiLayoutContractTests` + Avalonia Release XAML 编译 |
| 验收计划 | 包含 `roadmap-91-120.md` 的逐项通过条件和实机操作方法 | 文档审查 |

## 自动门结果

- Release 构建：0 警告、0 错误。
- 领域测试：31/31 通过。
- 应用与 UI 服务测试：163/163 通过。
- 合计：194/194 通过。

## r42 仍需真实设备完成的项目

1. 在同一 10 秒窗口使用 HWiNFO 与任务管理器，按 CSV 的 `sensor_id`、`unit`、`external_reference` 和 `comparison_note` 对照 CPU、GPU、内存、磁盘、网络、温度与风扇。
2. 验证 Win10/Win11、DPI、单/双屏、睡眠唤醒、托盘、最小化记忆、启动项和 30 分钟连续运行。
3. 只有真实 RPM 传感器实际出现时才验证风扇停转告警；r42 不含任何风扇、电压、功耗或超频写入功能。
4. 发现差异时以同刻原始资料修复传感器映射或单位；不能用模拟值、常数、百分比换算或不同时间的截图填补。

## 当前结论

r42 是 Windows x64 的便携候选修订。它新增了可审计、隐私受限的同刻对照采样和对应操作清单；自动测试已证明导出、质量边界和设置页布局，但“外部数值相等”和跨设备稳定性仍是实机验收结论，不在本文件中提前宣称通过。
