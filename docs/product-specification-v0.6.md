# 图灵洞见（TuringInsight） 0.6 Preview 技术说明

## 1. 本版目标

0.6 Preview 将 Windows 存储活动、NVIDIA GPU 温度与功耗接入真实只读路径，并让独立 Agent 可显式输出本机快照。应用继续以普通用户运行，不安装服务、驱动或计划任务，不写 EC、SMBus、GPU 设置或风扇控制寄存器。

## 2. 运行架构

```text
Avalonia UI / Agent --local
          |
    SamplingCoordinator
          |
          +-- RuntimeSystemTelemetryProvider
          |     Windows: GetSystemTimes / GlobalMemoryStatusEx / NetworkInterface
          |     Linux:   /proc/stat /proc/meminfo /proc/net/dev
          |
          +-- RuntimeGpuTelemetryProvider (Windows)
          |     PDH:  WDDM engine load + dedicated memory usage
          |     DXGI: adapter name + vendor + dedicated capacity
          |     NVML: optional NVIDIA temperature/power/fan queries
          |
          +-- RuntimeStorageTelemetryProvider (Windows)
          |     PDH PhysicalDisk(_Total): active/read/write
          |
          +-- SimulatedHardwareProvider (fallback scope)
                CPU temperature/power, SSD temperature, chassis fan
```

UI 与 `Agent --local` 组合相同的真实 Provider。默认 Agent 仍使用完整确定性模拟器，便于快照、故障和协议回归；本机模式必须显式传入 `--local`。0.6 尚未建立 UI 与 Agent 的 IPC，也不把 Agent 注册成系统服务。

## 3. 指标与来源

| 指标 | Windows 10/11 来源 | 缺失行为 |
|---|---|---|
| CPU 总负载 | `GetSystemTimes` 差值 | 首帧或异常为 `--` |
| 物理内存 | `GlobalMemoryStatusEx` | 查询失败为 `--` |
| 网络收发 | 托管 `NetworkInterface` 差值 | 首帧/无活动接口为 `--` |
| GPU 型号与显存容量 | DXGI | 无适配器为 `--` |
| GPU 最忙引擎负载 | PDH `GPU Engine` | 首帧/无 WDDM 计数器为 `--` |
| GPU 专用显存用量 | PDH `GPU Adapter Memory` | 无计数器为 `--` |
| NVIDIA GPU 温度 | NVML 查询 | DLL、设备或指标不支持时为 `--` |
| NVIDIA GPU 板卡功耗 | NVML 查询 | 同上 |
| NVIDIA GPU 风扇 | NVML 百分比/RPM 查询 | 驱动未公开时为 `--`，不估算 RPM |
| 磁盘活动、读/写速率 | PDH `PhysicalDisk(_Total)` | 首帧/无计数器为 `--` |
| CPU 温度/功耗 | 后备模拟 | UI 显示 `SIM` |
| SSD 温度、机箱 RPM | 后备模拟 | UI 显示 `SIM` |

模拟 Provider 的 UI 范围从原来的整机模拟缩小为 `UnsupportedFallbacksOnly`，不会再生成模拟 GPU、内存、网络或磁盘活动值。这样同一个指标只存在一个面向用户的权威来源。

## 4. NVML 边界

`NvmlGpuTelemetryProbe` 使用运行时 P/Invoke，只调用驱动已有的 `nvml.dll`。导入列表限于初始化/关闭、设备枚举以及温度、功耗、风扇百分比/RPM查询；没有导入任何 `Set` 或设备命令函数，也不打包 NVIDIA 二进制。

每项 NVML 指标独立降级。例如本机驱动可能提供温度和功耗，但对笔记本 GPU 风扇返回 `Not Supported`；此时 Provider 仍为健康，风扇两项显示 `--` 并附诊断，不用 0 或虚构转速替代。

## 5. PhysicalDisk 边界

存储 Provider 读取所有物理磁盘的聚合性能计数器，不读取路径、卷标、序列号或文件内容。速率的负数/非有限值被视为无效；多磁盘并行导致活动计数超过 100% 时，聚合 UI 封顶为 100%。

## 6. UI 行为

- 七个页面继续使用统一暗色科技风格。
- 每项混合数据就近标记 `LOCAL`、`NVML`、`DRIVER` 或 `SIM`。
- GPU 风扇优先显示 RPM，只有百分比时显示 `%`，二者都不可用则显示 `--`。
- 性能页新增磁盘活动、实时读速率和写速率。
- 设置页只影响当前会话；模拟故障只作用于剩余的后备模拟传感器。
- 控制页/策略预览没有硬件写入后端，所有能力仍报告只读或不支持。

## 7. 安全不变量

- 不请求管理员权限，不加载自带内核驱动。
- 不执行 `nvidia-smi` 或其他外部命令。
- 不联网，不上传硬件信息。
- 不导入 NVML 命令/设置函数。
- UI 不直接触达平台 API；所有采样封装在 Application Provider。
- Provider 失败由 `SamplingCoordinator` 隔离，其他来源继续采样。
- 风扇控制、超频、功耗限制和 EC 写入保持不可达。

## 8. 兼容性

- Windows 11 x64：本版主要验证目标。
- Windows 10 x64：同一只读 API 路线；WDDM GPU 计数器需要 WDDM 2.0+。
- Linux x64：保留 CPU/内存/网络 `/proc` Provider；GPU、磁盘和硬件传感器仍待平台 Provider。
- macOS：UI 与领域层可构建，当前系统遥测按不支持安全降级。

所有能力以运行时发现为准，不能只根据操作系统或 GPU 品牌推断某项一定可用。

## 9. 0.6 验收

- Debug 与 Release 构建：0 警告、0 错误。
- 自动测试：90/90。
- 本机 Agent 实测：WDDM GPU 负载/显存、NVML 温度/功耗、PhysicalDisk 活动/读写返回真实值。
- 本机 NVIDIA 驱动未公开风扇百分比/RPM时，UI 和 JSON 均明确返回不可用。
- 自包含 Windows x64 单文件发布，可在没有单独安装 .NET 运行时的目标机启动。

## 10. 后续路线

1. Linux hwmon/libsensors 只读 Provider。
2. AMD ADLX/Intel IGCL 的只读、许可可审计适配器。
3. Windows CPU/主板/机箱传感器的安全开源后端评估。
4. UI 与最小权限 Agent 的认证本机 IPC。
5. 只在确定目标硬件、白名单、看门狗与固件恢复策略后评审写入控制。
