# 图灵洞见（TuringInsight） 1.1 Preview 技术说明

## 目标

1.1 将 LibreHardwareMonitor 从四个聚合指标扩展为完整、可搜索、只读的设备与传感器目录，同时保留 1.0 的“仅真实数据”默认策略以及固定 loopback 安全边界。

## 数据路径

一次 `GET http://127.0.0.1:8085/data.json` 产生两类输出：

1. 仪表盘聚合指标：CPU Package 温度/功耗、最高存储温度、最快非 GPU 风扇。
2. 全量目录：LHM 当前公开的每个受支持硬件节点和传感器读数。

两类输出共享同一份有大小、深度、超时和回环地址限制的 JSON 响应；不会增加 POST、控制请求或第二个网络目标。

## 支持类型与单位

| LHM 类型 | 领域类型 | 单位 |
|---|---|---|
| Temperature | Temperature | °C |
| Load | Utilization | % |
| Clock | Clock | MHz |
| Power | Power | W |
| Voltage | Voltage | V |
| Current | Current | A |
| Fan | FanSpeed | RPM |

`Control` 始终排除。Data、SmallData、Throughput、Level、Factor 等单位语义未完成独立验证的类型暂不导入，避免错误换算。

## 身份与输入安全

- 原始 HardwareId/SensorId 是不受信任输入，不直接作为领域 ID。
- 内部 ID 使用原始硬件 ID或“硬件 ID + 传感器 ID”的 SHA-256 前 80 bit，格式为 `lhm-loopback/catalog/...`。
- 相同源 ID 在刷新和重启后得到相同内部 ID。
- 原始文本移除控制字符并限制长度；原始 SensorId 只进入最长 1,024 字符的诊断字段。
- 重复源 ID保留第一项，生成 ID 仍执行二次去重。
- 最多接收 128 个硬件节点和 1,024 个目录传感器。
- 每种已知单位执行有限值和合理范围检查，越界值标记为 `Error`，不会显示为有效读数。

## 设备归类

根据 LHM HardwareId 与硬件名称识别 CPU、GPU、存储、内存、电池、电源和主板；不能可靠识别时使用 `Unknown`，不会猜测为可控设备。能力只包含实际出现的 Temperature、Utilization、Clock、Power、Voltage 或 FanSpeed，绝不声明 FanControl。

## UI

- 左侧新增“传感器 / Sensors”页面，导航扩展为八页。
- 页面展示设备类型与名称、传感器名、Provider、稳定 ID、当前值、单位、质量和毫秒时间戳。
- 搜索同时匹配设备、传感器、类型、单位、Provider、稳定 ID 和原始来源诊断。
- 使用虚拟化 ListBox 承载大目录，搜索无结果或 LHM 未连接时显示明确空状态。
- 页面包含当前筛选数量和 LHM 原始目录数量。

## 与现有功能的关系

- 总览和散热页继续使用四个稳定聚合 ID，不因目录排序变化而跳动。
- 目录传感器自动进入现有内存历史和完整 CSV/JSON 导出。
- 仅真实数据模式下没有模拟目录；混合演示只显示原有四个 SIM 补齐通道。
- 端点不可用时动态目录清空，聚合传感器保持显式 `Unavailable`。

## 验收

- Release 构建 0 警告、0 错误。
- 自动测试 109/109。
- 测试覆盖 1,024 传感器上限、Control 排除、GPU Fan 只读目录、稳定安全 ID、控制字符清理、值/单位/质量显示和缺失不显示为 0。
- MSI、便携包、管理解包和 EXE 哈希一致性验证通过。

## 尚未实现

- 收藏、用户别名、按类型快捷筛选及传感器布局自定义。
- Data/Throughput 等尚未确认原始单位的 LHM 类型。
- SQLite 长期历史、自定义告警、托盘通知和安全 Agent IPC。
- 真实风扇曲线、校准、控制 owner 与 FailSafe。

