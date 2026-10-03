# 图灵洞见（TuringInsight） 0.4 Preview 技术说明

> 状态：已实现并完成发布验证  
> 日期：2026-08-26  
> 许可证：GPL-3.0-or-later

## 本版目标

0.4 Preview 集中解决设置页“看得到但不生效”的问题。在保持完全只读、不提权、不写硬件的前提下，将采样间隔、历史窗口和模拟故障场景全部接入会话运行时。

## 已实现设置

| 设置 | 可选值 | 生效范围 | 持久化 |
|---|---|---|---|
| 采样间隔 | 0.5、1.0、2.0 秒 | 下一个采样周期 | 否 |
| 历史窗口 | 5、10、30 分钟 | 立即更新缓冲容量和标签 | 否 |
| 模拟故障 | 正常、传感器过期、风扇断连 | 下一个模拟快照 | 否 |

“会话生效”表示关闭应用后恢复默认值：1 秒采样、5 分钟历史、正常模拟场景。本版没有在用户目录写入配置文件。

## 线程与生命周期

`InMemoryTelemetrySettings` 位于 Application 层，使用原子读写保存采样间隔与历史窗口：

```text
UI command
   │
   ├─ SetSamplingInterval ─> sampling loop reads next delay
   │
   └─ SetHistoryWindow ────> UI trims buffers and refreshes labels
```

采样循环不再把 UI 固定绑定到 `SamplingCoordinator.StreamAsync` 的构造间隔，而是每次：

1. 调用 `CaptureOnceAsync` 合并真实与模拟 Provider。
2. 在 UI 线程应用 Snapshot。
3. 读取当前会话采样间隔并等待。
4. 取消或窗口关闭时立即结束。

Agent 的流式输出仍使用 `SamplingCoordinator.StreamAsync`，因此 UI 动态设置不会影响独立 Agent。

## 动态历史容量

容量按以下公式计算：

```text
ceil(history_window_seconds / sampling_interval_seconds)
```

示例：

| 采样 | 历史 | 最大点数 |
|---:|---:|---:|
| 0.5 秒 | 5 分钟 | 600 |
| 1 秒 | 10 分钟 | 600 |
| 2 秒 | 30 分钟 | 900 |

Application 层对通用设置设置了 10,000 点安全上限。UI 公开组合最高为 3,600 点（0.5 秒、30 分钟），不会无限增长。

当容量缩小时，CPU、GPU 和 CSV 历史缓冲立即从最旧数据开始裁剪；当容量增大时，保留现有数据并继续填充。缺失或非当前读数仍不补 0。

## UI 状态同步

以下内容随设置同步刷新：

- 顶部 `LOCAL + SIM / x.x S` 状态。
- 性能页 `LIVE / x.x S`。
- 总览、性能和历史页的滚动窗口标题。
- 历史图左侧范围标签。
- `当前点数 / 最大点数`。
- 设置页 Runtime Truth。
- 设置按钮选中高亮与自动化名称。

所有设置按钮都执行真实命令，不再显示 `NOT APPLIED`。风扇档位按钮仍明确是策略曲线预览，因为当前版本没有硬件写入后端。

## 安全边界

- 设置只影响采样节奏、内存队列或模拟 Provider。
- 不创建配置文件、注册表项、服务、驱动或计划任务。
- 不改变本机 CPU/GPU 性能策略。
- 不发送风扇、EC、WMI、SMBus、功耗或超频写入。
- 关闭窗口会取消采样任务并释放会话设置。

## 验证基线

- Domain tests：31。
- Application/Contracts tests：50。
- 总计：81。
- Release 构建和格式检查为 0 警告、0 错误；已生成并实际启动 0.4 Windows 包。

0.3 的真实 CPU/内存/网络、历史告警、严格控制契约和故障 fixture 全部保留。完整底层数据源与硬件安全说明见 `product-specification-v0.3.md`。
