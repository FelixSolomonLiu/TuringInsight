# 图灵洞见 1.3.3 r61 执行记录

日期：2026-10-02

## 已完成

- Windows PDH + `CallNtPowerInformation` CPU 有效频率已在 Ryzen 7 5800H 实机读取成功。
- Lenovo Legion `LENOVO_FAN_METHOD` CPU/GPU 温度及 Fan 0/Fan 1 RPM 已接入只读 Provider；普通权限实机会明确报告需要高权限 Agent。
- Windows `MSFT_StorageReliabilityCounter` 存储温度回退已接入；硬件或权限不提供时保持 unavailable，不生成假温度。
- 总览、游戏 HUD、传感器目录、告警判断和来源说明已使用统一的真实数据优先级。
- Release 构建 0 警告、0 错误；应用测试 213 项、领域测试 31 项全部通过。

## 仍需用户参与的系统确认

- 首次启用高权限只读 Agent 时，需要在 Windows UAC 对话框选择“是”。
- UAC 被拒绝时，Lenovo 固件温度/RPM 与受保护的存储健康计数器会保持明确不可用；程序不会回填模拟值。
- CPU 当前封装功耗只有在硬件/驱动实际暴露时才显示，本机现有接口未暴露时保持 `--`。
