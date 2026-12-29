# TuringInsight 1.3.3 r58 执行状态

日期：2026-10-01

## 已完成并实际验证

- Windows 目标 Release 构建：0 警告、0 错误；应用与 UI 服务测试 204/204 通过。
- Avalonia 实际控件渲染：总览 10 组 + 八页 70 组，0 个裁切、重叠或缩放往返失败。
- 主程序成功启动独立 `TuringInsight.Overlay.exe`，通过当前用户命名管道发送快照；8 秒桌面预览结束后隐藏，主进程退出后 HUD 子进程退出。
- r58 进一步处理运行循环取消，退出路径不保留故障后台任务。
- 便携包固定携带 PresentMon 2.6.0 x64；SHA-256 为 `B2A706BC6AD475749E3B7E3409263AA1E6906D45BDCF993F6DBC0F660188F1AF`，MIT 许可证随包分发。

## 真实帧数据状态

- 当前 Windows 登录令牌运行 PresentMon 时真实返回 `failed to start trace session: access denied`。
- 程序会显示权限不足，FPS、1% Low、帧时间保持 `--`，不会使用模拟数据。
- 设置页提供显式“授权真实帧采集”按钮；只有点击后才请求 UAC 并把当前账户加入 Performance Log Users。授权后必须注销并重新登录。

## 授权后必须继续的实机验收

1. 对照 PresentMon 原始 CSV，验证 FPS 误差不超过 1 FPS 或 1%，并核验 60 秒窗口的 1% Low。
2. 覆盖 DX11、DX12、Vulkan、OpenGL，以及窗口化、无边框全屏、100%/125%/150% DPI 和双显示器。
3. 核验 2 秒游戏确认、Alt+Tab 1.5 秒防闪烁、`Ctrl+Shift+O`、四角位置与游戏退出清理。
4. 按游戏检查反作弊兼容；本实现不注入、不 Hook、不绕过反作弊。独占全屏暂不承诺普通置顶窗口可见。

结论：r58 的代码、界面、隔离进程、安全降级和便携发行物已完成；真实游戏帧值验收仍需用户完成 Windows 组授权和重新登录，未伪造为已通过。
