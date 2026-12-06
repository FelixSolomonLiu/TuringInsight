# r106 执行状态：真实内存与磁盘指标、稳定趋势悬停

- CPU 圆环：Windows PDH `\\Processor Information(_Total)\\% Processor Utility`，与任务管理器“速度/利用率”口径一致；不可用时回退 `GetSystemTimes`。
- 圆环语义：CPU 总利用率、GPU 利用率、内存占用率、磁盘活动率，圆环中心不再只显示缺少语义的百分比。
- 内存容量：展示真实 `已用 / 总量`，删除重复的独立总量行。
- 内存提交：Windows 来自 `GlobalMemoryStatusEx` 的 PageFile Total/Available，Linux 来自 `/proc/meminfo` 的 `Committed_AS` 与 `CommitLimit`。
- 内存温度：本机 19 个设备、73 个旧版传感器中没有 DIMM/DRAM/SPD 温度；因此保持整行隐藏，未使用估算、CPU 温度或 GPU 显存结温冒充。
- 磁盘响应：Windows PDH `\\PhysicalDisk(_Total)\\Avg. Disk sec/Transfer`，换算为毫秒。
- 磁盘队列：Windows PDH `\\PhysicalDisk(_Total)\\Current Disk Queue Length`。
- 磁盘口径：界面明确显示“全部物理磁盘”，避免将 `_Total` 误标为单块最忙磁盘。
- 趋势悬停：120ms 稳定后显示；6px 移动死区；离开 250ms 后清理；悬停时仅冻结可视快照，后台采样与历史记录不中断；单击锁定，Esc 解锁。
- 本机实时验证：新版 Agent 共 77 个传感器；内存已提交 `30,768,451,584 B`，提交限制 `35,824,914,432 B`，磁盘平均响应 `0.31 ms`，当前磁盘队列 `0`，均为 `Good`。
- 自动化：Domain 31 项、Application/UI 282 项，合计 313 项通过。
- UI 门禁：总览 10 组、其他页面 70 组、快速概览中英文，均 0 失败；含 1080×680、1280×720、1440×900 多 DPI、1920×1080 与 2560×1380。
