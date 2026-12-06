# r90 执行状态：游戏 HUD 鼠标穿透

## 已实施

- HUD 内容根节点禁用 Avalonia 命中测试。
- Windows 原生窗口收到 `WM_NCHITTEST` 时固定返回 `HTTRANSPARENT`。
- 每次 HUD 打开时附加原生消息钩子，并重新应用透明、工具窗口和不激活样式。
- 样式变更后调用 `SetWindowPos(..., SWP_FRAMECHANGED)`，使 Windows 立即刷新扩展窗口样式。

## 验收标准

1. HUD 覆盖在浏览器、文件资源管理器或普通窗口顶部时，鼠标单击、拖拽、双击和滚轮均操作下方窗口。
2. HUD 不成为活动窗口，不出现在任务栏，也不因鼠标悬停改变焦点。
3. HUD 的实时数值和透明背景仍正常显示。

## 自动化验证

- `GameOverlayClickThroughPolicyTests` 覆盖 `WM_NCHITTEST` 的透明响应以及其他消息不被拦截。
- 仍需在本机分别覆盖浏览器窗口模式与无边框游戏模式做最终实机交互验收。
