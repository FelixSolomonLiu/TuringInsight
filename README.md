# 图灵洞见 · TuringInsight

当前源码版本由 [Directory.Build.props](Directory.Build.props) 定义。最新交付与验收见 [r153 执行记录](docs/r153-execution-status.md)，历史编号见 [50 项台账](docs/r148-execution-status.md)。HUD 行为见 [游戏 HUD 技术方案](docs/gaming-overlay-plan-v0.1.md)。

图灵洞见（TuringInsight）是一个面向 Windows 10/11 的硬件信息与只读遥测桌面应用。项目采用科技感、低干扰的 Avalonia UI，并将普通权限的界面与未来可能需要特权的硬件代理隔离。Linux 与 macOS 仅保留架构研究，不属于当前发行范围。

> Windows x64 候选版的 FPS、帧时间和 1% Low 来自 PresentMon 帧事件；无权限或无游戏时保持 `--`。HUD 可手动显示/隐藏，也可在确认游戏帧后自动显示；硬件接口保持只读。

## 设计目标

- 在统一界面展示 CPU、GPU、内存、磁盘、网络、温度、功耗和风扇数据。
- Windows 10 1809+ 与 Windows 11 x64 是当前受支持的发行目标。
- 领域模型、应用逻辑和主要 UI 为未来平台适配保留抽象边界，但不承诺 Linux/macOS 当前可用。
- 通过平台 provider 隔离 WMI、PDH、sysfs、libsensors、IOKit 等系统差异。
- 监控和控制严格分级；未知硬件、权限不足或能力不确定时只读。
- UI 永不直接访问内核驱动、EC、SMBus、USB/HID 或可写 sysfs 节点。
- 一个物理设备同一时刻只能有一个写入 owner，并能恢复固件自动控制。

## 非目标

- 不承诺所有主板、笔记本或厂商私有控制器均可调节。
- 不绕过固件保护、驱动限制、操作系统安全模型或厂商签名要求。
- 不在只读模拟里程碑中安装服务、加载驱动、请求管理员权限或写入设备。
- 不把“显示了温度”视为系统散热安全的证明；BIOS/固件控制仍是安全基线。

## 项目结构

```text
HardwareDashboard.sln
src/
  HardwareDashboard.Domain/       纯领域模型、单位、能力与安全不变量
  HardwareDashboard.Contracts/    UI 与 Agent 间的版本化 DTO/命令/事件
  HardwareDashboard.Application/  用例、采样编排、曲线验证和 provider 抽象
  HardwareDashboard.Agent/        provider 宿主；未来可作为最小权限本地服务
  HardwareDashboard.UI/           Avalonia 桌面 UI，不直接操作硬件
tests/
  HardwareDashboard.Domain.Tests/
  HardwareDashboard.Application.Tests/
docs/
  development.md
  adr/
```

依赖方向和安全边界详见 [ADR-0001](docs/adr/0001-layered-agent-architecture.md)。

## 当前技术栈

- .NET 10
- Avalonia 12.1.1
- CommunityToolkit.Mvvm 8.4.2
- Microsoft.Data.Sqlite 10.0.11
- xUnit 2.9.3

第三方组件的许可证和拟采用方式记录在 [THIRD_PARTY.md](THIRD_PARTY.md)。
完整产品和跨平台技术决策见 [产品技术规格 v0.2](docs/product-specification-v0.2.md)，当前实现增量见 [1.3.3 技术说明](docs/product-specification-v1.3.3.md)。

## 快速开始

### Windows 安装向导与便携发行

1.3.3 提供 Windows x64 EXE 安装向导与 ZIP 便携包，不使用 MSI。安装向导支持简体中文和 English、用户级安装以及可选桌面快捷方式；便携版解压后运行 `TuringInsight.exe` 即可。两者均不安装系统服务、驱动或计划任务。

安装包由 `scripts/build-installer.ps1` 基于同修订号便携载荷生成；便携包由 `scripts/build-portable.ps1` 生成。当前发行说明与构建方式见 [Windows 发行文档](docs/installer.md)。窗口首次最小化时会询问是否放入托盘，可勾选“记住我的选择”，也可在设置中修改。开机启动默认关闭，只能由用户在设置中启用。

### 前置条件

- .NET 10 SDK
- Windows 10 1809+ 或 Windows 11 x64 桌面环境

确认 SDK：

```powershell
dotnet --info
```

恢复、构建和测试：

```powershell
dotnet restore HardwareDashboard.sln --configfile NuGet.config
dotnet build HardwareDashboard.sln -c Debug --no-restore
dotnet test HardwareDashboard.sln -c Debug --no-build
```

Windows 也可以运行完整校验脚本：

```powershell
.\scripts\verify.ps1 -Configuration Release
```

运行只读 UI（Windows 上含 WDDM/DXGI、PhysicalDisk 和可选 NVIDIA NVML 数据）：

```powershell
dotnet run --project src/HardwareDashboard.UI/HardwareDashboard.UI.csproj
```

输出一个 Agent JSON 快照：

```powershell
dotnet run --project src/HardwareDashboard.Agent/HardwareDashboard.Agent.csproj -- --once --seed 42
```

输出本机只读快照（Windows；首次差值计数器会自动预热）：

```powershell
dotnet run --project src/HardwareDashboard.Agent/HardwareDashboard.Agent.csproj -- --local --once --interval-ms 1000
```

持续输出每秒一个 NDJSON 快照：

```powershell
dotnet run --project src/HardwareDashboard.Agent/HardwareDashboard.Agent.csproj -- --stream --interval-ms 1000
```

启动当前用户可访问的 Windows 本地 Agent 命名管道：

```powershell
dotnet run --project src/HardwareDashboard.Agent/HardwareDashboard.Agent.csproj -- --local --pipe TuringInsight.Agent.v1 --interval-ms 1000
```

当前 UI 通过 `SamplingCoordinator` 合并本机系统、Windows GPU、Windows 物理磁盘和后备模拟 Provider。独立 Agent 默认保持确定性模拟模式，显式传入 `--local` 后使用相同的本机只读 Provider；UI 会自动启动随安装包部署的 Agent，记录启动/断线/权限降级/恢复审计，并在崩溃、管道断开和 Windows 唤醒后受限重连。恢复期间始终保留进程内只读采样，不会为了重试而反复弹出 UAC。详细规则见 [Windows Agent IPC](docs/windows-agent-ipc.md) 和 [r144 生命周期与稳定性说明](docs/r144-agent-lifecycle-and-stability.md)。

自动测试覆盖传感器质量与单位、源间对照、历史与告警、配置迁移、Agent 单例与停流恢复、窗口布局及控制权限。当前版本的执行结果见 [r153 执行记录](docs/r153-execution-status.md)。

更多平台命令、代码检查和调试说明见 [开发指南](docs/development.md)。

## 里程碑

### M0：脚手架与安全契约

- 固化分层边界、能力模型、许可证策略和安全披露流程。
- 本地验证脚本能恢复、构建、检查格式并运行测试；CI 工作流将在发布准备阶段补齐。
- 不包含真实硬件 provider。

### M1：只读确定性模拟器

- **已完成基线：**模拟 CPU、GPU、内存、磁盘、网络、温度和只读风扇遥测，共 6 个设备、13 个传感器。
- **已完成基线：**固定 seed、可注入时钟、每秒采样、Provider 故障/ID 冲突隔离和协议 1.0 映射。
- **已完成基线：**UI 动态数据、趋势图和只读能力提示；Agent 支持单次 JSON 与 NDJSON 流。
- **已完成基线：**总览、性能、散热监控、硬件信息、传感器、平台能力、历史与告警、设置八页导航；缺失/过期传感器不再显示为虚假 0。
- **已完成增量：**`SensorStale`、`FanDisconnected`、`InvalidReading`、`Hotplug` 故障场景；设置页可在内存中即时切换正常/过期/断连场景。
- **已完成增量：**采样间隔可在 0.5/1/2 秒间即时切换；历史窗口可在 5/10/30 分钟间切换，容量、图表标签和缓冲裁剪同步更新。
- **M1.1 已完成：**Windows 唤醒后清空采样连续性基线、恢复视觉刷新和 Agent 受限重连；CI 已构建、测试并运行布局回归门。
- UI 与 Agent 使用和未来真实 provider 相同的 Contracts。
- 无管理员提示、无网络请求、无系统服务、无驱动、无设备写入。
- **已完成增量：**版本化语义控制请求/结果契约与只读策略，明确返回 `ReadOnly`/`Unsupported`，不能表达成功写入。

前三项是已经落地的 M1.0 基础纵向切片；回放、故障 fixture、显式控制拒绝协议和 CI 是完整 M1 验收的剩余工作。

验收标准详见 [ADR-0002](docs/adr/0002-read-only-simulation-first.md)。

### M2：真实只读遥测

- **已完成第一步：**无提权本机系统清单，包括 OS、CPU、物理内存、固定磁盘和活动网卡；不采集用户名、主机名、序列号、MAC 或 IP。
- **已完成第二步：**Windows 使用 `GetSystemTimes`、`GlobalMemoryStatusEx` 和托管网卡计数器读取 CPU、内存和聚合网络速率；Linux 使用只读 `/proc/stat`、`/proc/meminfo`、`/proc/net/dev`。首帧差值指标显示 `--`，不伪造 0。
- **已完成第三步：**Windows 10/11 使用 PDH 读取 WDDM GPU Engine/Adapter Memory，并用 DXGI 枚举显卡型号与完整专用显存容量；不依赖 NVIDIA/AMD SDK 或外部命令。
- **已完成第四步：**Windows 使用 PDH `PhysicalDisk(_Total)` 读取磁盘活动、读速率和写速率。
- **已完成第五步：**NVIDIA 显卡可选调用已安装驱动提供的 NVML 查询 API，读取温度、功耗及驱动实际公开的风扇百分比/RPM；缺失或不支持时逐项显示 `--`。
- **已完成第六步：**可选 LibreHardwareMonitor loopback Provider 建立完整只读设备/传感器目录，支持搜索温度、负载、频率、功耗、电压、电流和风扇 RPM；最多 1,024 个目录传感器，Control 节点不可进入模型。
- 逐平台接入受支持的只读 provider。
- 每个指标携带来源、时间戳、单位、质量和能力信息。
- provider 崩溃、超时或权限不足不会拖垮 UI。
- macOS 首版保持只读；Windows/Linux 的写入能力仍未启用。

### M3：受保护的本地 Agent

- **已完成第一步：**Windows 当前用户命名管道、版本握手、只读 welcome、长度受限快照帧和断开重连。
- **已完成增量：**UI 自动接管随应用部署的 Agent；崩溃、断线与 Windows 唤醒统一进入限速恢复流程，失败时降级为进程内只读采样。
- **已完成增量：**Agent 不作为 Windows 服务独立安装；它随主程序安装、升级与卸载，安装包会验证 `TuringInsight.Agent.exe` 和主程序同版本部署。生命周期审计写入用户本地日志，未记录遥测值。
- 完成写入威胁模型，但仍不对普通用户开放控制。

### M4：白名单控制试点

- 仅针对明确白名单的设备/provider 开启实验性控制。
- 必须具备曲线验证、最低占空比、迟滞、斜率限制、看门狗、单写入 owner 和固件恢复。
- 笔记本 EC/ACPI 控制不随 M4 自动启用，须单独安全评审。

## 平台策略

| 平台 | 首个真实版本 | 控制策略 |
|---|---|---|
| Windows 11 x64 | 系统、WDDM/DXGI、磁盘及可选 NVIDIA NVML 只读遥测 | 后续按设备白名单逐项启用 |
| Windows 10 x64 | 同上；GPU 需要 WDDM 2.0+ | 后续按设备白名单逐项启用 |
| Linux x64 | hwmon/libsensors 等只读遥测 | 后续通过最小权限 Agent 与 provider 白名单启用 |
| macOS Intel/Apple Silicon | 公共 API 只读遥测 | 首版不提供内置风扇写入 |

所有功能都以运行时 capability 为准，不根据操作系统名称推断设备可写。

## 贡献与安全

- 贡献须使用 DCO sign-off，参见 [CONTRIBUTING.md](CONTRIBUTING.md)。
- 涉及权限、驱动、EC/SMBus、风扇或功耗写入的改动必须先提交设计和安全评审。
- 安全问题请不要直接公开利用细节，参见 [SECURITY.md](SECURITY.md)。

## AI 对接包

面向后续 AI 审查、自动化维护和跨电脑诊断的入口见 [docs/AI_INTEGRATION.md](docs/AI_INTEGRATION.md)。可复现的源码、测试、协议契约和 UI 回归证据包由 `scripts/build-ai-integration-package.ps1` 生成。

## 许可证

图灵洞见（TuringInsight）以 **GNU General Public License v3.0 or later（GPL-3.0-or-later）** 发布。仓库中的第三方文件可能保留各自兼容许可证及版权声明；详情以对应文件和 [THIRD_PARTY.md](THIRD_PARTY.md) 为准。
