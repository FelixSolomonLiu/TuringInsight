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

## 帧与握手

所有帧都是长度前缀 JSON，单帧上限 1 MiB：

1. 客户端发送 `AgentPipeHelloDto`，包含协议版本和最多 128 字符的客户端名称。
2. Agent 验证版本兼容性，返回 `AgentPipeWelcomeDto`，明确 `readOnly: true`。
3. Agent 持续发送 `HardwareSnapshotDto`；不存在控制、文件路径、Provider 名称或风扇曲线输入帧。

连接、握手、JSON 解析、版本或帧长度失败均关闭本次会话。客户端会丢弃已断开的管道，下一次读取自动重连；Agent 则继续等待下一客户端。

## 安全规则

- 仅限本机命名管道；不监听 TCP/HTTP 端口。
- 使用账户级 ACL 和版本化只读握手；不定义任何硬件写入帧。由于 Windows 的 `CurrentUserOnly` 会同时校验提权级别，提权 Agent 模式不使用该标志。
- 握手超时为 5 秒，客户端连接超时为 3 秒。
- 帧的最大长度固定为 1 MiB；未知 JSON 字段、空帧和畸形长度均拒绝。
- IPC 模块不会解释或转发 `HardwareControlRequestDto`。真实控制仍由后续白名单、设备校准、看门狗和实机验证阶段单独评审。
