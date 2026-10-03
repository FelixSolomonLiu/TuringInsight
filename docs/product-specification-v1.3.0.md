# 图灵洞见（TuringInsight） 1.3.0 Preview 技术说明

## 目标

1.3.0 在 Windows 上交付受限的本地 Agent 采集链路。UI 可在设置中保存“本地采集 Agent”开关；启用后下一次启动会拉起与主程序同目录的自包含 Agent，并通过当前用户命名管道接收只读快照。

## Agent 生命周期

- 默认关闭，保留进程内只读采样。
- 启用后需要重启应用，避免运行中切换采样源造成历史、告警和传感器目录不连续。
- `TuringInsight.exe --agent` 可只对当前启动强制启用，便于部署诊断，不修改保存的设置。
- UI 只启动与自身同目录的 `TuringInsight.Agent.exe`，不查找 PATH、不安装服务、不创建计划任务、不提权。
- UI 退出时仅终止自己启动的精确 Agent 子进程。
- Agent 未打包、启动失败或不支持的平台时，UI 明确显示状态并使用进程内只读回退。

## IPC 安全边界

- Windows 当前用户命名管道，使用 `PipeOptions.CurrentUserOnly`。
- 5 秒握手超时、3 秒连接超时、单帧最大 1 MiB。
- 先交换版本化 hello/welcome，再仅流式传送 `HardwareSnapshotDto`。
- Agent welcome 必须显式确认 `readOnly: true`；没有控制、路径、Provider 选择或风扇曲线输入帧。
- 客户端连接中断时保留 UI 进程并尝试重连；Agent 客户端断开后继续监听。

## 风扇与控制边界

- 本版本继续显示 GPU RPM/驱动公开的占空比及 LibreHardwareMonitor 非 GPU 风扇 RPM。
- 安静、均衡、性能档位仅显示已经验证的说明性曲线；不保存到硬件，也不向 Agent 发送控制请求。
- 真实写入必须等待设备白名单、每通道识别、校准、最低转速、迟滞、斜率限制、看门狗、单 owner 锁和实机回退验证完成。

## 发行物

- 便携包与 MSI 均包含 `TuringInsight.exe` 和 `TuringInsight.Agent.exe`。
- 主程序、Agent、安装器和所有数据库操作均不需要管理员权限。
- Windows 10 1809 及以上与 Windows 11 为当前支持目标。

## 验收

- Release 解决方案构建、格式检查和全部自动测试通过。
- 命名管道端到端测试覆盖握手、只读快照、客户端不可用时的可恢复 I/O 错误。
- Agent 独立进程可使用 `--local --pipe 名称` 启动并保持监听。
- MSI 解包后的 Agent 与便携版中同名文件一致。
