// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.UI.Services;
using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HardwareDashboard.Application.FanControl;
using HardwareDashboard.Domain;

namespace HardwareDashboard.UI.ViewModels;

public partial class MainViewModel
{
    private readonly FanControlClient _fanClient = new();
    private readonly FanControlProfileStore _fanProfiles = new();
    private string? _loadedFanProfileId;
    private string[] _lastBackendDiagnostics = [];
    private string _lastMachineFingerprint = MachineFingerprintProvider.Read().ShortFingerprint;
    private DispatcherTimer? _fanPoll;
    [ObservableProperty] private string _selectedThermalTab = "Zones";
    public bool IsThermalZonesVisible => SelectedThermalTab == "Zones";
    public bool IsThermalTrendsVisible => SelectedThermalTab == "Trends";
    public bool IsFanControlPageVisible => SelectedThermalTab == "Control";
    [ObservableProperty] private bool _isFanControlBusy;
    [ObservableProperty] private string _fanControlMessage = "点击“检测通道”读取实际控制接口；不会自动接管风扇。";
    [ObservableProperty] private FanControlChannelItem? _selectedFanControlChannel;
    [ObservableProperty] private decimal? _fanFixedDuty = 60;
    [ObservableProperty] private bool _useFanCurve;
    public ObservableCollection<FanControlChannelItem> FanControlChannels { get; } = [];
    public string FanControlSelectionText => SelectedFanControlChannel is { } channel
        ? $"{channel.Title}  ·  {channel.Detail}"
        : (IsEnglishLanguage ? "Select a detected fan channel on the left to inspect protocol and safety bounds." : "请在左侧选择一个检测到的风扇通道以查看控制协议与安全边界。");
    public IList<Avalonia.Point> FanEffectivePlotPoints
    {
        get
        {
            if (UseFanCurve)
            {
                return FanCurvePreview.Plot;
            }

            var duty = (double)Math.Clamp(FanFixedDuty ?? 60m, 0m, 100m);
            var y = Math.Clamp(100d - duty, 2d, 98d);
            return [new Avalonia.Point(0, y), new Avalonia.Point(1000, y)];
        }
    }
    public string FanControlStepGuideText
    {
        get
        {
            var hasChannel = FanControlChannels.Count > 0;
            var hasWritable = FanControlChannels.Any(c => c.Channel.HasWriteInterface);
            var hasVerified = SelectedFanControlChannel is { Channel.Verified: true };
            var hasOwned = FanControlChannels.Any(c => c.Channel.Owned);
            var pawnNote = _fanControlReadiness.PawnIoRegistered
                ? string.Empty
                : (IsEnglishLanguage ? " · Motherboard fans need PawnIO driver" : " · 主板风扇需安装 PawnIO 驱动");

            if (hasOwned)
                return IsEnglishLanguage
                    ? "Step 3/3 Active — Guarded by independent watchdog. Click Restore Auto anytime."
                    : "步骤 3/3 控制中 — 独立看门狗监护中，可随时点击“恢复固件自动”。";
            if (hasVerified)
                return IsEnglishLanguage
                    ? "Step 3/3 Ready — Validation passed; adjust duty or curve and click Apply."
                    : "步骤 3/3 就绪 — 安全验证已通过，可设置固定转速或曲线后点击“应用”。";
            if (hasWritable)
                return IsEnglishLanguage
                    ? $"Step 2/3 — Writable channel detected. Select it and click Validate{pawnNote}."
                    : $"步骤 2/3 — 已检测到可控风扇通道，选中后点击“验证安全控制”{pawnNote}。";
            if (hasChannel)
                return IsEnglishLanguage
                    ? $"Step 1/3 — Read-only channels only{pawnNote}."
                    : $"步骤 1/3 — 当前仅为只读通道{pawnNote}。";
            return IsEnglishLanguage
                ? $"Step 1/3 — Click Detect Channels to scan GPU & motherboard fans{pawnNote}."
                : $"步骤 1/3 — 点击“检测通道”扫描显卡与主板风扇{pawnNote}。";
        }
    }
    public bool IsThermalProfileChannelSelected => SelectedFanControlChannel?.Channel.EffectiveTier == FanControlTier.ThermalProfile;
    public bool IsPwmChannelSelected => SelectedFanControlChannel is null || SelectedFanControlChannel.Channel.EffectiveTier == FanControlTier.PwmControl;
    public bool CanSetThermalProfileMode => !IsFanControlBusy && SelectedFanControlChannel is { Channel: { HasWriteInterface: true } ch } && ch.EffectiveTier == FanControlTier.ThermalProfile;
    public bool CanValidateFanChannel => !IsFanControlBusy && SelectedFanControlChannel is { Channel: { HasWriteInterface: true, Verified: false, Mode: "Automatic" } ch } &&
        ch.EffectiveTier == FanControlTier.PwmControl &&
        (ch.Rpm > 0 || (ch.ValidationProfile == "ZeroRpmGpu" && ch.Rpm == 0));
    public bool CanApplyFanControl => !IsFanControlBusy && SelectedFanControlChannel is { Channel: { Verified: true, HasWriteInterface: true, Rpm: > 0, Temperature: > 0 and < 85 } ch } &&
        ch.EffectiveTier == FanControlTier.PwmControl;
    public bool CanRestoreFanControl => !IsFanControlBusy && FanControlChannels.Any(c => c.Channel.Owned);
    public bool IsFanControlIdle => !IsFanControlBusy;

    [RelayCommand]
    private void SelectThermalTab(string? tab)
    {
        SelectedThermalTab = tab is "Trends" or "Control" ? tab : "Zones";
        SyncFanControlPolling();
    }

    private void SyncFanControlPolling()
    {
        var shouldPoll = IsThermalPage && IsFanControlPageVisible && !IsDisposed;
        if (shouldPoll)
        {
            if (_fanPoll is null)
            {
                _fanPoll = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                _fanPoll.Tick += async (_, _) =>
                {
                    if (!IsFanControlBusy && !IsDisposed && IsThermalPage && IsFanControlPageVisible)
                    {
                        try
                        {
                            await RunFanRequestAsync(new("probe"));
                        }
                        catch (ObjectDisposedException)
                        {
                            // Shutting down while the periodic probe fired.
                        }
                        catch (Exception exception)
                        {
                            ApplicationRuntimeLog.Write("FanControlPoll", exception);
                        }
                    }
                };
            }

            if (!_fanPoll.IsEnabled)
            {
                _fanPoll.Start();
                _ = RunFanRequestAsync(new("probe"));
            }
        }
        else if (_fanPoll is { IsEnabled: true })
        {
            _fanPoll.Stop();
        }
    }
    partial void OnSelectedThermalTabChanged(string value)
    {
        OnPropertyChanged(nameof(IsThermalZonesVisible));
        OnPropertyChanged(nameof(IsThermalTrendsVisible));
        OnPropertyChanged(nameof(IsFanControlPageVisible));
        SyncFanControlPolling();
    }
    partial void OnSelectedFanControlChannelChanged(FanControlChannelItem? value)
    {
        if (value is not null && value.Channel.Id != _loadedFanProfileId)
        {
            _loadedFanProfileId = value.Channel.Id;
            if (_fanProfiles.Load(value.Channel) is { Points.Length: 4 } profile)
            {
                FanFixedDuty = profile.Duty;
                UseFanCurve = profile.UseCurve;
                for (var i = 0; i < 4; i++)
                {
                    FanCurvePreview.Points[i].Temperature = (decimal)profile.Points[i].TemperatureCelsius;
                    FanCurvePreview.Points[i].Duty = (decimal)profile.Points[i].DutyPercent;
                }
            }
        }
        NotifyFanControls();
    }
    partial void OnFanFixedDutyChanged(decimal? value) => OnPropertyChanged(nameof(FanEffectivePlotPoints));
    partial void OnUseFanCurveChanged(bool value) => OnPropertyChanged(nameof(FanEffectivePlotPoints));
    partial void OnIsFanControlBusyChanged(bool value) => NotifyFanControls();
    private void NotifyFanControls()
    {
        OnPropertyChanged(nameof(FanControlSelectionText));
        OnPropertyChanged(nameof(FanControlStepGuideText));
        OnPropertyChanged(nameof(FanEffectivePlotPoints));
        OnPropertyChanged(nameof(IsThermalProfileChannelSelected));
        OnPropertyChanged(nameof(IsPwmChannelSelected));
        OnPropertyChanged(nameof(CanSetThermalProfileMode));
        OnPropertyChanged(nameof(CanValidateFanChannel));
        OnPropertyChanged(nameof(CanApplyFanControl));
        OnPropertyChanged(nameof(CanRestoreFanControl));
        OnPropertyChanged(nameof(IsFanControlIdle));
    }

    [RelayCommand]
    private void ApplyFanCurvePreset(string? preset)
    {
        var minDuty = SelectedFanControlChannel is { } sel ? (decimal)Math.Clamp(sel.Channel.Minimum, 20, 100) : 40m;
        (decimal T, decimal D)[] nodes = preset switch
        {
            "Quiet" => [(35m, Math.Max(minDuty, 40m)), (55m, Math.Max(minDuty, 50m)), (70m, Math.Max(minDuty, 70m)), (80m, 100m)],
            "Performance" => [(35m, Math.Max(minDuty, 55m)), (50m, Math.Max(minDuty, 75m)), (65m, Math.Max(minDuty, 90m)), (75m, 100m)],
            _ => [(38m, Math.Max(minDuty, 45m)), (55m, Math.Max(minDuty, 60m)), (68m, Math.Max(minDuty, 80m)), (78m, 100m)],
        };
        for (var i = 0; i < Math.Min(nodes.Length, FanCurvePreview.Points.Count); i++)
        {
            FanCurvePreview.Points[i].Temperature = nodes[i].T;
            FanCurvePreview.Points[i].Duty = nodes[i].D;
        }
        OnPropertyChanged(nameof(FanEffectivePlotPoints));
    }
    [RelayCommand]
    private Task DetectFanChannels() => RunFanRequestAsync(new("probe"));
    [RelayCommand]
    private Task ValidateFanChannel() => RunFanRequestAsync(new("validate", SelectedFanControlChannel?.Channel.Id));
    [RelayCommand]
    private Task RestoreFanControl() => RunFanRequestAsync(new("restore_all"));
    [RelayCommand]
    private Task SetThermalProfileMode(string? mode) =>
        SelectedFanControlChannel is { Channel.Id: { } id } && !string.IsNullOrWhiteSpace(mode)
            ? RunFanRequestAsync(new("set_mode", id, ThermalMode: mode))
            : Task.CompletedTask;
    [RelayCommand]
    private void ExportFanCompatibilityReport()
    {
        try
        {
            var path = FanCompatibilityReportService.ExportToFile(
                FanControlChannels.Select(c => c.Channel).ToArray(),
                _lastBackendDiagnostics);
            FanControlMessage = IsEnglishLanguage
                ? $"Compatibility report saved: {path}"
                : $"已导出硬件兼容报告：{path}";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            FanControlMessage = (IsEnglishLanguage ? "Failed to export report: " : "导出兼容报告失败：") + error.Message;
        }
    }
    [RelayCommand]
    private async Task ApplyFanControl()
    {
        try
        {
            if (FanFixedDuty is null) throw new ArgumentException("请输入固定占空比。");
            FanCurvePoint[]? points = UseFanCurve ? FanCurvePreview.Points.Select(p =>
                new FanCurvePoint((double)(p.Temperature ?? throw new ArgumentException("曲线温度不可为空。")),
                    (double)(p.Duty ?? throw new ArgumentException("曲线输出不可为空。")))).ToArray() : null;
            await RunFanRequestAsync(new("apply", SelectedFanControlChannel?.Channel.Id,
                UseFanCurve ? "Curve" : "Fixed", (double)FanFixedDuty.Value, points));
        }
        catch (ArgumentException error) { FanControlMessage = error.Message; }
    }
    private async Task RunFanRequestAsync(FanControlRequest request)
    {
        if (IsFanControlBusy || IsDisposed) return;
        IsFanControlBusy = true;
        if (request.Action == "validate") FanControlMessage = "正在执行短时升速与自动恢复验证，请保持窗口打开。";
        try
        {
            var response = await _fanClient.SendAsync(request);
            if (IsDisposed) return;
            if (!string.IsNullOrWhiteSpace(response.MachineFingerprint)) _lastMachineFingerprint = response.MachineFingerprint;
            if (response.BackendDiagnostics is { Length: > 0 }) _lastBackendDiagnostics = response.BackendDiagnostics;
            var selected = SelectedFanControlChannel?.Channel.Id;
            FanControlChannels.Clear();
            foreach (var channel in response.Channels) FanControlChannels.Add(new(channel, IsEnglishLanguage));
            SelectedFanControlChannel = FanControlChannels.FirstOrDefault(c => c.Channel.Id == selected) ?? FanControlChannels.FirstOrDefault();
            FanControlMessage = response.Message;
            if (request.Action == "validate" && response.Success && SelectedFanControlChannel is { } validated)
            {
                var minimum = (decimal)validated.Channel.Minimum;
                FanFixedDuty = Math.Max(FanFixedDuty ?? 60, minimum);
                foreach (var point in FanCurvePreview.Points) point.Duty = Math.Max(point.Duty ?? minimum, minimum);
            }
            if (request.Action == "apply" && response.Success && SelectedFanControlChannel is { } applied)
            {
                try
                {
                    var points = FanCurvePreview.Points.Where(p => p.Temperature.HasValue && p.Duty.HasValue)
                        .Select(p => new FanCurvePoint((double)p.Temperature!.Value, (double)p.Duty!.Value)).ToArray();
                    _fanProfiles.Save(applied.Channel, new FanControlProfile(FanFixedDuty ?? 60, UseFanCurve, points));
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
                { FanControlMessage += " 编辑参数保存失败：" + error.Message; }
            }
            OnPropertyChanged(nameof(IsFanControlWriteAvailable));
            OnPropertyChanged(nameof(FanControlReadinessText));
        }
        catch (Exception error) { FanControlMessage = error.Message; }
        finally { IsFanControlBusy = false; }
    }
    private readonly FanControlReadiness _fanControlReadiness = FanControlReadinessProbe.Probe();
    private FanCurvePreviewModel? _fanCurvePreview;
    public FanCurvePreviewModel FanCurvePreview
    {
        get
        {
            if (_fanCurvePreview is null)
            {
                _fanCurvePreview = new FanCurvePreviewModel();
                _fanCurvePreview.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(FanCurvePreviewModel.Plot))
                    {
                        OnPropertyChanged(nameof(FanEffectivePlotPoints));
                    }
                };
            }

            return _fanCurvePreview;
        }
    }

    public string FanControlDeviceText =>
        $"{_fanControlReadiness.MachineType} / BIOS {_fanControlReadiness.BiosVersion} · FP {_lastMachineFingerprint}";

    public string FanControlReadinessText => IsEnglishLanguage
        ? "Open Fan Control to detect channels; only verified channels can be controlled."
        : "前往风扇控制检测通道；仅对本会话已验证通道开放调速。";

    public string FanControlDriverText => IsEnglishLanguage
        ? _fanControlReadiness.PawnIoRegistered
            ? "PawnIO service registered · not write authorization"
            : "PawnIO not detected · firmware remains in control"
        : _fanControlReadiness.PawnIoRegistered
            ? "检测到 PawnIO 服务 · 不代表已获写入授权"
            : "未检测到 PawnIO · 风扇仍由固件控制";

    public bool IsFanControlWriteAvailable => FanControlChannels.Any(c => c.Channel.Verified);
}

public sealed record FanControlChannelItem(FanChannel Channel, bool English = false)
{
    public string Title => $"{(English ? Channel.Name : SensorReadingItemViewModel.LocalizeCommonSensorName(Channel.Name))} · {Channel.Device}";
    public string TierLabel => Channel.EffectiveTier switch
    {
        FanControlTier.PwmControl => English ? "PWM / Curve" : "PWM / 曲线",
        FanControlTier.ThermalProfile => English ? "Mode Switch" : "档位模式",
        _ => English ? "Read Only" : "只读监控",
    };
    public string State
    {
        get
        {
            if (Channel.EffectiveTier == FanControlTier.ThermalProfile)
                return $"{TierLabel} · {(Channel.HasWriteInterface ? (English ? "Ready" : "可切换") : (English ? "Locked" : "只读"))}";
            var status = Channel.Verified ? (English ? "Validated" : "已验证")
                : Channel.HasWriteInterface ? (English ? "Validation required" : "待验证")
                : (English ? "Read only" : "仅可读取");
            return $"{TierLabel} · {status}";
        }
    }
    public string Detail
    {
        get
        {
            var mode = English
                ? Channel.Mode
                : Channel.Mode switch
                {
                    "Automatic" => "固件自动",
                    "Fixed" => "固定占空比",
                    "Curve" => "温控曲线",
                    "Quiet" => "安静 / 节能",
                    "Balanced" => "均衡 / 自动",
                    "Performance" => "性能 / 狂暴",
                    _ => Channel.Mode,
                };
            var range = Channel.EffectiveTier == FanControlTier.PwmControl
                ? $" · {Channel.Minimum:0}–{Channel.Maximum:0}%"
                : string.Empty;
            var codeSuffix = string.IsNullOrWhiteSpace(Channel.BlockedReasonCode) ? string.Empty : $" [{Channel.BlockedReasonCode}]";
            return $"{Channel.Backend} · {mode}{range}{codeSuffix}\n{Channel.Reason}";
        }
    }
    public string Readings => Channel.EffectiveTier == FanControlTier.ThermalProfile
        ? (English ? $"Mode: {Channel.Mode}" : $"当前档位：{Channel.Mode}")
        : $"{Format(Channel.Temperature, "°C")}  /  {Format(Channel.Rpm, " RPM")}  /  {Format(Channel.Duty, "%")}";
    private static string Format(double? value, string unit) => value is { } v ? v.ToString("0", CultureInfo.CurrentCulture) + unit : "--";
}
