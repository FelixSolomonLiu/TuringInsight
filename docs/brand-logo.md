# 图灵洞见品牌 Logo · 01.1

本版从用户确认的 01.1 大标志提取轮廓，拟合为两条可编辑贝塞尔曲线和一个独立圆点。r167 修正 r166 重绘时的比例与曲率偏差。矢量路径、圆点和渐变均可单独编辑，无嵌入位图、字体或外部依赖。

![当前品牌 Logo](images/logo.png)

| 文件 | 用途 |
| --- | --- |
| [SVG 主稿](../src/HardwareDashboard.UI/Assets/turing-insight-logo.svg) | 正式曲线、渐变与圆点 |
| [单色 SVG](../src/HardwareDashboard.UI/Assets/turing-insight-logo-tray.svg) | 托盘及小尺寸，圆点作光学补偿 |
| [白色 SVG](images/logo-white.svg) | 深色背景上的反白标志 |
| [黑色 SVG](images/logo-black.svg) | 浅色背景上的单色标志 |
| [透明 PNG](images/logo.png) | 1024 × 1024 像素 |
| [Windows ICO](../src/HardwareDashboard.UI/Assets/turing-insight-logo.ico) | 16 / 20 / 24 / 32 / 40 / 48 / 64 / 128 / 256 像素 |

SVG 以确认图的实际轮廓为依据，所有单色版本保持同一组曲线和圆点位置。警告和严重状态通过右下角独立角标标识。

[确认图与新旧版本对比](design/logo-01.1-comparison.png)保留了核对依据。按同一 512 × 512 视窗比较，修正稿的二值轮廓交并比为 99.42%，95% 边界距离不超过 1 像素，最大约 2.24 像素。渐变通过图内颜色拟合，颜色与抗锯齿并非逐像素一致。具体方法见[匹配报告](design/logo-01.1-match-report.json)。

## 图形与理念

回旋纹路延续「运行指纹」的识别基础，表达持续观察电脑的运行特征。内侧圆点提供聚焦感。真实、清晰、可追溯是产品持续实践的原则，不能通过 Logo 形状证明。此版本采用已确认的简洁造型。

## 更新与导出

编辑主稿或托盘 SVG 后，在 Windows PowerShell 中运行：

```powershell
./scripts/generate-logo-icon.ps1
Copy-Item src/HardwareDashboard.UI/Assets/turing-insight-logo.png docs/images/logo.png
Copy-Item src/HardwareDashboard.UI/Assets/turing-insight-logo.svg docs/images/logo.svg
```

默认 Fingerprint 路径调用 `export-brand-assets.ps1`，直接解析本项目 SVG 的绝对 M / C / Z 路径、圆和线性渐变。每个 ICO 尺寸独立从矢量以四倍像素采样后缩小一次。新增 SVG 元素或命令时，应同时扩展导出器。

主程序、Agent、Overlay 和安装构建均引用同一 ICO。既有历史截图记录此前界面，本文所列资源为当前品牌源稿。
