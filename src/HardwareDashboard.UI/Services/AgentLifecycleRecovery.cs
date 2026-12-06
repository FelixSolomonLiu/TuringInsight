// SPDX-License-Identifier: GPL-3.0-or-later

namespace HardwareDashboard.UI.Services;

/// <summary>
/// Owns the small state machine between an Agent fault and its next recovery
/// attempt. It deliberately knows nothing about processes, UAC, or Avalonia so
/// the desktop shell can be tested without launching a privileged child.
/// </summary>
public sealed class AgentLifecycleRecovery
{
    private readonly AgentReconnectBackoff _backoff;
    private int _recoveryScheduled;
    private int _consecutivePipeFailures;

    public AgentLifecycleRecovery(AgentReconnectBackoff? backoff = null)
    {
        _backoff = backoff ?? new AgentReconnectBackoff();
    }

    public bool TryScheduleAfterFailure(DateTimeOffset now, out TimeSpan delay)
    {
        if (Interlocked.CompareExchange(ref _recoveryScheduled, 1, 0) != 0)
        {
            delay = TimeSpan.Zero;
            return false;
        }

        delay = _backoff.RecordFailure(now);
        return true;
    }

    public void BeginRecoveryAttempt() => Volatile.Write(ref _recoveryScheduled, 0);

    // The pipe client already disconnects and retries after an interrupted frame.
    // A single timeout (especially on resume) must not replace a healthy elevated
    // Agent with a current-user fallback that loses firmware sensor access.
    public bool RecordPipeFailure() => Interlocked.Increment(ref _consecutivePipeFailures) >= 3;

    public void RecordHealthyFrame() => Volatile.Write(ref _consecutivePipeFailures, 0);

    public void RecordConnected()
    {
        Volatile.Write(ref _recoveryScheduled, 0);
        RecordHealthyFrame();
        _backoff.Reset();
    }

    public bool IsRecoveryScheduled => Volatile.Read(ref _recoveryScheduled) != 0;
}
