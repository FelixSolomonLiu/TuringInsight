# ADR-0001：分层 UI 与本地 Agent 架构

- 状态：已接受
- 日期：2026-08-23

## 背景

图灵洞见（TuringInsight）需要共用跨平台 UI，同时访问差异很大的 Windows、Linux 和 macOS 遥测来源。未来部分风扇/泵控制可能需要管理员权限、设备 ACL、原生库、外部工具或驱动。让 UI 直接持有这些权限会扩大攻击面，并使崩溃恢复、设备所有权和许可证隔离变得困难。

## 决策

采用五个逻辑层：

1. `Domain`：纯领域模型、安全不变量、单位和 capability。
2. `Contracts`：UI/Agent 间的版本化 DTO、命令和事件。
3. `Application`：用例、采样编排、缓存、曲线验证和 provider 抽象。
4. `Agent`：provider 宿主、IPC、资源所有权、权限和审计边界。
5. `UI`：Avalonia 展示和交互，不直接访问硬件。

真实硬件接入由 provider adapter 完成。provider 必须按具体设备和通道报告 capability；上层不按操作系统、厂商名或传感器名称猜测可写性。

UI 默认以普通用户运行。Agent 在只读阶段也以普通用户运行。未来如确需提权，优先把权限限制在单个 provider 子进程或极小模块，而不是提升整个 Agent。

IPC 首先保持本机：Windows 使用有 ACL 的命名管道，Linux/macOS 使用权限受控的 Unix domain socket。首版不提供远程写入。

## 依赖规则

```text
UI/Agent -> Application -> Contracts -> Domain
Agent -> platform provider adapters
```

- Domain 不引用平台、UI 或序列化实现。
- Contracts 不暴露 SDK 类型、指针、句柄或原始设备路径。
- Application 通过接口调用 provider。
- UI 不引用具体 provider。
- Agent 必须再次验证所有来自 UI 的命令。

## 安全原则

- capability 驱动而非平台驱动。
- 读写能力分离；发现设备不得产生写入。
- 一个物理设备只有一个写入 owner。
- provider 失败彼此隔离，UI 退出不影响安全恢复。
- 复杂内容解析留在低权限进程。
- 未知设备、协议版本不兼容或权限不足时降级为只读。

## 结果

### 正面

- 最大化 UI、领域和测试代码的跨平台复用。
- 可以在没有真实硬件时用模拟 provider 开发。
- 缩小未来特权代码和第三方驱动的影响范围。
- 支持外部进程型 GPL 后端及原生库型 provider 的不同集成方式。

### 代价

- 需要维护 Contracts 版本与 IPC。
- 进程边界增加部署、诊断和错误处理工作。
- 无法把平台 SDK 对象直接传给 UI，需要显式 DTO 映射。

## 被否决方案

### UI 直接访问所有硬件 API

否决，因为会让 UI 获得过多权限，并使崩溃、升级和控制恢复不安全。

### 单一跨平台硬件库处理全部设备

否决，因为各平台的传感器、权限和控制机制差异过大，也不存在覆盖目标硬件且许可证、安全模型均合适的单一依赖。

### 首版开放本地 HTTP/TCP 服务

否决，因为增加认证、CORS、TLS、端口暴露和远程攻击面；本机 IPC 足以满足首个版本。
