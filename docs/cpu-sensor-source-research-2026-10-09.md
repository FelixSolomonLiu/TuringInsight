# CPU 温度、封装功率与风扇 RPM：Windows 真实数据来源评估

研究日期：2026-10-09。范围：图灵洞见 / TuringInsight 的 Windows 10/11 台式机和笔记本**只读**监控。本文是来源与架构建议，不代表任何机器已经实测通过，也不授权驱动安装或风扇写入。

## 结论

没有证据表明 Windows 提供一个跨 Intel/AMD、跨 OEM 固件的通用 API，能同时稳定返回 **CPU Package 温度、CPU Package 功率、实际风扇 RPM**。Windows 的 ACPI 热区是固件定义的热管理区域，不等同于 CPU 封装传感器；`Win32_Fan.DesiredSpeed` 是“请求速度”，不是实测速率。把这些值改名为 CPU 温度或风扇实测会制造假数据。来源：[Microsoft Windows thermal design guide](https://learn.microsoft.com/en-us/windows-hardware/design/device-experiences/design-guide)、[Microsoft `Win32_Fan` 文档](https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-fan)。

建议保留已集成的 [LibreHardwareMonitor（LHM）](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/master/README.md) 作为默认的跨厂商只读来源。其官方说明覆盖主板、Intel/AMD CPU、GPU、存储，并明确部分传感器需要管理员权限。当前仓库的 0.9.6 与查询时的[官方最新稳定版](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases)一致，因此“盲目升级 LHM 包”不是首选修复。[PawnIO](https://github.com/namazso/PawnIO) 的驱动/模块可扩展底层访问，但“已安装/服务运行”只证明入口存在，不证明该机型的 CPU、EC、风扇通道已公开或映射正确。最后一句是基于硬件/固件差异和 LHM 能力的工程推断，不是官方对所有机型的保证。

## 方案对比

| 来源 | 可用于什么 | 不能承诺什么 / 代价 | 建议 |
| --- | --- | --- | --- |
| LHM 0.9.6 + 授权的只读 Agent + 正式 PawnIO | 跨多厂商枚举 CPU 温度/功率及主板风扇等可见传感器；LHM 官方支持嵌入库。见 [LHM README](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/master/README.md)、[LHM 官方版本](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases)。 | 型号、BIOS、权限及硬件通道决定是否存在；风扇节点可能不是 CPU 风扇。底层采集崩溃须隔离。 | **默认主路径**；每个值保留 SensorId、设备名、来源、采样时间和缺失原因。 |
| Windows ACPI/WMI 热区和 `Win32_Fan` | 可作“热区温度”或风扇设备发现的辅助诊断。[ACPI 热区定义](https://learn.microsoft.com/en-us/windows-hardware/drivers/bringup/acpi-defined-devices)；[Win32_Fan](https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-fan)。 | ACPI 区域不必是 CPU Package；`DesiredSpeed` 不是 RPM 实测，`SetSpeed` 未实现。 | **不能补 CPU Package 或实测 RPM 的空位**；如显示，必须用“ACPI 热区”原名并带来源。 |
| Intel PCM / AMD uProf 等厂商分析器 | 可作为对应平台的交叉验证与特定机型实验。例如 [Intel PCM Windows HOWTO](https://github.com/intel/pcm/blob/master/doc/WINDOWS_HOWTO.md)、[AMD uProf power profiling](https://www.amd.com/en/developer/uprof/uprof-power-profiling.html)。 | Intel PCM Windows 路径涉及管理员与 MSR 驱动；[其 FAQ](https://github.com/intel/pcm/blob/master/doc/FAQ.md)说明部分客户端处理器不支持所需计数器。AMD [发行说明](https://docs.amd.com/r/en-US/63856-uProf-release-notes/Power-Profiling?contentId=QavRMQX1S_~Y2QqIKwZ5kw)甚至注明 Windows Power Profile API 有问题。均不是轻量、跨厂商、零驱动替换。 | 诊断/对照，**不作为现阶段默认生产后端**。 |
| 用户自装 HWiNFO 的界面；或经授权的 HWiNFO SDK | 很强的实机人工对照能力。官方提供[共享内存接口](https://www.hwinfo.com/forum/threads/shared-memory-support.18/)与[商业 SDK](https://www.hwinfo.com/sdk/)。 | [现行许可](https://www.hwinfo.com/files/license.pdf)限制将 HWiNFO 随第三方软件嵌入/捆绑，以及绕过共享内存限制；官方[共享内存接口条款](https://www.hwinfo.com/forum/threads/shared-memory-support.18/)也对第三方用途设限。作者说明用户自己的 Pro 许可不能覆盖向第三方用户分发的集成，[此场景应洽谈 SDK](https://www.hwinfo.com/forum/threads/commercial-use-help.9415/)。 | **先用 HWiNFO 界面作人工验收基准**；不接入其共享内存或捆绑软件，除非先落实适用的书面授权。 |
| Lenovo/OEM 官方诊断与性能模式 | 对对应机型可提供温度/风扇交叉验证。联想[诊断工具指南](https://download.lenovo.com/pccbbs/thinkvantage_en/ldiag_5.23.2_windows_user_guide.pdf)指出热监控可显示“部分”设备温度和风扇速度；[Lenovo Vantage 运行模式](https://download.lenovo.com/pccbbs/pubs/loq_15_16/html_en/EN/intro_operation_mode_legion.html)由固件/OEM 管理风扇上限。 | 并无从这些资料得出 82JQ 或所有台式机存在公开、稳定的第三方传感器 API。不要通过未文档化 EC 寄存器猜测并写入。 | 单机验证与 OEM 支持通道，不做泛化默认方案。 |

## 对当前缺值与崩溃最有效的改法

1. **先区分“采集进程死亡”与“本机无传感器”。** CPU 利用率/频率可仍从其他来源更新，不能据此推断 CPU Package 后端健康。每项读数记录 `source / hardwareId / sensorId / sample timestamp / last error`；界面区分“Agent 未启动、已崩溃、无权限、驱动不可用、未暴露、过期”。这是建议的产品诊断契约，不是对当前实现状态的断言。
2. **把不可信原生调用按故障域隔离。** NVIDIA NVML 的 GPU 读取不应与 CPU LHM 采集共死；优先放到单独辅助进程，主界面和 CPU Agent 即使它异常退出仍继续。为子进程设置握手/超时、指数退避、连续崩溃后的暂时熔断和最近一次错误码；不要用 `try/catch` 伪装能从 `0xC0000005` 安全恢复。.NET 官方称损坏进程状态异常默认不交给普通捕获，且不建议在该状态继续执行：[Microsoft .NET 异常迁移说明](https://learn.microsoft.com/en-us/dotnet/framework/migration-guide/net-framework-4-migration-issues)、[属性文档](https://learn.microsoft.com/en-us/dotnet/api/system.runtime.exceptionservices.handleprocesscorruptedstateexceptionsattribute?view=netframework-4.7.2)。崩溃归因仍需 WER dump 验证，不能仅凭同一时刻日志把 NVML 定为最终根因；[微软的按应用 LocalDumps 机制](https://learn.microsoft.com/en-us/windows/win32/wer/collecting-user-mode-dumps)可供**用户同意后**诊断，注意转储可能含隐私信息。
3. **只做有证据的来源回退。** CPU 温度优先明确标识的 Package / Tctl-Tdie 等 CPU 节点；功率优先 Package Power；RPM 只有能映射到 CPU 风扇/CPU_FAN 或 OEM 文档证实时才标“CPU 风扇”。其它主板风扇另列设备名。缺值显示“未读取”，不从 GPU 温度、负载、ACPI 热区、额定 TDP、风扇控制百分比推算。此处是质量规则，需通过跨机样本验证具体优先级。
4. **逐机同刻验收。** 至少记录 CPU 型号、主板/笔记本型号、BIOS、LHM/PawnIO/Agent 状态、操作系统/DPI、原始传感器目录，与 HWiNFO/联想官方诊断同刻截图。分 82JQ 与其他台式机分别对照，不把一台机器的 SensorId 硬编码成通用映射。HWiNFO 是否有值、LHM 是否有值、应用是否映射到 UI 是三个不同问题。

## 安全边界与未决事项

- 只从 [LHM 官方发布页](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases)及 [PawnIO 官方项目/站点](https://github.com/namazso/PawnIO)获取组件；核查签名、哈希、版本和 Windows 安全策略。PawnIO 是内核驱动，不应静默安装；只读采集权限与日后风扇控制写权限应分开征求。PawnIO 源码许可证还需在再分发前审查，[项目 README 载明 GPL 与例外](https://github.com/namazso/PawnIO/blob/master/README.md)。
- 本研究不保证 PawnIO 对 82JQ 或任意台式机暴露 CPU 封装功率/风扇 RPM，也不保证 HWiNFO 与 LHM 对同名传感器使用同一口径。必须查看原始传感器名称和单位，再定义“真实”映射。
- 后续若考虑 HWiNFO SDK 商业集成，应先联系 HWiNFO 取得书面许可；在此之前仅把用户自行运行的 HWiNFO 当验收参照。[官方 SDK](https://www.hwinfo.com/sdk/)、[官方许可](https://www.hwinfo.com/files/license.pdf)。
