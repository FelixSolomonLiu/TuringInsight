using System.Diagnostics;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application.FanControl;

/// <summary>Session-scoped ownership. A separate guardian holds the global lease until recovery completes.</summary>
public sealed class FanControlSession(IFanControlBackend backend, Func<string, IDisposable> acquireGuardian,
    Func<TimeSpan, CancellationToken, Task>? delay = null) : IDisposable
{
    private readonly HashSet<string> _verified = [];
    private readonly Dictionary<string, double> _validatedMinimum = [];
    private readonly HashSet<string> _seenRequests = [];
    private readonly Queue<string> _requestOrder = [];
    private IDisposable? _guardian;
    private string? _owned;
    private FanCurve? _curve;
    private double _target;
    private DateTimeOffset _lastClient = DateTimeOffset.UtcNow;
    private DateTimeOffset _lastDecrease = DateTimeOffset.MinValue;
    private DateTimeOffset _lastApply = DateTimeOffset.MinValue;
    private string _message = "尚未接管风扇，由固件控制。";
    private static string ValidationKey(FanChannel channel) => $"{channel.Id}|{channel.Device}|{channel.Backend}|{channel.Minimum:R}|{channel.Maximum:R}";
    public FanControlSnapshot Snapshot() => new(backend.Read().Select(c => c with { Verified = _verified.Contains(ValidationKey(c)), Owned = _owned == c.Id,
        Minimum = Math.Max(c.Minimum, _validatedMinimum.GetValueOrDefault(ValidationKey(c), c.Minimum)),
        Reason = _verified.Contains(ValidationKey(c)) ? "本会话调速与恢复验证已通过。退出或断连后释放控制；下次启动需重新验证。" : c.Reason }).ToArray(), _message);

    public async Task<FanControlSnapshot> ExecuteAsync(FanControlRequest request, CancellationToken cancellationToken = default)
    {
        _lastClient = DateTimeOffset.UtcNow;
        try
        {
            if (request.Version != 1) throw new ArgumentException("不支持的风扇协议版本。");
            if (request.Action == "probe") return Snapshot();
            if (!Guid.TryParse(request.RequestId, out _) || request.ExpiresAt is null ||
                request.ExpiresAt <= DateTimeOffset.UtcNow || request.ExpiresAt > DateTimeOffset.UtcNow.AddSeconds(30))
                throw new ArgumentException("控制请求缺少有效关联 ID 或已过期。");
            if (!_seenRequests.Add(request.RequestId)) throw new ArgumentException("重复的控制请求已被拒绝。");
            _requestOrder.Enqueue(request.RequestId);
            if (_requestOrder.Count > 1024) _seenRequests.Remove(_requestOrder.Dequeue());
            var channel = Snapshot().Channels.SingleOrDefault(c => c.Id == request.ChannelId)
                ?? throw new ArgumentException("请选择实际检测到的通道。");
            if (request.Action == "restore")
            {
                if (_owned != channel.Id) throw new InvalidOperationException("本会话未接管此通道，不改动其他软件的控制状态。");
                Restore();
                return Snapshot();
            }
            if (request.Action == "validate")
            {
                if (_owned is not null) throw new InvalidOperationException("请先恢复固件自动，再验证通道。");
                if (!channel.HasWriteInterface || channel.Mode != "Automatic" || channel.Duty is not >= 0 ||
                    channel.Temperature is not (> 0 and < 75) || channel.Rpm is not > 0)
                    throw new InvalidOperationException("验证需要固件自动模式、有效温度/RPM，且温度低于 75°C；其他控制软件接管时不可验证。");
                var testDuty = Math.Max(channel.Minimum, Math.Max(60, channel.Duty.Value + 15));
                if (testDuty > Math.Min(90, channel.Maximum)) throw new InvalidOperationException("当前输出较高，无法安全执行短时升速验证。");
                TakeOwnership(channel.Id);
                try
                {
                    backend.SetDuty(channel.Id, testDuty);
                    await (delay ?? Task.Delay)(TimeSpan.FromSeconds(4), cancellationToken);
                    var observed = backend.Read().Single(c => c.Id == channel.Id);
                    if (observed.Mode != "Manual" || observed.Duty is null || Math.Abs(observed.Duty.Value - testDuty) > 5 ||
                        observed.Rpm is null || observed.Rpm < channel.Rpm * 1.05 || observed.Rpm - channel.Rpm < 80 ||
                        observed.Temperature is not (> 0 and < 80))
                        throw new InvalidOperationException("未确认有效升速响应，通道继续保持待验证。");
                    // Never sweep below the known-running firmware baseline. Validate the allowed floor explicitly.
                    var floor = Math.Max(channel.Minimum, Math.Ceiling(channel.Duty.Value));
                    backend.SetDuty(channel.Id, floor);
                    await (delay ?? Task.Delay)(TimeSpan.FromSeconds(3), cancellationToken);
                    var atFloor = backend.Read().Single(c => c.Id == channel.Id);
                    if (atFloor.Rpm is not > 0 || atFloor.Duty is null || Math.Abs(atFloor.Duty.Value - floor) > 5 ||
                        atFloor.Temperature is not (> 0 and < 80))
                        throw new InvalidOperationException("最低允许输出未取得稳定转速反馈，通道保持待验证。");
                    Restore();
                    await (delay ?? Task.Delay)(TimeSpan.FromSeconds(2), cancellationToken);
                    if (backend.Read().Single(c => c.Id == channel.Id).Mode != "Automatic")
                        throw new InvalidOperationException("未确认恢复自动模式。");
                    _verified.Add(ValidationKey(channel));
                    _validatedMinimum[ValidationKey(channel)] = floor;
                    _message = $"升速、{floor:0}% 最低输出与自动恢复验证通过：{channel.Rpm:0} → {observed.Rpm:0} RPM；当前已恢复固件自动。";
                }
                finally { if (_owned is not null) Restore(); }
                return Snapshot();
            }
            if (request.Action != "apply") throw new ArgumentException("未知风扇操作。");
            if (request.Mode is not ("Fixed" or "Curve")) throw new ArgumentException("未知控制模式。");
            var curve = request.Mode == "Curve" ? FanControlPolicy.ValidateCurve(request.Points, channel.Minimum) : null;
            if (curve?.Points.Any(p => p.DutyPercent > channel.Maximum) == true)
                throw new ArgumentException("曲线输出超过该通道的最大范围。");
            var target = curve?.Evaluate(channel.Temperature ?? double.NaN) ?? request.Duty;
            FanControlPolicy.ValidateTarget(channel, target);
            if (DateTimeOffset.UtcNow - _lastApply < TimeSpan.FromMilliseconds(250))
                throw new InvalidOperationException("控制命令过于频繁，请稍后重试。");
            if (_owned is not null && _owned != channel.Id) throw new InvalidOperationException("请先释放当前通道。");
            if (_owned is null && channel.Mode != "Automatic") throw new InvalidOperationException("检测到外部手动控制，请先释放其他工具。");
            TakeOwnership(channel.Id);
            try { backend.SetDuty(channel.Id, target); }
            catch { Restore(); throw; }
            _lastApply = DateTimeOffset.UtcNow;
            _target = target;
            _curve = curve;
            _lastDecrease = DateTimeOffset.UtcNow;
            _message = curve is null ? $"固定输出 {target:0}% · Agent 监护中" : "温控曲线已应用 · Agent 监护中";
            return Snapshot();
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or IOException)
        {
            return new(Snapshot().Channels, exception.Message, false);
        }
    }

    public void Tick()
    {
        if (_owned is null) return;
        try
        {
            if (DateTimeOffset.UtcNow - _lastClient > TimeSpan.FromSeconds(8))
                throw new InvalidOperationException("界面心跳中断");
            var current = backend.Read().Single(c => c.Id == _owned);
            FanControlPolicy.ValidateTarget(current with { Verified = true }, _target);
            if (current.Mode != "Manual" || current.Duty is null || Math.Abs(current.Duty.Value - _target) > 5)
                throw new InvalidOperationException("控制模式或输出已被外部修改");
            if (_curve is not null)
            {
                var desired = _curve.Evaluate(current.Temperature!.Value);
                // A rise is immediate; a fall needs a 3% difference and 8 seconds between steps.
                if (desired > _target + 1 || desired < _target - 3 && DateTimeOffset.UtcNow - _lastDecrease > TimeSpan.FromSeconds(8))
                {
                    if (desired < _target) { desired = Math.Max(desired, _target - 5); _lastDecrease = DateTimeOffset.UtcNow; }
                    FanControlPolicy.ValidateTarget(current with { Verified = true }, desired);
                    backend.SetDuty(_owned, desired);
                    _target = desired;
                }
            }
        }
        catch (Exception error)
        {
            Restore();
            _message = $"保护触发：{error.Message}；已恢复固件自动。";
        }
    }
    private void TakeOwnership(string id)
    {
        if (_owned == id) return;
        _guardian = acquireGuardian(id);
        _owned = id;
    }
    public void Restore()
    {
        if (_owned is null) return;
        backend.Restore(_owned);
        if (backend.Read().Single(c => c.Id == _owned).Mode != "Automatic")
            throw new IOException("恢复自动模式未确认；独立监护进程仍在保护此通道。");
        _owned = null;
        _curve = null;
        _guardian?.Dispose();
        _guardian = null;
        _message = "已恢复固件自动控制。";
    }
    public void Dispose()
    {
        try { Restore(); }
        finally { backend.Dispose(); }
    }
}
