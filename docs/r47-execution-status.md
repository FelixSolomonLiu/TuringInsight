# r47：第 211–270 步执行状态

## 本轮落地

- 新增聚合层真实数据规范化：越界值、未来样本和过期样本不再伪装成当前正常读数。
- 同刻对照采样新增外部参考模板、设置页显式导入、单位换算、5 秒时间窗口、指标容差和隐私受限 JSON 结论。
- 直读与回环 CPU 温度统一优先 `Tctl/Tdie`，并在详细提示中保留实际 SensorId 与名称。
- Agent 断线重试增加 1–30 秒指数退避，避免高频采样时反复启动或重复出现权限请求。
- 设置页新增的导入按钮通过四种尺寸与中英文实际控件渲染，传感器表和总览也重新验收。

## 自动证据

- `dotnet test HardwareDashboard.sln --no-restore`：领域 31 项、应用/UI 198 项，合计 229 项通过。
- `dotnet build HardwareDashboard.sln --no-restore -warnaserror`：0 警告、0 错误。
- `dotnet format HardwareDashboard.sln --verify-no-changes --no-restore`：通过。
- `scripts/verify-ui-layout.ps1 -Revision r47`：8 页、中英文、四种尺寸共 64 组实际 Avalonia/Skia 控件渲染通过。

## 必须保留为实机待验

- 独立 Win10、真实 Windows DPI、多显示器拔插、睡眠唤醒、托盘点击和 30 分钟稳定性运行。
- 当前设备只有在真实暴露 CPU 温度、风扇或磁盘温度后，才能填写同刻外部参考并判定偏差。
- PawnIO 属于内核驱动变更；r47 未安装，也没有把未授权状态写成已完成。
