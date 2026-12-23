<div align="center">

<img src="docs/images/logo.png" alt="TuringInsight Logo" width="96" height="96" />

[SVG 矢量 Logo 与品牌资源](docs/brand-logo.md)

# 图灵洞见 · TuringInsight

**面向 Windows 10 / 11 & Linux（x64 / arm64）的跨平台硬件遥测、7 主题工作台与分层安全风扇控制中心**

[![GitHub Release](https://img.shields.io/github/v/release/FelixSolomonLiu/TuringInsight?style=for-the-badge&logo=github&color=00D9FF&labelColor=0A151B)](https://github.com/FelixSolomonLiu/TuringInsight/releases/latest)
[![Platform](https://img.shields.io/badge/Platform-Win%2010%2F11%20%7C%20Linux%20x64%2Farm64-0078D4?style=for-the-badge&logo=windows&labelColor=0A151B)](https://github.com/FelixSolomonLiu/TuringInsight/releases/latest)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?style=for-the-badge&logo=dotnet&labelColor=0A151B)](https://dotnet.microsoft.com/)
[![Avalonia](https://img.shields.io/badge/Avalonia-12.1.3-8B44AC?style=for-the-badge&labelColor=0A151B)](https://avaloniaui.net/)
[![Tests](https://img.shields.io/badge/Tests-496%20Passed-45E6A8?style=for-the-badge&labelColor=0A151B)](#-%E6%BA%90%E7%A0%81%E6%9E%84%E5%BB%BA%E4%B8%8E%E8%87%AA%E5%8A%A8%E5%8C%96%E9%AA%8C%E8%AF%81)
[![License](https://img.shields.io/badge/License-GPL--3.0--or--later-FFB020?style=for-the-badge&labelColor=0A151B)](LICENSE)

<p>
  <a href="#-%E4%B8%8B%E8%BD%BD%E4%B8%8E%E5%AE%89%E8%A3%85%E5%8C%85">下载安装包</a> •
  <a href="#-7-%E5%A5%97%E4%B8%93%E4%B8%9A%E4%B8%BB%E9%A2%98%E4%B8%8E%E8%A7%86%E8%A7%89%E5%BC%95%E6%93%8E">7 套主题</a> •
  <a href="#-%E5%AE%9E%E6%9C%BA%E4%B8%8E%E5%85%A8%E6%99%AF%E7%95%8C%E9%9D%A2%E5%B1%95%E7%A4%BA">界面展示</a> •
  <a href="#-%E8%B7%A8%E7%A1%AC%E4%BB%B6%E5%88%86%E5%B1%82%E9%A3%8E%E6%89%87%E6%8E%A7%E5%88%B6">风扇控制</a> •
  <a href="#-%E5%85%AB%E5%A4%A7%E5%8A%9F%E8%83%BD%E9%A1%B5%E4%B8%8E%E4%B8%89%E7%A7%8D%E6%A1%8C%E9%9D%A2%E5%BD%A2%E6%80%81">功能详解</a> •
  <a href="#-%E5%BA%95%E5%B1%82%E6%8E%A2%E9%92%88%E4%B8%8E%E5%AE%89%E5%85%A8%E5%8E%9F%E5%88%99">安全架构</a> •
  <a href="#-%E5%B8%B8%E8%A7%81%E9%97%AE%E9%A2%98-faq">FAQ</a>
</p>

<br />

<img src="docs/images/turinginsight-showcase.gif" alt="TuringInsight v1.3.3-r199 演示轮播" width="960" />

<sub>▲ 图灵洞见 <code>1.3.3+r199</code> 全景演示：冷雾白实机总览（含浅色原生标题栏）→ 深海青总览 → 性能/GPU/散热 → 分层跨硬件风扇控制 → 7 主题选择器 → 关于页 → 7 主题对比墙</sub>

</div>

---

## ✨ 最新版本亮点（`v1.3.3-r199`）

- **🎨 7 套多维度专业主题引擎**（不仅是换色）：覆盖底布纹理（暗色微格 / 哑光雾灰 / 纯白 / 浅蓝极光玻璃 / 深蓝极光玻璃 / 纯黑 OLED / 直角点阵 TUI）、圆环样式、分段 LED 条、圆点游标、折线面积填充与 Windows 原生标题栏浅深色联动（Win11 自动同步标题栏底色与字色）。
- **👁️ 「冷雾白」护眼哑光重设计**：告别刺眼纯白，采用 `#F0F3F7` 雾面卡片 + `#E2E8F0` / `#D8E0EA` 柔和阶梯底色，全部 11 项语义与文本色均通过 WCAG AA 对比度（`4.68:1–14.66:1`），修复了首页右栏正常数值误染黄色、温度条直角不统一、圆点游标溢出与绿幕遮挡折线的问题。
- **🌀 跨硬件三层风扇控制中心（Phase 1–3 全量落地）**：支持 **PWM/曲线控制**（NVAPI / AMD ADL2 / SuperIO / Linux `hwmon`）、**系统/固件散热档位降级**（Windows `powercfg` / Linux ACPI `platform_profile` / 联想 Legion GameZone WMI）与**只读诊断**；支持**多通道并发接管**、**0 RPM 显卡安全唤醒验证**、**慢响应大扇 `SlowRamp` 验证**、**硬件指纹绑定配置**（换电脑绝不误套旧曲线）以及**一键导出脱敏硬件兼容报告**。
- **🪟 交互与细节全面升级**：边缘快捷总览支持无抖动拖拽调宽并记忆（`440–1080px`）；托盘左键打开主界面、右键打开任务栏快览（新增**网络**行、三按钮统一 `30px` 对齐）；全站统一 Font Awesome 6 Solid + Lucide 风格矢量图标与侧边栏居中对齐；新增 **设置 → 关于** 页面（作者、理念、社区链接、运行环境与第三方致谢）。
- **🐧 Win 10 / 11 & Linux 双平台原生支持**：覆盖 Windows `10 1809–11` 及 Linux `x64` / `arm64`（X11 边缘吸附 + 穿透 HUD / Wayland 托盘 + `--toggle-quick-overview`）。

---

## 🎨 7 套专业主题与视觉引擎

<div align="center">
  <img src="docs/images/themes-showcase.png" alt="TuringInsight 7 套主题全景对比" width="960" />
  <sub>▲ 7 套主题全景对比（排版预览渲染）：深海青 / 冷雾白 / 纯白 / 浅蓝玻璃 / 深蓝玻璃 / 曜石黑 / 极简灰</sub>
</div>

<br />

| 主题名称 | 风格标签 | 关键特征 |
| :--- | :--- | :--- |
| **深海青**（`LabScope`） | 默认深色 | 4px 锐角 · 暗色示波微格 · 洁净圆环 · 渐变面积填充 |
| **冷雾白**（`ArcticPaper`） | 磨砂浅色 | 10px 柔角 · 护眼哑光雾灰 · 圆点游标 · WCAG AA 高对比（`4.68:1+`） |
| **纯白**（`CloudPaper`） | 简约办公 | 10px 柔角 · 雾白无噪 · 双层柔影 · 轻透面积填充 |
| **浅蓝玻璃**（`IceGlass`） | 通透浅色 | 12px 柔角 · 晨光粉蓝极光 · 半透明磨砂白卡 |
| **深蓝玻璃**（`FrostGlass`） | 极光暗色 | 12px 柔角 · 多光球暗色极光 · 半透明毛玻璃 |
| **曜石黑**（`AeroHUD`） | 纯黑高对比 | `#000000` OLED 纯黑 · 琥珀战术 HUD · 12 段 LED 条 · 阶梯折线 |
| **极简灰**（`MonoTerm`） | 直角素色 | 0px 直角 · 点阵极客背景 · 方块进度条 · 零干扰 TUI |

<details>
<summary>🪟 <b>点击展开：7 套主题下的任务栏实时概览卡片（含网络行与统一 30px 顶栏按钮）</b></summary>
<br />
<div align="center">
  <img src="docs/images/taskbar-themes.png" alt="7 套主题任务栏快览卡片对比" width="920" />
</div>
</details>

---

## 📸 实机与全景界面展示

<table>
  <tr>
    <td width="50%" align="center">
      <strong>① 系统总览 · 冷雾白实机（<code>1.3.3+r198</code>）</strong><br />
      <sub>真实 Windows 桌面截图（含同步浅色原生标题栏 · 低眩光高对比配色）</sub><br /><br />
      <img src="docs/images/overview-mist.png" alt="冷雾白系统总览实机截图" />
    </td>
    <td width="50%" align="center">
      <strong>② 系统总览 · 深海青实机</strong><br />
      <sub>CPU/GPU/内存/磁盘环形仪表 · 实时多线趋势 · 系统焦点健康</sub><br /><br />
      <img src="docs/images/overview.png" alt="深海青系统总览实机截图" />
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <strong>③ 跨硬件三层风扇控制 · 深海青 / 冷雾白</strong><br />
      <sub>PWM 曲线 · 散热档位降级 · 硬件指纹绑定 · 一键导出兼容报告（排版预览）</sub><br /><br />
      <img src="docs/images/fan-control-dark.png" alt="风扇控制深色截图" />
    </td>
    <td width="50%" align="center">
      <strong>④ 设置 · 7 主题选择器与「关于」页</strong><br />
      <sub>微缩实景预览卡片（4+3 布局）· 一键切换全站及所有弹窗主题（排版预览）</sub><br /><br />
      <img src="docs/images/settings-themes.png" alt="设置 7 主题选择器截图" />
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <strong>⑤ 性能深剖（CPU）· Performance</strong><br />
      <sub>分核负载与频率矩阵 · RAPL 功耗 · P95 会话统计（实机截图）</sub><br /><br />
      <img src="docs/images/performance.png" alt="性能CPU实机截图" />
    </td>
    <td width="50%" align="center">
      <strong>⑥ 性能深剖（GPU）· Graphics & VRAM</strong><br />
      <sub>WDDM 四引擎 · NvAPI 核心电压与热点（实机截图）</sub><br /><br />
      <img src="docs/images/performance-gpu.png" alt="性能GPU实机截图" />
    </td>
  </tr>
</table>

<details>
<summary>📂 <b>点击展开更多页面截图：冷雾白风扇控制 / 关于页 / 磁盘网络 / 散热 / 硬件 / 传感器 / 诊断 / 历史告警 / 浮窗与任务栏</b></summary>
<br />
<table>
  <tr>
    <td width="50%" align="center">
      <strong>⑦ 风扇控制（冷雾白）</strong><br /><br />
      <img src="docs/images/fan-control.png" alt="风扇控制冷雾白截图" />
    </td>
    <td width="50%" align="center">
      <strong>⑧ 设置 → 关于（作者 / 理念 / 开源致谢）</strong><br /><br />
      <img src="docs/images/settings-about.png" alt="设置关于页截图" />
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <strong>⑨ 性能深剖（磁盘与网络）</strong><br /><br />
      <img src="docs/images/performance-io.png" alt="性能存储网络实机截图" />
    </td>
    <td width="50%" align="center">
      <strong>⑩ 散热监控 · Thermal</strong><br /><br />
      <img src="docs/images/thermal.png" alt="散热监控实机截图" />
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <strong>⑪ 硬件信息 · Hardware Inventory</strong><br /><br />
      <img src="docs/images/hardware.png" alt="硬件信息实机截图" />
    </td>
    <td width="50%" align="center">
      <strong>⑫ 实时传感器目录 · Sensors</strong><br /><br />
      <img src="docs/images/sensors.png" alt="传感器目录实机截图" />
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <strong>⑬ 采集与诊断中心 · Diagnostics</strong><br /><br />
      <img src="docs/images/capabilities.png" alt="采集诊断实机截图" />
    </td>
    <td width="50%" align="center">
      <strong>⑭ SQLite 历史与告警 · History & Alerts</strong><br /><br />
      <img src="docs/images/history-alerts.png" alt="历史与告警实机截图" />
    </td>
  </tr>
  <tr>
    <td colspan="2" align="center">
      <strong>⑮ 边缘快捷总览浮窗 & 任务栏快览（深海青 / 冷雾白）</strong><br /><br />
      <img src="docs/images/quick-overview.png" alt="边缘快捷总览截图" width="320" />
      <img src="docs/images/taskbar-overview.png" alt="任务栏实时概览深色截图" width="230" />
      <img src="docs/images/taskbar-overview-mist.png" alt="任务栏实时概览冷雾白截图" width="230" />
    </td>
  </tr>
</table>
</details>

---

## 🌀 跨硬件分层风扇控制

不同电脑暴露风扇控制的底层机制完全不同（台式主板走 SuperIO、独显走 NVAPI/ADLX、笔记本走私有 EC/WMI）。图灵洞见采用 **四层适配器 + 三级能力分级**，换到任何电脑都会自动探测并安全呈现真实能力：

| 能力等级 | 界面呈现 | 后端覆盖 | 安全保护机制 |
| :--- | :--- | :--- | :--- |
| **Tier A · PWM / 曲线控制** | 百分比滑块 + 4 节点温控曲线 + 实测验证 | Windows：`NVAPI`（含 `0 RPM` 停转唤醒）、`AMD ADL2`（`atiadlxx.dll`）、`LHM SuperIO`（`SlowRamp`）<br/>Linux：`/sys/class/hwmon/*/pwm*`（Polkit `pkexec`） | 独立看门狗进程、分通道互斥锁、外部冲突检测（`FanControl`/`MSIAfterburner`/`SIV`）、8s 心跳超时、`<85°C` 保护与退出/崩溃自动恢复 |
| **Tier B · 档位模式切换** | `安静 / 均衡 / 性能` 一键切换与恢复 | Windows：`powercfg` 通用电源方案、联想 Legion/LOQ/GeekPro `LENOVO_GAMEZONE_DATA`<br/>Linux：ACPI `/sys/firmware/acpi/platform_profile` | 记录接管前原模式，点击恢复或退出自动还原；**绝不盲写未验证 EC 端口** |
| **Tier C · 只读监控 + 诊断** | 实时显示温度/转速，禁用无效滑块并标注原因 | 华硕 `AsusAtkWmi_WMNB`、戴尔 `AWCC`/SMBIOS、惠普 `hpqBIntM` 只读识别；Linux DMI 内核模块提示 | 可一键点击**导出兼容报告**（脱敏 JSON），方便针对新机型快速补齐适配 |

> [!NOTE]
> 已在当前开发机（Windows 11 · GTX 1660 SUPER + ITE IT8689E）完成实机 `--fan-probe` 全链路验证（识别出 `nvapi/1/1`、`nvapi/1/2` `ZERO_RPM_STOP`、`IT8689E` 只读与 Windows `powercfg` 三档降级）；AMD ADL2、联想 Legion WMI 及 Linux `hwmon`/`platform_profile` 已通过接口与单元测试验证，在对应真机上可导出兼容报告协助进一步微调。

---

## 🧩 八大功能页与三种桌面形态

### 主工作台 8 大功能页面
1. **系统总览 (`Overview`)**：四联 KPI 卡片（圆环 + 圆角进度条 + 温度标尺 + 圆点游标）、交互式实时负载曲线（`1/5/10/30 分钟` 切换、悬停十字准线、点击图例开关/双击单看）、系统焦点与健康面板（正常值深墨色、真警告琥珀、严重绯红）与底部系统规模条。
2. **性能深剖 (`Performance`)**：CPU 分核矩阵与 RAPL 功耗、GPU 四引擎与显存/热点/电压、内存结构与提交池、物理盘分盘吞吐/温度/TBW/健康度与 `Min / Avg / P95 / Max` 汇总。
3. **散热监控 (`Thermal`)**：热区余量网格、温度趋势以及升级后的**跨硬件分层风扇控制中心**。
4. **硬件信息 (`Hardware`)**：12 类本机设备只读清单，支持一键复制脱敏配置单。
5. **实时传感器目录 (`Sensors`)**：多维筛选、自定义别名、收藏置顶、单传感器火花线透视与右键收藏菜单。
6. **采集与诊断中心 (`Capabilities`)**：各采集 Provider 健康状态、脱敏诊断报告导出、同刻对照采样及 SQLite 维护。
7. **历史与告警 (`History & Alerts`)**：30 天有界 SQLite 历史回溯、持久化告警事件、防抖持续秒数与恢复迟滞规则。
8. **设置 (`Settings`)**：简中/English 热切换、7 套专业主题、采样/呈现节奏、托盘驻留、开机自启、环境与依赖检测、备份恢复以及新增的 **「关于」** 页。

### 3 种轻量化桌面形态
| 形态 | 触发方式 | 核心作用 |
| :--- | :--- | :--- |
| **边缘快捷总览浮窗** | 屏幕边缘极细光缝 / 圆弧页签悬停，或 `Ctrl + Shift + Space` | 支持无抖动边缘/底角拖拽调宽并记忆（`440–1080px`，双击重置 `640px`）；顶部功耗与累计耗电胶囊、可折叠调高趋势图、原地切换 **CPU/GPU/内存/磁盘/网络** 排行与明细 |
| **任务栏实时概览** | 右键点击系统托盘图标（左键打开主界面） | 汇总 CPU/GPU/RAM、磁盘 I/O、**网络**上下行、最高热源与 C 盘余量，顶栏三按钮统一 `30px`，一键控制游戏 HUD / 暂停通知 / 确认告警 / 快捷总览 |
| **无侵入游戏性能 HUD** | `Ctrl + Shift + O` 或前台游戏产生真实帧后自动弹出 | 独立透明窗口展示 FPS、1% Low、帧时间、CPU/GPU/RAM；不注入游戏进程、不读取游戏内存 |

---

## 📦 下载与安装包

前往 [**GitHub Releases 页面**](https://github.com/FelixSolomonLiu/TuringInsight/releases/latest) 下载 **`v1.3.3-r199`** 多平台安装包（均附带 SHA-256 校验文件）：

| 系统 / 架构 | 安装包类型 | 文件名 | 适用场景 |
| :--- | :--- | :--- | :--- |
| **Windows 10 / 11 (x64)** | 安装向导（推荐） | `TuringInsight-1.3.3-win-x64-setup-r199.exe` | 简中/English 向导安装、用户级目录、规范卸载 |
| **Windows 10 / 11 (x64)** | 绿色便携压缩包 | `TuringInsight-1.3.3-win-x64-portable-r199.zip` | 自包含 UI / Agent / Overlay / PresentMon，解压即用 |
| **Linux x64（通用）** | 自包含归档包 | `TuringInsight-1.3.3-linux-x64-r199.tar.gz` | Fedora / Arch / 任意发行版解压即用 |
| **Linux x64（Debian/Ubuntu）** | `.deb` 安装包 | `turing-insight_1.3.3-199_amd64.deb` | 自动安装 `.desktop` 快捷方式与 Polkit 风扇授权策略 |
| **Linux arm64（通用）** | 自包含归档包 | `TuringInsight-1.3.3-linux-arm64-r199.tar.gz` | ARM64 Linux 桌面 / 开发板 |
| **Linux arm64（Debian/Ubuntu）** | `.deb` 安装包 | `turing-insight_1.3.3-199_arm64.deb` | ARM64 Ubuntu / Debian 原生包管理安装 |

> [!TIP]
> 在 Linux 下也可以自行运行 `./scripts/build-linux-packages.sh linux-x64`（若系统装有 `appimagetool` 会自动追加生成 `.AppImage`）。Wayland 桌面建议为系统快捷键绑定 `/usr/bin/turing-insight --toggle-quick-overview`。

---

## 🛡️ 底层探针与安全原则

1. **监控与控制严格隔离**：日常采集全程走只读通道（`GetSystemTimes` / `PDH` / `DXGI` / `WMI` / `NVML` / `NvAPI` / `RAPL` / 只读 `LHM` / `PresentMon 2.6.0` / Linux `hwmon` & `/proc`）；风扇写入独立运行在受限子进程 `TuringInsight.Agent` 会话内，退出/断连/异常即自动恢复固件默认。
2. **不编造假数值**：硬件未暴露或无权限读取的传感器诚实显示 `--` 与原因。
3. **零隐私采集、零后台联网**：配置、别名、历史数据库与兼容报告均保存在本地用户目录，严格剥离用户名、主机名、序列号、MAC 与 IP。
4. **机器指纹防误用**：风扇编辑曲线按 `厂商 + 型号 + 主板 + BIOS` 指纹独立存储，跨机迁移绝不误套其他电脑的转速曲线。

---

## 🏗️ 架构与技术栈

```mermaid
flowchart LR
    UI["HardwareDashboard.UI<br/>(Avalonia 12 · 7 主题引擎 · 桌面浮窗)"] --> Contracts["HardwareDashboard.Contracts<br/>(版本化 DTO / 命令契约)"]
    Overlay["HardwareDashboard.Overlay<br/>(透明游戏 HUD · PresentMon 只读)"] --> Contracts
    UI --> App["HardwareDashboard.Application<br/>(采样编排 · SQLite · 分层风扇路由器)"]
    App --> Domain["HardwareDashboard.Domain<br/>(领域模型 · 安全不变量)"]
    Agent["HardwareDashboard.Agent<br/>(独立采集/风扇监护进程 · 看门狗)"] --> App
    App --> Backends["跨平台探针与适配器<br/>(Win: PDH/WMI/NVAPI/ADL2/LHM · Linux: hwmon/ACPI/DRM)"]
```

| 技术栈 | 版本 | 用途 |
| :--- | :--- | :--- |
| `.NET` | `10.0` (`net10.0` / `net10.0-windows10.0.17763.0`) | 跨平台核心引擎与 Windows/Linux 桌面宿主 |
| `Avalonia` + `Skia` | `12.1.3` | 7 主题高帧率自绘仪表、折线图、玻璃质感与多 DPI 适配 |
| `CommunityToolkit.Mvvm` | `8.4.2` | 高性能绑定与命令驱动 |
| `Microsoft.Data.Sqlite` | `10.0.12` | 本地 30 天有界历史库与告警持久化 |
| `xUnit` + `UiLayoutVerifier` | `2.9.3` | **496 项单元测试** + **118 例 Skia 双语排版防裁切门禁** |

---

## 🛠️ 源码构建与自动化验证

```powershell
# Windows: Release 构建与全部 496 项测试
dotnet restore HardwareDashboard.sln --configfile NuGet.config
dotnet build HardwareDashboard.sln -c Release --no-restore
dotnet test HardwareDashboard.sln -c Release --no-build

# 生成 Windows 便携版 ZIP 与 Inno Setup 安装向导 EXE
.\scripts\build-portable.ps1
.\scripts\build-installer.ps1
```

```bash
# Linux: 自包含 .tar.gz / .deb（装有 appimagetool 时一并生成 .AppImage）
chmod +x scripts/build-linux-packages.sh
./scripts/build-linux-packages.sh linux-x64     # 或 linux-arm64
```

---

## ❓ 常见问题 (FAQ)

<details>
<summary><b>1. 为什么某台电脑只能切换「安静 / 均衡 / 性能」，不能拉百分比风扇滑块？</b></summary>

不同电脑的硬件控制层不同：部分笔记本/品牌机在 EC/BIOS 中锁死了直接 PWM 写入，强制写寄存器会导致异常。图灵洞见会自动识别并降级到 **Tier B 档位模式** 或 **Tier C 只读监控**；点击风扇页的**「导出兼容报告」**发回 JSON，即可按机型继续补充适配。
</details>

<details>
<summary><b>2. 为什么部分温度或转速显示 <code>--</code>？</b></summary>

图灵洞见严格遵守**只读不伪造**原则。当主板/EC 未暴露或当前权限无法访问对应传感器时，会诚实显示 `--` 并在《采集与诊断中心》说明原因。
</details>

<details>
<summary><b>3. 游戏 HUD 看不到 FPS 怎么办？</b></summary>

在《设置 → 游戏 HUD》点击一次“授权真实帧采集”，将当前账户加入 `Performance Log Users` 组并注销重登即可（无注入、不装驱动）。
</details>

<details>
<summary><b>4. 换电脑或重装系统如何迁移设置与告警规则？</b></summary>

在《设置 → 常规与桌面》创建脱敏 JSON 配置备份即可迁移语言、主题、收藏、别名与告警规则；风扇曲线因绑定机器硬件指纹，换机后需重新验证，防止误套其他机器曲线。
</details>

---

## 🗺️ 里程碑规划

- [x] **M0–M3+**：分层契约、八大功能页、Windows 无提权只读探针、SQLite 30 天历史、Agent IPC 与游戏 HUD
- [x] **M3++**：快捷总览深度重构（拖拽调宽/功耗胶囊/原地排行）、内存优化与全局图标统一（`r175–r194`）
- [x] **M4**：Windows `10/11` + Linux `x64/arm64` 双平台适配、CI 自动打包与多架构 Release 发布（`r185`、`r199`）
- [x] **M4+**：7 套多维度专业主题引擎、冷雾白护眼重设计、DWM 原生标题栏浅深色联动与设置「关于」页（`r195–r198`）
- [x] **M4++**：跨硬件三层风扇控制 Phase 1–3 全量落地（能力分级、多通道并发、0 RPM/慢扇验证、AMD ADL2、联想 GameZone WMI、通用电源/ACPI 档位、硬件指纹绑定与兼容报告导出）（`r199`）
- [ ] **M5**：基于真实社区兼容报告扩展更多笔记本 WMI 写适配、`.rpm` / Layer-Shell 与 macOS `IOKit` 只读探索

---

## 📄 开源许可证与致谢

**图灵洞见（TuringInsight）** 以 [**GNU General Public License v3.0 or later (GPL-3.0-or-later)**](LICENSE) 开源发布。  
贡献请遵循 DCO sign-off（[CONTRIBUTING.md](CONTRIBUTING.md)），安全披露见 [SECURITY.md](SECURITY.md)，第三方依赖及字体声明见 [NOTICE](NOTICE) 与 [THIRD_PARTY.md](THIRD_PARTY.md)。

<div align="center">
  <br />
  <sub>⭐ 如果图灵洞见对你的日常监控、装机烤机或性能排查有所帮助，欢迎点亮右上角 <b>Star</b> 支持项目！</sub>
</div>
