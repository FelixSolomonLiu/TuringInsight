# TuringInsight AI 对接包

这份文档是给后续 AI、自动化审查器和维护者使用的项目入口。它描述当前工作区的真实代码边界、传感器来源、构建方式和安全限制；它不是一份可以绕过 Windows 权限或固件保护的控制协议。

## 快速开始

```powershell
dotnet restore HardwareDashboard.sln --locked-mode
dotnet test HardwareDashboard.sln -c Release --no-restore
dotnet run --project src/HardwareDashboard.UI/HardwareDashboard.UI.csproj -c Release -f net10.0-windows10.0.17763.0
```

当前交付与验证范围见 [r150 执行记录](r150-execution-status.md)，任务编号见 [50 项台账](r148-execution-status.md)。真实硬件读数仍取决于目标电脑、BIOS、驱动、权限和传感器是否暴露。缺少的传感器显示为 `Unavailable`。

## 离线回放

Agent 接受单行 JSON 快照、NDJSON 或历史导出的 JSON 快照数组。历史页可打开同一份录制进行逐帧查看。回放保持录制时的时间戳、序号及数据质量，可用于复现缺样、时间跳跃和来源变化。输入文件上限为 32 MiB，单帧上限为 1 MiB。

```powershell
dotnet run --project src/HardwareDashboard.Agent -c Release -- --replay .\recording.ndjson
```

## 本机只读快照接口

在 Windows 上启动一个专用于自动化的本机管道，然后在同一用户会话中读取。每帧按版本化快照契约输出设备、传感器、单位、质量与时间戳。客户端在连接或协议失败时退出并返回非零状态。

```powershell
# 终端 A，独立采集器
TuringInsight.Agent.exe --local --pipe TuringInsight.Export.v1 --interval-ms 1000

# 终端 B，读出一帧；去掉 --once 可持续输出 NDJSON
TuringInsight.Agent.exe --connect TuringInsight.Export.v1 --once
```

## AI 阅读顺序

1. `src/HardwareDashboard.Domain`：硬件快照、设备、传感器质量和 provider 状态的稳定模型。
2. `src/HardwareDashboard.Contracts`：UI、Agent 和隔离进程之间的协议 DTO。
3. `src/HardwareDashboard.Application/SamplingCoordinator.cs`：统一采集边界；用户可选的 0.25 秒是 UI 检查节奏，真实硬件 provider 最小读取间隔为 1 秒。
4. `src/HardwareDashboard.Application/RuntimeLibreHardwareMonitorProvider.cs`：Windows 进程内只读 LHM 适配器。
5. `src/HardwareDashboard.Application/LibreHardwareMonitorLoopbackProvider.cs`：固定 `127.0.0.1:8085/data.json` 的只读 loopback 适配器。
6. `src/HardwareDashboard.Application/RuntimeLenovoLegionTelemetryProvider.cs`：联想固件可见的只读传感器。
7. `src/HardwareDashboard.UI/ViewModels`：展示层、游戏 HUD、快捷总览和设置；不得在这里推断或伪造传感器身份。
8. `tests`：先读测试再改 provider，尤其是采样节流、传感器选择和缺失数据状态。
9. `src/HardwareDashboard.UI/Services/AgentLifecycleRecovery.cs`：Agent 故障、断线与唤醒后的限速恢复状态机；不得在 UI 渲染路径内直接重启提权子进程。

## 传感器身份规则

CPU 风扇和机箱风扇是两个不同的语义：

- `RuntimeLibreHardwareMonitorProvider.CpuFanSensorId` 和 `LibreHardwareMonitorLoopbackProvider.CpuFanSensorId` 只接受名称包含 `CPU_FAN`、`CPU FAN` 或 `CPU_OPT` 的真实风扇传感器。
- `...ChassisFanSensorId` 只接受排除 GPU 和已确认 CPU_FAN 后的非 GPU 风扇。
- CPU 卡片和游戏 HUD 只绑定已确认 CPU_FAN；没有该读数时显示 `-- RPM`/未暴露。
- 快捷总览继续显示机箱风扇，避免把机箱转速误标为 CPU 转速。
- `FanTelemetryIdentity` 是唯一的名称分类入口；新增 provider 必须复用它，并添加回归测试。

## 采样与刷新

`SamplingCoordinator` 对真实 provider 使用每 provider 的最小读取间隔缓存。UI 可以以 0.25 秒检查和动画，但不会把 PDH、LHM、固件或驱动 provider 强制每 0.25 秒重新读取。采集失败保留质量和诊断状态，不以旧数据冒充新数据；短缓存只用于节流同一 UI 周期内的重复请求。

## 安全边界

- LHM、PDH、NVML 和固件读取在当前实现中是只读。
- 不在 AI 对接包中自动安装 PawnIO、修改 BIOS、写入风扇控制寄存器或改变功耗策略。
- NVIDIA LHM 原生崩溃风险通过独立 GPU provider/Agent 隔离策略规避；不要为了“补齐数据”重新在 UI 进程内调用危险 native path。
- `Unavailable`、`Stale`、`Error` 是可见的业务状态，调用方必须保留它们。

## 真实数据诊断

当另一台电脑缺少功率、风扇、CPU 温度或内存温度时，按以下顺序判断：

1. 检查 `ProviderStatus` 和对应 `SensorReading.Diagnostic`，不要只看卡片显示文本。
2. 确认 Windows 版本、BIOS、厂商服务、驱动和管理员权限；不同机型不会暴露同一组传感器。
3. 检查 LHM loopback 是否真的提供了目标 `SensorType`、`Text` 和数值。
4. 对可选传感器保持 `Unavailable`；只有明确的硬件来源才能进入 `Good`。
5. 需要跨进程隔离时启用 Agent IPC，不要在 UI 里捕获原生访问冲突。

## 构建和交付

可复现的源码包由 `scripts/build-ai-integration-package.ps1` 生成。它包含源代码、测试、协议契约、脚本、许可证、最新 UI 回归证据和本清单，排除 `.git`、`bin`、`obj`、临时工作目录以及机器本地缓存。它不是带签名的安装程序；安装程序仍应使用仓库中既有的 `build-installer.ps1` 流程，并在目标机上重新验证真实传感器。

机器可读契约见 `docs/ai-integration/telemetry-contract.json`。包根目录的 `MANIFEST.json` 记录实际构建版本和每个源文件的 SHA-256；ZIP 同目录的 `.sha256` 文件用于校验整包。打包前应运行同修订的布局验证，脚本会检查报告对应的源码哈希。

## Agent 生命周期与长期运行

- Agent 是随 `TuringInsight.exe` 一起部署的子进程，不注册为服务、不常驻自启动，也不会单独写入驱动或设备配置。
- UI 启动时可请求一次 UAC，用于只读高级传感器；拒绝、不可用或故障时立即保留进程内只读采样。
- 运行中断线、Agent 崩溃和 Windows 唤醒会转为当前用户只读重连，使用指数退避并合并重复恢复请求，避免 UAC 循环。
- Windows 唤醒会重置趋势连续性基线；暂停期间不画成一条误导性的长趋势线。
- `agent.log` 和 `application.log` 仅写入生命周期状态、异常类型和时间，不记录硬件读数、设备清单或用户配置。
