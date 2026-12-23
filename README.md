<div align="center">

<img src="docs/images/logo.png" alt="TuringInsight" width="80" height="80" />

# 图灵洞见 · TuringInsight

**跨平台、零遥测、本地优先的硬件监控与安全风扇控制工具**

[![Release](https://img.shields.io/github/v/release/FelixSolomonLiu/TuringInsight?style=flat-square&label=Release&color=00D9FF&labelColor=0A151B)](https://github.com/FelixSolomonLiu/TuringInsight/releases/latest)
[![Platforms](https://img.shields.io/badge/Windows%2010%2F11%20%7C%20Linux%20x64%2Farm64-0078D4?style=flat-square&labelColor=0A151B)](#-下载)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?style=flat-square&labelColor=0A151B)](https://dotnet.microsoft.com/)
[![License](https://img.shields.io/badge/GPL--3.0--or--later-FFB020?style=flat-square&labelColor=0A151B)](LICENSE)

[下载](#-下载) · [特性对比](#-工作模式与权限) · [工作原理](#-工作原理) · [快捷键](#-快捷键) · [构建](#-从源码构建) · [FAQ](#-常见问题)

</div>

<br />

<p align="center">
  <img src="docs/images/turinginsight-showcase.gif" alt="TuringInsight 1.3.3+r199 默认主题实机演示" width="960" />
</p>
<p align="center">
  <sub>Windows 11 23H2 实机录屏（<code>1.3.3+r199</code> 默认主题）· Intel Core i5-10400F · GTX 1660 SUPER · Gigabyte H470M K<br />
  系统总览 → 性能（CPU / GPU / 磁盘网络）→ 散热监控 → 硬件信息 → 传感器目录 → 采集诊断 → SQLite 历史与告警</sub>
</p>

---

## 为什么做这个工具

大多数硬件监控工具要么界面割裂、广告和提权弹窗繁杂，要么在驱动/固件未暴露数据时填入假的 `0`。TuringInsight 追求三件事：

- **只看真实数据**：硬件未暴露或当前权限读不到的传感器直接标注 `--`，并在诊断页说明原因。
- **监控归监控，控制归控制**：日常采样保持纯只读、零管理员弹窗；风扇调节单独隔离在受看门狗保护的子进程会话内，换电脑自动按硬件能力分级降级。
- **全本地、零上报**：30 天 SQLite 历史、告警规则、传感器别名与配置备份都保存在本机用户目录，不包含任何遥测上报、账号体系或云端依赖。

---

## 下载

最新版本：[**`v1.3.3-r199`**](https://github.com/FelixSolomonLiu/TuringInsight/releases/tag/v1.3.3-r199)（全部发行包均附带 SHA-256 校验文件，免装 .NET 运行时）。

| Windows 10 / 11 (x64) | Linux x64 | Linux arm64 |
| :--- | :--- | :--- |
| [安装向导 (.exe · 157.7 MB)](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r199/TuringInsight-1.3.3-win-x64-setup-r199.exe) | [Debian / Ubuntu (.deb · 65.0 MB)](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r199/turing-insight_1.3.3-199_amd64.deb) | [Debian / Ubuntu (.deb · 62.3 MB)](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r199/turing-insight_1.3.3-199_arm64.deb) |
| [绿色便携版 (.zip · 220.0 MB)](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r199/TuringInsight-1.3.3-win-x64-portable-r199.zip) | [通用自包含 (.tar.gz · 81.3 MB)](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r199/TuringInsight-1.3.3-linux-x64-r199.tar.gz) | [通用自包含 (.tar.gz · 78.8 MB)](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r199/TuringInsight-1.3.3-linux-arm64-r199.tar.gz) |
| [Setup SHA-256](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r199/TuringInsight-1.3.3-win-x64-setup-r199-SHA256SUMS.txt) · [ZIP SHA-256](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r199/TuringInsight-1.3.3-win-x64-portable-r199-SHA256SUMS.txt) | [x64 SHA-256](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r199/TuringInsight-linux-x64-SHA256SUMS.txt) | [arm64 SHA-256](https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r199/TuringInsight-linux-arm64-SHA256SUMS.txt) |

**Linux 安装提示**

```bash
# Ubuntu / Debian
sudo apt install ./turing-insight_1.3.3-199_amd64.deb

# Wayland 桌面建议为系统快捷键绑定浮窗呼出：
/usr/bin/turing-insight --toggle-quick-overview
```

---

## 工作模式与权限

不同硬件平台暴露的传感器和风扇控制接口差异很大，TuringInsight 会在启动时自动探测并切换对应能力：

| 能力 | 默认监控 | 档位模式（Tier B） | PWM / 温控曲线（Tier A） | 游戏 HUD |
| :--- | :---: | :---: | :---: | :---: |
| 温度 / 负载 / 频率 / 功耗 / 磁盘 / 网络 | ✓ | ✓ | ✓ | ✓（FPS / 1% Low） |
| 30 天 SQLite 历史与防抖告警 | ✓ | ✓ | ✓ | — |
| 硬件切换：`安静 / 均衡 / 性能` | — | ✓ | ✓ | — |
| 自定义固定占空比 / 4 节点曲线 | — | — | ✓ | — |
| 需要管理员 / `pkexec` 提权 | 否 | 视接口 | 是 | 仅一次性加入 ETW 组 |
| 退出 / 崩溃自动恢复默认 | — | ✓ | ✓（独立看门狗） | 不注入进程 |

- **PWM 通道**：Windows 支持 `NVAPI`（含 `0 RPM` 停转唤醒）、`AMD ADL2`、`LHM SuperIO`（`SlowRamp` 校验）；Linux 支持 `/sys/class/hwmon/*/pwm*`。
- **档位降级**：硬件锁死 PWM 时自动提供 Windows `powercfg`、联想 Legion GameZone WMI 或 Linux ACPI `platform_profile`。
- **未知机型诊断**：点击风扇页「导出兼容报告」可生成脱敏 JSON（不含用户名、序列号、MAC/IP），便于定位并补充新机型适配。

---

## 三种桌面形态

| 形态 | 触发方式 | 定位 |
| :--- | :--- | :--- |
| **主工作台** | 点击托盘左键 / 双击启动 | 总览、性能深剖（CPU/GPU/内存/存储网络）、散热与风扇控制、12 类硬件清单、传感器目录、采集诊断、历史告警、设置与环境自检 |
| **边缘快捷总览** | `Ctrl + Shift + Space` 或屏幕边缘悬停 | 可拖拽调宽并记忆（`440–1080px`）、顶部实时功耗与累计耗电胶囊、可折叠趋势图、点击卡片原地切换 CPU/GPU/内存/磁盘/网络排行 |
| **任务栏快览 & 游戏 HUD** | 右键托盘 / `Ctrl + Shift + O` | 紧凑状态卡片（含磁盘 I/O 与网络）和零注入透明 FPS / 帧时间悬浮条 |

---

## 工作原理

```text
TuringInsight.UI (Avalonia 12)   ──┐
TuringInsight.Overlay (游戏 HUD) ──┼── HardwareDashboard.Contracts (版本化 DTO)
                                   │        │
                                   └── HardwareDashboard.Application (采样编排 / SQLite / 告警 / 分层风扇路由)
                                            ├── Windows: PDH · WMI · DXGI · NVML · NVAPI · ADL2 · RAPL · 只读 LHM
                                            ├── Linux:   hwmon · RAPL · DRM · NVML · /proc/diskstats · platform_profile
                                            └── TuringInsight.Agent (独立 IPC 采集宿主 + 风扇看门狗守护进程)
```

1. **进程解耦**：Agent 异常断开或系统休眠唤醒后自动重连，期间由进程内只读采样保底。
2. **防误用保护**：风扇编辑曲线按 `厂商 + 型号 + 主板 + BIOS` 硬件指纹隔离保存，跨机绝不误套旧曲线；接管期间检测 `FanControl` / `MSIAfterburner` / `SIV` 冲突，8 秒心跳中断即自动恢复固件默认。
3. **隐私边界**：导出配置单、诊断报告、备份与兼容报告均剥离主机名、用户名、序列号、MAC 与 IP。

---

## 快捷键

| 快捷键 | 操作 |
| :--- | :--- |
| `Ctrl + Shift + Space` | 呼出 / 收起边缘快捷总览浮窗 |
| `Ctrl + Shift + O` | 切换游戏性能 HUD 显隐 |
| `Ctrl + 1` ~ `Ctrl + 8` | 切换主界面 8 个页面 |
| 托盘左键 / 右键 | 左键打开主界面 · 右键弹出任务栏快览 |

---

## 常见问题

<details>
<summary><b>为什么某几项温度或风扇转速显示 <code>--</code>？</b></summary>
部分主板 EC 或笔记本未向普通用户/当前驱动暴露对应传感器。程序遵守“只读不伪造”原则，直接在《采集与诊断中心》列出原因，可在《设置 → 环境与依赖》检查可选组件。
</details>

<details>
<summary><b>为什么换了一台电脑后只能切「安静 / 均衡 / 性能」，不能拉百分比？</b></summary>
不同品牌电脑的 EC 开放程度不同，部分轻薄本或品牌机锁死了直接 PWM 写入。程序会自动降级到档位模式或只读诊断；点击风扇页「导出兼容报告」即可获取脱敏信息用于后续适配。
</details>

<details>
<summary><b>游戏 HUD 不显示 FPS 怎么办？</b></summary>
在《设置 → 游戏 HUD》点击一次授权，将当前账号加入 <code>Performance Log Users</code> 组并注销重新登录即可生效（使用 PresentMon 2.6.0 ETW 只读采集，不注入游戏）。
</details>

<details>
<summary><b>怎么迁移配置和告警规则到另一台电脑？</b></summary>
在《设置 → 常规与桌面》导出脱敏 JSON 备份即可在新机器还原语言、收藏、别名与告警规则；风扇曲线因绑定机器硬件指纹，换机后需重新验证。
</details>

---

## 从源码构建

需要 **.NET 10 SDK**（可选 Inno Setup 6 生成 Windows 安装向导、`dpkg-deb` 生成 Linux `.deb`）：

```powershell
# Windows: 构建与全部 496 项自动化测试
dotnet restore HardwareDashboard.sln --configfile NuGet.config
dotnet build HardwareDashboard.sln -c Release --no-restore
dotnet test HardwareDashboard.sln -c Release --no-build

# 生成便携版 ZIP 与安装向导 EXE（输出至 outputs/）
.\scripts\build-portable.ps1
.\scripts\build-installer.ps1
```

```bash
# Linux: 构建自包含 .tar.gz 与 .deb（装有 appimagetool 时一并生成 .AppImage）
chmod +x scripts/build-linux-packages.sh
./scripts/build-linux-packages.sh linux-x64    # 或 linux-arm64
```

<details>
<summary><b>Agent 独立命令行模式</b></summary>

```powershell
dotnet run --project src/HardwareDashboard.Agent/HardwareDashboard.Agent.csproj -- --local --once --interval-ms 1000
dotnet run --project src/HardwareDashboard.Agent/HardwareDashboard.Agent.csproj -- --fan-probe
```

</details>

---

## 参与贡献与许可

- 欢迎提交 Issue / PR，贡献请遵循 DCO sign-off（[CONTRIBUTING.md](CONTRIBUTING.md)）；安全问题请通过 [SECURITY.md](SECURITY.md) 私密披露。
- 本项目以 [**GPL-3.0-or-later**](LICENSE) 开源发布，第三方组件及字体声明见 [NOTICE](NOTICE) 与 [THIRD_PARTY.md](THIRD_PARTY.md)。
