// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Domain;

namespace HardwareDashboard.Application.FanControl;

/// <summary>
/// Multi-channel session-scoped ownership manager supporting:
/// - Tier A (PWM/Curve) concurrent control with guardian leases, Zero-RPM wakeup & SlowRamp validation;
/// - Tier B (ThermalProfile) OS/firmware mode switching (Quiet/Balanced/Performance) with clean restore.
/// </summary>
public sealed class FanControlSession(
    IFanControlBackend backend,
    Func<string, IDisposable> acquireGuardian,
    Func<TimeSpan, CancellationToken, Task>? delay = null) : IDisposable
{
    private sealed class OwnedChannelState(IDisposable guardian, FanControlTier tier)
    {
        public IDisposable Guardian { get; } = guardian;
        public FanControlTier Tier { get; } = tier;
        public FanCurve? Curve { get; set; }
        public double Target { get; set; }
        public string? ThermalMode { get; set; }
        public DateTimeOffset LastDecrease { get; set; } = DateTimeOffset.MinValue;
        public long LastDecreaseTicks { get; set; }
        public long LastApplyTicks { get; set; }
    }

    private readonly object _sync = new();
    private readonly HashSet<string> _verified = [];
    private readonly Dictionary<string, double> _validatedMinimum = [];
    private readonly Dictionary<string, OwnedChannelState> _owned = [];
    private readonly HashSet<string> _seenRequests = [];
    private readonly Queue<string> _requestOrder = [];
    private readonly string _fingerprint = MachineFingerprintProvider.Read().ShortFingerprint;
    private long _lastClientTicks = Environment.TickCount64;
    private string _message = "尚未接管风扇，由固件控制。";

    private static string ValidationKey(FanChannel channel) =>
        $"{channel.Id}|{channel.Device}|{channel.Backend}|{channel.Minimum:R}|{channel.Maximum:R}";

    public FanControlSnapshot Snapshot()
    {
        var diagnostics = (backend as CombinedFanControlBackend)?.BackendDiagnostics;
        var channels = backend.Read().Select(c =>
        {
            var tier = c.EffectiveTier;
            bool isVerified;
            bool isOwned;
            double min;
            lock (_sync)
            {
                var key = ValidationKey(c);
                isVerified = tier == FanControlTier.ThermalProfile
                    ? c.HasWriteInterface
                    : _verified.Contains(key);
                isOwned = _owned.ContainsKey(c.Id);
                min = Math.Max(c.Minimum, _validatedMinimum.GetValueOrDefault(key, c.Minimum));
            }
            return c with
            {
                Tier = tier,
                Verified = isVerified,
                Owned = isOwned,
                Minimum = min,
                Reason = isVerified && tier == FanControlTier.PwmControl
                    ? "本会话调速与恢复验证已通过。退出或断连后释放控制；下次启动需重新验证。"
                    : c.Reason,
            };
        }).ToArray();

        return new(channels, _message, MachineFingerprint: _fingerprint, BackendDiagnostics: diagnostics);
    }

    public async Task<FanControlSnapshot> ExecuteAsync(FanControlRequest request, CancellationToken cancellationToken = default)
    {
        Volatile.Write(ref _lastClientTicks, Environment.TickCount64);
        try
        {
            if (request.Version != 1) throw new ArgumentException("不支持的风扇协议版本。");
            if (request.Action == "probe") return Snapshot();
            if (!Guid.TryParse(request.RequestId, out var parsedId) || parsedId == Guid.Empty || request.ExpiresAt is null ||
                request.ExpiresAt <= DateTimeOffset.UtcNow || request.ExpiresAt > DateTimeOffset.UtcNow.AddSeconds(30))
                throw new ArgumentException("控制请求缺少有效关联 ID 或已过期。");
            lock (_sync)
            {
                if (!_seenRequests.Add(request.RequestId)) throw new ArgumentException("重复的控制请求已被拒绝。");
                _requestOrder.Enqueue(request.RequestId);
                if (_requestOrder.Count > 1024) _seenRequests.Remove(_requestOrder.Dequeue());
            }

            if (request.Action == "restore_all")
            {
                Restore();
                return Snapshot();
            }

            var channel = Snapshot().Channels.SingleOrDefault(c => c.Id == request.ChannelId)
                ?? throw new ArgumentException("请选择实际检测到的通道。");

            if (request.Action == "restore")
            {
                bool isOwned;
                lock (_sync) isOwned = channel.Id is not null && _owned.ContainsKey(channel.Id);
                if (!isOwned)
                    throw new InvalidOperationException("本会话未接管此通道，不改动其他软件的控制状态。");
                RestoreChannel(channel.Id!);
                return Snapshot();
            }

            if (request.Action == "set_mode")
            {
                if (channel.EffectiveTier != FanControlTier.ThermalProfile || !channel.HasWriteInterface)
                    throw new InvalidOperationException("该通道不支持散热档位切换。");
                var mode = request.ThermalMode ?? string.Empty;
                if (channel.SupportedModes is not { Length: > 0 } modes || !modes.Contains(mode, StringComparer.OrdinalIgnoreCase))
                    throw new ArgumentException($"通道不支持档位：{mode}");
                var canonical = modes.First(m => m.Equals(mode, StringComparison.OrdinalIgnoreCase));
                var state = TakeOwnership(channel.Id, FanControlTier.ThermalProfile);
                try
                {
                    backend.SetThermalMode(channel.Id, canonical);
                    state.ThermalMode = canonical;
                    state.LastApplyTicks = Environment.TickCount64;
                    _message = $"已切换散热/电源档位：{canonical}（退出或点击恢复可还原）。";
                }
                catch
                {
                    RestoreChannel(channel.Id);
                    throw;
                }
                return Snapshot();
            }

            if (request.Action == "validate")
            {
                bool alreadyOwned;
                lock (_sync) alreadyOwned = _owned.ContainsKey(channel.Id);
                if (alreadyOwned)
                    throw new InvalidOperationException("请先恢复此通道为固件自动，再重新验证。");

                var isZeroRpmGpu = channel.ValidationProfile == "ZeroRpmGpu" && channel.Rpm == 0;
                var isSlowRamp = channel.ValidationProfile == "SlowRamp";
                var hasTachFeedback = channel.Rpm is > 0;
                if (!channel.HasWriteInterface || channel.Mode != "Automatic" ||
                    channel.Temperature is not (> 0 and < 75) ||
                    (!isZeroRpmGpu && (!hasTachFeedback && channel.Duty is not >= 0)))
                {
                    throw new InvalidOperationException("验证需要固件自动模式、有效温度/RPM，且温度低于 75°C；其他控制软件接管时不可验证。");
                }

                var baselineDuty = channel.Duty ?? channel.Minimum;
                var testDuty = isZeroRpmGpu
                    ? Math.Max(channel.Minimum, 55)
                    : Math.Max(channel.Minimum, Math.Max(60, baselineDuty + 15));
                if (testDuty > Math.Min(90, channel.Maximum))
                    throw new InvalidOperationException("当前输出较高，无法安全执行短时升速验证。");

                TakeOwnership(channel.Id, FanControlTier.PwmControl);
                try
                {
                    backend.SetDuty(channel.Id, testDuty);
                    var rampDelay = isSlowRamp ? TimeSpan.FromSeconds(6) : isZeroRpmGpu ? TimeSpan.FromSeconds(5) : TimeSpan.FromSeconds(4);
                    await (delay ?? Task.Delay)(rampDelay, cancellationToken);
                    var observed = backend.Read().Single(c => c.Id == channel.Id);

                    var rpmPassed = isZeroRpmGpu
                        ? observed.Rpm is > 200
                        : isSlowRamp
                            ? observed.Rpm is not null && observed.Rpm >= channel.Rpm * 1.04 && observed.Rpm - channel.Rpm >= 40
                            : observed.Rpm is not null && observed.Rpm >= channel.Rpm * 1.05 && observed.Rpm - channel.Rpm >= 80;
                    // Tachometer-only GPU backends (e.g. AMD ADLX / ADL2 RPM mode) report RPM without duty %.
                    var dutyMatches = observed.Duty is null ? rpmPassed : Math.Abs(observed.Duty.Value - testDuty) <= 5;
                    if (observed.Mode != "Manual" || !dutyMatches ||
                        !rpmPassed || observed.Temperature is not (> 0 and < 80))
                    {
                        throw new InvalidOperationException(isZeroRpmGpu
                            ? "0 RPM 唤醒测试未检测到转速回升，通道继续保持待验证。"
                            : "未确认有效升速响应，通道继续保持待验证。");
                    }

                    // Never sweep below the known-running firmware baseline. Validate the allowed floor explicitly.
                    var floor = isZeroRpmGpu
                        ? Math.Max(channel.Minimum, 40)
                        : Math.Max(channel.Minimum, Math.Ceiling(baselineDuty));
                    backend.SetDuty(channel.Id, floor);
                    await (delay ?? Task.Delay)(TimeSpan.FromSeconds(3), cancellationToken);
                    var atFloor = backend.Read().Single(c => c.Id == channel.Id);
                    var floorDutyMatches = atFloor.Duty is null ? (atFloor.Rpm is > 0) : Math.Abs(atFloor.Duty.Value - floor) <= 5;
                    if (atFloor.Rpm is not > 0 || !floorDutyMatches ||
                        atFloor.Temperature is not (> 0 and < 80))
                    {
                        throw new InvalidOperationException("最低允许输出未取得稳定转速反馈，通道保持待验证。");
                    }

                    RestoreChannel(channel.Id);
                    await (delay ?? Task.Delay)(TimeSpan.FromSeconds(2), cancellationToken);
                    if (backend.Read().Single(c => c.Id == channel.Id).Mode != "Automatic")
                        throw new InvalidOperationException("未确认恢复自动模式。");

                    lock (_sync)
                    {
                        _verified.Add(ValidationKey(channel));
                        _validatedMinimum[ValidationKey(channel)] = floor;
                        _message = isZeroRpmGpu
                            ? $"0 RPM 唤醒、{floor:0}% 最低输出与自动恢复验证通过（{observed.Rpm:0} RPM）。"
                            : $"升速、{floor:0}% 最低输出与自动恢复验证通过：{channel.Rpm:0} → {observed.Rpm:0} RPM；当前已恢复固件自动。";
                    }
                }
                finally
                {
                    bool stillOwned;
                    lock (_sync) stillOwned = _owned.ContainsKey(channel.Id);
                    if (stillOwned) RestoreChannel(channel.Id);
                }
                return Snapshot();
            }

            if (request.Action != "apply") throw new ArgumentException("未知风扇操作。");
            if (channel.EffectiveTier != FanControlTier.PwmControl)
                throw new InvalidOperationException("该通道仅支持散热档位切换或只读监控，不支持百分比 PWM 控制。");
            if (request.Mode is not ("Fixed" or "Curve")) throw new ArgumentException("未知控制模式。");
            var curve = request.Mode == "Curve" ? FanControlPolicy.ValidateCurve(request.Points, channel.Minimum) : null;
            if (curve?.Points.Any(p => p.DutyPercent > channel.Maximum) == true)
                throw new ArgumentException("曲线输出超过该通道的最大范围。");
            var target = curve?.Evaluate(channel.Temperature ?? double.NaN) ?? request.Duty;
            FanControlPolicy.ValidateTarget(channel, target);

            var nowTicks = Environment.TickCount64;
            bool isOwnedNow;
            lock (_sync)
            {
                if (_owned.TryGetValue(channel.Id, out var existing) &&
                    nowTicks - existing.LastApplyTicks < 250)
                {
                    throw new InvalidOperationException("控制命令过于频繁，请稍后重试。");
                }
                isOwnedNow = _owned.ContainsKey(channel.Id);
            }
            if (!isOwnedNow && channel.Mode != "Automatic")
                throw new InvalidOperationException("检测到外部手动控制，请先释放其他工具。");

            var ownedState = TakeOwnership(channel.Id, FanControlTier.PwmControl);
            try
            {
                backend.SetDuty(channel.Id, target);
            }
            catch
            {
                RestoreChannel(channel.Id);
                throw;
            }
            ownedState.LastApplyTicks = Environment.TickCount64;
            ownedState.Target = target;
            ownedState.Curve = curve;
            ownedState.LastDecreaseTicks = Environment.TickCount64;
            lock (_sync)
            {
                _message = curve is null
                    ? $"固定输出 {target:0}% · {_owned.Count} 通道受监护中"
                    : $"温控曲线已应用 · {_owned.Count} 通道受监护中";
            }
            return Snapshot();
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            return Snapshot() with { Message = exception.Message, Success = false };
        }
    }

    public void Tick()
    {
        KeyValuePair<string, OwnedChannelState>[] snapshotOwned;
        lock (_sync)
        {
            if (_owned.Count == 0) return;
            snapshotOwned = _owned.ToArray();
        }

        var nowTicks = Environment.TickCount64;
        if (nowTicks - Volatile.Read(ref _lastClientTicks) > 8_000)
        {
            Restore();
            _message = "保护触发：界面心跳中断；已恢复全部受控通道。";
            return;
        }

        FanChannel[] latest;
        try { latest = backend.Read(); }
        catch (Exception error)
        {
            Restore();
            _message = $"保护触发：{error.Message}；已恢复全部受控通道。";
            return;
        }

        foreach (var (id, state) in snapshotOwned)
        {
            if (state.Tier == FanControlTier.ThermalProfile) continue;
            try
            {
                var current = latest.FirstOrDefault(c => c.Id == id)
                    ?? throw new InvalidOperationException("风扇通道已消失");
                FanControlPolicy.ValidateTarget(current with { Verified = true }, state.Target);
                if (current.Mode != "Manual" || (current.Duty is { } currentDuty && Math.Abs(currentDuty - state.Target) > 5))
                    throw new InvalidOperationException("控制模式或输出已被外部修改");

                if (state.Curve is not null)
                {
                    var desired = state.Curve.Evaluate(current.Temperature!.Value);
                    // A rise is immediate; a fall needs a 3% difference and 8 seconds between steps.
                    if (desired > state.Target + 1 ||
                        (desired < state.Target - 3 && nowTicks - state.LastDecreaseTicks > 8_000))
                    {
                        if (desired < state.Target)
                        {
                            desired = Math.Max(desired, state.Target - 5);
                            state.LastDecreaseTicks = nowTicks;
                        }
                        FanControlPolicy.ValidateTarget(current with { Verified = true }, desired);
                        backend.SetDuty(id, desired);
                        state.Target = desired;
                    }
                }
            }
            catch (Exception error)
            {
                try { RestoreChannel(id); } catch { }
                _message = $"保护触发（{id}）：{error.Message}；已恢复固件自动。";
            }
        }
    }

    private OwnedChannelState TakeOwnership(string id, FanControlTier tier)
    {
        lock (_sync)
        {
            if (_owned.TryGetValue(id, out var existing)) return existing;
        }
        var guardian = acquireGuardian(id);
        var state = new OwnedChannelState(guardian, tier);
        lock (_sync)
        {
            _owned[id] = state;
        }
        return state;
    }

    public void RestoreChannel(string id)
    {
        OwnedChannelState? state;
        lock (_sync)
        {
            if (!_owned.TryGetValue(id, out state)) return;
        }
        backend.Restore(id);
        if (state.Tier == FanControlTier.PwmControl)
        {
            var after = backend.Read().FirstOrDefault(c => c.Id == id)
                ?? throw new IOException("恢复后未检测到该通道；独立监护进程仍在保护此通道。");
            if (after.Mode != "Automatic")
                throw new IOException("恢复自动模式未确认；独立监护进程仍在保护此通道。");
        }
        state.Guardian.Dispose();
        lock (_sync)
        {
            _owned.Remove(id);
            _message = _owned.Count == 0
                ? "已恢复固件自动控制。"
                : $"已恢复通道 {id}；其余 {_owned.Count} 个通道仍受监护。";
        }
    }

    public void Restore()
    {
        IOException? firstError = null;
        string[] ownedIds;
        lock (_sync)
        {
            ownedIds = _owned.Keys.ToArray();
        }
        foreach (var id in ownedIds)
        {
            try { RestoreChannel(id); }
            catch (IOException error) { firstError ??= error; }
        }
        if (firstError is not null) throw firstError;
    }

    public void Dispose()
    {
        try { Restore(); } catch { }
    }
}
