# r46：第 151–210 步执行记录

## 本轮结论

r46 修复了两个会影响可信度的产品问题：内存容量不再由百分比推导，CPU 温度缺失不再只显示无解释的 `--`。系统仍只显示真实读取结果；没有读取到温度时，界面会说明当前是驱动未检测、Agent 未启用，还是固件/权限没有公开读数。

## 已落地

- `RuntimeSystemTelemetryProvider` 现在在同一 `GlobalMemoryStatusEx` 快照中公开内存已用、可用和总字节传感器；UI 不再用库存容量乘百分比。
- 新增只读 `LocalSensorAccessReadinessProbe`。它只查询 LibreHardwareMonitor 的 PawnIO 已安装标记，不安装驱动、服务或软件，不请求提权。
- CPU 温度状态以稳定状态码保存，并在中文/English 切换时重新本地化。概览、散热、设置和平台能力页均能看到状态或完整提示。
- 诊断报告不再导出完整 Agent 日志路径；仅保留是否存在日志和安全的文件名。
- 不新增风扇控制、系统服务、MSI、驱动安装、硬件写入或联网数据通道。

## 自动证据

- `dotnet test HardwareDashboard.sln --no-restore`：领域 31 项、应用/UI 185 项，合计 216 项通过。
- `dotnet build HardwareDashboard.sln --no-restore -warnaserror`：0 警告、0 错误。
- `scripts/verify-ui-layout.ps1 -Revision r46`：总览 8 组、全页 56 组实际 Avalonia/Skia 控件渲染通过；中英与四种窗口尺寸均覆盖，偏心圆环和文字裁切负例都被检查器检出。
- r46 包装和验证结果由 `validate-release.ps1` 生成，包含 SHA-256、UI 报告源码哈希和 Agent 协议烟雾检查。

## 仍需真实设备复核

- 当前机器虽可读取 CPU 占用率，并不代表 BIOS/驱动公开了 CPU 温度。驱动检测和高级只读 Agent 只能帮助读取，不能保证硬件一定提供温度。
- PawnIO 安装属于内核驱动变更，未在本轮静默执行。
- 独立 Win10、DPI/多显示器、睡眠唤醒、30 分钟运行、托盘交互和 HWiNFO 同刻对照仍需按 `windows-compatibility-regression.md` 实机完成。
