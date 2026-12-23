<div align="center">

<img src="docs/images/logo.png" alt="TuringInsight Logo" width="88" height="88" />

# 图灵洞见 · TuringInsight

面向 **Windows 10 / 11** 与 **Linux（x64 / arm64）** 的硬件监控、性能分析与分层安全风扇控制桌面工具。

[![Release](https://img.shields.io/github/v/release/FelixSolomonLiu/TuringInsight?style=flat-square&color=00D9FF&labelColor=0A151B)](https://github.com/FelixSolomonLiu/TuringInsight/releases/latest)
[![Platform](https://img.shields.io/badge/Platform-Win%2010%2F11%20%7C%20Linux%20x64%2Farm64-0078D4?style=flat-square&labelColor=0A151B)](https://github.com/FelixSolomonLiu/TuringInsight/releases/latest)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square&labelColor=0A151B)](https://dotnet.microsoft.com/)
[![Tests](https://img.shields.io/badge/Tests-496%20Passed-45E6A8?style=flat-square&labelColor=0A151B)](#-源码构建)
[![License](https://img.shields.io/badge/License-GPL--3.0--or--later-FFB020?style=flat-square&labelColor=0A151B)](LICENSE)

<br />

<img src="docs/images/turinginsight-showcase.gif" alt="TuringInsight 默认主题实机演示" width="960" />

<sub>实机运行录屏（默认主题）：系统总览 → 性能深剖（CPU / GPU / 磁盘网络）→ 散热监控 → 硬件清单 → 传感器目录 → 采集诊断 → 历史与告警</sub>

</div>

---

## 核心功能

- **实时硬件监控**：覆盖 CPU（总体/分核负载、频率、RAPL 功耗）、GPU（四引擎、显存、热点温度、电压、功耗、风扇）、内存、物理磁盘（读写、延迟、队列、温度、TBW、健康度）与网络吞吐。
- **诚实遥测、本地隐私**：硬件未暴露或无权限读取的指标直接显示 `--`，绝不伪造数值；历史数据与配置全部保存在本地用户目录，无遥测上报、无广告、无后台联网。
- **三种轻量化形态**：
  - **主工作台**：总览、性能深剖、散热监控、硬件信息、传感器目录、采集诊断、30 天 SQLite 历史与告警、设置（含环境检测与关于页）。
  - **边缘快捷总览浮窗**（`Ctrl + Shift + Space`）：屏幕边缘悬停呼出，支持拖拽调宽并记忆、功耗胶囊、可折叠趋势图以及 CPU/GPU/内存/磁盘/网络原地排行。
  - **任务栏快览 & 无侵入游戏 HUD**（`Ctrl + Shift + O`）：托盘右键弹出紧凑快览（含网络与快捷控制）；游戏 HUD 不注入进程、不读取游戏内存。
- **分层跨硬件风扇控制**：按本机真实硬件能力自动分级，支持多通道并发接管、0 RPM 显卡唤醒验证、慢速大扇验证、机器指纹绑定配置及一键导出兼容报告。

---

## 下载与安装（`v1.3.3-r199`）

前往 [**Releases 页面**](https://github.com/FelixSolomonLiu/TuringInsight/releases/latest) 或直接下载对应平台安装包：

| 系统 / 架构 | 类型 | 下载 | 校验 |
| :--- | :--- | :--- | :--- |
| **Windows 10 / 11 (x64)** | 安装向导（推荐） | [TuringInsight-1.3.3-win-x64-setup-r199.exe](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r199/TuringInsight-1.3.3-win-x64-setup-r199.exe) | [SHA-256](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r199/TuringInsight-1.3.3-win-x64-setup-r199-SHA256SUMS.txt) |
| **Windows 10 / 11 (x64)** | 绿色便携版 | [TuringInsight-1.3.3-win-x64-portable-r199.zip](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r199/TuringInsight-1.3.3-win-x64-portable-r199.zip) | [SHA-256](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r199/TuringInsight-1.3.3-win-x64-portable-r199-SHA256SUMS.txt) |
| **Linux x64** | `.deb`（Ubuntu/Debian） | [turing-insight_1.3.3-199_amd64.deb](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r199/turing-insight_1.3.3-199_amd64.deb) | [SHA-256](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r199/TuringInsight-linux-x64-SHA256SUMS.txt) |
| **Linux x64** | 通用 `.tar.gz` | [TuringInsight-1.3.3-linux-x64-r199.tar.gz](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r199/TuringInsight-1.3.3-linux-x64-r199.tar.gz) | — |
| **Linux arm64** | `.deb`（Ubuntu/Debian） | [turing-insight_1.3.3-199_arm64.deb](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r199/turing-insight_1.3.3-199_arm64.deb) | [SHA-256](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r199/TuringInsight-linux-arm64-SHA256SUMS.txt) |
| **Linux arm64** | 通用 `.tar.gz` | [TuringInsight-1.3.3-linux-arm64-r199.tar.gz](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r199/TuringInsight-1.3.3-linux-arm64-r199.tar.gz) | — |

---

## 快捷键

| 快捷键 / 操作 | 功能 |
| :--- | :--- |
| `Ctrl + Shift + Space` | 呼出 / 收起边缘快捷总览浮窗 |
| `Ctrl + Shift + O` | 开关游戏性能 HUD |
| `Ctrl + 1` ~ `Ctrl + 8` | 切换主界面 8 个页面 |
| 托盘左键 / 右键 | 左键打开主界面 · 右键打开任务栏快览 |

---

## 分层风扇控制说明

不同电脑的风扇接口差异很大（台式主板 SuperIO、独显 NVAPI/ADL2、笔记本私有 EC/WMI）。程序会自动识别当前机器并按以下三级呈现：

| 等级 | 支持方式 | 覆盖范围 |
| :--- | :--- | :--- |
| **PWM / 曲线** | 固定占空比 + 4 节点温控曲线 + 安全验证 | Windows：`NVAPI`、`AMD ADL2`、`LHM SuperIO` · Linux：`hwmon`（`pkexec`） |
| **档位模式** | `安静 / 均衡 / 性能` 切换与恢复 | Windows：`powercfg`、联想 Legion GameZone WMI · Linux：ACPI `platform_profile` |
| **只读监控** | 实时显示温度/转速 + 原因诊断 | 固件锁死写接口或未验证机型；可点击**导出兼容报告**协助补充适配 |

> 所有写入操作运行在独立监护进程内，具备看门狗、8 秒心跳超时、高温保护及退出/崩溃自动恢复固件默认机制；绝不盲写未验证的 EC 寄存器。

---

## 源码构建

依赖 **.NET 10 SDK**（可选 Inno Setup 6 用于 Windows 安装包、`dpkg-deb` 用于 Linux `.deb`）：

```powershell
# Windows: 构建与测试
dotnet restore HardwareDashboard.sln --configfile NuGet.config
dotnet build HardwareDashboard.sln -c Release --no-restore
dotnet test HardwareDashboard.sln -c Release --no-build

# 生成便携版 ZIP 与安装向导 EXE
.\scripts\build-portable.ps1
.\scripts\build-installer.ps1
```

```bash
# Linux: 自包含打包（.tar.gz / .deb）
chmod +x scripts/build-linux-packages.sh
./scripts/build-linux-packages.sh linux-x64   # 或 linux-arm64
```

---

## 常见问题

<details>
<summary><b>为什么某几项温度或转速显示 <code>--</code>？</b></summary>
因为驱动或固件未向当前权限暴露该传感器，程序不会填假数值。可在《采集与诊断中心》查看具体原因。
</details>

<details>
<summary><b>为什么这台电脑不能拖风扇百分比滑块，只能切档位？</b></summary>
部分笔记本/品牌机在 EC/BIOS 中锁死了直接 PWM 写入。程序会自动降级为档位模式或只读监控，点击风扇页「导出兼容报告」即可获取脱敏诊断信息用于适配。
</details>

<details>
<summary><b>游戏 HUD 看不到帧率（FPS）怎么办？</b></summary>
在《设置 → 游戏 HUD》点击一次授权，将当前账号加入 <code>Performance Log Users</code> 组并注销重新登录即可（无注入、不装驱动）。
</details>

---

## 许可证

以 [GPL-3.0-or-later](LICENSE) 开源发布。贡献规范见 [CONTRIBUTING.md](CONTRIBUTING.md)，安全披露见 [SECURITY.md](SECURITY.md)，第三方声明见 [NOTICE](NOTICE) 与 [THIRD_PARTY.md](THIRD_PARTY.md)。
