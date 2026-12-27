// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Domain;

namespace HardwareDashboard.Application.FanControl;

/// <summary>
/// Honest capability tier advertised per detected cooling channel so any PC/hardware
/// automatically exposes the safest control surface without dead or fake sliders.
/// </summary>
public enum FanControlTier
{
    ReadOnly = 0,
    ThermalProfile = 1,
    PwmControl = 2,
}

public sealed record FanChannel(
    string Id,
    string Name,
    string Device,
    string Backend,
    double? Temperature,
    double? Rpm,
    double? Duty,
    double Minimum,
    double Maximum,
    bool HasWriteInterface,
    bool Verified,
    string Reason,
    string Mode = "Automatic",
    bool Owned = false,
    FanControlTier Tier = FanControlTier.ReadOnly,
    string[]? SupportedModes = null,
    string BlockedReasonCode = "",
    string ValidationProfile = "Standard")
{
    public FanControlTier EffectiveTier =>
        Tier != FanControlTier.ReadOnly
            ? Tier
            : HasWriteInterface ? FanControlTier.PwmControl : FanControlTier.ReadOnly;
}

public sealed record FanControlSnapshot(
    FanChannel[] Channels,
    string Message,
    bool Success = true,
    int Version = 1,
    string? RequestId = null,
    string? MachineFingerprint = null,
    string[]? BackendDiagnostics = null);

public sealed record FanControlRequest(
    string Action,
    string? ChannelId = null,
    string Mode = "Fixed",
    double Duty = 60,
    FanCurvePoint[]? Points = null,
    int Version = 1,
    string? RequestId = null,
    DateTimeOffset? ExpiresAt = null,
    string? ThermalMode = null);

public interface IFanControlBackend : IDisposable
{
    FanChannel[] Read();
    void SetDuty(string channelId, double duty);
    void Restore(string channelId);

    /// <summary>
    /// Optional Tier-B firmware/OS thermal profile switch (e.g. Quiet / Balanced / Performance).
    /// Backends that only support PWM or read-only telemetry leave this unsupported.
    /// </summary>
    void SetThermalMode(string channelId, string mode) =>
        throw new NotSupportedException($"通道 {channelId} 不支持散热档位切换（{mode}）。");

    /// <summary>
    /// Optional baseline restore token (e.g. original Windows power scheme GUID, Lenovo SmartFan code,
    /// or Linux platform_profile) passed to turing_fan_guard for zero-CLR emergency crash rollback.
    /// </summary>
    string? GetGuardianRestoreArgument(string channelId) => null;
}

public static class FanControlPolicy
{
    public static void ValidateTarget(FanChannel channel, double duty)
    {
        if (!channel.HasWriteInterface || !channel.Verified)
            throw new InvalidOperationException("通道尚未通过调速及恢复验证。");
        if (!double.IsFinite(duty) || duty < channel.Minimum || duty > channel.Maximum)
            throw new ArgumentOutOfRangeException(nameof(duty), "输出超出已允许范围。");
        if (channel.Temperature is not (> 0 and < 85) || channel.Rpm is not > 0)
            throw new InvalidOperationException("温度或转速反馈不可用，或已达到保护温度。");
    }

    public static FanCurve ValidateCurve(FanCurvePoint[]? points, double minimum)
    {
        if (points is null || points.Length is < 2 or > 12)
            throw new ArgumentException("曲线需要 2 至 12 个节点。");
        if (points.Any(p => p.TemperatureCelsius is < 20 or > 90 || p.DutyPercent < minimum))
            throw new ArgumentException("曲线节点超出允许温度或最低输出范围。");
        var curve = new FanCurve(points);
        if (curve.Points[^1].TemperatureCelsius > 80 || curve.Points[^1].DutyPercent != 100)
            throw new ArgumentException("曲线须在不高于 80°C 时达到 100%，以保留保护余量。");
        return curve;
    }
}
