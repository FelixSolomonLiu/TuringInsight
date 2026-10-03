# 图灵洞见（TuringInsight）0.9 Preview 技术说明

## 目标

0.9 在不把驱动、提权和硬件写入引入图灵洞见的前提下，复用用户运行的 LibreHardwareMonitor，优先替换 CPU 温度/功耗、存储温度和机箱风扇模拟值。

## 架构决策

- 不直接引用或分发 `LibreHardwareMonitorLib`。
- 不从 UI 加载 PawnIO、MSR、Super I/O 或 EC 访问代码。
- 只读取固定 `http://127.0.0.1:8085/data.json`。
- LHM 是可选补充 Provider；未运行时不降低系统、WDDM、NVML 或 PhysicalDisk 核心 Provider 的健康状态。
- LHM 数据可用时 UI 优先显示真实读数；单项缺失时逐项回退 `SIM`，不会用 0 代表缺失。

详细启用和安全规则见 [LibreHardwareMonitor 接入说明](librehardwaremonitor-integration.md)。

## 读取与解析

- 支持 `RawValue` 为 JSON number 或带单位字符串的 0.9.6 输出。
- 继承硬件节点 `HardwareId`，并结合 `SensorId` 判断 CPU、存储、GPU 和主板范围。
- CPU Package 温度/功耗、最高存储温度和最快非 GPU 风扇映射为四个稳定的聚合传感器 ID。
- 忽略 `Control` 类型和所有 GPU 风扇，防止把控制占空比或 GPU RPM 冒充机箱风扇。
- 所有值必须是有限数，并通过 -20–125°C CPU、-20–100°C 存储、0–2000 W、0–20000 RPM 范围检查。

## 网络与输入边界

- IPv4 loopback 固定地址；无 DNS、无代理、无重定向、无 Cookie、无凭据。
- 仅 GET `data.json`；代码中不存在 LHM POST 或 Set 调用。
- 350 ms 连接超时、750 ms 总超时、2 MiB 响应上限、JSON 深度 32；失败后 5 秒退避，期间立即返回不可用快照。
- HTTP、超时、I/O 和 JSON 错误都映射为明确 `Unavailable` 快照。

## UI

- 总览和散热页根据当前生效传感器显示 `LHM` 或 `SIM`。
- “FRONT INTAKE”改为“CHASSIS FAN / FASTEST”，避免对未知主板传感器作错误接口归属。
- 平台能力页显示 `AVAILABLE`、`PARTIAL` 或 `LHM NOT DETECTED`，并给出固定 loopback 地址。
- Agent `--local` 输出同一个 LHM 补充 Provider。

## 验收

- Release 构建 0 警告、0 错误。
- 自动测试 103/103。
- 测试覆盖固定 loopback GET、CPU/存储/风扇映射、格式化数值、GPU 风扇与 Control 排除、不可用降级。
- 本机当前未运行 LHM Web Server，因此本机验证结果为预期的 `LHM NOT DETECTED`；未冒充真实数据。
