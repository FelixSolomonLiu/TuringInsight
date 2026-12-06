# r144 Agent 生命周期与长期稳定性验收

发布日期：2026-10-13  
产品版本：`1.3.3+r144`  
范围：Windows UI、随包 Agent、采样连续性、发布脚本与 AI 源码包。

## 已实现

1. UI 在开启 Agent IPC 后自动启动同目录的只读 `TuringInsight.Agent.exe`，并保留当前用户命名管道和父进程退出保护。
2. 进程退出、命名管道读失败、Windows 唤醒三类事件进入同一恢复模型；重复事件合并，首次失败 1 秒后恢复，连续失败以指数退避且上限 30 秒。
3. 运行中恢复使用当前用户只读 Agent，不重复触发 UAC；采样不中断时 UI 使用进程内只读 provider，状态明确标记为 `RECOVERING` 或 `FALLBACK`。
4. Windows 唤醒重置趋势连续性基线与视觉刷新时间，避免把睡眠前后的读数绘制为连续趋势；界面添加一条本地信息事件。
5. Agent 和应用运行日志新增生命周期审计：启动模式、进程退出、恢复原因、退避延迟和异常类型。日志不写入遥测值、硬件清单或个人配置。
6. Agent 不是独立服务：便携包和安装包将 UI、Overlay、Agent 同版本并列部署；升级替换整套应用，卸载应用即移除 Agent，不遗留服务、驱动或任务。
7. `Directory.Build.props` 成为程序集版本单一来源，UI、Overlay 与 Agent 都构建为 `1.3.3.144` / `1.3.3+r144`；CI 和交付脚本默认也使用 `r144`。

## 自动化验证

```powershell
dotnet test HardwareDashboard.sln -c Release --no-restore
./scripts/verify-ui-layout.ps1 -Revision r144
```

预期：Domain 32 项、Application 326 项，合计 358 项通过；布局验证应产生 10 个主视图与 70 个全页渲染结果且无失败。

## 需要在目标机手动验收的事项

1. 在启用 Agent 后观察一次 UAC 接受、一次拒绝；拒绝时应持续显示本机只读数据且不循环弹窗。
2. 结束 `TuringInsight.Agent.exe`，确认约 1 秒后自动以当前用户只读模式恢复，应用无卡死。
3. 让 Windows 睡眠/唤醒，确认趋势没有跨睡眠连线、状态出现恢复记录，并恢复到新基线。
4. 长时间运行至少 30 分钟，检查曲线缓冲、日志轮转以及 Agent 断开后的退避不会造成 CPU 占用峰值。

## 非本次范围

- PawnIO、EC/ACPI、BIOS 与风扇写入仍未安装或启用。
- 不会因机型不公开功率、风扇 RPM、CPU/内存温度而填充假数据；缺失值保留 `Unavailable`。
