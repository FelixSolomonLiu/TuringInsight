# Windows 发行：安装向导与便携包

图灵洞见（TuringInsight）1.3.3 面向 Windows 10 1809 及以上、Windows 11 的 x64 设备。当前提供带向导的 EXE 安装包与 ZIP 便携包；不使用 MSI。

## EXE 安装向导

运行 `TuringInsight-<版本>-win-x64-setup-<修订>.exe` 后，按向导选择语言（简体中文或 English）、接受许可证、确认安装位置与开始菜单文件夹，再决定是否创建桌面快捷方式。默认安装到当前用户的 `%LOCALAPPDATA%\Programs\TuringInsight`，无需管理员权限。安装完毕可自行选择是否立即启动，默认不勾选。

安装程序会在图灵洞见仍在运行时要求先关闭；不会强制结束正在运行的窗口。卸载入口位于开始菜单及 Windows“已安装的应用”。安装和卸载不安装驱动、服务、计划任务，也不会自动开启开机启动。

卸载程序默认只移除安装目录和快捷方式。配置、历史记录及 Agent 日志位于当前用户应用数据目录，不由卸载器自动清除，以免误删用户数据；如需清理，请先在应用设置页检查数据维护入口。

## ZIP 便携包

解压 `TuringInsight-<版本>-win-x64-portable-<修订>.zip` 到用户可写目录，再运行 `TuringInsight.exe`。退出程序后可以删除解压目录；用户配置与历史记录同样独立存放，不随便携目录删除。便携包不会创建快捷方式或系统卸载入口。

## 从源码构建

安装包使用现有同修订号的便携目录作为完整载荷；若目录不存在，脚本先构建便携版。构建安装包需要 Inno Setup 6 的 `ISCC.exe`：

```powershell
.\scripts\build-installer.ps1
```

脚本拒绝覆盖已有发行物，并生成安装 EXE 与 SHA-256 校验文件。便携版单独构建：

```powershell
.\scripts\build-portable.ps1
```

## GitHub Actions 发布

仓库上传到 GitHub 后，可在 **Actions → Build Windows installer → Run workflow** 手动构建单个安装 EXE，并从运行结果下载 `TuringInsight-windows-x64-installer` 工件。推送与 `Directory.Build.props` 版本一致的标签（例如当前版本 `v1.3.3-r160`）时，工作流会构建同一安装包，并将安装 EXE 和 SHA-256 校验文件附加到 GitHub Release。发布内容只有一个供用户运行的安装程序；Agent 和 HUD 作为安装目录内的应用组件部署。

安装向导使用 [Inno Setup](https://jrsoftware.org/isinfo.php)；简体中文向导翻译来自 [kira-96/Inno-Setup-Chinese-Simplified-Translation](https://github.com/kira-96/Inno-Setup-Chinese-Simplified-Translation)，固定到提交 `1ff90acc4ed4aee82b1cda43253243deee3daed4`。其 MIT 许可证保存在源码的 `installer/Languages/LICENSE`，并随安装包安装到 `LICENSES/Inno-Setup-Chinese-Translation-MIT.txt`。

## 验证与签名

可用 `Get-FileHash -Algorithm SHA256` 比对校验文件。构建成功只代表安装包可生成、完整载荷被打入；仍需在目标设备上确认安装、快捷方式、运行、卸载及 Win10/Win11 兼容性。未提供证书时，安装包没有 Authenticode 签名，Windows 可能显示未知发布者或 SmartScreen 提示；不要把未签名包称作已签名正式发行物。本机 Inno Setup 编译器标注为“Non-commercial use only”；若要商业分发，须先核对并满足其现行许可要求。
