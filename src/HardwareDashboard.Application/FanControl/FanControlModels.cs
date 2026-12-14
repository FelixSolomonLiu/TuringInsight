using HardwareDashboard.Domain;

namespace HardwareDashboard.Application.FanControl;

public sealed record FanChannel(string Id, string Name, string Device, string Backend,
    double? Temperature, double? Rpm, double? Duty, double Minimum, double Maximum,
    bool HasWriteInterface, bool Verified, string Reason, string Mode = "Automatic", bool Owned = false);
public sealed record FanControlSnapshot(FanChannel[] Channels, string Message, bool Success = true, int Version = 1, string? RequestId = null);
public sealed record FanControlRequest(string Action, string? ChannelId = null, string Mode = "Fixed",
    double Duty = 60, FanCurvePoint[]? Points = null, int Version = 1, string? RequestId = null, DateTimeOffset? ExpiresAt = null);

public interface IFanControlBackend : IDisposable
{
    FanChannel[] Read();
    void SetDuty(string channelId, double duty);
    void Restore(string channelId);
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
