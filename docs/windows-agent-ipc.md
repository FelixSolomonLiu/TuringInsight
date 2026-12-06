# Windows 本地 Agent IPC（只读）

## 范围

本阶段提供 Windows 当前用户命名管道的只读遥测流。Agent 与 UI 使用已有的 `HardwareSnapshotDto` 和协议版本；传输层没有控制命令帧，也不会加载驱动、提升权限或写入任何硬件。

## 启动

在开发环境中启动本机只读 Agent：

```powershell
dotnet run --project src/HardwareDashboard.Agent/HardwareDashboard.Agent.csproj -- --local --pipe TuringInsight.Agent.v1 --interval-ms 1000
```

在发行包中，也可以使用 `TuringInsight.exe --agent` 只为当前一次启动强制启用 Agent；设置页的开关会在后续启动中持久生效。

管道由当前 Windows 用户创建，并使用账户级 ACL 允许未提权 UI 与提权 Agent 在同一账户下通信。Agent 长时间运行时，一个客户端断开不会终止 Agent；下一个客户端会重新握手后取得新的快照流。

## 生命周期、升级与降级

- UI 在启用设置后自动启动与 `TuringInsight.exe` 同目录的 `TuringInsight.Agent.exe`；Agent 是受 UI 父进程约束的子进程，不安装 Windows 服务、计划任务或驱动。
- 安装、升级和卸载由主程序安装包一次完成：Agent 与 UI 使用同一 `1.3.3+r144` 版本；卸载主程序即移除 Agent 文件。安装脚本会拒绝缺少 Agent 的发布载荷。
- 启动时可以请求一次 UAC 来取得只读高级传感器。若用户拒绝权限、文件缺失或管道不可用，UI 立即降级到进程内只读采样；不把失败伪装为真实数据。
- Agent 退出、管道读失败或 Windows 从睡眠/休眠恢复时，UI 合并重复事件、按指数退避安排恢复，并以当前用户只读模式尝试重新建立 IPC，避免故障时连续 UAC 弹窗。
- 生命周期审计写入用户本地 `agent.log` 与 `application.log`，仅包含时间、进程结果、恢复原因和异常类型；不会写入遥测数值、设备清单或用户配置。

## 帧与握手

所有帧都是长度前缀 JSON，单帧上限 1 MiB：

1. 客户端发送 `AgentPipeHelloDto`，包含协议版本和最多 128 字符的客户端名称。
2. Agent 验证版本兼容性，返回 `AgentPipeWelcomeDto`，明确 `readOnly: true`。
3. Agent 持续发送 `HardwareSnapshotDto`；不存在控制、文件路径、Provider 名称或风扇曲线输入帧。

连接、握手、JSON 解析、版本或帧长度失败均关闭本次会话。客户端会丢弃已断开的管道，下一次读取自动重连；Agent 则继续等待下一客户端。

## 安全规则

- 仅限本机命名管道；不监听 TCP/HTTP 端口。
- 使用账户级 ACL 和版本化只读握手；不定义任何硬件写入帧。由于 Windows 的 `CurrentUserOnly` 会同时校验提权级别，提权 Agent 模式不使用该标志。
- 客户端连接最多等待 3 秒，连接加握手合计最多等待 5 秒。图灵洞见桌面端等待下一完整快照最多 5 秒。通用客户端默认等待 65 秒，以支持独立 Agent 的 60 秒采样档。
- 快照最多允许落后本机墙钟 15 秒或领先 5 秒，同连接须采用严格递增序号。断线后新连接重新建立序号基线。
- 帧的最大长度固定为 1 MiB；未知 JSON 字段、空帧和畸形长度均拒绝。
- IPC 模块不会解释或转发 `HardwareControlRequestDto`。真实控制仍由后续白名单、设备校准、看门狗和实机验证阶段单独评审。
