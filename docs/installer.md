# Windows 便携发行

图灵洞见（TuringInsight）1.3.3 使用 **Windows x64 便携包**发行。当前版本不生成、不提供、不验证 MSI；历史 MSI 文件不属于当前发行物。

## 使用方式

1. 解压 `TuringInsight-1.3.3-win-x64-portable-r45.zip` 到用户可写目录。
2. 双击 `TuringInsight.exe`。
3. 若不再使用，先从托盘菜单选择“退出”，再删除整个解压目录。

程序配置、历史与 Agent 日志独立存放在当前用户的应用数据目录。删除便携目录不会删除这些数据；设置页提供相应的数据维护入口。

便携包不会安装服务、驱动、计划任务、文件关联、开始菜单快捷方式或开机启动项，不要求管理员权限。开机启动只能由用户在设置中显式启用；首次最小化时可选择托盘行为并记住选择。

## 构建

从当前源码构建 r45 便携发行物：

```powershell
.\scripts\build-portable.ps1 -ReleaseVersion 1.3.3 -Revision r45
```

该脚本拒绝覆盖已有目标，生成：

- `outputs/TuringInsight-1.3.3-win-x64-portable-r45/`
- `outputs/TuringInsight-1.3.3-win-x64-portable-r45.zip`
- `outputs/TuringInsight-1.3.3-win-x64-portable-r45-SHA256SUMS.txt`

输出目录包含主程序、只读 Agent、许可证、第三方告知、产品说明、发布说明、执行状态、91–120 路线图和 Windows 兼容性回归清单。

## 实际控件渲染

构建前自动执行 scripts/verify-ui-layout.ps1。报告和中英文审阅图位于包内 UI_REVIEW；它们明确使用排版压力样本，不能作为实测遥测数据。

## 自动验证

```powershell
.\scripts\validate-release.ps1 -ReleaseVersion 1.3.3 -Revision r45
```

验证会检查 ZIP 内容与 SHA-256，并以 `--once --seed 42` 启动便携 Agent 以确认协议快照结构。它不替代 [Windows 兼容性回归清单](windows-compatibility-regression.md) 中的 Win10/Win11、睡眠恢复、DPI、多显示器、托盘或 HWiNFO 实机检查。

## 签名状态

当前 EXE 与 ZIP 未进行 Authenticode 签名。公开分发前如需要签名，应先完成最终构建、签名所有最终二进制，再生成并发布对应 SHA-256；签名后不得修改包内容。
