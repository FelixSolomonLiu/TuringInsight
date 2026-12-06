// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.UI.Services;

namespace HardwareDashboard.UI.ViewModels;

public partial class MainViewModel
{
    private readonly FanControlReadiness _fanControlReadiness = FanControlReadinessProbe.Probe();
    public FanCurvePreviewModel FanCurvePreview { get; } = new();

    public string FanControlDeviceText =>
        $"{_fanControlReadiness.MachineType} / BIOS {_fanControlReadiness.BiosVersion}";

    public string FanControlReadinessText => IsEnglishLanguage
        ? _fanControlReadiness.IsCandidateModel
            ? "Model identified · Windows write path not validated"
            : "No verified fan-control provider for this model"
        : _fanControlReadiness.IsCandidateModel
            ? "已识别机型 · Windows 写入路径尚未验证"
            : "此机型暂无已验证的风扇控制后端";

    public string FanControlDriverText => IsEnglishLanguage
        ? _fanControlReadiness.PawnIoRegistered
            ? "PawnIO service registered · not write authorization"
            : "PawnIO not detected · firmware remains in control"
        : _fanControlReadiness.PawnIoRegistered
            ? "检测到 PawnIO 服务 · 不代表已获写入授权"
            : "未检测到 PawnIO · 风扇仍由固件控制";

    public bool IsFanControlWriteAvailable => _fanControlReadiness.CanWrite;
}
