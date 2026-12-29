# r108 执行状态：CPU 核心负载与真实内存缓存

- CPU 最高核心：LibreHardwareMonitor `Load` 类型；优先 `CPU Core Max` / `Core Max`，否则在真实单核心读数中取最大值。
- CPU 平均负载：Windows `Processor Information(_Total) / % Processor Utility`，与系统总览圆环口径一致。
- CPU 轨道：填充为最高核心，白色刻度为平均负载；数值顺序为 `最高 / 平均`。
- 内存缓存：Windows `GetPerformanceInfo` 的 `SystemCache × PageSize`；Linux `/proc/meminfo` 的 `Cached`。
- 无数据策略：任何新增读数不可用时隐藏对应行，不用可用内存、已提交或其它温度冒充。
- 本机验证：最高核心 `45.35%`、CPU 平均 `16.95%`、系统缓存 `7,620,366,336 B`，质量均为 `Good`。
- 设备与传感器：19 个设备、79 个传感器。
- 自动化：Domain 31 项、Application/UI 282 项，合计 313 项通过。
- UI 门禁：总览 10 组、其他页面 70 组、快速概览中英文均 0 失败；已人工检查 1920×1080 与 1080×680 渲染截图。
