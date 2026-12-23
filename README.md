<div align="center">

<img src="docs/images/logo.png" alt="TuringInsight Logo" width="96" height="96" />

[SVG 矢量 Logo 与品牌资源](docs/brand-logo.md)

# 图灵洞见 · TuringInsight

**面向 Windows 10 / 11 & Linux x64 的硬件遥测、性能洞察与可选风扇控制工作台**

[![GitHub Release](https://img.shields.io/github/v/release/FelixSolomonLiu/TuringInsight?style=for-the-badge&logo=github&color=00D9FF&labelColor=0A151B)](https://github.com/FelixSolomonLiu/TuringInsight/releases/latest)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20%7C%20Linux%20x64-0078D4?style=for-the-badge&logo=windows&labelColor=0A151B)](https://github.com/FelixSolomonLiu/TuringInsight/releases/latest)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?style=for-the-badge&logo=dotnet&labelColor=0A151B)](https://dotnet.microsoft.com/)
[![Avalonia](https://img.shields.io/badge/Avalonia-12.1.3-8B44AC?style=for-the-badge&labelColor=0A151B)](https://avaloniaui.net/)
[![Tests](https://img.shields.io/badge/Tests-470%20Passed-45E6A8?style=for-the-badge&labelColor=0A151B)](#-%E6%BA%90%E7%A0%81%E6%9E%84%E5%BB%BA%E4%B8%8E%E8%87%AA%E5%8A%A8%E5%8C%96%E9%AA%8C%E8%AF%81)
[![License](https://img.shields.io/badge/License-GPL--3.0--or--later-FFB020?style=for-the-badge&labelColor=0A151B)](LICENSE)

<p>
  <a href="#-%E4%B8%8B%E8%BD%BD%E4%B8%8E%E5%BF%AB%E9%80%9F%E4%B8%8A%E6%89%8B">立即下载</a> •
  <a href="#-%E5%AE%9E%E6%9C%BA%E7%95%8C%E9%9D%A2%E5%85%A8%E6%99%AF%E5%B1%95%E7%A4%BA">实机截图</a> •
  <a href="#-%E5%85%AB%E5%A4%A7%E5%8A%9F%E8%83%BD%E9%A1%B5%E4%B8%8E%E4%B8%89%E7%A7%8D%E6%A1%8C%E9%9D%A2%E5%BD%A2%E6%80%81%E8%AF%A6%E8%A7%A3">功能详解</a> •
  <a href="#-%E5%BA%95%E5%B1%82%E5%8F%AA%E8%AF%BB%E6%8E%A2%E9%92%88%E4%B8%8E%E6%95%B0%E6%8D%AE%E9%80%9A%E9%81%93">数据通道</a> •
  <a href="#-%E5%8F%AA%E8%AF%BB%E5%AE%89%E5%85%A8%E4%B8%8E%E8%AF%9A%E5%AE%9E%E9%81%A5%E6%B5%8B%E5%93%B2%E5%AD%A6">安全原则</a> •
  <a href="#-%E5%88%86%E5%B1%82%E6%9E%B6%E6%9E%84%E4%B8%8E%E6%8A%80%E6%9C%AF%E6%A0%88">架构设计</a> •
  <a href="#-%E5%B8%B8%E8%A7%81%E9%97%AE%E9%A2%98-faq">FAQ</a>
</p>

<br />

<img src="docs/images/turinginsight-showcase.gif" alt="TuringInsight 实机运行态多页面演示" width="960" />

<sub>▲ 本机真实硬件运行态实拍（Windows 11 · Intel Core i5-10400F · NVIDIA GeForce GTX 1660 SUPER · NVMe SSD + SATA HDD）：系统总览 → 性能深剖（CPU / GPU / 磁盘 I/O）→ 散热监控 → 硬件清单 → 传感器目录 → 采集诊断 → SQLite 长期历史与告警</sub>

</div>

---

## ✨ 项目简介与核心定位

**图灵洞见（TuringInsight）** 是一款为现代 Windows 桌面与游戏玩家打造的专业级硬件遥测工作台，致力于解决传统硬件工具**“界面割裂、广告/提权泛滥、传感器缺失时乱填假数值”**的痛点：

- **一眼看全**：在一个统一的高对比暗色界面中，实时掌握 CPU、GPU、内存、各物理磁盘、网络吞吐、全机热区、功耗与真实风扇转速。
- **随叫随到**：除了完整工作台，还提供**屏幕边缘快捷总览浮窗（`Ctrl+Shift+Space`）**、**系统托盘任务栏快览卡片**以及**零注入游戏性能 HUD（`Ctrl+Shift+O`）**。
- **默认只读、按通道验证**：日常采集保持只读；r163 的可选风扇控制需要明确启用、实测调速与固件恢复。驱动或硬件未提供的数据显示 `--`，真实停转反馈保留 `0 RPM`。详见 [r163 控制边界](docs/fan-control-r163.md)。
- **全本地持久与零隐私采集**：30 天有界 SQLite 长期历史、自定义多级迟滞告警与设置快照均保存在本机当前用户目录，绝不收集用户名、主机名、硬件序列号、MAC 地址或 IP 地址，无任何后台联网请求。

---

## 📸 实机界面全景展示

<table>
  <tr>
    <td width="50%" align="center">
      <strong>① 系统总览 · Overview</strong><br />
      <sub>CPU/GPU/内存/磁盘环形仪表 · 实时多线趋势 · 系统焦点健康</sub><br /><br />
      <img src="docs/images/overview.png" alt="系统总览实机截图" />
    </td>
    <td width="50%" align="center">
      <strong>② 性能深剖（CPU）· Performance</strong><br />
      <sub>12 线程独立负载与频率矩阵 · RAPL/PP0 功耗 · P95 会话统计</sub><br /><br />
      <img src="docs/images/performance.png" alt="性能CPU实机截图" />
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <strong>③ 性能深剖（GPU）· Graphics & VRAM</strong><br />
      <sub>WDDM 3D/Copy/Decode/Encode 四引擎 · NvAPI 核心电压与热点</sub><br /><br />
      <img src="docs/images/performance-gpu.png" alt="性能GPU实机截图" />
    </td>
    <td width="50%" align="center">
      <strong>④ 性能深剖（存储与网络）· Disk & I/O</strong><br />
      <sub>分盘独立负载/温度/TBW/寿命/通电时长 · 队列深度与双线收发趋势</sub><br /><br />
      <img src="docs/images/performance-io.png" alt="性能存储网络实机截图" />
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <strong>⑤ 散热监控 · Thermal</strong><br />
      <sub>全机真实热区余量（Headroom）· NvAPI 风扇 RPM/Duty · 温度趋势</sub><br /><br />
      <img src="docs/images/thermal.png" alt="散热监控实机截图" />
    </td>
    <td width="50%" align="center">
      <strong>⑥ 硬件信息 · Hardware Inventory</strong><br />
      <sub>12 大类本机只读设备目录 · 处理器架构缓存 · 一键复制脱敏配置单</sub><br /><br />
      <img src="docs/images/hardware.png" alt="硬件信息实机截图" />
    </td>
  </tr>
</table>

<details>
<summary>📂 <b>点击展开更多实机页面截图：实时传感器目录 / 采集诊断中心 / SQLite 历史告警 / 快捷总览浮窗 / 任务栏快览</b></summary>
<br />
<table>
  <tr>
    <td width="50%" align="center">
      <strong>⑦ 实时传感器目录与透视 · Sensors</strong><br />
      <sub>支持类型/设备/来源/质量多维过滤 · 自定义别名 · 单传感器火花线统计</sub><br /><br />
      <img src="docs/images/sensors.png" alt="传感器目录实机截图" />
    </td>
    <td width="50%" align="center">
      <strong>⑧ 采集与诊断中心 · Diagnostics</strong><br />
      <sub>9 大 Provider 健康矩阵 · 同刻对照采样校验 · 脱敏诊断报告导出</sub><br /><br />
      <img src="docs/images/capabilities.png" alt="采集诊断实机截图" />
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <strong>⑨ SQLite 长期历史与告警 · History & Alerts</strong><br />
      <sub>1小时/24小时/7天/30天缩放回溯 · 持久化告警事件 · 持续秒数+恢复迟滞规则</sub><br /><br />
      <img src="docs/images/history-alerts.png" alt="历史与告警实机截图" />
    </td>
    <td width="50%" align="center">
      <strong>⑩ 边缘快捷总览浮窗 & 任务栏快览</strong><br />
      <sub><code>Ctrl+Shift+Space</code> 屏幕边缘秒开 + 托盘左键任务栏快览卡片</sub><br /><br />
      <img src="docs/images/quick-overview.png" alt="边缘快捷总览实机截图" width="320" />
      <img src="docs/images/taskbar-overview.png" alt="任务栏实时概览实机截图" width="230" />
    </td>
  </tr>
</table>
</details>

---

## 🧩 八大功能页与三种桌面形态详解

### 主工作台 8 大功能页面

1. **系统总览 (`Overview`)**
   - 顶部四联子系统卡片：实时显示 CPU（利用率/频率/RAPL 功耗/核心负载）、GPU（负载/核心温度/频率/功耗/专用显存/风扇 RPM）、内存（占用率/已用总量/已提交/缓存/速率）、物理磁盘（活动率/读写速率/响应延迟/队列深度/温度）。
   - 中部交互式实时负载曲线：支持 **1 分钟 / 5 分钟 / 10 分钟 / 30 分钟** 窗口切换与鼠标悬停十字准线精读；图例胶囊（`CPU / GPU / 内存 / 磁盘`）支持**单击开关曲线、双击仅看单条**；右侧**系统焦点与健康**自动高亮系统盘剩余空间告急、整机最高热源余量、整机实测功耗及关注传感器。
   - CPU 副指标与风扇读数已全局统一为**总体 CPU 利用率**（与圆环同源一致）；未单独标记 `CPU_FAN` 的主板回退转速会同时渲染粉色真实转速条与读数。
   - 底部常驻系统规模状态条：实时展示进程/线程/句柄规模、活动网卡链路速率、传感器健康计数、采集模式与内核/会话运行时间。
2. **性能深剖 (`Performance`)**
   - 顶部四等分交互式子系统选项卡，点击切换 **CPU 深度**（全核心/线程负载与频率矩阵、RAPL Package/PP0 功耗、Windows 调度规模）、**GPU 引擎与显存**（WDDM 3D/Copy/Decode/Encode 四引擎趋势、热点温度、NvAPI 核心电压 `0.769 V`、PCIe 总线与显存控制器负载）、**内存结构**（物理占用、虚拟提交内存、内核分页/非分页池、DIMM 模组规格）、**磁盘延迟与网络**（各物理盘 NVMe/HDD 分盘读写速率、SMART 温度、健康寿命百分比、TBW 累计写入、通电小时数与启停次数）。
   - 底部固定输出本窗口 `Min / Avg / P95 / Max` 统计总表，方便压测对比。
3. **散热监控 (`Thermal`)**
   - 按实测热源自动网格化展示各部件当前温度、参考/临界线与**热安全余量（Headroom）**，并单独诚实列出当前固件或权限下未暴露的温区。
   - 右侧**全部真实风扇通道**区分 GPU 驱动实际报告的风扇 RPM/占空比（Duty %）与主板通道；新增**风扇控制**子页，提供通道探测、短时验证、固定输出、温控曲线与恢复固件自动；未通过验证的通道保持只读。
4. **硬件信息 (`Hardware`)**
   - 覆盖处理器、主板、内存、显卡、显示器、磁盘、声卡、网卡、电池、键盘、鼠标与触控板、蓝牙与 USB 控制器共 **12 类本机设备**，展示核心/线程数、L2/L3 缓存、显存、逻辑分区容量条，并支持**一键复制脱敏配置单**。
5. **实时传感器目录 (`Sensors`)**
   - 汇总全部底层 Provider 上报的 100+ 传感器节点（自动安全剔除可写 Control 节点），支持按**类型（温度/负载/风扇/功耗/频率/电压/电流/容量/吞吐率）**、**设备**、**来源**、**仅有效值 / 仅异常 / 只看收藏**瞬间检索。
   - 点击任意行可在右侧**传感器实时透视**查看本次会话实时火花线、Min/Avg/Max、诊断来源、收藏置顶、设置自定义本机别名，以及一键跳转建立告警或查看长期历史。
6. **采集与诊断中心 (`Capabilities & Diagnostics`)**
   - 透明展示全部只读探针（`runtime-system`、`runtime-gpu`、`runtime-storage`、`runtime-storage-health`、`runtime-processor-clock`、`runtime-memory-modules`、`lhm-runtime` 等）实时健康状态与诊断详情。
   - 提供**预览/导出脱敏诊断报告**、**同刻对照采样导出/导入（用于与 HWiNFO 等工具交叉核验）**及 **SQLite 一致性备份与完整性自愈维护**。
7. **历史与告警 (`History & Alerts`)**
   - 基于本地有界 SQLite 存储提供 **1 小时 / 24 小时 / 7 天 / 30 天**及任意自定义时间段回溯、前后平移与缩放；下方按时间倒序记录全部告警事件与离线快照回放，点击告警行即可定位图表与规则。
   - 右侧**自定义传感器告警**支持对任意传感器配置“高于/低于”方向、警告/严重双阈值、**持续防抖秒数（0–3600s）**、**恢复迟滞**以及一键静音 1 小时。
8. **设置 (`Settings`)**
   - 支持**简体中文 / English** 热切换、**青色科技 / 午夜蓝 / 石墨紫**三套配色主题、采样间隔（0.25s / 0.5s / 1.0s / 2.0s）、数字防抖呈现节奏、托盘驻留策略、当前用户免提权开机自启、配置快照备份导入/恢复安全默认，以及快捷浮窗与游戏 HUD 全套可视化配置。

### 3 种轻量化桌面便携形态

| 形态 | 触发方式 | 核心作用 |
| :--- | :--- | :--- |
| **边缘快捷总览浮窗** | 屏幕边缘极细光缝 / 圆弧页签悬停，或 `Ctrl + Shift + Space` | `640px` 紧凑 `2×2` 卡片（`90px` + `48px` 圆环 + 16 项横条）、统一 `86px` 网络/系统状态、顶部 **`CPU + GPU` 实时功耗与累计耗电胶囊**（支持本次运行 / 今日累计）、可折叠且可拖拽调高（`120~340px`）的趋势图、点击胶囊开关/双击聚焦曲线；点击 `CPU / GPU / 内存 / 磁盘 / 网络` 卡片以**微亮玻璃光框**原地切换 **CPU 进程排行 / 显卡引擎速览 / 内存占用排行（真实图标 + 可选条长比例） / 各物理盘实时状态 / 网卡与可复制 IPv4**（严格只读、双击直达主界面对应页） |
| **任务栏实时概览** | 左键点击系统托盘图标 | 紧凑弹出窗口汇总 CPU/GPU/RAM、最高热源、C 盘余量，并提供 **游戏 HUD / 暂停通知 / 确认告警 / 快捷总览** 一键开关 |
| **无侵入游戏性能 HUD** | 全局热键 `Ctrl + Shift + O` 或检测到前台游戏产生真实帧 2 秒后自动弹出 | 独立透明窗口展示 FPS、1% Low、帧时间、CPU/GPU/RAM 实时数据；**不注入游戏进程、不读取游戏内存**，支持按进程保存独立样式 |

---

开发版可运行 `scripts/build-portable.ps1 -FolderOnly -IncludeReviewEvidence`，直接生成运行文件夹。r163 的风扇能力与实测范围见 [控制说明](docs/fan-control-r163.md)。

## 🔌 底层只读探针与数据通道

| 采集通道 | 底层接口 / 技术 | 读取到的真实数据 | 权限与安全说明 |
| :--- | :--- | :--- | :--- |
| **系统核心资源** | `GetSystemTimes`、`GlobalMemoryStatusEx`、托管网卡计数器、WMI | CPU 总体利用率、物理/提交/分页池内存、活动网卡上下行吞吐、系统运行规模与时间 | 无需管理员权限，无提权请求 |
| **CPU 时钟与功耗** | Windows Processor Utility PDH、原生 Intel RAPL 接口 | 基准/睿频倍比、实时有效频率、Package 功耗与 PP0 核心功耗（W） | 只读能量计数器 |
| **显卡 GPU** | WDDM PDH Engine/Memory、DXGI、NVIDIA `NVML` & `NvAPI` | 3D/Copy/Decode/Encode 分引擎负载、专用/共享显存、核心温度/热点温度、核心电压（V）、功耗与上限、风扇 RPM/占空比 | 仅调用官方只读查询接口，绝不调频或改写风扇 |
| **存储与磁盘健康** | `PhysicalDisk` PDH、WMI `MSFT_PhysicalDisk` / `MSFT_StorageReliabilityCounter` | 分盘活动率、读写速率、响应延迟（ms）、队列深度、SMART 温度、健康寿命、TBW 累计写入、通电小时与启停次数 | 标准只读查询，自动去重虚拟盘 |
| **全机传感器目录** | 内置只读 `LibreHardwareMonitor` / 可选本机 Web 回环 | 12 线程分核负载与频率、主板/供电/散热通道等上百个细粒度传感器 | **严格过滤剔除一切可写 `Control` 节点** |
| **游戏帧率分析** | PresentMon 2.6.0（只读随附命令行工具） | 游戏真实渲染 FPS、1% Low FPS、帧时间（ms） | 用户自主决定是否授权 `Performance Log Users`，不安装服务/驱动 |

---

## 🛡️ 只读安全与诚实遥测哲学

> [!IMPORTANT]
> **监控归监控，控制归控制。** 图灵洞见的设计底线是：决不能为了“好看”或功能列表“满格”，而牺牲系统稳定性或编造虚假传感器数值。

1. **绝不悄悄装驱动 / 注册服务**：既不捆绑安装未签名驱动，也不在系统服务管理器或计划任务中驻留后门进程；软件关闭或随应用卸载即完全释放。
2. **缺失即标 `--`，不填假 0**：例如桌面台式机固件未开放主板风扇或内存条温度传感器时，对应栏位会诚实显示 `--` 或“硬件未暴露”，并在热区栏清晰列出原因。
3. **可审计的脱敏边界**：无论是“复制配置单”、“导出诊断报告”还是“配置备份快照”，均严格过滤用户名、计算机名、主板/硬盘序列号、MAC 地址与 IP 地址。
4. **独立进程容错恢复**：UI 与本地采集 Agent 通过受限命名管道解耦，Agent 异常断线或电脑休眠唤醒后自动限速重连，期间始终由进程内只读采样保底不断流。

---

## 🚀 下载与快速上手

### 1. 选择发行包（Windows 10 1809+ / Windows 11 / Linux x64）

前往 [**GitHub Releases 页面**](https://github.com/FelixSolomonLiu/TuringInsight/releases/latest) 获取最新版本（已发布资产以页面列表为准；主分支最新源码版本为 **`1.3.3+r185`**）：

| 发行版本 | 文件名 / 构建命令 | 适用场景 | 特点 |
| :--- | :--- | :--- | :--- |
| **Windows 安装向导** | `TuringInsight-1.3.3-win-x64-setup-r161.exe` | 推荐 Win10/11 日常使用 | 支持简中/English 安装向导、用户级目录安装、自动创建快捷方式与规范卸载 |
| **绿色免安装便携版** | `TuringInsight-1.3.3-win-x64-portable-r161.zip` | U 盘随身测机 / 极简党 | 自包含全部运行时与工具（`TuringInsight.exe`、`Overlay`、`Agent`、`PresentMon`），解压即用 |
| **Linux 便携包 / `.deb` / `AppImage`** | `scripts/build-linux-packages.sh linux-x64`（CI 自动产出于 `ubuntu-24.04`） | Ubuntu / Debian / Fedora / Arch x64 | 支持 X11（边缘吸附 + 穿透 HUD）与 Wayland（托盘 / `--toggle-quick-overview` 呼出）、`hwmon`/RAPL/DRM/NVML、`diskstats`/`smartctl`、Polkit `pkexec` 安全风扇调速 |

> [!TIP]
> 每个安装包均同步提供 `*-SHA256SUMS.txt` 校验文件，可使用 PowerShell `Get-FileHash` 核验二进制哈希。

### 2. 全局快捷键速查

| 快捷键 / 手势 | 功能说明 |
| :--- | :--- |
| `Ctrl + Shift + Space` | 呼出 / 收起 **边缘快捷总览浮窗**（亦可在屏幕边缘光缝悬停呼出） |
| `Ctrl + Shift + O` | 切换 **游戏性能 HUD** 显隐 |
| 点击最小化 / 托盘图标 | 可在首次最小化时选择“放入系统托盘保持后台曲线监控”；托盘左键打开任务栏快览，双击打开主界面 |

---

## 🏗️ 分层架构与技术栈

### 依赖边界与安全隔离架构

```mermaid
flowchart LR
    UI["HardwareDashboard.UI<br/>(Avalonia 12 主工作台 / 边缘浮窗 / 任务栏快览)"] --> Contracts["HardwareDashboard.Contracts<br/>(版本化 DTO / 命令 / 生命周期事件契约)"]
    Overlay["HardwareDashboard.Overlay<br/>(独立透明游戏 HUD 窗口 / PresentMon 只读)"] --> Contracts
    UI --> App["HardwareDashboard.Application<br/>(SamplingCoordinator / SQLite 历史库 / 告警引擎)"]
    App --> Domain["HardwareDashboard.Domain<br/>(纯领域模型 / 单位体系 / 只读安全不变量)"]
    Agent["HardwareDashboard.Agent<br/>(独立受保护本机采集宿主 · Named Pipe IPC)"] --> App
    App --> Probes["Windows 只读 Provider 集合<br/>(PDH · WMI · DXGI · NVML · NvAPI · RAPL · LHM)"]
```

### 解决方案结构与核心技术选型

```text
HardwareDashboard.sln
├── src/
│   ├── HardwareDashboard.Domain/        # 纯领域模型、传感器单位、质量枚举与只读不变量
│   ├── HardwareDashboard.Contracts/     # UI 与 Agent 间的版本化通信 DTO 与审计契约
│   ├── HardwareDashboard.Application/   # 采样编排、SQLite 持久化、告警状态机与 Provider 抽象
│   ├── HardwareDashboard.Agent/         # 独立本地采集宿主（支持 --once / --stream / --pipe）
│   ├── HardwareDashboard.Overlay/       # 游戏 HUD 与 PresentMon 只读帧时间采集集成
│   └── HardwareDashboard.UI/            # Avalonia 12 桌面 UI、FontAwesome/Icones 矢量图标与自绘控件
├── tests/
│   ├── HardwareDashboard.Domain.Tests/       # 32 项领域模型与单位不变量测试
│   └── HardwareDashboard.Application.Tests/  # 438 项采集、SQLite 历史、Linux 虚拟夹具、排行、功耗积分与 UI 契约测试
├── tools/UiLayoutVerifier/              # Headless Skia 多分辨率双语布局防裁切回归引擎（108 例门禁）
├── packaging/linux/                     # Linux .desktop 入口与 Polkit 风扇安全调速策略
├── installer/                           # Inno Setup 6 多语言安装脚本
└── scripts/                             # 一键门禁、UI 视觉截图回归、Windows 与 Linux 打包脚本
```

| 技术栈 | 版本 | 用途 |
| :--- | :--- | :--- |
| 运行时 | `.NET 10` (`net10.0` / `net10.0-windows10.0.17763.0`) | 跨层核心引擎与 Windows 桌面宿主 |
| UI 渲染 | `Avalonia 12.1.3` + `Skia` + `HarfBuzz` | 高帧率矢量折线图、环形仪表、多 DPI 自适应网格 |
| MVVM 框架 | `CommunityToolkit.Mvvm 8.4.2` | 高性能绑定与命令驱动 |
| 数据存储 | `Microsoft.Data.Sqlite 10.0.12` | 本地有界传感器历史与告警记录（支持 WAL 检查与修复） |
| 质量保障 | `xUnit 2.9.3` + `UiLayoutVerifier` | 470 项自动化单元测试（含 Linux 虚拟 `/proc` & `/sys` 夹具）+ 108 例 Windows/Linux 双平台 Skia 排版门禁 |

---

## 🛠️ 源码构建与自动化验证

### 前置环境
- **.NET 10 SDK**（版本锁定见 [global.json](global.json)，仓库自带工具链或系统全局安装均可）
- **Windows 10 1809+ / Windows 11 x64**，或 **Linux x64（Ubuntu 22.04/24.04、Debian 12+、Fedora 40+、Arch，X11 / Wayland）**
- （可选）**Inno Setup 6**：仅在 Windows 生成安装向导 `.exe` 时需要
- （可选）**`dpkg-deb` / `appimagetool`**：仅在 Linux 生成 `.deb` / `AppImage` 时需要

### 常用构建与检验命令（Windows PowerShell / Linux Bash）

```powershell
# 1. 恢复依赖、Release 构建与运行全部 470 项自动化测试
dotnet restore HardwareDashboard.sln --configfile NuGet.config
dotnet build HardwareDashboard.sln -c Release --no-restore
dotnet test HardwareDashboard.sln -c Release --no-build

# 2. 启动桌面主程序
dotnet run --project src/HardwareDashboard.UI/HardwareDashboard.UI.csproj -c Release

# 3. 执行全量发布校验（代码格式检查 + 全部单元测试 + 108 例多分辨率 UI 截图门禁）
.\scripts\verify.ps1 -Configuration Release

# 4. 构建便携版 ZIP 与 Windows 安装向导 EXE（产出于 outputs/）
.\scripts\build-portable.ps1
.\scripts\build-installer.ps1
```

```bash
# Linux x64 自包含打包（生成 .tar.gz，并在存在 dpkg-deb / appimagetool 时一并构建 .deb / .AppImage）
chmod +x scripts/build-linux-packages.sh
./scripts/build-linux-packages.sh linux-x64

# Wayland 桌面建议为系统快捷键绑定：
/usr/bin/turing-insight --toggle-quick-overview
```

<details>
<summary>⌨️ <b>Agent 独立 CLI 调试命令（JSON / NDJSON / 命名管道）</b></summary>

```powershell
# 单次输出本机只读 JSON 硬件快照
dotnet run --project src/HardwareDashboard.Agent/HardwareDashboard.Agent.csproj -- --local --once --interval-ms 1000

# 持续输出每秒一条 NDJSON 数据流（确定性模拟模式）
dotnet run --project src/HardwareDashboard.Agent/HardwareDashboard.Agent.csproj -- --stream --interval-ms 1000

# 启动当前用户受限命名管道服务端
dotnet run --project src/HardwareDashboard.Agent/HardwareDashboard.Agent.csproj -- --local --pipe TuringInsight.Agent.v1 --interval-ms 1000
```

</details>

---

## ❓ 常见问题 (FAQ)

<details>
<summary><b>1. 为什么某几项温度或风扇转速显示为 <code>--</code> 或“硬件未暴露”？</b></summary>

图灵洞见严格遵守**只读不伪造**原则。在没有内核驱动提权的情况下，部分主板 EC 芯片或特定笔记本（非公开 WMI 接口）会屏蔽普通用户读取 CPU 核心温度或机箱风扇转速。此时软件会坦诚标注 `--` 并在《采集与诊断中心》给出原因，而 GPU（通过 NVML/NvAPI）与硬盘温度/健康度通常均可正常读取。
</details>

<details>
<summary><b>2. 我能否通过图灵洞见调节机箱或显卡风扇转速？</b></summary>

当前发布版本为**严格只读版本**。我们在《散热监控》页仅提供静音/均衡/性能曲线的说明性预览，实际风扇控制权仍安全交由主板 BIOS / 显卡驱动固件负责，确保绝不会因为软件崩溃导致散热停转。
</details>

<details>
<summary><b>3. 游戏 HUD 看不到帧率（FPS）怎么办？</b></summary>

Windows 上非注入方式读取 DX11/DX12/Vulkan 真实游戏帧率需要系统 ETW（PresentMon）权限：只需在《设置 → 游戏 HUD》中点击一次“授权真实帧采集”，将当前账号加入 `Performance Log Users` 组并注销重新登录即可生效，整个过程不安装任何驱动或服务。
</details>

<details>
<summary><b>4. 换电脑或重装系统如何迁移我的配置、传感器别名和告警规则？</b></summary>

在《设置 → 常规与桌面》底部点击**创建配置备份**即可导出一份不含隐私机器标识的 JSON 备份文件；在新环境通过**选择备份文件**即可瞬间还原语言、主题、采样习惯、收藏传感器、自定义别名及所有告警规则。
</details>

---

## 🗺️ 里程碑规划

- [x] **M0**：分层依赖契约、只读安全不变量与自动化门禁体系
- [x] **M1**：确定性模拟器、八大功能页工作台与休眠唤醒恢复基线
- [x] **M2**：Windows 无提权全套真实硬件只读探针（RAPL / PDH / DXGI / WMI / NVML / NvAPI / LHM / SMART）
- [x] **M3**：本地受限命名管道 Agent 宿主、SQLite 30 天有界历史与进程内降级保底
- [x] **M3+**：全局 FontAwesome/Icones 矢量图标系统、游戏 HUD 与桌面双形态浮窗打磨（`v1.3.3-r161`）
- [x] **M3++**：快捷总览深度重构与内存瘦身（`r175`–`r184`）：`90px` 紧凑全横条卡片、`WS_EX_TOOLWINDOW` 边缘吸附与置顶自恢复、可折叠与可拖拽趋势图、点击图例开关/聚焦曲线、顶部 `CPU + GPU` 功耗与耗电胶囊、微亮玻璃选中态切换 **CPU/GPU/内存/磁盘/网络** 原地只读排行与明细、全局 CPU 指标统一为总体负载、`r184` 公共 Win32 Helper 去重、隐患修复、页面惰性刷新与快照裁剪（实机 WS `652.8 → 463.4 MB`、DLL `−1.19 MB`）
- [x] **M4（Win10/11 + Linux 全栈）**：`r185` 完成 Windows 10 `1809–22H2` 兼容加固（`ReleaseId`+`UBR`、旧版 `NVSMI\nvml.dll`、`PerMonitorV2`、DWM 暗色属性 `19/20`）与 Linux `x64` 全功能适配（`hwmon`/`thermal_zone`/RAPL、NVIDIA `libnvidia-ml.so.1` + AMD `amdgpu` + Intel `i915/xe`、`/proc/diskstats` + `nvme`/`drivetemp`/`smartctl`、`/proc/[pid]` 进程排行与 `.desktop` 图标、Unix Domain Socket IPC、Polkit `pkexec` 风扇控制、X11 边缘吸附/穿透 HUD 与 MangoHud CSV 桥接、Wayland 托盘/`--toggle-quick-overview`、Linux 环境自检、双平台 GitHub Actions CI 与 `.tar.gz`/`.deb`/`AppImage` 打包脚本；物理 Linux 桌面与 Win10 1809 实机建议按目标机复核）
- [ ] **M5**：macOS `IOKit` 只读适配与 Linux 实机/发行版专项打磨（`linux-arm64` / `.rpm` / Layer-Shell）

---

## 🤝 参与贡献与安全披露

- 贡献代码请遵循 DCO sign-off 规范，详见 [CONTRIBUTING.md](CONTRIBUTING.md)。
- 任何涉及硬件控制、驱动接口、EC/SMBus 写入的提案须先经设计评审与安全边界审计。
- 发现潜在安全问题请通过私密渠道披露，详见 [SECURITY.md](SECURITY.md)。

---

## 📄 开源许可证

**图灵洞见（TuringInsight）** 以 [**GNU General Public License v3.0 or later (GPL-3.0-or-later)**](LICENSE) 开源发布。  
项目使用的第三方开源库及字体声明与兼容许可证详情请参阅 [NOTICE](NOTICE) 与 [THIRD_PARTY.md](THIRD_PARTY.md)。

<div align="center">
  <br />
  <sub>⭐ 如果图灵洞见对你的日常装机、烤机监控或游戏性能排查有所帮助，欢迎点亮右上角 <b>Star</b> 支持项目！</sub>
</div>
