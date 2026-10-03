# 为图灵洞见（TuringInsight）贡献

感谢参与图灵洞见（TuringInsight）。硬件监控和控制会跨越普通应用、系统服务、驱动与固件边界，因此可维护性和失效安全优先于快速扩大设备覆盖。

## 开始之前

- 小型文档、测试和纯 UI 修复可以直接提交。
- 新 provider、IPC 变更、权限提升、后台服务、设备写入或第三方代码引入，必须先建立设计讨论。
- 风扇、泵、功耗、频率、电压、EC、SMBus、USB/HID 写入必须附威胁分析、支持矩阵、恢复路径和真实硬件测试计划。
- 不要提交来源不明的寄存器表、反编译代码、厂商 SDK 文件、固件、密钥、证书或不允许再分发的配置数据库。

## 开发环境

需要 .NET 10 SDK。首次构建：

```powershell
dotnet restore HardwareDashboard.sln --configfile NuGet.config
dotnet build HardwareDashboard.sln -c Debug --no-restore
dotnet test HardwareDashboard.sln -c Debug --no-build
```

完整说明见 [docs/development.md](docs/development.md)。

## 分层规则

- `Domain` 不依赖 UI、平台 API、文件系统、网络、时钟实现或 provider SDK。
- `Contracts` 只包含可版本化的跨进程数据契约；不得泄露平台句柄或 SDK 类型。
- `Application` 编排用例并依赖抽象，不直接调用 WMI、sysfs、IOKit、NVAPI 等平台 API。
- `Agent` 托管 provider 和未来的权限边界；提权代码应尽可能小。
- `UI` 只经 Application/Contracts 获取数据或请求操作，不直接写硬件。
- provider 不得把原始、不可信的设备值直接映射为 UI 可执行命令。

若改动会反转以上依赖方向，应先新增或更新 ADR。

## 只读模拟优先

在 M1 完成前，功能必须能以模拟 provider 开发和测试。模拟器应：

- 使用固定 seed 或版本化 fixture，测试不能依赖墙上时钟和随机设备状态。
- 生成正常、边界、过期、缺失、乱序和热插拔数据。
- 使用与真实 provider 相同的领域模型和 Contracts。
- 不访问真实硬件，不枚举可写节点，不请求管理员权限，也不调用外部控制工具。
- 对写入请求显式返回 `ReadOnly` 或 `Unsupported`。

不要通过在 UI 中隐藏按钮来模拟安全边界；Agent/Application 本身必须拒绝写入。

## 提交一个改动

1. 从最新主分支创建范围明确的分支。
2. 添加或更新测试和文档。
3. 运行构建、测试和格式检查。
4. 确认没有二进制、硬件快照中的序列号、用户名、路径或其他隐私数据。
5. 使用 DCO sign-off 创建提交。
6. 在 PR 中描述行为变化、风险、验证环境和回滚方式。

建议保持一个 PR 只解决一个问题。大规模机械重排应与功能修改分开。

## Developer Certificate of Origin（DCO）

本项目使用 [Developer Certificate of Origin 1.1](https://developercertificate.org/) 而不是 CLA。每个提交必须包含：

```text
Signed-off-by: Your Name <your.email@example.com>
```

最简单的方法是：

```powershell
git commit -s -m "Describe the change"
```

sign-off 表示你有权按照本项目许可证贡献该改动。它不是 GPG 签名，也不能由维护者替你添加。修正缺失的 sign-off 时，请在确认提交内容后重新签署或按维护流程补充；不要伪造他人身份。

## 代码与测试要求

- 启用 nullable 的项目不得通过无依据的 null 抑制绕过分析。
- 时间使用注入的时钟或时间戳；传感器数据必须标明采样时间与新鲜度。
- 单位应在领域边界标准化，禁止依靠 UI 字符串解释物理量。
- provider 的异常、超时和无权限状态必须转换成稳定的领域错误。
- 对硬件 ID、传感器名称和外部命令输出一律按不可信输入处理。
- 关键安全不变量必须有 Domain/Application 单元测试。
- 平台集成测试默认只读，并能在无相应硬件时安全跳过。

建议在提交前运行：

```powershell
dotnet build HardwareDashboard.sln -c Release
dotnet test HardwareDashboard.sln -c Release --no-build
dotnet format HardwareDashboard.sln --verify-no-changes
```

如果 `dotnet format` 修改了文件，请检查差异后再提交，不要把无关格式变化混入 PR。

## 新增 provider 的检查表

- [ ] 有唯一、稳定的 provider ID 和设备 ID 策略。
- [ ] 声明 `Read`、`Write`、`Experimental`、`RequiresElevation` 等 capability，而非猜测。
- [ ] 默认只读，未识别设备自动降级。
- [ ] 有超时、取消、资源释放和进程退出恢复。
- [ ] 不在高权限上下文解析复杂 UI 输入。
- [ ] 写入前重新读取设备状态并验证目标仍一致。
- [ ] 与其他控制软件冲突时拒绝获取写入 owner。
- [ ] 有模拟 fixture、故障注入与至少一套真实硬件验证记录。
- [ ] 第三方依赖、协议来源和许可证已加入 `THIRD_PARTY.md`。

## 风扇或泵控制改动的额外要求

此类 PR 必须证明：

- 曲线温度点严格递增，输出范围有效，并有保守最低占空比。
- 具备 kick-start、迟滞、升降速限制和传感器过期处理。
- provider/IPC/UI 崩溃、系统睡眠、用户注销或设备断开时能恢复固件自动模式或安全固定值。
- 看门狗在心跳丢失后进入安全状态。
- 不允许未经明确确认的 `0 RPM`，泵通道不得套用普通风扇默认值。
- 写入有审计记录且不包含不必要的个人或设备隐私信息。

详细边界见 [SECURITY.md](SECURITY.md)。

## 第三方代码和资料

引用或复制第三方实现前：

- 记录上游仓库、版本/提交、SPDX 许可证、原始文件与修改内容。
- 保留版权和许可证头。
- 确认许可证与 GPL-3.0-or-later 兼容。
- 不从论坛帖子、反编译输出或无许可证 gist 复制代码。
- 即使只通过外部进程或 API 集成，也要记录运行时依赖和安全边界。

具体规划见 [THIRD_PARTY.md](THIRD_PARTY.md) 和 [ADR-0003](docs/adr/0003-third-party-provider-boundaries.md)。

## 行为与隐私

请保持专业、尊重和以证据为基础。日志、截图和硬件快照在提交前必须清除：

- 用户名、主机名和绝对路径；
- 序列号、MAC 地址、设备 UUID；
- 访问令牌、证书、密钥和完整环境变量；
- 可能包含个人信息的进程名或文件名。
