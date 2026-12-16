# 开发指南

本文面向当前图灵洞见（TuringInsight）`.NET 10 + Avalonia` 1.3.3 Windows x64 便携正式版：Windows 已接入 CPU、内存、网络、WDDM/DXGI GPU、PhysicalDisk、可选 NVIDIA NVML，以及 `LibreHardwareMonitorLib` 0.9.6 的直接只读 Provider；固定 loopback GET 的外部 LibreHardwareMonitor 是后备。直接 Provider 提供 CPU 温度/功耗、存储温度和非 GPU 风扇 RPM，零值或异常值不显示；默认真实数据模式不启用模拟补齐。简体中文/英文、遥测模式、采样间隔、历史窗口和实时负载范围可以动态调整并保存到当前用户配置；设置页可导出隐私边界明确的诊断报告，Agent 生命周期写入有界本地日志。当前不提供 Linux/macOS 发行包，也不提供 MSI。任何命令与仓库不一致时，以项目文件和本地验证脚本为准，并同步修正文档。

## 环境准备

安装 global.json 锁定的 .NET SDK 10.0.405（或同功能带的更新补丁），然后确认：

```powershell
dotnet --info
dotnet --list-sdks
```

r169 使用包含 COM 包装对象诊断登记去重修复的 .NET 10.0.16。`TargetLatestRuntimePatch` 启用最新补丁选择；便携构建会逐一验证三份自包含 EXE 的 includedFrameworks，并生成 `RUNTIME_MANIFEST.json`，防止只更新测试宿主却仍分发旧运行时。不要通过禁用调试器或无障碍功能规避这个问题。回归证据见 [r169 执行记录](r169-execution-status.md)。

Windows 可使用 PowerShell 7 或系统 PowerShell；Linux/macOS 可将同样的 `dotnet` 命令放入 shell 执行。仓库的 `NuGet.config` 仅声明 nuget.org。

## 恢复与构建

在仓库根目录运行：

```powershell
dotnet restore HardwareDashboard.sln --configfile NuGet.config
dotnet build HardwareDashboard.sln -c Debug --no-restore
```

发布配置验证：

```powershell
dotnet build HardwareDashboard.sln -c Release
```

不要以管理员/root 身份恢复或构建。M0/M1 不需要额外驱动、服务或设备权限。

## 运行

UI：

```powershell
dotnet run --project src/HardwareDashboard.UI/HardwareDashboard.UI.csproj
```

Agent：

```powershell
dotnet run --project src/HardwareDashboard.Agent/HardwareDashboard.Agent.csproj -- --once --seed 42
dotnet run --project src/HardwareDashboard.Agent/HardwareDashboard.Agent.csproj -- --stream --interval-ms 1000
dotnet run --project src/HardwareDashboard.Agent/HardwareDashboard.Agent.csproj -- --local --once --interval-ms 1000
```

当前 Agent 是只读控制台宿主：默认提供确定性模拟 JSON/NDJSON；`--local` 显式启用本机系统、Windows GPU 与物理磁盘 Provider。UI 仍在进程内采样，二者尚无 IPC；不要根据进程名称推断 Agent 已经是后台服务。

模拟模式保持默认、无需权限和完全离线。真实 Provider 未来必须使用显式名称与能力报告，不能复用模糊开关悄悄启用。

## 测试与格式

运行全部测试：

```powershell
dotnet test HardwareDashboard.sln -c Debug
```

Release 测试：

```powershell
dotnet build HardwareDashboard.sln -c Release
dotnet test HardwareDashboard.sln -c Release --no-build
```

格式检查：

```powershell
dotnet format HardwareDashboard.sln --verify-no-changes
```

覆盖率收集可使用测试项目已引用的 coverlet collector：

```powershell
dotnet test HardwareDashboard.sln --collect:"XPlat Code Coverage"
```

测试结果目录可能包含本机路径；分享前应清理隐私信息。

## 架构依赖

```text
UI ───────────────┐
                  ├──> Application ──> Contracts ──> Domain
Agent ────────────┘         │               │
      └── provider adapters ┘               └── versioned IPC DTOs
```

实际项目引用目前允许 UI/Agent 直接引用多个内层项目；代码组织仍应遵守以下语义边界：

- Domain：实体、值对象、单位、质量、capability、安全不变量。
- Contracts：跨进程 DTO、请求、响应、事件和协议版本。
- Application：用例、provider 接口、采样、缓存、策略验证。
- Agent：provider 生命周期、资源所有权、IPC、权限与审计。
- UI：展示、交互、可访问性和用户确认。

平台实现不能进入 Domain。外部 SDK 类型不能跨越 Contracts。

## 建议领域约定

每个遥测值至少携带：

- 稳定的 `DeviceId` 与 `SensorId`；
- 指标类型及规范单位；
- 原始采样时间与 Agent 接收时间；
- `Fresh`、`Stale`、`Unavailable`、`Invalid` 等质量；
- provider ID 和只读/可写 capability；
- 可选的合理范围和精度。

禁止用 `0` 表示缺失温度或转速。缺失、无权限和不支持是不同状态。

## M1 模拟器开发约束

已实现的模拟基线包含 6 个设备、13 个传感器、固定 seed、可注入时钟、每秒异步采样、动态 UI 和版本 1.0 JSON 快照。当前还实现 `SensorStale`、`FanDisconnected`、`InvalidReading` 与 `Hotplug` 故障 fixture；快照文件回放和休眠恢复仍属于后续范围。

模拟 provider 必须与真实 provider 实现相同的 Application 接口。fixture 规划如下：

1. `idle-desktop`：低负载、稳定温度和低转速。
2. `gaming-ramp`：GPU 负载、温度和风扇随时间上升。
3. `sensor-stale`：温度停止更新但 Agent 仍存活。
4. `fan-disconnect`：RPM 通道在运行中消失。
5. `hotplug-gpu`：设备加入、离开和重新出现。
6. `suspend-resume`：时间跳跃并要求清空旧状态。
7. `invalid-values`：NaN、越界、负 RPM、未知单位和乱序时间戳。

模拟时间由可注入时钟推进，不使用不可控的 `Task.Delay` 作为业务断言。固定 seed 和 fixture 版本应进入失败报告。

M1 的自动测试应证明：

- 不创建系统服务或计划任务；
- 不加载原生驱动或打开设备路径；
- 不启动 `liquidctl`、`sensors-detect`、`pwmconfig`、NBFC 等外部工具；
- 不访问网络；
- 所有写命令在 Agent/Application 层被拒绝；
- UI 能区分正常、过期、无效、不支持和无权限。

## M2 本机系统遥测

`RuntimeSystemTelemetryProvider` 当前只读取操作系统公开计数器，不提权、不加载驱动、不启动外部进程、不联网，也不读写 EC/SMBus：

- Windows：`GetSystemTimes` 计算 CPU 总利用率，`GlobalMemoryStatusEx` 计算物理内存利用率，`NetworkInterface` 统计非 loopback 接口的聚合收发字节。
- Linux：只读解析 `/proc/stat`、`/proc/meminfo` 与 `/proc/net/dev`。
- macOS/其他平台：四个指标明确返回 `Unavailable`，不会用模拟值冒充本机值。

CPU、网络速率、Windows GPU Engine 利用率与物理磁盘计数器依赖两次采样，因此首帧必须返回带诊断的 `Unavailable`；内存和 GPU 专用显存可在首帧返回。计数器倒退、时间未推进、溢出或格式错误时安全降级。UI 使用 `runtime-system/*`、`runtime-gpu/*` 与 `runtime-storage/*` 稳定 ID。默认真实数据模式关闭模拟 Provider；只有用户显式启用混合演示模式后，模拟器才补齐 CPU 温度/功耗、SSD 温度和机箱风扇，并在界面中逐项标明 `SIM`。

## M2 Windows GPU 遥测

`RuntimeGpuTelemetryProvider` 在 Windows 10/11 上使用两组系统接口：

- PDH `GPU Engine(*)\\Utilization Percentage`：按 LUID 和物理引擎汇总各进程占用，再选择所有适配器中最忙引擎，语义与 Windows 任务管理器总 GPU 利用率一致。
- PDH `GPU Adapter Memory(*)\\Dedicated Usage`：按适配器聚合专用显存用量。
- DXGI `IDXGIFactory1/IDXGIAdapter1::GetDesc1`：读取显卡名称、厂商、LUID 与 `DedicatedVideoMemory`。不使用只有 32 位容量的旧 WMI 字段。

Provider 不运行 `nvidia-smi`、不访问设备路径、不请求管理员权限。仅当 DXGI 发现 NVIDIA 适配器时，`NvmlGpuTelemetryProbe` 才尝试加载驱动安装的 `nvml.dll`，并且只声明初始化、枚举、温度、功耗和风扇查询函数；代码中没有 NVML 设置/命令导入。PDH/NVML 缺失或驱动不支持某项时对应读数返回 `Unavailable`，其他指标继续工作。Linux/macOS GPU provider 是后续增量，当前不会以模拟数据冒充本机 GPU 负载。

## M2 Windows 物理磁盘遥测

`RuntimeStorageTelemetryProvider` 使用 PDH `PhysicalDisk(_Total)` 的 `% Disk Time`、`Disk Read Bytes/sec` 与 `Disk Write Bytes/sec`。它显示所有物理磁盘聚合值，不枚举卷名、文件路径或序列号。负数、非有限值和查询异常按缺失处理；活动率因多磁盘并行可能超过 100%，UI 聚合展示封顶为 100%。

## 运行时设置与持久化

`InMemoryTelemetrySettings` 是 UI 线程与后台采样循环之间的线程安全设置对象。当前 UI 只公开 0.5/1/2 秒采样和 5/10/30 分钟历史；Application 的通用验证范围为 200 ms–60 s、1 分钟–1 天，并把历史容量限制在 10,000 点。

UI 通过 `CaptureOnceAsync -> apply snapshot -> dynamic delay` 循环读取最新采样间隔。修改历史窗口或采样间隔后，应立即按 `ceil(window / interval)` 重新计算容量、裁剪旧缓冲并通知所有范围标签。`DashboardUserPreferencesStore` 只保存 schema 版本、语言、采样间隔、历史窗口和是否启用模拟回退，并使用临时文件替换；损坏或不支持的配置必须退回“仅真实数据”等安全默认值。模拟故障不持久化，也不得在配置中加入任意路径、硬件命令或可写设备状态。

## Provider 生命周期

未来 provider 应遵循：

```text
Discover -> Describe capabilities -> Open read-only -> Sample -> Close
                                             |
                                             +-> explicit audited write session
```

要求：

- 发现与打开分离，枚举设备不应产生写入。
- 每次打开都有超时、取消和幂等释放。
- provider 失败被隔离，不阻塞其他 provider。
- 写 session 使用短租约和单 owner 锁，不能由“曾经支持”推断当前可写。
- Agent 重启后不会自动恢复实验性写入，除非有经过审计的持久配置和安全握手。

## IPC 规划

M1 可先使用进程内 transport 验证 Contracts，但不得让 UI 依赖具体 provider。M3 计划使用：

- Windows：本机命名管道与显式 ACL；
- Linux/macOS：权限受控的 Unix domain socket；
- 相同的版本化消息语义和 capability 模型。

首个版本不开放 TCP 远程控制。消息需限制大小、深度、速率和截止时间；Agent 不信任 UI 传入的路径、设备 ID、曲线或 provider 名称。

## 调试原则

- 首先用模拟 fixture 复现问题。
- 日志采用结构化事件和关联 ID，不记录完整环境变量、命令行或稳定设备标识符。
- 原始 provider 数据仅在用户明确同意的诊断包中收集，并执行脱敏。
- 不建议用户为了“测试”关闭驱动签名、系统完整性保护或安全启动。
- 不在普通 bug 报告中要求用户读取/写入 EC、SMBus 或未知寄存器。

## 添加第三方依赖

修改项目文件前先完成 [THIRD_PARTY.md](../THIRD_PARTY.md) 的准入清单。PR 必须列明上游、版本、SPDX、用途、权限、传递依赖和安全降级。

## 发布前检查（规划）

- Release 构建和全部测试通过。
- 依赖、原生二进制和字体 SBOM 完整。
- Debug 诊断包未进入发行物。
- 安装/卸载不遗留服务、驱动、计划任务、socket 或危险配置。
- 在无权限、无设备和不支持平台上安全降级。
- Windows 10/11、目标 Linux 发行版、macOS Intel/Apple Silicon 分别验证。
- 只读构建不包含可达的写入代码路径或隐藏控制开关。
