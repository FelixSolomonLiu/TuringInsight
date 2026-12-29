# 图灵洞见（TuringInsight）1.3.3 r41 执行状态

> 记录日期：2026-09-22。本文件区分已由代码和自动化证明的结果，与必须在目标物理设备完成的验收；不把历史截图、模拟数据或旧版本结果当成本修订实测。

## r41 已完成并自动验证

| 范围 | 已交付内容 | 自动证据 |
| --- | --- | --- |
| UI 质量 | 五个总览圆环、性能/散热摘要按 1080px 最小窗口内容宽度压缩；所有次要读数截断而非相互覆盖 | `UiLayoutContractTests` + Avalonia Release XAML 编译 |
| 传感器与历史 | 传感器表从 `300px` 侧栏收紧为 `260px`，表格的收藏、编辑、数值和质量列有固定非重叠尺寸；历史工具栏改为可换行双带 | `UiLayoutContractTests` |
| 设置与恢复 | 修复设置页配置恢复行未声明第 4 网格行的问题；支持“选择备份文件”并在读取前执行大小、路径与 schema 验证 | `ConfigurationBackupServiceTests` |
| 迁移与恢复 | 设置、传感器目录和告警规则升级为 schema 2；schema 1 文件被规范化迁移，未来未知 schema 被安全拒绝 | 偏好与配置备份测试 |
| 可访问性 | `Ctrl+1` 至 `Ctrl+8` 可切换八个页面；导航、设置和时间范围按钮提供键盘焦点边界 | Release 编译；快捷键仅在 Ctrl 修饰时触发，不影响文本输入 |
| 数据可信度 | CPU/网络在超过 15 秒采样间隙后重置累计计数器基线；缺失读数保持 `--` | `RuntimeSystemTelemetryProviderTests`、`TelemetryContinuityTrackerTests` |
| 安全边界 | 所有 Provider、Agent、恢复、历史维护和诊断路径均没有风扇/功耗/电压/超频/EC 写入 | `ReadOnlyHardwareControlPolicyTests`、发布构建检查 |

## 自动门结果

- Release 构建：0 警告、0 错误。
- 领域测试：31/31 通过。
- 应用与 UI 服务测试：161/161 通过。
- 合计：192/192 通过。
- 格式校验和便携包验证在打包时再次执行；包内 `EXECUTION_STATUS.md` 与此文件相同。

## 当前 Windows 主机的 r41 只读快照

- 运行方式：`TuringInsight.Agent.exe --local --once --interval-ms 500`；未启用模拟回退。
- 协议 / 设备 / 传感器 / 读数：1.0 / 13 / 61 / 61。
- 质量：49 `good`、2 `estimated`、10 `unavailable`；`simulated` 读数为 0。
- Provider：`runtime-system`、`runtime-storage` 为 `healthy`；本机 `runtime-gpu` 与 `lhm-runtime` 为 `degraded`；未运行 LHM Web Server 时 `lhm-loopback` 为 `unavailable`。
- `estimated` 的 GPU 忙碌度和显存仍由 Windows 驱动聚合，界面不会将它们宣传为硬件传感器精确值；未公开的 CPU/SSD 温度和非 GPU 风扇 RPM 保持 `--`。
- r41 ZIP 的可核验 SHA-256 位于发行包旁的 `TuringInsight-1.3.3-win-x64-portable-r41-SHA256SUMS.txt`；不将哈希写回 ZIP 内部，避免“文档变化导致自身哈希变化”的循环。

## r41 不会伪造的事项

下列项目不可能由无显示器、无 Win10 设备、没有同一时刻 HWiNFO 的自动化会话替代。它们是 r41 便携候选的实际签发前验收项，而不是“未发现问题即通过”。

1. 在相同 10 秒窗口内对比 HWiNFO/任务管理器：CPU、GPU、内存、磁盘读写/活动、网络、温度和风扇；对不上时按传感器 ID、来源与单位修正，不能用常量或 SIM 填补。
2. 在 Win10 1809+ x64 和 Win11 x64 的真实显示器上验证 100/125/150% DPI、单/双显示器、分辨率切换与窗口位置恢复。
3. 实际睡眠后唤醒，确认第一帧 CPU/网络为基线重置、连续下一帧恢复；“检测到间隙”不能单独宣称完成了睡眠测试。
4. 连续运行至少 30 分钟，手动检查托盘菜单、首次最小化“记住选择”、快捷键、配置导入/安全默认恢复和内存/CPU 占用。
5. 风扇控制仍不在本修订范围。若未来获得明确授权，必须另行实现权限检测、设备白名单、恢复默认、风险确认和不可篡改操作日志；不能以显示 RPM 作为“控制已完成”。

## 当前结论

r41 是 Windows x64 的便携候选修订：自动化可证明的 UI、配置恢复、数据间隙与只读安全改进已完成；跨设备硬件、睡眠、DPI、多显示器和 HWiNFO 同时对照仍待真实环境验收。当前主机未发现运行中的 HWiNFO 进程或常见安装路径，因此本修订没有新增伪造的同刻对照记录。
