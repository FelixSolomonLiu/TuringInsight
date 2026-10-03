# LibreHardwareMonitor 只读传感器接入

图灵洞见（TuringInsight）1.3.3 内置固定版本的 `LibreHardwareMonitorLib` 0.9.6，作为 Windows 的可选、**只读**传感器后端。它在进程内读取 CPU 温度/功耗、存储温度与非 GPU 风扇 RPM；不调用任何控制 API、不安装服务。读取失败、零值或越界值一律显示 `--`，不会用模拟值填充。

若直接读取受设备权限、驱动或另一款硬件监控器占用影响，应用仍可读取用户单独运行的 LibreHardwareMonitor Web Server（固定 loopback `GET /data.json`）作为后备。Web Server 不是运行内置读取所必需的组件。

## 启用步骤

1. 先直接打开图灵洞见；“平台能力”显示 `AVAILABLE / DIRECT READ` 或 `PARTIAL / DIRECT READ` 即代表内置只读数据已经可用。
2. 如普通用户读取不到完整指标，在“设置 → 高级真实传感器 Agent”启用后重启应用；Windows 会显示 UAC。只有同目录的 Agent 获得管理员只读令牌，主界面不提权。拒绝 UAC 时应用继续显示已验证的普通用户真实指标，不会填充模拟值。
   - r46 会在概览、散热、设置和平台能力页说明 CPU 温度是否为直接/回环/演示读数；无读数时区分“硬件访问驱动未检测”“Agent 未启用”和“固件、驱动或权限未公开”。这只是诊断，不会自动安装 PawnIO 或承诺硬件一定提供温度。
   - r47 令直读和回环路径使用同一候选顺序：AMD `Tctl/Tdie` 优先，其次 Package、Core Max；诊断详情保留实际 SensorId/名称，便于和 HWiNFO 做同刻映射。
3. 若需要更多型号特有的传感器，先关闭会访问底层硬件的其他监控软件，再重新打开图灵洞见。
4. 如直接读取仍不可用，可从 [LibreHardwareMonitor 官方 GitHub Releases](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases) 下载稳定版 0.9.6。不要从与官方无关的同名网站下载。
5. 解压并运行 LibreHardwareMonitor。官方说明部分传感器需要管理员权限；是否提升 LibreHardwareMonitor 由用户决定，图灵洞见自身不会申请提升。
6. 在 LibreHardwareMonitor 中启用内置 Web Server，并设置为 `127.0.0.1`、端口 `8085`。
7. 在浏览器或 PowerShell 中确认 `http://127.0.0.1:8085/data.json` 能返回 JSON。
8. 打开图灵洞见（TuringInsight）；“平台能力”页会在直接读取不可用时显示 `AVAILABLE / LOOPBACK GET` 或 `PARTIAL / LOOPBACK GET`。

PowerShell 只读检查：

```powershell
Invoke-WebRequest -Uri 'http://127.0.0.1:8085/data.json' -Method Get -TimeoutSec 2
```

## 映射规则

- CPU 温度：优先 `Tctl/Tdie`，其次名称含 `Package`、`Core Max`。
- CPU 功耗：优先名称含 `Package`，否则选 CPU 功耗最大值。
- 存储温度：选择 HDD/SSD/NVMe 温度最大值。
- 机箱风扇：选择最快的非 GPU `Fan` 传感器；`Control` 节点和 GPU 风扇会被排除。
- LHM 缺失、超时、返回异常或未提供某项时，默认“仅真实数据”模式显示 `--`；只有用户在设置中显式启用“混合演示”后才显示明确的 `SIM` 后备。

## 1.1 全量只读目录

“传感器”页面会在保留四个聚合指标的同时，枚举 LHM 实际公开的以下只读类型：

- `Temperature`：摄氏温度；
- `Load`：负载百分比；
- `Clock`：MHz；
- `Power`：W；
- `Voltage`：V；
- `Current`：A；
- `Fan`：RPM，包括 GPU 风扇的只读目录项。

`Control` 以及单位语义不明确的类型不会进入目录。目录最多接收 128 个硬件节点、1,024 个传感器；原始 HardwareId/SensorId 经 SHA-256 派生为符合领域约束的稳定内部 ID，原始 ID 仅作为只读来源诊断显示。搜索支持设备名、传感器名、类型、Provider、稳定 ID 和原始来源文本。

## 安全边界

- 目标地址固定为 IPv4 loopback `127.0.0.1:8085/data.json`，不能在配置中改成远程主机。
- 只发送 HTTP GET；不调用 LHM 可写的 `/Sensor` POST 接口。
- 禁用系统代理、Cookie 和重定向。
- 超时 750 ms，连接超时 350 ms，响应上限 2 MiB，JSON 最大深度 32；不可用后退避 5 秒再试，避免拖慢每一帧。
- 不传凭据，不执行外部命令，不启动外部 LHM，不安装服务、不请求管理员权限。
- 返回的数值经过有限值和温度/功耗/RPM 合理范围检查。

## 已知限制

- LHM 是否提供主板和 CPU 传感器取决于硬件、权限及 PawnIO 安装状态。
- “最快非 GPU 风扇”不能保证就是机箱前进风扇，因此 UI 不再把它误标成特定接口。
- 当前只支持默认 `127.0.0.1:8085`，不连接局域网地址。
- 图灵洞见（TuringInsight）不负责 LHM 的安装、更新、驱动和卸载。
- PawnIO 状态仅通过 LHM 的已安装标记进行只读检查；“已检测到”也不表示 BIOS、厂商驱动或当前权限一定会公开 CPU 温度。
- LHM `Fan` 返回的 RPM 不会被图灵洞见推算成 PWM/占空比；只有驱动明确提供百分比时才显示百分比。
- 全量目录只表示 LHM 当前 JSON 中实际存在的节点；端点断开时动态目录会清空，四个聚合槽位继续明确显示不可用。
