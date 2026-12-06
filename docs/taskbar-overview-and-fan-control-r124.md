# r124：任务栏概览与风扇写入边界

## 任务栏概览

Windows 10/11 任务栏没有供普通桌面应用嵌入任意实时面板的稳定通用接口。本版使用任务栏通知区域的已有图灵洞见图标：左键打开靠近该图标的 372×510 DIP 实时概览，右键菜单可选任务栏概览、完整界面或原贴边快捷总览。图标悬停提示每秒更新 CPU、GPU、内存摘要。任务栏位于屏幕上、下、左、右时，弹窗按对应显示器的工作区定位；多屏负坐标与 100%／125%／150% 比例有纯函数测试。窄屏/矮屏时面板按可用高度缩放，内容纵向滚动。弹窗与贴边快捷总览共用一个真实遥测 ViewModel，不改变当前 Left/Right/Top 设置，也不制造缺失值。

依据：[Microsoft 通知区域说明](https://learn.microsoft.com/en-us/windows/win32/shell/notification-area)、[通知图标与富弹窗示例](https://learn.microsoft.com/en-us/windows/win32/shell/samples-notificationicon)。能否将托盘图标固定显示在任务栏外层由 Windows 和用户控制，本程序不会擅自修改系统设置。

## 当前风扇能力

此机只读识别为 `LENOVO 82JQ / Lenovo Legion R9000P2021H`，BIOS `GKCN65WW`；当前未检测到 PawnIO 服务或 `PawnIO.sys`。`Fan` 传感器读出 RPM 只证明可读取转速，不证明可写 PWM/EC。此项目迄今没有经过这台机器、此 BIOS 的真实写入与恢复默认验收，因此 `IsFanControlWriteAvailable=false`，不会显示假装可用的转速滑块，不会写寄存器，也不会安装驱动。

公开资料的边界不一致：Lenovo Legion Toolkit 表示其内置风扇控制只支持第 7 代及以上；[LenovoLegionLinux](https://github.com/johnfanv2/LenovoLegionLinux) 报告在 82JQ 的 `GKCN58WW` 上实现过曲线，但那是 Linux 驱动，不等于 Windows `GKCN65WW` 已验证；[Legion-Fan-Controller](https://github.com/Kangarroar/Legion-Fan-Controller) 针对 5/6 代 Windows，但要求管理员权限和 PawnIO，且标注风险自负。[Fan Control 的兼容性说明](https://github.com/Rem0o/FanControl.Releases#does-it-work-on-laptops) 也明确笔记本通常需要专用插件。

## 真实调节启用门槛

1. 独立审查兼容 Windows 后端的授权、源代码、二进制和驱动签名；绝不自动从非官方来源下载内核驱动。
2. 将 `82JQ + GKCN65WW` 作为待验证组合，不把相近机型或旧 BIOS 的寄存器值照搬。对照本机硬件标识、ACPI/WMI 能力与厂商固件行为，完成只读探测。
3. 有用户明确同意后才安装 PawnIO。安装前保存恢复点/驱动状态并提示管理员权限与重启；拒绝授权时监控功能照常运行。
4. 写入进程与只读监控分开，默认固件自动控制；单一 Owner、原始状态备份、温度/RPM 新鲜度检查、幅度和升降速率限制、超温/转速异常/通信失败/睡眠/退出时恢复固件自动模式；操作日志可审计。
5. 在可控热负载下实机验证命令与 RPM 响应，确认软件异常退出、断电重启后仍由固件安全接管。未通过前不发布可写功能。

用户已同意**后续**在满足上述前提后安装 PawnIO 并测试，但这不是跳过安全门槛的授权。

## 本轮验证状态

- `dotnet test HardwareDashboard.sln -c Release --no-restore -v quiet`：328 项通过。
- `scripts/verify-ui-layout.ps1 -Revision r124`：80 个全页/总览场景与 A/B 的 4 个布局场景通过，另有任务栏概览的中英文真实控件渲染图。
- 当前 Codex 会话无法访问交互式 Windows 桌面（`GetCursorPos` 返回 `0x80070005`），托盘实际点击、弹窗焦点/关闭、真实 DPI 切换仍待用户桌面验收。本轮没有实施风扇写入或驱动安装。
