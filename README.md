<div align="center">

<img src="docs/images/logo.png" alt="TuringInsight Logo" width="96" height="96" />

# 图灵洞见 · TuringInsight

**面向 Windows 10 / 11 x64 的现代、高精度、严格只读硬件遥测与性能洞察工作台**

[![GitHub Release](https://img.shields.io/github/v/release/FelixSolomonLiu/TuringInsight?style=for-the-badge&logo=github&color=00D9FF&labelColor=0A151B)](https://github.com/FelixSolomonLiu/TuringInsight/releases/latest)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D4?style=for-the-badge&logo=windows&labelColor=0A151B)](https://github.com/FelixSolomonLiu/TuringInsight/releases/latest)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?style=for-the-badge&logo=dotnet&labelColor=0A151B)](https://dotnet.microsoft.com/)
[![Avalonia](https://img.shields.io/badge/Avalonia-12.1.3-8B44AC?style=for-the-badge&labelColor=0A151B)](https://avaloniaui.net/)
[![License](https://img.shields.io/badge/License-GPL--3.0--or--later-45E6A8?style=for-the-badge&labelColor=0A151B)](LICENSE)

<p>
  <a href="#-下载与快速上手">立即下载</a> •
  <a href="#-实机演示与界面一览">实机演示</a> •
  <a href="#-核心能力矩阵">核心能力</a> •
  <a href="#-只读安全与诚实遥测">安全边界</a> •
  <a href="#-分层架构与技术栈">架构设计</a> •
  <a href="#-源码构建与调试">源码构建</a>
</p>

<br />

<img src="docs/images/turinginsight-showcase.gif" alt="TuringInsight 多页面实时遥测演示" width="960" />

<sub>▲ 1440×900 实机界面演示：系统总览 → 性能深度剖析 → 散热与风扇 → 硬件清单 → 传感器目录 → SQLite 长期历史与告警</sub>

</div>

---

## ✨ 为什么选择图灵洞见？

**图灵洞见（TuringInsight）** 致力于将零散、晦涩的系统硬件指标整合为一个**高对比、低噪声、看得清、用得顺手**的桌面监控中心：

| 维度 | 核心体验 |
| :--- | :--- |
| 🎯 **全局系统总览** | 一屏掌握 CPU / GPU / 内存 / 物理磁盘 / 网络吞吐的实时环形仪表、60 FPS 平滑曲线与系统焦点健康评估 |
| ⚡ **子系统性能深剖** | 12+ 线程独立负载与有效频率矩阵、RAPL 功耗、GPU 3D 引擎与显存、内核分页池、磁盘队列延迟及 `Min / Avg / P95 / Max` 会话统计 |
| 🌡️ **真实热区与风扇通道** | 整合 NvAPI / WMI / LHM 实时热源温度与安全余量（Headroom），区分显卡风扇与主板风扇真实通道转速（RPM） |
| 🧲 **边缘快捷总览浮窗** | 屏幕边缘极细光缝呼出 / 全局热键 `Ctrl+Shift+Space` 秒级查看核心指标与趋势曲线，支持固定与双布局切换 |
| 🎮 **无侵入游戏性能 HUD** | 全局热键 `Ctrl+Shift+O` 开关游戏顶部横向电竞条，集成 PresentMon 帧率与硬件关键状态 |
| 🗄️ **SQLite 长期历史与告警** | 支持 1 小时 / 24 小时 / 7 天 / 30 天跨会话历史回溯，自定义多级阈值、持续秒数与迟滞恢复告警规则 |
| 🛡️ **严格只读 · 零风险** | **不安装内核驱动、不弹窗索要管理员权限、不写入 EC/风扇控制器、不采集任何个人/机器隐私标识** |

---

## 📸 实机演示与界面一览

<table>
  <tr>
    <td width="50%" align="center">
      <strong>系统总览 · Overview</strong><br />
      <sub>核心子系统仪表、实时负载曲线与健康焦点</sub><br /><br />
      <img src="docs/images/overview.png" alt="系统总览" />
    </td>
    <td width="50%" align="center">
      <strong>性能深剖 · Performance</strong><br />
      <sub>全核心线程负载矩阵、Windows 调度统计与 P95 极值表</sub><br /><br />
      <img src="docs/images/performance.png" alt="性能深剖" />
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <strong>散热监控 · Thermal</strong><br />
      <sub>全机真实热区安全余量、温度趋势与风扇通道转速</sub><br /><br />
      <img src="docs/images/thermal.png" alt="散热监控" />
    </td>
    <td width="50%" align="center">
      <strong>边缘快捷总览 · Quick Overview</strong><br />
      <sub>屏幕边缘光缝 / Ctrl+Shift+Space 呼出轻量化看板</sub><br /><br />
      <img src="docs/images/quick-overview.png" alt="边缘快捷总览" width="420" />
    </td>
  </tr>
</table>

<details>
<summary>📂 <b>点击展开更多页面截图：硬件信息 / 全量传感器目录 / SQLite 历史与告警</b></summary>
<br />
<table>
  <tr>
    <td width="33%" align="center">
      <strong>硬件信息清单</strong><br />
      <img src="docs/images/hardware.png" alt="硬件信息" />
    </td>
    <td width="33%" align="center">
      <strong>实时传感器目录与别名</strong><br />
      <img src="docs/images/sensors.png" alt="传感器目录" />
    </td>
    <td width="33%" align="center">
      <strong>长期历史曲线与告警规则</strong><br />
      <img src="docs/images/history-alerts.png" alt="历史与告警" />
    </td>
  </tr>
</table>
</details>

---

## 🛡️ 只读安全与诚实遥测

> [!IMPORTANT]
> **监控归监控，控制归控制。** 未知硬件、权限不足或驱动未暴露时，图灵洞见严格保持只读，绝不为了“好看”而填入虚假 `0` 或猜测数值。

- **零驱动 / 零 UAC / 零服务污染**：不静默安装任何内核驱动（如 WinRing0/PawnIO），不注册后台 Windows 系统服务或计划任务，不触发 UAC 提权弹窗。
- **诚实显示未暴露项**：能够读取哪些温度、功耗、核心电压与风扇转速取决于硬件与驱动自身暴露的传感器；读取不到的项目统一标注为 `--`（未读取），不伪造 `0`。
- **隐私安全边界**：零联网遥测请求；配置与硬件清单绝不采集、导出或上传用户名、主机名、硬件序列号、MAC 地址或 IP 地址。
- **三色主题与双语热切换**：支持 **青色科技 / 午夜深蓝 / 石墨霓紫** 主题与 **简体中文 / English** 一键无损切换，同时支持设置备份快照导入/导出与安全回退。

---

## 🚀 下载与快速上手

### 1. 选择发行包（Windows 10 1809+ / Windows 11 x64）

前往 [**GitHub Releases 页面**](https://github.com/FelixSolomonLiu/TuringInsight/releases/latest) 下载最新版本（当前最新：`v1.3.3-r161`）：

| 发行形式 | 文件名示例 | 适用场景 | 说明 |
| :--- | :--- | :--- | :--- |
| **Windows 安装向导** | `TuringInsight-1.3.3-win-x64-setup-r161.exe` | 推荐日常桌面使用 | 支持简体中文 / English、用户级目录安装、可选桌面快捷方式与干净卸载 |
| **绿色便携压缩包** | `TuringInsight-1.3.3-win-x64-portable-r161.zip` | 免安装 / U 盘随身携带 | 解压后直接双击 `TuringInsight.exe` 即可运行，无注册表残留 |

> [!TIP]
> 每个发行包均附带对应的 `*-SHA256SUMS.txt` 校验文件，方便核验二进制完整性。

### 2. 常用全局快捷键与桌面交互

| 快捷键 / 操作 | 功能说明 |
| :--- | :--- |
| `Ctrl + Shift + Space` | 呼出 / 收起 **边缘快捷总览浮窗**（亦可在屏幕边缘光缝悬停唤醒） |
| `Ctrl + Shift + O` | 切换 **游戏性能 HUD** 显隐 |
| **最小化 / 关闭行为** | 首次最小化可选择驻留系统托盘保持后台曲线与告警监控（可在设置页随时更改） |

---

## 🧩 核心能力矩阵

| 子系统 | 采集源（Windows 只读路径） | 呈现指标 |
| :--- | :--- | :--- |
| **CPU** | `GetSystemTimes` / PDH / 原生 RAPL / LHM | 总利用率、全核心线程负载、基准/睿频/有效频率、Package/PP0 功耗、核心温度 |
| **GPU** | DXGI / WDDM PDH / NVIDIA NVML & NvAPI | 3D/Copy/Video 引擎负载、专用/共享显存、核心温度/热点温度、核心电压、功耗、风扇转速 |
| **内存** | `GlobalMemoryStatusEx` / WMI / PDH | 物理占用率、已提交内存、内核分页/非分页池、缓存、内存规格与速率 |
| **存储磁盘** | `PhysicalDisk` PDH / `MSFT_PhysicalDisk` / SMART | 各物理盘实时活动率、读写吞吐、响应延迟、队列深度、温度、健康度、TBW 写入量、通电时长 |
| **网络** | 托管网卡性能计数器 | 活动链路带宽、实时下载/上传吞吐趋势 |
| **游戏帧率** | PresentMon 2.6.0（只读附属工具） | 游戏进程帧率（FPS）、帧时间与硬件实时状态 |

---

## 🏗️ 分层架构与技术栈

### 依赖边界与进程模型

```mermaid
flowchart LR
    UI["HardwareDashboard.UI<br/>(Avalonia 12 桌面工作台)"] --> Contracts["HardwareDashboard.Contracts<br/>(版本化 DTO / 命令 / 审计契约)"]
    Overlay["HardwareDashboard.Overlay<br/>(游戏 HUD / 边缘浮窗)"] --> Contracts
    UI --> App["HardwareDashboard.Application<br/>(SamplingCoordinator / SQLite 历史 / 告警引擎)"]
    App --> Domain["HardwareDashboard.Domain<br/>(纯领域模型 / 单位 / 只读安全不变量)"]
    Agent["HardwareDashboard.Agent<br/>(独立采集宿主 / Named Pipe IPC)"] --> App
    App --> Probes["本机只读 Provider<br/>(WMI / PDH / DXGI / NVML / NvAPI / RAPL / LHM)"]
```

- **UI 永不直接触碰底层驱动或硬件总线**；
- 主界面内置 `SamplingCoordinator` 合并本机只读采样与独立 `TuringInsight.Agent` 命名管道数据，Agent 异常断开或系统休眠唤醒后自动限速重连并无缝降级保底。

### 解决方案结构 & 技术栈

```text
HardwareDashboard.sln
├── src/
│   ├── HardwareDashboard.Domain/        # 纯领域模型、单位体系、能力模型与只读安全不变量
│   ├── HardwareDashboard.Contracts/     # UI 与 Agent 间的版本化 DTO / 命令 / 生命周期事件
│   ├── HardwareDashboard.Application/   # 采样编排、SQLite 历史库、告警引擎与 Provider 抽象
│   ├── HardwareDashboard.Agent/         # 独立受保护本地采集宿主（支持 --once / --stream / --pipe）
│   ├── HardwareDashboard.Overlay/       # 游戏性能 HUD（PresentMon 只读集成）
│   └── HardwareDashboard.UI/            # Avalonia 12 桌面主界面与任务栏快览浮窗
├── tests/
│   ├── HardwareDashboard.Domain.Tests/       # 领域不变量与单位测试
│   └── HardwareDashboard.Application.Tests/  # 采样质量、历史告警、配置迁移与 80+ UI 布局门禁测试
├── installer/                           # Inno Setup 6 安装脚本与多语言词条
└── scripts/                             # 一键校验、全量 UI 截图门禁、便携包与安装包构建脚本
```

| 组件 | 版本 / 选型 | 用途 |
| :--- | :--- | :--- |
| 运行时 | `.NET 10` (`net10.0` / `net10.0-windows10.0.17763.0`) | 高性能跨层核心与 Windows 桌面宿主 |
| 桌面框架 | `Avalonia 12.1.3` + `Skia` | 60 FPS 矢量曲线、圆形仪表与自绘控件 |
| MVVM | `CommunityToolkit.Mvvm 8.4.2` | 源生成绑定与命令调度 |
| 历史存储 | `Microsoft.Data.Sqlite 10.0.11` | 本地有界长期传感器历史与告警事件持久化 |
| 测试套件 | `xUnit 2.9.3`（399 项自动化测试 + 84 项实机 UI 布局门禁） | 核心逻辑与全分辨率/双语排版回归防护 |

---

## 🛠️ 源码构建与调试

### 前置条件

- **.NET 10 SDK**（仓库 `global.json` 锁定版本，如使用仓库内置工具链可直接调用 `.tooling\dotnet\dotnet.exe`）
- **Windows 10 1809+ 或 Windows 11 x64**
- （可选）**Inno Setup 6**：仅在打包 `.exe` 安装向导时需要

### 常用命令（PowerShell）

```powershell
# 1. 恢复依赖、Release 构建并运行全量 399 项单元测试
dotnet restore HardwareDashboard.sln --configfile NuGet.config
dotnet build HardwareDashboard.sln -c Release --no-restore
dotnet test HardwareDashboard.sln -c Release --no-build

# 2. 启动桌面主程序（含本机只读采集）
dotnet run --project src/HardwareDashboard.UI/HardwareDashboard.UI.csproj -c Release

# 3. 运行完整发布门禁（含格式化、测试与多分辨率 UI 截图回归检查）
.\scripts\verify.ps1 -Configuration Release

# 4. 打包便携版 ZIP 与 Windows 安装向导 EXE（输出至 outputs/）
.\scripts\build-portable.ps1
.\scripts\build-installer.ps1
```

<details>
<summary>⌨️ <b>Agent 独立 CLI 调试命令（JSON / NDJSON / 命名管道）</b></summary>

```powershell
# 输出单次本机只读 JSON 快照
dotnet run --project src/HardwareDashboard.Agent/HardwareDashboard.Agent.csproj -- --local --once --interval-ms 1000

# 持续输出每秒一条 NDJSON 流（确定性模拟模式）
dotnet run --project src/HardwareDashboard.Agent/HardwareDashboard.Agent.csproj -- --stream --interval-ms 1000

# 启动当前用户本地命名管道服务端
dotnet run --project src/HardwareDashboard.Agent/HardwareDashboard.Agent.csproj -- --local --pipe TuringInsight.Agent.v1 --interval-ms 1000
```

</details>

---

## 🗺️ 里程碑与平台路线

- [x] **M0**：分层架构契约、只读安全不变量与自动化门禁
- [x] **M1**：确定性模拟器、八大功能页与故障/休眠唤醒恢复基线
- [x] **M2**：Windows 无提权真实只读遥测（RAPL / PDH / DXGI / WMI / NVML / NvAPI / LHM / SMART）
- [x] **M3**：本地命名管道受保护 Agent 宿主与故障无缝降级
- [ ] **M4**：白名单设备只读验证与跨平台（Linux `hwmon/libsensors`、macOS `IOKit`）只读适配

> 完整产品规划与架构决策记录请查阅：[ADR-0001 分层架构](docs/adr/0001-layered-agent-architecture.md) · [产品技术规格 v1.3.3](docs/product-specification-v1.3.3.md) · [游戏 HUD 技术方案](docs/gaming-overlay-plan-v0.1.md) · [开发指南](docs/development.md)

---

## 🤝 参与贡献与安全披露

- 提交 Pull Request 需遵循 DCO sign-off 规范，详见 [CONTRIBUTING.md](CONTRIBUTING.md)。
- 涉及硬件权限、驱动接口、EC/SMBus、风扇或功耗写入的任何提案必须先提交设计与安全评审。
- 如发现安全漏洞，请勿公开利用细节，请按照 [SECURITY.md](SECURITY.md) 指引私密报告。

---

## 📄 开源许可证

**图灵洞见（TuringInsight）** 基于 [**GNU General Public License v3.0 or later (GPL-3.0-or-later)**](LICENSE) 开源发布。  
仓库内包含的第三方组件与字体保留各自兼容许可证及版权声明，详见 [NOTICE](NOTICE) 与 [THIRD_PARTY.md](THIRD_PARTY.md)。

<div align="center">
  <br />
  <sub>如果图灵洞见对你有帮助，欢迎点亮右上角 ⭐ <b>Star</b> 支持项目持续演进！</sub>
</div>
