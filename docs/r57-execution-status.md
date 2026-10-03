# TuringInsight 1.3.3 r57 执行状态

日期：2026-10-01

## 已完成并实际验证

- Windows 目标 Debug/Release 构建：0 警告、0 错误。
- 应用与 UI 服务自动测试：204/204 通过。
- 实际 Avalonia 控件渲染：总览 10 组 + 八页 70 组，0 个裁切、重叠或缩放往返失败。
- 独立 HUD 生命周期：主程序使用随机当前进程管道名启动 `TuringInsight.Overlay.exe`；8 秒预览后隐藏；主进程退出后 HUD 子进程退出，无残留。
- 便携包包含 `TuringInsight.exe`、`TuringInsight.Agent.exe`、`TuringInsight.Overlay.exe`、PresentMon 2.6.0 x64、MIT 许可证、HUD 技术说明与 UI 审核证据。
- PresentMon 固定文件 SHA-256：`B2A706BC6AD475749E3B7E3409263AA1E6906D45BDCF993F6DBC0F660188F1AF`。

## 本机发现且已正确降级的问题

- 直接运行 PresentMon 对图灵洞见窗口采集时，Windows 返回 `failed to start trace session: access denied`。
- 原因是当前登录令牌尚未具备 Performance Log Users 组权限；程序会显示 `PERMISSION_REQUIRED`，FPS、1% Low 和帧时间保持 `--`，不会使用模拟值。
- 设置页已提供显式“授权真实帧采集”按钮。只有用户点击才会出现 UAC；授权后必须注销并重新登录 Windows，新的登录令牌才会包含组权限。

## 仍需授权和真实游戏后验收

1. 点击设置页“授权真实帧采集”，接受 UAC，注销并重新登录。
2. 分别用 DX11、DX12、Vulkan、OpenGL 游戏验证自动识别、2 秒显示延迟、Alt+Tab 1.5 秒防闪烁与退出清理。
3. 同场景对照 PresentMon 原始 CSV、图灵洞见 HUD 和另一款可信工具；FPS 误差应不超过 1 FPS 或 1%，1% Low 使用 60 秒最差 1% 帧时间平均的倒数。
4. 验证窗口化/无边框全屏、100%/125%/150% DPI、双显示器四角定位。独占全屏不承诺普通置顶窗口可见。
5. 按游戏逐项检查反作弊兼容；图灵洞见不注入、不 Hook、不绕过反作弊。

结论：r57 游戏 HUD 功能链路、隔离、安全降级和发行物已完成；当前机器的真实帧值验收被明确的 Windows 组权限与重新登录步骤阻挡，未标记为通过。
