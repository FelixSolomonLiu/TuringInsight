# 图灵洞见（TuringInsight） 0.3 Preview 技术说明

> 状态：已实现并进入本机验证  
> 日期：2026-08-26  
> 许可证：GPL-3.0-or-later  
> 支持方向：Windows 11 x64 首发，Windows 10 x64 产品兼容目标；Linux/macOS 保持安全降级

## 1. 本版目标

0.3 Preview 把 0.2 的“真实系统清单 + 全模拟遥测”推进为混合只读架构：

- CPU 总负载、物理内存利用率、网络收发速率来自本机操作系统计数器。
- GPU、温度、功耗、存储活动和风扇 RPM 继续使用明确标注的确定性模拟数据。
- 新增五分钟内存历史、告警状态、最近事件和 CSV 文本预览。
- 新增设置页，并允许即时切换安全的模拟传感器过期/风扇断连场景。
- 增加版本化控制请求契约，但当前策略只能明确返回 `ReadOnly` 或 `Unsupported`。
- 不安装驱动、服务或计划任务，不请求管理员权限，不写硬件。

## 2. 当前界面

侧栏包含七个页面：

1. 总览：本机 CPU/内存/网络与模拟 GPU/温度/功耗/RPM 摘要。
2. 性能：混合来源负载、存储与网络流。
3. 散热监控：只读模拟温度和 RPM，进度条不是 PWM。
4. 硬件信息：本机 OS、机器、CPU、内存、固定磁盘、活动网卡及 Provider 设备图。
5. 平台能力：显示已启用、未安装和锁定能力。
6. 历史与告警：最多 300 个有效点、40 条状态变化事件、20 行 CSV 文本预览。
7. 设置：采样/历史为明确的预览项；模拟故障场景会立即在内存中生效。

所有关键按钮都有命令、选中高亮和自动化名称。缺失、过期、无效或断连读数显示 `--`，不补成 0。

## 3. 运行时数据路径

```text
RuntimeSystemTelemetryProvider ─┐
  CPU / memory / network       │
                               ├─> SamplingCoordinator ─> MainViewModel ─> Avalonia UI
SimulatedHardwareProvider ─────┘
  GPU / thermal / power / fan
```

`SamplingCoordinator` 每秒并行采样两个 Provider，隔离 Provider 异常，检查设备/传感器稳定 ID 冲突，再输出一个统一 `HardwareSnapshot`。UI 按稳定传感器 ID 取值，并保留每个读数的 `SensorQuality`。

### 3.1 Windows 只读实现

| 指标 | 数据源 | 首帧行为 |
|---|---|---|
| CPU 总利用率 | `GetSystemTimes` 的 idle/kernel/user 累计时间差 | `Unavailable`，第二帧开始计算 |
| 物理内存利用率 | `GlobalMemoryStatusEx` | 可直接显示 |
| 网络接收/发送速率 | 非 loopback `NetworkInterface` 累计字节差 | `Unavailable`，第二帧开始计算 |

### 3.2 Linux 只读实现

| 指标 | 数据源 |
|---|---|
| CPU 总利用率 | `/proc/stat` |
| 物理内存利用率 | `/proc/meminfo` |
| 网络接收/发送速率 | `/proc/net/dev`，排除 `lo` |

macOS 和其他平台在本版对这些动态指标返回明确的 `Unavailable`；系统清单仍按公共接口能力降级。后续添加 macOS Provider 时保持相同稳定 ID、单位和质量语义。

## 4. 历史、告警与导出

- CPU 历史只追加当前有效的本机读数。
- GPU 历史只追加当前有效的模拟读数。
- 任一值不可用时 CSV 保留空字段，不写 0。
- 当前缓冲只存在内存中，应用关闭后清空。
- CSV 功能只生成可复制的文本预览，不打开文件选择器、不访问剪贴板、不写用户目录。
- 当前告警规则检查 80°C/90°C 模拟温度阈值、Provider 健康和非当前读数质量。
- 告警仅提示，不会自动发送控制请求。

## 5. 模拟故障场景

Application 层支持：

- `Normal`：正常确定性数据。
- `SensorStale`：保留有限值，但时间戳停止更新并标记 `Stale`。
- `FanDisconnected`：风扇值为 `null` 并标记 `Unavailable`。
- `InvalidReading`：非法值在进入快照前被隔离为 `Error`，不会泄漏 NaN/Infinity。
- `Hotplug`：完整移除并重新加入一个设备、传感器和读数图。

设置页目前开放 Normal、SensorStale 和 FanDisconnected。切换使用线程安全的内存状态，不接触本机 Provider，也没有持久化或硬件副作用。

## 6. 控制安全契约

控制层只接受语义命令：

- `ApplyProfile`
- `RestoreFirmwareControl`

请求不能携带地址、寄存器、原始字节、命令行或任意文件路径。0.3 的 `ReadOnlyHardwareControlPolicy` 没有 Provider/actuator 依赖，因此所有已知命令返回 `ReadOnly`，未知命令返回 `Unsupported`。结果模型的 `HardwareWritePerformed` 恒为 `false`，当前协议不能表示成功写入。

风扇档位按钮仍只更新说明性曲线。真实风扇控制必须经过 M3 本机 Agent、身份授权、审计、设备白名单、固件恢复、看门狗和实机安全评审。

## 7. 当前联想机型边界

本机清单识别为 Lenovo 82JQ、AMD Ryzen 7 5800H、BIOS GKCN65WW。该系列属于笔记本 EC/固件敏感设备：

- [LenovoLegionLinux](https://github.com/johnfanv2/LenovoLegionLinux) 可作为 Linux 传感器和机型兼容性研究参考，并列出 82JQ 系列测试信息；它是 Linux 内核模块路线，不能直接当作 Windows 写入后端。
- [Lenovo Legion Toolkit](https://github.com/LenovoLegionToolkit-Team/LenovoLegionToolkit) 可作为 Windows OEM 能力、WMI 与兼容性设计参考，但不能据 BIOS 前缀自动推断这台 Gen 6 设备的风扇写入安全性。

因此 0.3 不实现直接 EC/WMI 风扇写入。后续若为 82JQ 开启控制，需要单独确认命令来源、BIOS 范围、双风扇映射、最低安全转速、恢复固件自动控制以及睡眠/崩溃恢复。

## 8. 代码边界

```text
Domain       设备、传感器、质量、控制语义与不变量
Contracts    版本化 Snapshot/Control DTO 和规范 JSON
Application  Provider、采样编排、系统探针、模拟场景、只读控制策略
Agent        当前模拟 JSON/NDJSON 宿主；尚不是服务
UI           Avalonia 页面、历史、告警、来源标记与安全交互
```

依赖方向保持 `UI/Agent -> Application -> Contracts -> Domain`。UI 不调用 Win32、`/proc`、驱动或设备路径；平台实现不进入 Domain；控制请求和遥测快照使用不同语义。

## 9. 验收基线

- Release 全解决方案构建：0 警告、0 错误。
- 自动测试：72/72。
- 覆盖：领域不变量、快照契约、Provider 隔离、Windows/Linux 系统计数器、首帧预热、故障场景、控制拒绝和 JSON 边界。
- Windows 发布：`win-x64`、self-contained、single-file 主程序，不依赖用户预装 .NET。
- 启动检查：直接运行发布目录中的 `TuringInsight.exe`，页面导航和模拟场景切换必须可操作。

## 10. 仍未实现

- 真实 GPU、温度、功耗、磁盘活动/健康和 RPM Provider。
- 安全本机 IPC、系统服务、托盘、通知与持久化配置。
- 文件导出、历史数据库、回放和休眠恢复 fixture。
- Windows 10/11、Linux、macOS 的正式多机回归与签名安装器。
- 任何硬件写入、风扇曲线应用、超频、降压或功耗限制。

下一阶段推荐先做真实 GPU/温度/RPM 的只读 Provider 准入和 M3 IPC 威胁模型，继续保持写入锁定。
