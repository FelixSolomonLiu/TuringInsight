# 第三方组件与复用规划

本文记录图灵洞见（TuringInsight）当前直接依赖、候选硬件后端和允许的复用边界。它不是完整的法律意见；发布前必须以锁定版本的实际包元数据、许可证文件和 SBOM 为准。

项目整体许可证为 GPL-3.0-or-later。所有合入或随发行物分发的组件必须具备兼容许可证，并满足通知、源码、修改说明和再分发义务。

## 当前直接依赖

| 组件 | 当前版本 | 用途 | 预期许可证 | 状态/要求 |
|---|---:|---|---|---|
| .NET | 10 | 运行时和 SDK | MIT 及随附第三方声明 | 已采用；发布时保留运行时 notices |
| Avalonia | 12.1.1 | 跨平台 UI | MIT | 已采用；保留版权与许可证 |
| Avalonia.Desktop | 12.1.1 | 桌面后端 | MIT | 已采用 |
| Avalonia.Themes.Fluent | 12.1.1 | Fluent 主题 | MIT | 已采用 |
| Avalonia.Fonts.Inter | 12.1.1 | Inter 字体封装 | 需同时核对包与字体许可证 | 已采用；发布前核验字体文件的 SIL OFL/notice |
| IBM Plex Sans / Mono | `763c36ef9117782905ae010056dfbe8fd2653a25` | 主界面拉丁文字、实时数值与 HUD 等宽数字 | SIL OFL-1.1 | 已采用；仅分发 Regular/Medium/SemiBold TTF；许可证见 `LICENSES/IBM-Plex-OFL-1.1.txt` |
| Noto Sans CJK SC | `f8d157532fbfaeda587e826d4cd5b21a49186f7c` | 简体中文界面字形与缺字回退 | SIL OFL-1.1 | 已采用可变 TTF；许可证见 `LICENSES/Noto-CJK-OFL-1.1.txt` |
| Lucide Icons | `2f44fd7ca3943a86f73de4416ab316c8261eb232` | 导航、硬件、传感器及上下行图标；复用 SVG 几何路径 | ISC；部分 Feather 派生图标为 MIT | 图标另有来自 Icônes 的 Lucide 集合数据，原稿见 `docs/design/lucide-icons/`；ISC 及 Feather MIT 完整许可见 `LICENSES/Lucide-ISC.txt` |
| AvaloniaUI.DiagnosticsSupport | 2.2.3 | Debug 诊断支持 | 待从锁定包核验 | 仅 Debug；未经许可证核验不得进入 Release 发行物 |
| CommunityToolkit.Mvvm | 8.4.2 | MVVM 基础设施 | MIT | 已采用 |
| Microsoft.Data.Sqlite | 10.0.11 | 当前用户目录中的长期遥测历史数据库 | MIT；原生 SQLite 组件需随锁定包 notices 一并核验 | 已采用；参数化 SQL、私有连接、30 天保留、行数与文件体积上限 |
| LibreHardwareMonitorLib | 0.9.6 | Windows 可选的 CPU 温度/功耗、存储温度和非 GPU 风扇 RPM 只读遥测 | MPL-2.0；发布时随锁定包再次核验传递依赖与许可证 | 已采用；仅调用 `Computer.Open`、`Update` 和传感器读取，不调用任何 `Control`、参数写入或风扇曲线 API；不提权、不安装服务；无法读取时明确报不可用 |
| xUnit | 2.9.3 | 测试 | Apache-2.0 | 仅开发/测试 |
| Microsoft.NET.Test.Sdk | 17.14.1 | 测试宿主 | 需从锁定包核验 | 仅开发/测试 |
| coverlet.collector | 6.0.4 | 覆盖率 | MIT | 仅开发/测试 |
| xunit.runner.visualstudio | 3.1.4 | 测试适配器 | Apache-2.0 | 仅开发/测试 |
| WiX Toolset | 4.0.6 | 生成 Windows Installer MSI | Microsoft Reciprocal License (MS-RL) | 仅构建/验证工具；固定安装在 `work/wix`，不随应用、MSI 或便携包分发 |
| PresentMon Console | 2.6.0 | Windows 游戏逐帧 ETW 采集，用于真实 FPS、帧时间与 1% Low | MIT | 随 Windows 便携包分发固定的官方 x64 单文件；SHA-256 `B2A706BC6AD475749E3B7E3409263AA1E6906D45BDCF993F6DBC0F660188F1AF`；只读取帧事件，不注入游戏，不启用上游注入实验功能；许可证见 `LICENSES/PresentMon-MIT.txt` |
| Intel Graphics Control Library (IGCL) 头文件 | `native/third_party/igcl/igcl_api.h` | Windows Intel Arc / Xe 原生只读 GPU 遥测 ABI 声明 | MIT | 仅编译期头文件，运行时动态加载系统已有 `ControlLib.dll`，不静态链接或分发厂商 DLL；许可证见 `native/third_party/igcl/LICENSE` |
| AMD ADLX SDK 头文件 | `v2.0.0.125` (`native/third_party/adlx/`) | Windows AMD Radeon 原生只读 GPU 遥测 ABI 声明 | MIT | 仅编译期头文件，运行时动态加载系统已有 `amdadlx64.dll`（失败时回退至 `atiadlxx.dll` ADL2），不静态链接或分发厂商 DLL；许可证见 `native/third_party/adlx/LICENSE` |

“预期许可证”必须由自动生成的依赖清单复核，不能作为发行审核的唯一依据。

## 可选系统接口（不随发行物分发）

| 接口 | 用途 | 分发状态 | 边界 |
|---|---|---|---|
| Windows PDH / DXGI | CPU、GPU、显存与物理磁盘只读遥测 | Windows 系统组件，不打包 | 只调用查询接口，不提权、不写设备 |
| NVIDIA NVML | NVIDIA GPU 温度、功耗与驱动公开的风扇只读指标 | 来自用户已安装的 NVIDIA 驱动；项目不复制或分发 `nvml.dll` | 仅声明查询函数；未导入设备命令或设置函数；缺失时安全降级 |
| LibreHardwareMonitor 0.9.6 Web Server | CPU、存储、主板、GPU 和风扇的聚合指标与可搜索只读目录 | 用户单独安装并运行；项目不复制其 Web Server 程序或配置 | 作为直接库读取不可用时的可选后备；只对固定 `http://127.0.0.1:8085/data.json` 发起 GET；禁用代理和重定向，不调用可写 `/Sensor`，排除 Control，2 MiB/750 ms/JSON 深度及 1,024 传感器限制；默认不使用模拟后备 |

NVML 的许可和再分发条款属于用户安装的 NVIDIA 驱动。本项目的自有 GPL 代码只在运行时按名称加载系统已有 DLL，不捆绑 NVIDIA SDK、头文件、二进制或示例代码。

## 候选硬件项目

| 项目 | 平台/能力 | 上游许可证 | 规划方式 | 状态与限制 |
|---|---|---|---|---|
| [lm-sensors](https://github.com/lm-sensors/lm-sensors) / libsensors | Linux hwmon 温度、RPM、电压等 | libsensors LGPL-2.1；其余 GPL-2.0 | 优先动态链接 libsensors 或实现隔离 adapter | 候选；M2 只读。`sensors-detect`、`pwmconfig`、`fancontrol` 不在 M2 自动执行 |
| [liquidctl](https://github.com/liquidctl/liquidctl) | Windows/Linux/macOS USB AIO、泵和风扇控制器 | GPL-3.0-or-later | 优先作为用户可选的独立进程，以结构化 JSON/受控参数调用 | 候选；M2 仅 `list/status`。写入与 `--unsafe` 选项需独立评审；检查并发 owner |
| [LACT](https://github.com/ilya-zlobintsev/LACT) | Linux GPU 遥测与控制架构 | MIT | 可借鉴或按文件复用，保留版权、来源、提交和修改记录 | 候选；先只读 GPU provider。仍需审计其每个依赖和厂商 API 条款 |
| [CoolerControl](https://github.com/codifryed/coolercontrol) | Linux 完整散热 daemon、策略和 REST API | GPL-3.0-or-later | 学习能力模型、profile、迟滞、看门狗；或作为独立已安装服务对接 | 参考/可选集成；不在未记录 provenance 时复制代码 |
| [NBFC-Linux](https://github.com/nbfc-linux/nbfc-linux) | Linux 笔记本 EC/ACPI 风扇 | GPL-3.0 | 只考虑用户主动安装的外部 provider，经 JSON Unix socket 对接 | 高风险、默认禁用；不得直接导入整个机型配置库，直到许可证和硬件安全评审完成 |
| LibreHardwareMonitor | Windows 传感器与控制库 | MPL-2.0 | 固定 `LibreHardwareMonitorLib` 0.9.6 直接库依赖，另保留 Web Server 只读后备 | 仅只读传感器聚合；不调用 Control、不请求管理员权限、不安装服务或驱动；真实值为缺失/异常时不使用模拟替代 |
| Apple Mach/IOKit 公共 API | macOS CPU/系统只读指标 | 平台 SDK 条款 | 自有 provider，不引入私有 SMC 写入实现 | M2 候选；首版 macOS 内置 provider 保持只读 |

CoreCtrl 的官方源码主要托管于 GitLab。本项目在完成官方来源、许可证和维护状态审核前不从非官方 GitHub 镜像复制或依赖其代码。

## 复用等级

### A：直接库依赖

仅适用于许可证兼容、API 稳定、供应链可固定且安全边界清晰的组件。必须记录版本、哈希、许可证、传递依赖和运行权限。

### B：独立进程或系统服务

适用于 Python 工具、GPL 后端或已有成熟 daemon。集成层必须：

- 使用参数数组而不是拼接 shell 命令；
- 固定可执行文件发现规则并验证来源；
- 有超时、取消、输出大小限制和结构化解析；
- 默认只读，明确展示外部依赖版本；
- 处理另一个控制程序已经拥有设备的情况。

进程隔离不会自动解决许可证问题；若捆绑、修改或形成单一组合发行物，仍需单独分析相应义务。

### C：协议或架构参考

可以研究公开文档和带许可证的源码来理解能力，但新实现不得无记录地逐行改写。设计文档需注明参考来源；复制代码、表格或配置时必须升级到 A 类 provenance 管理。

### D：不接受

- 无许可证或来源不明的代码、gist、论坛片段和设备数据库；
- 限制商业使用、限制领域使用或禁止修改的组件；
- 泄露的厂商 SDK、固件、密钥、签名材料或逆向工程成果；
- 要求关闭系统安全功能、加载未审计驱动或默认执行危险原始写入的依赖。

## 新依赖准入清单

- [ ] 记录规范名称、上游 URL、版本/提交和内容哈希。
- [ ] 确认 SPDX 标识、许可证文本、版权通知和传递依赖。
- [ ] 确认与 GPL-3.0-or-later 的组合/分发兼容性。
- [ ] 说明是构建、测试、运行时、可选插件还是外部工具。
- [ ] 描述需要的用户、组、capability、驱动和设备权限。
- [ ] 完成供应链、命令执行、解析、更新和卸载威胁分析。
- [ ] 提供离线和依赖缺失时的安全降级。
- [ ] 增加 SBOM、notice 和源码获取流程。
- [ ] 在 PR 和本文件中记录批准决定。

## 发行要求

每个发行物应生成或保存：

- NuGet 直接和传递依赖锁定清单；
- 运行时、字体、原生库、外部工具和驱动的 SBOM；
- `THIRD-PARTY-NOTICES` 及对应许可证文本；
- GPL/LGPL/MPL 要求的源码、修改说明或获取方式；
- 可重现的包版本和哈希；
- 未批准组件未进入产物的验证结果。

发行前应检查 `AvaloniaUI.DiagnosticsSupport` 等 Debug-only 包没有被错误打包。
